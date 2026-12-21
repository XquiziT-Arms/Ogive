using System.Text;
using System.Text.Json;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged prefs.json never stops Ogive starting. The bad file is kept next to it, Ogive starts
/// with defaults for what could not be read, and says so once.</summary>
public class PrefsFuzzTests
{
    static Prefs Good()
    {
        var p = new Prefs { Theme = "light", Imperial = false, Language = "de", Bnp1Model = true, Bnp1HeatLoss = 0.5, GroupRings = true, GroupRingMm = 12, CardPaper = "letter", ChronoDistanceM = 4.5, TourDone = true, ChosenDatabase = "C:\\Somewhere", RecentCommands = ["theme", "card", "key:Brass.Title"] };
        for (int i = 0; i < 3; i++)
            p.Remember(new RecentLoad($"/loads/load {i}.grtload", $"Load {i}", "6.5 CM", "Berger 144", "H4350", 0.0025 + i * 1e-5, 810 + i, 3900, 4350, [1, 2, 3, 2, 1], new DateTime(2026, 12, 1, 8, 30, i)));
        // The pop-out windows' places per monitor setup and the wall view's tiles
        ScreenFit.Remember(p.WindowPlaces, "1920x1080+0+0@1;2560x1440+1920+0@1.25", "canvas.pressure", new WindowPlace { X = 2400, Y = 200, Width = 1000, Height = 640 });
        ScreenFit.Remember(p.WindowPlaces, "1920x1080+0+0@1", "wall", new WindowPlace { X = -10, Y = 0, Width = 1920, Height = 1040, FullScreen = true });
        p.WallTiles = ["canvas.numbers", "ladder.chart"];
        // Make it yours
        p.TextScale = 1.25;
        p.ResultTiles = [ResultTiles.Pressure, ResultTiles.Velocity, ResultTiles.Burnt];
        p.PanelOrder = [CanvasPanels.Charts, CanvasPanels.Tiles, CanvasPanels.Views, CanvasPanels.Charge];
        p.HiddenPanels = [CanvasPanels.Charge];
        p.InspectorRight = true;
        p.Layouts = [new ScreenLayout("At the bench", [ResultTiles.Velocity], [.. CanvasPanels.Order], [CanvasPanels.Inspector], false, 1.5)];
        p.KeyOverrides = new() { ["card"] = "Shift+K", ["pin"] = "" };
        p.FavPowders = ["Hodgdon|H4350"];
        p.FavBullets = ["Berger|Hybrid|140|6.706"];
        return p;
    }

    static byte[] GoodBytes()
    {
        string file = Path.Combine(TestHome.NewFolder("prefs-good"), "prefs.json");
        Good().Save(file);
        return File.ReadAllBytes(file);
    }

