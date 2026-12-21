using System.Security.Cryptography;
using System.Text;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.MoveIn;
using Xunit;

namespace Ogive.Tests;

/// <summary>Made-up setups of GMP and Gordon's Reloading Tool, in temp folders only (never a real one on this
/// computer): a portable GMP, an installed GMP whose loads are found through its session, and Gordon's Reloading Tool's
/// folder with its cfg. Shared by the tests and the moving-in fuzz tests.</summary>
static class MadeUpSetups
{
    public static UserEntry Gun(string name, string barrel = "600") =>
        DbEntry.Blank("gun").With("name", name).With("cdate", "2026-11-01").With("mode", "userfile").With("descr", barrel);

    public static UserEntry Bullet(string maker, string name) =>
        DbEntry.Blank("projectile").With("mname", maker).With("pname", name).With("cdate", "2026-11-01").With("mode", "userfile");

    /// <summary>A load saved by GMP's own code, with a made-up identity.</summary>
    public static string Load(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        using var s = LoadSession.New();
        s.Doc.Set("caliber", "CaliberName", "6.5 Test");
        s.Doc.Set("propellant", "mname", "Maker");
        s.Doc.Set("propellant", "pname", "P " + name);
        string path = Path.Combine(folder, name + ".grtload");
        s.Save(path);
        return path;
    }

    public static void Powder(string userData, string name)
    {
        var store = Bnp1PowderStore.Load(Path.Combine(userData, "bnp1-powders.json"));
        store.Set(new PowderName("Maker", name), new Bnp1Entry(Bnp1Base.Double, Bnp1Book.FromBookBa(0.5), "user", null, new DateTime(2026, 11, 1)));
    }

    public static LastOpen Session(IReadOnlyList<string>? paths = null) => new(paths ?? [], 0, Imperial: true, GuiLanguage: "de",
        Bnp1Model: true, Bnp1HeatLoss: 0.5, Bnp1Covolume: true, ObtChronoDistance: 4.5, ObtHalfNodes: true);

    /// <summary>A portable GMP: UserData (two guns, a bullet, a BNP1 powder, its session) and Loads (two loads, a
    /// damaged one and a note). Returns the GMP folder.</summary>
    public static string PortableGmp(string root)
    {
        string gmp = Path.Combine(root, "GRTMultiPlatform"), data = Path.Combine(gmp, UserDb.PortableFolderName), loads = Path.Combine(gmp, "Loads");
        Directory.CreateDirectory(data);
        UserDb.WriteFile("gun", [Gun("Range rifle"), Gun("Hunter", "560")], Path.Combine(data, "gun.xml"));
        UserDb.WriteFile("projectile", [Bullet("Maker", "B 140")], Path.Combine(data, "projectile.xml"));
        Powder(data, "P 1");
        LastOpen.Write(Path.Combine(data, PortableStart.SessionFile), Session());
        Load(loads, "Ladder");
        Load(loads, "Seating");
        File.WriteAllText(Path.Combine(loads, "Broken.grtload"), "not a load");
        File.WriteAllText(Path.Combine(loads, "notes.txt"), "made up");
        return gmp;
    }

    /// <summary>An installed GMP's user folder: a gun and a session whose open and recent loads sit in one folder.</summary>
    public static string InstalledGmp(string root)
    {
        string user = Path.Combine(root, "GRTMultiPlatform"), loads = Path.Combine(root, "My loads");
        Directory.CreateDirectory(user);
        UserDb.WriteFile("gun", [Gun("Bench gun")], Path.Combine(user, "gun.xml"));
        string a = Load(loads, "One"), b = Load(loads, "Two");
        LastOpen.Write(Path.Combine(user, PortableStart.SessionFile), Session([a]) with { Recent = [b, a] });
        return user;
    }

    public const string Cfg = "[GordonsReloadingTool][3.0.0][CFG]\r\nWindowLeft = 10\r\nValueUnits = system=imperial\r\nGuiLanguage = de\r\n";