    static void AssertUsable(Prefs p, string what)
    {
        Assert.True(p.Theme is "dark" or "light", what);
        Assert.True(p.CardPaper is "a4" or "letter", what);
        Assert.True(double.IsFinite(p.Bnp1HeatLoss) && p.Bnp1HeatLoss is >= 0 and <= 1, what);
        Assert.True(double.IsFinite(p.GroupRingMm) && p.GroupRingMm > 0, what);
        Assert.True(p.ChronoDistanceM is null || (double.IsFinite(p.ChronoDistanceM.Value) && p.ChronoDistanceM > 0), what);
        Assert.NotNull(p.Language);
        Assert.NotNull(p.ChosenDatabase);
        Assert.True(p.Recent.Count <= Prefs.MaxRecent, what);
        Assert.NotNull(p.WindowPlaces);
        Assert.True(p.WindowPlaces.Count <= ScreenFit.MaxSetups, what);
        foreach (var setup in p.WindowPlaces)
        {
            Assert.False(string.IsNullOrEmpty(setup.Setup), what);
            Assert.True(setup.Places.Count <= ScreenFit.MaxPlaces, what);
            foreach (var (id, place) in setup.Places)
            {
                Assert.True(ScreenFit.IsId(id), what);
                Assert.True(double.IsFinite(place.Width) && double.IsFinite(place.Height) && place.Width > 0 && place.Height > 0, what);
                Assert.True(ScreenFit.OnScreen(ScreenFit.Fit(place, [new ScreenInfo(new PixelBox(0, 0, 1920, 1080), new PixelBox(0, 0, 1920, 1040), 1.5, true)]),
                    [new ScreenInfo(new PixelBox(0, 0, 1920, 1080), new PixelBox(0, 0, 1920, 1040), 1.5, true)]), what);
            }
        }
        Assert.NotNull(p.WallTiles);
        Assert.All(p.WallTiles, id => Assert.True(ScreenFit.IsId(id), what));
        Assert.True(p.RecentCommands.Count <= ShellViewModel.MaxRecentCommands && p.RecentCommands.All(id => id is { Length: > 0 and <= 80 })
            && p.RecentCommands.Distinct().Count() == p.RecentCommands.Count, what);
        // Every new field is usable whatever the file held
        Assert.True(double.IsFinite(p.TextScale) && p.TextScale is >= TextScale.Min and <= TextScale.Max, what);
        Assert.NotNull(p.ResultTiles); Assert.NotNull(p.PanelOrder); Assert.NotNull(p.HiddenPanels);
        Assert.All(p.ResultTiles, t => Assert.Contains(t, ResultTiles.Offered));
        Assert.All(p.PanelOrder, t => Assert.Contains(t, CanvasPanels.Order));
        Assert.All(p.HiddenPanels, t => Assert.Contains(t, CanvasPanels.Hideable));
        Assert.True(p.Layouts.Count <= ScreenLayout.MaxLayouts, what);
        Assert.All(p.Layouts, l => Assert.False(string.IsNullOrWhiteSpace(l.Name)));
        Assert.All(p.Layouts, l => Assert.True(l.Name.Length <= ScreenLayout.MaxName && l.Tiles != null && l.PanelOrder != null && l.HiddenPanels != null));
        Assert.All(p.Layouts, l => Assert.True(l.TextScale is null || (double.IsFinite(l.TextScale.Value) && l.TextScale is >= 1 and <= 2)));
        Assert.All(p.KeyOverrides, kv => Assert.True(!string.IsNullOrWhiteSpace(kv.Key) && kv.Key.Length <= 40 && kv.Value != null && kv.Value.Length <= 200));
        _ = new KeyMap(p.KeyOverrides);
        Assert.True(p.FavPowders.Count <= Favourites.MaxEach && p.FavBullets.Count <= Favourites.MaxEach, what);
        Assert.All(p.FavPowders.Concat(p.FavBullets), k => Assert.True(k.Length <= Favourites.MaxKey && k.Contains('|')));
        foreach (var r in p.Recent)
        {
            Assert.False(string.IsNullOrWhiteSpace(r.Path), what);
            Assert.NotNull(r.Title); Assert.NotNull(r.Caliber); Assert.NotNull(r.Bullet); Assert.NotNull(r.Powder); Assert.NotNull(r.Spark);
            Assert.True(new[] { r.ChargeKg, r.VelocityMs, r.PressureBar, r.MaxAllowedBar }.All(double.IsFinite) && r.Spark.All(double.IsFinite), what);
        }
    }

    [Fact]
    public void A_good_file_reads_back_as_it_was_written_with_no_notice()
    {
        string file = Path.Combine(TestHome.NewFolder("prefs-ok"), "prefs.json");
        var was = Good();
        was.Save(file);
        var p = Prefs.Load(file);
        Assert.Equal(PrefsProblem.None, p.Problem);
        Assert.False(File.Exists(file + ".bad"));
        Assert.Equal("light", p.Theme); Assert.Equal("de", p.Language); Assert.Equal(0.5, p.Bnp1HeatLoss); Assert.Equal(12, p.GroupRingMm);
        Assert.Equal(4.5, p.ChronoDistanceM); Assert.Equal(3, p.Recent.Count);
        Assert.Equal(2, p.WindowPlaces.Count); Assert.Equal(["canvas.numbers", "ladder.chart"], p.WallTiles);
        Assert.Equal(1.25, p.TextScale); Assert.True(p.InspectorRight); Assert.Equal("Shift+K", p.KeyOverrides["card"]);
        Assert.Equal(1.5, Assert.Single(p.Layouts).TextScale); Assert.Equal(["Hodgdon|H4350"], p.FavPowders);
        Assert.Equal(was.Recent[1], p.Recent[1], new RecentComparer());
        // saving it again changes nothing
        string again = Path.Combine(Path.GetDirectoryName(file)!, "again.json");
        p.Save(again);
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(again));
    }

    sealed class RecentComparer : IEqualityComparer<RecentLoad>
    {
        public bool Equals(RecentLoad? a, RecentLoad? b) => a != null && b != null && a with { Spark = [] } == b with { Spark = [] } && a.Spark.SequenceEqual(b.Spark);
        public int GetHashCode(RecentLoad r) => r.Path.GetHashCode();
    }

    [Fact]
    public void Every_damaged_file_starts_Ogive_with_a_usable_prefs_and_keeps_the_bad_file()
    {
        var good = GoodBytes();
        string dir = TestHome.NewFolder("prefs-fuzz");
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            string file = Path.Combine(dir, "prefs.json");
            File.Delete(file + ".bad");
            File.WriteAllBytes(file, bytes);
            Prefs p;
            try { p = Prefs.Load(file); }
            catch (Exception e) { Assert.Fail($"{name}: Load threw {e.GetType().Name}: {e.Message}"); return; }
            AssertUsable(p, name);
            if (p.Problem == PrefsProblem.Damaged)
            {
                damaged++;
                Assert.True(File.Exists(file + ".bad"), name + ": the bad file was not kept");
                Assert.Equal(bytes, File.ReadAllBytes(file + ".bad"));
                Assert.Equal(file + ".bad", p.BadCopy);
            }
            else { fine++; Assert.Equal(PrefsProblem.None, p.Problem); Assert.False(File.Exists(file + ".bad"), name); }
            // whatever came out saves and reads back as a good file
            p.Save(file);
            var back = Prefs.Load(file);
            Assert.True(back.Problem == PrefsProblem.None, name + ": what was saved reads back with a notice");
            AssertUsable(back, name);
        }
        Assert.True(damaged > 40 && fine > 0, $"{damaged} damaged, {fine} fine");
    }

    [Fact]
    public void A_file_with_one_wrong_field_keeps_the_others()
    {
        string file = Path.Combine(TestHome.NewFolder("prefs-one"), "prefs.json");
        File.WriteAllText(file, "{\"Theme\":\"light\",\"Imperial\":\"yes\",\"Language\":\"fr\",\"GroupRingMm\":-3,\"Recent\":[{\"Path\":\"/a.grtload\"},{\"Path\":null},5]}");
        var p = Prefs.Load(file);
        Assert.Equal(PrefsProblem.Damaged, p.Problem);
        Assert.Equal("light", p.Theme); Assert.Equal("fr", p.Language);
        Assert.True(p.Imperial);   // the default
        Assert.Equal(10, p.GroupRingMm);
        Assert.Single(p.Recent);
        Assert.Equal("/a.grtload", p.Recent[0].Path);
    }

    [Theory]
    [InlineData("[\"theme\",5,null]")]
    [InlineData("\"theme\"")]
    [InlineData("{\"a\":1}")]
    [InlineData("[\"\",\"theme\",\"theme\",\"card\",\"a\",\"b\",\"c\",\"d\",\"e\",\"f\",\"g\"]")]
    public void Round75_damaged_recent_commands_keep_the_other_fields(string value)
    {
        string file = Path.Combine(TestHome.NewFolder("prefs-recent-commands"), "prefs.json");
        File.WriteAllText(file, "{\"Theme\":\"light\",\"Language\":\"fr\",\"RecentCommands\":" + value + "}");
        var p = Prefs.Load(file);
        AssertUsable(p, value);
        Assert.Equal("light", p.Theme);
        Assert.Equal("fr", p.Language);
        if (value.StartsWith("[\"\"", StringComparison.Ordinal)) Assert.Equal(new[] { "theme", "card", "a", "b", "c", "d", "e", "f" }, p.RecentCommands);
    }

    [Fact]
    public void A_file_a_newer_Ogive_wrote_with_more_fields_is_fine()
    {
        string file = Path.Combine(TestHome.NewFolder("prefs-new"), "prefs.json");
        File.WriteAllText(file, "{\"Theme\":\"light\",\"SomethingNew\":{\"a\":[1,2]},\"Recent\":[]}");
        var p = Prefs.Load(file);
        Assert.Equal(PrefsProblem.None, p.Problem);
        Assert.Equal("light", p.Theme);
    }

    [Fact]
    public void A_file_over_the_limit_is_damaged_without_being_read_whole()
    {
        string file = Path.Combine(TestHome.NewFolder("prefs-huge"), "prefs.json");
        using (var f = File.Create(file)) f.SetLength(Prefs.MaxBytes + 1);
        var p = Prefs.Load(file);
        Assert.Equal(PrefsProblem.Damaged, p.Problem);
        AssertUsable(p, "huge");
    }

    [Fact]
    public void A_file_another_program_holds_open_is_left_alone_and_never_written_over()
    {
        string file = Path.Combine(TestHome.NewFolder("prefs-locked"), "prefs.json");
        Good().Save(file);
        var before = File.ReadAllBytes(file);
        Prefs p;
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            p = Prefs.Load(file);
            Assert.Equal(PrefsProblem.Unreadable, p.Problem);
            AssertUsable(p, "locked");
            p.Theme = "dark";
            p.Save(file);   // refused quietly: the file is not ours to replace this run
        }
        Assert.Equal(before, File.ReadAllBytes(file));
        // the lock alone keeps the file on Windows; with it gone, a save must still be refused (it is the prefs
        // that say no, not the system), so this holds on every system
        p.Save(file);
        Assert.Equal(before, File.ReadAllBytes(file));
        Assert.False(File.Exists(file + ".bad"));
    }

    [Fact]
    public void A_folder_where_the_file_should_be_or_no_folder_at_all_gives_defaults()
    {
        string dir = TestHome.NewFolder("prefs-dir");
        Directory.CreateDirectory(Path.Combine(dir, "prefs.json"));
        AssertUsable(Prefs.Load(Path.Combine(dir, "prefs.json")), "directory");
        var gone = Prefs.Load(Path.Combine(dir, "nope", "prefs.json"));
        Assert.Equal(PrefsProblem.None, gone.Problem);
        AssertUsable(gone, "missing");
    }

    [Fact]
    public void A_damaged_file_that_cannot_be_copied_aside_is_never_written_over()
    {
        // With no copy, the damaged file is the only one; it is left alone like an unreadable one
        string dir = TestHome.NewFolder("prefs-nocopy");
        string file = Path.Combine(dir, "prefs.json");
        File.WriteAllText(file, "{\"Theme\":\"light\",\"Imperial\":\"yes\"");
        var before = File.ReadAllBytes(file);
        Directory.CreateDirectory(file + ".bad");   // the copy cannot be made
        var p = Prefs.Load(file);
        Assert.Equal(PrefsProblem.Unreadable, p.Problem);
        Assert.Equal("", p.BadCopy);
        p.Theme = "dark";
        p.Save(file);
        Assert.Equal(before, File.ReadAllBytes(file));
    }

    [Fact]
    public void An_oversized_file_is_moved_aside_not_copied()
    {
        string file = Path.Combine(TestHome.NewFolder("prefs-hugemove"), "prefs.json");
        using (var f = File.Create(file)) f.SetLength(Prefs.MaxBytes + 1);
        var p = Prefs.Load(file);
        Assert.Equal(PrefsProblem.Damaged, p.Problem);
        Assert.False(File.Exists(file));
        Assert.Equal(Prefs.MaxBytes + 1, new FileInfo(file + ".bad").Length);
        p.Save(file);
        Assert.Equal(PrefsProblem.None, Prefs.Load(file).Problem);
    }

    [Fact]
    public void Values_out_of_any_real_range_are_not_taken()
    {
        // A chronograph 5 km out, a negative charge, a "language" that is not a code
        string file = Path.Combine(TestHome.NewFolder("prefs-range"), "prefs.json");
        File.WriteAllText(file, "{\"ChronoDistanceM\":5000,\"Language\":\"" + new string('x', 1500) + "\",\"Recent\":[{\"Path\":\"/a.grtload\",\"ChargeKg\":-1,\"VelocityMs\":-800,\"PressureBar\":-3,\"MaxAllowedBar\":-4,\"Spark\":[-1,2]}]}");
        var p = Prefs.Load(file);
        Assert.Null(p.ChronoDistanceM);
        Assert.Equal("", p.Language);
        var r = Assert.Single(p.Recent);
        Assert.Equal([0.0, 0, 0, 0], new[] { r.ChargeKg, r.VelocityMs, r.PressureBar, r.MaxAllowedBar });
        Assert.Equal([0.0, 2], r.Spark);
        foreach (var code in new[] { "de", "pt-br", "es-419", "zh" })
        {
            File.WriteAllText(file, "{\"Language\":\"" + code + "\",\"ChronoDistanceM\":91.44}");
            var q = Prefs.Load(file);
            Assert.Equal(PrefsProblem.None, q.Problem);
            Assert.Equal(code, q.Language);
            Assert.Equal(91.44, q.ChronoDistanceM);
        }
        foreach (var bad in new[] { "de\\n", "../x", "de;rm", "a" })
        {
            File.WriteAllText(file, "{\"Language\":\"" + bad + "\"}");
            Assert.Equal("", Prefs.Load(file).Language);
        }
    }

    [Fact]
    public void Saving_uses_a_temp_name_of_its_own_and_leaves_none_behind()
    {
        // Two Ogives saving at once never share "prefs.json.tmp", and a failed move leaves no temp
        string dir = TestHome.NewFolder("prefs-atomic");
        string file = Path.Combine(dir, "prefs.json");
        Directory.CreateDirectory(file + ".tmp");   // the fixed temp name is taken
        Good().Save(file);
        Assert.Equal("light", Prefs.Load(file).Theme);
        Assert.Equal(new[] { file }, Directory.GetFiles(dir));

        string dir2 = TestHome.NewFolder("prefs-atomic2");
        string blocked = Path.Combine(dir2, "prefs.json");
        Directory.CreateDirectory(blocked);   // the move cannot land
        Good().Save(blocked);
        Assert.Empty(Directory.GetFiles(dir2));
    }

    [Fact]
    public void The_shell_starts_with_a_damaged_file_and_says_so_once()
    {
        string file = Path.Combine(TestHome.NewFolder("prefs-shell"), "prefs.json");
        File.WriteAllBytes(file, [0, 1, 2, 3, 0xFF, 0xFE, 0x7B]);
        var prefs = Prefs.Load(file);
        var shell = new ShellViewModel(prefs, Grt.Core.ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db")), TestHome.NewFolder("loads"), new Grt.Core.UserDb(TestHome.NewFolder("userdb")));
        shell.FirstRun();
        Assert.True(shell.ConfirmOpen);
        Assert.Contains("prefs.json.bad", shell.ConfirmTitle);
        Assert.Equal(PrefsProblem.None, prefs.Problem);   // said, and not said again
        Assert.True(shell.Escape());
        Assert.False(shell.ConfirmOpen);
        shell.FirstRun();
        Assert.False(shell.ConfirmOpen && shell.ConfirmTitle.Contains("prefs.json.bad"), "the damaged file was said twice");
    }
}