    /// <summary>Gordon's Reloading Tool's folder: a gun table and its cfg.</summary>
    public static string Gordons(string root, string cfg = Cfg)
    {
        string folder = Path.Combine(root, "GordonsReloadingTool");
        Directory.CreateDirectory(folder);
        UserDb.WriteFile("gun", [Gun("Old rifle")], Path.Combine(folder, "gun.xml"));
        File.WriteAllText(Path.Combine(folder, GordonsCfg.FileName), cfg);
        return folder;
    }

    /// <summary>Every file's bytes and time and every folder's listing and time, under <paramref name="root"/>.</summary>
    public static string Fingerprint(string root)
    {
        var sb = new StringBuilder();
        sb.Append(Directory.GetLastWriteTimeUtc(root).Ticks).Append('\n');
        foreach (var path in Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            sb.Append(Path.GetRelativePath(root, path)).Append('|');
            if (File.Exists(path))
                sb.Append(new FileInfo(path).Length).Append('|').Append(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))))
                    .Append('|').Append(File.GetLastWriteTimeUtc(path).Ticks);
            else sb.Append("dir|").Append(Directory.GetLastWriteTimeUtc(path).Ticks);
            sb.Append('\n');
        }
        return sb.ToString();
    }
}

/// <summary>The moving-in wizard. It finds a setup of GMP or Gordon's Reloading Tool, reports
/// what it holds and what it skips and why, copies it or uses it where it is, and never changes the originals.</summary>
[Collection("Language")]   // its wizard sets the language back to English on Dispose: the first Loc.Use("en") of a run
                           // changes the culture (en to the system's own) and Loc.Changed reaches every live shell
public class Round39MoveInTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static string Scratch() => TestHome.NewFolder("movein-scratch");

    static IEnumerable<string> Tags(IEnumerable<MoveInNote> notes) => notes.Select(n => n.Tag);

    [Fact]
    public void A_portable_GMP_is_found_with_its_entries_powders_loads_and_settings()
    {
        string gmp = MadeUpSetups.PortableGmp(TestHome.NewFolder("movein-portable"));
        Assert.Equal(MoveInKind.PortableGmp, MoveIn.Classify(gmp));
        var s = MoveIn.Scan(new MoveInPlace(gmp, MoveInKind.PortableGmp), Scratch(), Ct)!;

        Assert.Equal(Path.Combine(gmp, "UserData"), s.UserData);
        Assert.Equal(Path.Combine(gmp, "Loads"), s.Loads);
        Assert.Equal(3, s.EntryCount);
        Assert.Equal(2, s.Entries["gun"]);
        Assert.Equal(1, s.Powders);
        Assert.Equal(3, s.LoadCount);                       // two loads and the broken one; the note is no load
        Assert.Equal("Broken.grtload", Path.GetFileName(Assert.Single(s.BadLoads)));
        Assert.Equal(new MoveInSettings(true, "de", 0.5, true, 4.5, true), s.Settings);
        Assert.True(s.CanUseInPlace);
        Assert.Equal(["entries", "powders", "units", "language", "model", "loads"], Tags(s.Found));
        Assert.Equal(["load-damaged"], Tags(s.Skipped));
        Assert.All(s.Found.Concat(s.Skipped), n => Assert.False(string.IsNullOrWhiteSpace(n.Text)));
        Assert.Contains("Broken.grtload", s.Skipped[0].Text);
        MoveIn.Forget([s]);
    }

    [Fact]
    public void An_installed_GMP_finds_its_loads_folder_through_its_session()
    {
        string root = TestHome.NewFolder("movein-installed");
        string user = MadeUpSetups.InstalledGmp(root);
        Assert.Equal(MoveInKind.Gmp, MoveIn.Classify(user));
        var s = MoveIn.Scan(new MoveInPlace(user, MoveInKind.Gmp), Scratch(), Ct)!;
        Assert.Equal(Path.Combine(root, "My loads"), s.Loads);
        Assert.Equal(2, s.LoadCount);
        Assert.Equal(1, s.EntryCount);
        Assert.Equal(0, s.Powders);
        Assert.Equal(user, MoveIn.InPlaceFolder(s));
        Assert.Empty(s.Skipped);
        MoveIn.Forget([s]);
    }

    [Fact]
    public void Gordons_Reloading_Tool_is_copied_never_used_in_place_and_says_what_it_lacks()
    {
        string folder = MadeUpSetups.Gordons(TestHome.NewFolder("movein-gordons"));
        Assert.Equal(MoveInKind.Gordons, MoveIn.Classify(folder));
        var s = MoveIn.Scan(new MoveInPlace(folder, MoveInKind.Gordons), Scratch(), Ct)!;
        Assert.False(s.CanUseInPlace);
        Assert.Equal(1, s.EntryCount);
        Assert.True(s.Settings.Imperial);
        Assert.Null(s.Settings.Language);                  // its cfg's language is its own, not GMP's codes
        Assert.Equal(["entries", "units"], Tags(s.Found));
        Assert.Equal(["powders-none", "language-gordons", "loads-unknown"], Tags(s.Skipped));
        MoveIn.Forget([s]);
    }

    [Fact]
    public void Folders_are_told_apart_and_an_empty_or_missing_one_holds_nothing()
    {
        string root = TestHome.NewFolder("movein-classify");
        string tablesOnly = Path.Combine(root, "Copy of GordonsReloadingTool"), plain = Path.Combine(root, "tables"), empty = Path.Combine(root, "empty");
        foreach (var f in new[] { tablesOnly, plain, empty }) Directory.CreateDirectory(f);
        UserDb.WriteFile("gun", [MadeUpSetups.Gun("x")], Path.Combine(tablesOnly, "gun.xml"));
        UserDb.WriteFile("gun", [MadeUpSetups.Gun("x")], Path.Combine(plain, "gun.xml"));
        Assert.Equal(MoveInKind.Gordons, MoveIn.Classify(tablesOnly));
        Assert.Equal(MoveInKind.Gmp, MoveIn.Classify(plain));
        Assert.Null(MoveIn.Classify(empty));
        Assert.Null(MoveIn.Classify(Path.Combine(root, "missing")));
        var nothing = MoveIn.Scan(new MoveInPlace(empty, MoveInKind.Gmp), Scratch(), Ct)!;
        Assert.False(nothing.HasAnything);                 // scanned, but Find leaves it out
        Assert.Empty(nothing.Found.Concat(nothing.Skipped));
        MoveIn.Forget([nothing]);
        Assert.Null(MoveIn.Scan(new MoveInPlace(Path.Combine(root, "missing"), MoveInKind.Gmp), Scratch(), Ct));
        Assert.Empty(MoveIn.Find([new(empty, MoveInKind.Gmp), new(Path.Combine(root, "missing"), MoveInKind.Gordons)], Scratch(), Ct));
    }

    [Fact]
    public void Find_looks_at_each_folder_once()
    {
        string gmp = MadeUpSetups.PortableGmp(TestHome.NewFolder("movein-once"));
        var found = MoveIn.Find([new(gmp, MoveInKind.PortableGmp), new(gmp + Path.DirectorySeparatorChar, MoveInKind.PortableGmp)], Scratch(), Ct);
        Assert.Single(found);
        MoveIn.Forget(found);
    }

    [Fact]
    public void Looking_and_copying_never_change_the_originals()
    {
        string root = TestHome.NewFolder("movein-hash");
        string portable = MadeUpSetups.PortableGmp(Path.Combine(root, "stick"));
        string installed = MadeUpSetups.InstalledGmp(Path.Combine(root, "pc"));
        string gordons = MadeUpSetups.Gordons(Path.Combine(root, "old"));
        File.WriteAllText(Path.Combine(installed, "projectile.xml"), "<damaged");      // a damaged table, read and skipped
        string before = MadeUpSetups.Fingerprint(root);

        var found = MoveIn.Find([new(portable, MoveInKind.PortableGmp), new(installed, MoveInKind.Gmp), new(gordons, MoveInKind.Gordons)], Scratch(), Ct);
        Assert.Equal(3, found.Count);
        string target = TestHome.NewFolder("movein-target");
        foreach (var s in found)
        {
            var r = MoveIn.Copy(s, new MoveInChoice(), MoveIn.NewCopyFolder(target, new DateTime(2026, 12, 6, 9, 30, 0)), Path.Combine(target, "Loads"));
            Assert.NotNull(r.UserFolder);
        }
        MoveIn.Forget(found);

        Assert.Equal(before, MadeUpSetups.Fingerprint(root));
    }

    [Fact]
    public void A_copy_brings_the_entries_the_powders_and_new_loads_only()
    {
        string gmp = MadeUpSetups.PortableGmp(TestHome.NewFolder("movein-copy"));
        var s = MoveIn.Scan(new MoveInPlace(gmp, MoveInKind.PortableGmp), Scratch(), Ct)!;
        string data = TestHome.NewFolder("movein-copy-data"), loads = TestHome.NewFolder("movein-copy-loads");
        File.WriteAllText(Path.Combine(loads, "Ladder.grtload"), "mine");               // already there: never replaced
        string root = MoveIn.NewCopyFolder(data, new DateTime(2026, 12, 6, 9, 30, 0));
        Assert.Equal("Moved in 2026-12-06 0930", Path.GetFileName(root));

        var r = MoveIn.Copy(s, new MoveInChoice(), root, loads);

        Assert.Equal((3, 1, 1), (r.Entries, r.Powders, r.Loads));
        Assert.Equal(Path.Combine(root, "UserData"), r.UserFolder);
        Assert.Empty(r.Failed);
        var user = new UserDb(r.UserFolder!);
        Assert.Equal(["Range rifle", "Hunter"], user.Entries("gun").Select(e => e.Get("name")));
        Assert.Single(Bnp1PowderStore.ReadSaved(Path.Combine(r.UserFolder!, "bnp1-powders.json")));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(loads, "Ladder.grtload")));
        Assert.True(File.Exists(Path.Combine(loads, "Seating.grtload")));
        Assert.False(File.Exists(Path.Combine(loads, "Broken.grtload")));
        Assert.False(File.Exists(Path.Combine(loads, "notes.txt")));
        Assert.Equal(["loads-there", "loads-other"], Tags(r.Left));
        Assert.All(r.Left, n => Assert.Contains("1", n.Text));

        // a second copy gets its own folder, never the first one
        Directory.CreateDirectory(root);
        Assert.Equal("Moved in 2026-12-06 0930 (2)", Path.GetFileName(MoveIn.NewCopyFolder(data, new DateTime(2026, 12, 6, 9, 30, 0))));
        MoveIn.Forget([s]);
    }

    [Fact]
    public void Only_what_was_ticked_is_copied_and_powders_alone_still_make_a_database()
    {
        string gmp = MadeUpSetups.PortableGmp(TestHome.NewFolder("movein-ticked"));
        var s = MoveIn.Scan(new MoveInPlace(gmp, MoveInKind.PortableGmp), Scratch(), Ct)!;
        string root = Path.Combine(TestHome.NewFolder("movein-ticked-data"), "copy"), loads = TestHome.NewFolder("movein-ticked-loads");
        var r = MoveIn.Copy(s, new MoveInChoice(Entries: false, Loads: false), root, loads);
        Assert.Equal((0, 1, 0), (r.Entries, r.Powders, r.Loads));
        Assert.NotNull(r.UserFolder);
        Assert.Empty(new UserDb(r.UserFolder!).Entries("gun"));
        Assert.NotNull(UserFolders.Resolve(r.UserFolder));
        Assert.Empty(Directory.EnumerateFileSystemEntries(loads));
        MoveIn.Forget([s]);
    }

    [Fact]
    public void Damaged_files_are_reported_and_skipped_never_thrown_and_stay_as_they_were()
    {
        string root = TestHome.NewFolder("movein-damaged");
        string gmp = MadeUpSetups.PortableGmp(root), data = Path.Combine(gmp, "UserData");
        File.WriteAllText(Path.Combine(data, "gun.xml"), "<gun><entry name=");
        File.WriteAllText(Path.Combine(data, "bnp1-powders.json"), "{ \"Version\": 1, \"Powders\": [");
        File.WriteAllText(Path.Combine(data, PortableStart.SessionFile), "{ not json");
        string before = MadeUpSetups.Fingerprint(root);

        var s = MoveIn.Scan(new MoveInPlace(gmp, MoveInKind.PortableGmp), Scratch(), Ct)!;

        Assert.Equal(["gun"], s.DamagedTables);
        Assert.Equal(1, s.EntryCount);                      // the bullet table still reads
        Assert.Equal(0, s.Powders);
        Assert.False(s.Settings.Any);
        Assert.Equal(["table-damaged", "powders-damaged", "session-damaged", "load-damaged"], Tags(s.Skipped));
        var r = MoveIn.Copy(s, new MoveInChoice(), Path.Combine(TestHome.NewFolder("movein-damaged-to"), "c"), TestHome.NewFolder("movein-damaged-loads"));
        Assert.Equal((1, 0), (r.Entries, r.Powders));
        MoveIn.Forget([s]);
        Assert.Equal(before, MadeUpSetups.Fingerprint(root));   // no ".bad" copy beside the originals
    }

    [Fact]
    public void Odd_settings_are_left_out_with_the_reason()
    {
        string root = TestHome.NewFolder("movein-odd");
        Directory.CreateDirectory(root);
        UserDb.WriteFile("gun", [MadeUpSetups.Gun("x")], Path.Combine(root, "gun.xml"));
        LastOpen.Write(Path.Combine(root, PortableStart.SessionFile),
            new LastOpen([], 0, GuiLanguage: "tlh", Bnp1HeatLoss: 0.6, ObtChronoDistance: 5000));
        var s = MoveIn.Scan(new MoveInPlace(root, MoveInKind.Gmp), Scratch(), Ct)!;
        Assert.Null(s.Settings.Language);
        Assert.Null(s.Settings.HeatLoss);
        Assert.Null(s.Settings.ChronoDistanceM);
        Assert.False(s.Settings.Imperial);
        Assert.Equal(["language-unknown", "heat-loss", "chrono", "loads-unknown"], Tags(s.Skipped));
        Assert.Contains("tlh", s.Skipped[0].Text);
        MoveIn.Forget([s]);
    }

    [Theory]
    [InlineData("de", "de")]
    [InlineData("pt-br", "pt-br")]
    [InlineData("es-419", "es-419")]
    [InlineData("pt_BR", "pt-br")]
    [InlineData("DE", "de")]
    [InlineData("de-AT", "de")]
    [InlineData("no", "nb")]
    [InlineData("nn", "nb")]
    [InlineData("zh", "zh")]
    [InlineData("tlh", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("deeeeeeeeeeeeeeeeeeeeeeeee", null)]
    public void GMP_language_codes_map_to_Ogive_languages(string? gmp, string? ogive) => Assert.Equal(ogive, MoveIn.LanguageOf(gmp));

    [Fact]
    public void Units_count_as_imperial_when_velocity_is_in_feet_per_second()
    {
        Assert.True(MoveIn.IsImperial(UnitSet.Imperial));
        Assert.False(MoveIn.IsImperial(UnitSet.Metric));
        Assert.True(MoveIn.IsImperial(UnitSet.Parse("system=imperial")));
        Assert.False(MoveIn.IsImperial(UnitSet.Parse("")));
    }

    [Fact]
    public void Gordons_cfg_is_read_by_its_header_and_keys_and_junk_lines_are_skipped()
    {
        var cfg = GordonsCfg.Parse("﻿\r\n[GordonsReloadingTool][3.0.0][CFG]\r\nA = 1\r\nUnitConvWinHeigh  t = 9\r\nB=two = parts\r\na = again\r\n=x\r\nno equals\r\n")!;
        Assert.Equal("3.0.0", cfg.Version);
        Assert.Equal("1", cfg.Get("a"));                   // the first value, case ignored
        Assert.Equal("two = parts", cfg.Get("B"));
        Assert.Null(cfg.Get("UnitConvWinHeigh  t"));
        Assert.Equal(2, cfg.Count);
        Assert.Null(GordonsCfg.Parse("A = 1\n[GordonsReloadingTool][3][CFG]"));
        Assert.Null(GordonsCfg.Parse(""));
        Assert.Null(GordonsCfg.Read(Path.Combine(TestHome.NewFolder("cfg-missing"), GordonsCfg.FileName)));
    }

    [Fact]
    public void A_damaged_cfg_is_reported_and_its_units_are_left_out()
    {
        string folder = MadeUpSetups.Gordons(TestHome.NewFolder("movein-badcfg"), "ValueUnits = system=imperial\n");
        var s = MoveIn.Scan(new MoveInPlace(folder, MoveInKind.Gordons), Scratch(), Ct)!;
        Assert.Null(s.Settings.Imperial);
        Assert.Contains("cfg-damaged", Tags(s.Skipped));
        MoveIn.Forget([s]);
    }

    // ── the wizard in the shell ──

    sealed class Wizard : IDisposable
    {
        public readonly Ogive.Features.Shell.ShellViewModel Shell = TestHome.Shell();
        public readonly string Root = TestHome.NewFolder("movein-wizard");
        public readonly string Gmp;
        public readonly string OwnLoads = TestHome.NewFolder("movein-own-loads");

        public Wizard()
        {
            Gmp = MadeUpSetups.PortableGmp(Root);
            Shell.MoveInPlaces = () => [new(Gmp, MoveInKind.PortableGmp), new(Path.Combine(Root, "none"), MoveInKind.Gordons)];
            Shell.OwnLoadsFolder = OwnLoads;
        }

        public MoveInViewModel Vm => Shell.MoveIn;

        public void Dispose()
        {
            if (Vm.IsOpen) Vm.Close();
            Shell.Dispose();
            Loc.Use("en");
        }
    }

    [Fact]
    public async Task The_wizard_is_in_search_and_copies_with_the_settings_without_changing_the_original()
    {
        using var w = new Wizard();
        string before = MadeUpSetups.Fingerprint(w.Root);
        w.Shell.ShowPalette();
        w.Shell.Palette.Query = Loc.T("MoveIn.Action");
        w.Shell.Palette.Items.First(i => i.Title == Loc.T("MoveIn.Action")).Run();
        Assert.True(w.Vm.IsOpen && w.Shell.AnyOverlay);
        await w.Vm.Look;

        Assert.True(w.Vm.IsChoose);
        var row = Assert.Single(w.Vm.Rows);
        Assert.Same(row, w.Vm.Chosen);
        Assert.True(row.On);
        Assert.True(w.Vm.CanInPlace && w.Vm.IsCopy);       // a copy unless the user chooses otherwise
        Assert.True(w.Vm.BringEntries && w.Vm.BringPowders && w.Vm.BringLoads);
        Assert.Contains("Broken.grtload", Assert.Single(w.Vm.ChosenSkipped).Text);
        w.Vm.BringSettings = false;                       // the language would change for the other tests
        await w.Vm.GoAsync();

        Assert.True(w.Vm.IsReport);
        Assert.StartsWith(Path.Combine(AppPaths.DataFolder, "Moved in "), w.Shell.User.Folder);
        Assert.Equal(2, w.Shell.User.Entries("gun").Count);
        Assert.True(File.Exists(Path.Combine(w.OwnLoads, "Ladder.grtload")));
        Assert.Equal("", w.Shell.Prefs.LoadsFolder);
        Assert.Contains(w.Vm.Lines, l => l.IsDone && l.Text.Contains(w.Shell.User.Folder));
        Assert.Contains(w.Vm.Lines, l => l.IsSkipped && l.Text.Contains("Broken.grtload"));
        Assert.Equal(Loc.T("MoveIn.OriginalsUntouched"), w.Vm.Lines[^1].Text);
        Assert.True(w.Shell.Escape());
        Assert.False(w.Vm.IsOpen);
        Assert.Equal(before, MadeUpSetups.Fingerprint(w.Root));
    }

    [Fact]
    public async Task Used_in_place_the_shell_works_on_the_setup_where_it_is_and_changes_nothing_while_doing_so()
    {
        using var w = new Wizard();
        string before = MadeUpSetups.Fingerprint(w.Root);
        w.Shell.OpenMoveIn();
        await w.Vm.Look;
        w.Vm.InPlace = true;
        w.Vm.BringSettings = false;
        Assert.Equal(Loc.T("MoveIn.GoInPlace"), w.Vm.GoText);
        await w.Vm.GoAsync();

        Assert.Equal(Path.Combine(w.Gmp, "UserData"), w.Shell.User.Folder);
        Assert.Equal(w.Gmp, w.Shell.Prefs.ChosenDatabase);
        Assert.Equal(Path.Combine(w.Gmp, "Loads"), w.Shell.Prefs.LoadsFolder);
        Assert.Contains(w.Vm.Lines, l => l.IsDone && l.Text == Loc.T("MoveIn.Done.NextStart"));
        w.Vm.Close();
        Assert.Equal(before, MadeUpSetups.Fingerprint(w.Root));

        // looked at again, the setup now in use is not offered a second time
        w.Shell.OpenMoveIn();
        await w.Vm.Look;
        Assert.True(w.Vm.IsNothing);
    }

    [Fact]
    public async Task Another_folder_can_be_picked_and_one_with_nothing_is_said_so()
    {
        using var w = new Wizard();
        w.Shell.MoveInPlaces = () => [];
        w.Shell.OpenMoveIn();
        await w.Vm.Look;
        Assert.True(w.Vm.IsNothing);
        await w.Vm.LookInAsync(Path.Combine(w.Root, "none"));
        Assert.Contains("none", w.Vm.Note);
        await w.Vm.LookInAsync(w.Gmp);
        Assert.True(w.Vm.IsChoose);
        Assert.Equal("", w.Vm.Note);
        await w.Vm.LookInAsync(w.Gmp);                       // the same folder again: chosen, not listed twice
        Assert.Single(w.Vm.Rows);
    }

    [Fact]
    public async Task The_first_run_offers_a_found_setup_before_the_tour_and_only_once()
    {
        using var w = new Wizard();
        w.Shell.FirstRun();
        await w.Shell.MoveInFirstRun;
        Assert.True(w.Shell.Prefs.MoveInDone);
        Assert.True(w.Vm.IsOpen);
        Assert.False(w.Shell.TourOpen);
        w.Vm.Close();
        Assert.True(w.Shell.TourOpen);                       // the tour follows the wizard
    }

    [Fact]
    public async Task With_nothing_found_the_first_run_goes_straight_to_the_tour()
    {
        using var w = new Wizard();
        w.Shell.MoveInPlaces = () => [];
        w.Shell.FirstRun();
        await w.Shell.MoveInFirstRun;
        Assert.True(w.Shell.Prefs.MoveInDone);
        Assert.False(w.Vm.IsOpen);
        Assert.True(w.Shell.TourOpen);
    }

    [Fact]
    public void Without_places_the_first_run_shows_the_tour_and_looks_nowhere()
    {
        using var shell = TestHome.Shell();
        shell.FirstRun();
        Assert.True(shell.TourOpen);
        Assert.False(shell.Prefs.MoveInDone);
        Assert.False(shell.MoveIn.IsOpen);
    }
}

/// <summary>The wizard moves the language over, so these run apart from the others.</summary>
[Collection("Language")]
public class Round39MoveInSettingsTests
{
    [Fact]
    public async Task The_settings_come_over_through_the_shell()
    {
        using var shell = TestHome.Shell();
        try
        {
            string gmp = MadeUpSetups.PortableGmp(TestHome.NewFolder("movein-settings"));
            shell.MoveInPlaces = () => [new(gmp, MoveInKind.PortableGmp)];
            shell.OwnLoadsFolder = TestHome.NewFolder("movein-settings-loads");
            shell.OpenMoveIn();
            await shell.MoveIn.Look;
            shell.MoveIn.BringEntries = shell.MoveIn.BringPowders = shell.MoveIn.BringLoads = false;
            Assert.True(shell.MoveIn.CanGo);
            await shell.MoveIn.GoAsync();

            Assert.True(shell.Imperial);
            Assert.Equal("de", Loc.Language);
            Assert.False(shell.Bnp1);   // The model an older GMP was left in does not come over
            Assert.Equal(0.5, shell.HeatLoss);
            Assert.True(shell.Covolume);
            Assert.Equal(4.5, shell.Prefs.ChronoDistanceM);
            Assert.True(shell.Prefs.HalfNodes);
            // the report was made again in the new language
            Assert.Contains(shell.MoveIn.Lines, l => l.Text == Loc.T("MoveIn.OriginalsUntouched"));
            Assert.Equal(Loc.T("MoveIn.ReportTitle"), shell.MoveIn.Heading);
            shell.MoveIn.Close();
        }
        finally { Loc.Use("en"); }
    }
}
