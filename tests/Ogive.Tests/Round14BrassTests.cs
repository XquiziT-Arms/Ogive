using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Brass;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>Linking a side file to a load by its path and a fingerprint of its identity (the .grtload is
/// never written), finding a moved load again, and the Brass sheet: lots, their log, the load that uses a lot, import,
/// export and undo.</summary>
public sealed class Round14BrassTests
{
    static readonly DateOnly Day = new(2026, 12, 5);

    /// <summary>A load saved by GMP's own code, with an identity made up here.</summary>
    static string SaveLoad(string folder, string name, string caliber = "6.5 Test", string bullet = "Maker B 140", string powder = "Maker P 1")
    {
        using var s = LoadSession.New();
        s.Doc.Set("caliber", "CaliberName", caliber);
        s.Doc.Set("projectile", "mname", bullet.Split(' ')[0]);
        s.Doc.Set("projectile", "pname", string.Join(' ', bullet.Split(' ').Skip(1)));
        s.Doc.Set("propellant", "mname", powder.Split(' ')[0]);
        s.Doc.Set("propellant", "pname", string.Join(' ', powder.Split(' ').Skip(1)));
        string path = Path.Combine(folder, name + ".grtload");
        s.Save(path);
        return path;
    }

    // ── fingerprints and linking ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_fingerprint_is_the_identity_and_ignores_case_and_spaces_round_it()
    {
        string a = LoadLinks.Fingerprint("6.5 Test", "B 140", "P 1", "my load");
        Assert.Matches("^[0-9a-f]{32}$", a);
        Assert.Equal(a, LoadLinks.Fingerprint(" 6.5 test ", "b 140", "p 1 ", "MY LOAD"));
        Assert.NotEqual(a, LoadLinks.Fingerprint("6.5 Test", "B 140", "P 2", "my load"));
        Assert.NotEqual(a, LoadLinks.Fingerprint("6.5 Test", "B 140", "P 1", "my load 2"));
        // the parts are kept apart: moving text from one part to the next is another identity
        Assert.NotEqual(LoadLinks.Fingerprint("a", "b c", "d", "e"), LoadLinks.Fingerprint("a b", "c", "d", "e"));
    }

    [Fact]
    public void A_link_reads_the_identity_with_GMPs_reader_and_never_writes_the_load()
    {
        string dir = TestHome.NewFolder("link");
        string path = SaveLoad(dir, "Krieger");
        byte[] before = File.ReadAllBytes(path);
        var stamp = File.GetLastWriteTimeUtc(path);
        using var s = LoadSession.Open(path);
        var link = LoadLinks.For(s)!;
        Assert.Equal(Path.GetFullPath(path), link.Path);
        Assert.Equal(("6.5 Test", "Maker B 140", "Maker P 1", "Krieger"), (link.Caliber, link.Bullet, link.Powder, link.FileName));
        Assert.Equal(LoadLinks.Fingerprint("6.5 Test", "Maker B 140", "Maker P 1", "Krieger"), link.Fingerprint);
        Assert.Equal(LinkState.Found, LoadLinks.Check(link));
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
        // an unsaved load has no link
        using var fresh = LoadSession.New();
        Assert.Null(LoadLinks.For(fresh));
    }

    [Fact]
    public void A_moved_load_is_found_again_by_its_fingerprint()
    {
        string root = TestHome.NewFolder("find");
        string old = Path.Combine(root, "old");
        Directory.CreateDirectory(old);
        string path = SaveLoad(old, "Shehane");
        var link = LoadLinks.Of(path, LoadLinks.Read(path)!);
        // moved deeper, with a decoy of the same name but another powder, and another load
        string deep = Path.Combine(root, "new", "2026", "december");
        Directory.CreateDirectory(deep);
        string decoyDir = Path.Combine(root, "a-decoy");
        Directory.CreateDirectory(decoyDir);
        SaveLoad(decoyDir, "Shehane", powder: "Maker P 2");
        SaveLoad(deep, "Other");
        string moved = Path.Combine(deep, "Shehane.grtload");
        File.Move(path, moved);

        Assert.Equal(LinkState.Moved, LoadLinks.Check(link));
        Assert.Equal(Path.GetFullPath(moved), LoadLinks.FindAgain(link, [root], TestContext.Current.CancellationToken));
        Assert.Equal([old, root], LoadLinks.NearFolders(link));
        Assert.Null(LoadLinks.FindAgain(link, [decoyDir], TestContext.Current.CancellationToken));
        Assert.Null(LoadLinks.FindAgain(link, [Path.Combine(root, "missing")], TestContext.Current.CancellationToken));
        Assert.Equal(LinkState.Found, LoadLinks.Check(LoadLinks.Relinked(link, moved, LoadLinks.Read(moved)!)));
    }

    [Fact]
    public void A_load_whose_powder_changed_is_Changed_until_the_link_is_kept()
    {
        string dir = TestHome.NewFolder("changed");
        string path = SaveLoad(dir, "Ladder");
        var link = LoadLinks.Of(path, LoadLinks.Read(path)!);
        SaveLoad(dir, "Ladder", powder: "Maker P 9");
        Assert.Equal(LinkState.Changed, LoadLinks.Check(link));
        var f = new BrassFile { Lots = [new BrassLot { Id = "a" }], Uses = [new BrassUse { Lot = "a", Load = link }] };
        BrassLots.Relink(f, path, path, LoadLinks.Read(path)!);
        Assert.Equal(LinkState.Found, LoadLinks.Check(f.Uses[0].Load));
        Assert.Equal("Maker P 9", f.Uses[0].Load.Powder);
    }

    [Fact]
    public void A_file_that_is_not_a_load_is_Moved_never_a_crash()
    {
        string dir = TestHome.NewFolder("notload");
        string fake = Path.Combine(dir, "fake.grtload");
        File.WriteAllText(fake, "this is not a load");
        Assert.Null(LoadLinks.Read(fake));
        Assert.Equal(LinkState.Moved, LoadLinks.Check(new LoadLink { Path = fake, FileName = "fake" }));
        Assert.Equal(LinkState.Moved, LoadLinks.Check(new LoadLink { Path = "", FileName = "" }));
        Assert.Equal(LinkState.Moved, LoadLinks.Check(new LoadLink { Path = "\0bad", FileName = "x" }));
    }

    [Fact]
    public void The_lot_of_a_moved_load_is_still_found_by_its_identity_when_only_one_matches()
    {
        var id = new LoadIdentity("6.5 Test", "B", "P", "x");
        var f = new BrassFile { Lots = [new BrassLot { Id = "a" }] };
        BrassLots.Use(f, "a", LoadLinks.Of("/one/x.grtload", id));
        Assert.Equal("a", BrassLots.UseOf(f, LoadLinks.Of("/two/x.grtload", id))!.Lot);
        f.Lots.Add(new BrassLot { Id = "b" });
        BrassLots.Use(f, "b", LoadLinks.Of("/three/x.grtload", id));
        Assert.Null(BrassLots.UseOf(f, LoadLinks.Of("/two/x.grtload", id)));   // two match: neither is guessed
        // one load, one lot
        BrassLots.Use(f, "a", LoadLinks.Of("/three/x.grtload", id));
        Assert.Equal(2, f.Uses.Count);
        Assert.All(f.Uses, u => Assert.Equal("a", u.Lot));
        BrassLots.Delete(f, "a");
        Assert.Empty(f.Uses);
    }

    // ── the sheet ──────────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet
    {
        public readonly BrassViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("brass-sheet"));
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Load;
        public string? Picked;
        public Sheet()
        {
            Vm.Store = () => Store;
            Vm.Today = () => Day;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.PickOpen = _ => Task.FromResult(Picked);
            Vm.PickSave = (_, _) => Task.FromResult(Picked);
            Vm.PickFolder = _ => Task.FromResult(Picked);
            Vm.Open(UnitSet.Metric);
        }
        public BrassLot Lot => BrassLots.Find(Vm.Data!, Vm.SelectedId)!;
    }

    [Fact]
    public void A_new_lot_takes_the_open_loads_cartridge_and_todays_date_and_boxes_commit_as_one_step()
    {
        string dir = TestHome.NewFolder("sheet-new");
        var sheet = new Sheet { };
        sheet.Load = LoadSession.Open(SaveLoad(dir, "Load A"));
        var vm = sheet.Vm;
        Assert.True(vm.NoLots);
        vm.NewLot();
        Assert.True(vm.HasSelected);
        Assert.Equal("6.5 Test", vm.Cartridge);
        Assert.Equal("2026-12-05", sheet.Lot.Bought);
        vm.Name = "Lapua lot 3";
        vm.Maker = "LAPUA";
        vm.CountText = "100";
        vm.NotesText = "sorted by weight";
        Assert.True(vm.HasDraft);
        vm.Commit();
        Assert.False(vm.HasDraft);
        Assert.Equal(("Lapua lot 3", "LAPUA", 100, "sorted by weight"), (sheet.Lot.Name, sheet.Lot.Maker, sheet.Lot.Count, sheet.Lot.Notes));
        Assert.Equal(Loc.F("Brass.LeftOf", 100, 100), vm.LeftText);
        // one step: undo brings back the new lot as it was made
        vm.Undo();
        Assert.Equal(Loc.T("Brass.NewLotName"), sheet.Lot.Name);
        Assert.Equal(0, sheet.Lot.Count);
        vm.Redo();
        Assert.Equal("Lapua lot 3", vm.Name);
        sheet.Load.Dispose();
    }

    [Fact]
    public void A_count_that_is_not_a_whole_number_stays_in_its_box_marked()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewLot();
        vm.CountText = "12.5";
        Assert.True(vm.CountBad);
        vm.Name = "Named";
        vm.Commit();
        Assert.Equal("Named", sheet.Lot.Name);
        Assert.Equal(0, sheet.Lot.Count);
        Assert.Equal("12.5", vm.CountText);
        vm.BoughtText = "not a date";
        Assert.True(vm.BoughtBad);
    }

    [Fact]
    public void The_log_counts_firings_and_takes_losses_off_the_cases_left()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewLot();
        vm.CountText = "50";
        vm.Commit();
        vm.PickKind(BrassEvent.Fired);
        vm.AddEvent();
        vm.AddEvent();
        vm.PickKind(BrassEvent.Lost);
        vm.NewAmount = "";
        vm.AddEvent();   // a loss needs its count
        Assert.Contains(Loc.T("Brass.CasesNeeded"), sheet.Said);
        vm.NewAmount = "4";
        vm.NewNote = "split";
        vm.AddEvent();
        vm.PickKind(BrassEvent.Trimmed);
        vm.NewAmount = "48.6";   // millimetres
        vm.AddEvent();
        vm.PickKind(BrassEvent.Annealed);
        vm.AddEvent();
        Assert.Equal(5, sheet.Lot.Events.Count);
        Assert.Equal(Loc.F("Brass.FiredTimes", 2), vm.FiringsText);
        Assert.Equal(Loc.F("Brass.LeftOfLost", 46, 50, 4), vm.LeftText);
        Assert.Equal(Loc.F("Brass.TrimmedAnnealed", 1, 1), vm.CareText);
        Assert.Equal(0.0486, sheet.Lot.Events.Single(e => e.Kind == BrassEvent.Trimmed).LengthM!.Value, 9);
        Assert.Equal("split", sheet.Lot.Events.Single(e => e.Kind == BrassEvent.Lost).Note);
        Assert.Equal(5, vm.Events.Count);
        Assert.All(sheet.Lot.Events, e => Assert.Equal("2026-12-05", e.Date));
        // a date that is not one is not taken
        vm.NewDate = "someday";
        vm.AddEvent();
        Assert.Equal(5, sheet.Lot.Events.Count);
        // deleting an entry is one step
        vm.DeleteEvent(vm.Events.First(e => e.Kind == Loc.T("Brass.Kind.lost")));
        Assert.Equal(Loc.F("Brass.LeftOf", 50, 50), vm.LeftText);
        vm.Undo();
        Assert.Equal(Loc.F("Brass.LeftOfLost", 46, 50, 4), vm.LeftText);
    }

    [Fact]
    public void A_trim_length_is_typed_in_the_units_shown()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.SetUnits(UnitSet.Imperial);
        vm.NewLot();
        vm.PickKind(BrassEvent.Trimmed);
        vm.NewAmount = "1.913";
        vm.AddEvent();
        Assert.Equal(1.913 * 0.0254, sheet.Lot.Events.Single().LengthM!.Value, 9);
    }

    [Fact]
    public async Task The_open_load_names_its_lot_without_its_file_being_written()
    {
        string dir = TestHome.NewFolder("sheet-use");
        string path = SaveLoad(dir, "Load U");
        byte[] before = File.ReadAllBytes(path);
        var sheet = new Sheet();
        var vm = sheet.Vm;
        Assert.False(vm.CanUseForOpenLoad);
        Assert.Equal(Loc.T("Brass.NoOpenLoad"), vm.OpenLoadText);
        vm.NewLot();
        vm.Name = "Lot U";
        vm.Commit();
        using (var s = LoadSession.Open(path))
        {
            sheet.Load = s;
            vm.Open(UnitSet.Metric);
            Assert.True(vm.CanUseForOpenLoad);
            Assert.False(vm.OpenLoadUsesThis);
            vm.UseForOpenLoad();
            Assert.True(vm.OpenLoadUsesThis);
            Assert.Equal(Loc.F("Brass.OpenLoadUses", s.Title, "Lot U"), vm.OpenLoadText);
            var row = Assert.Single(vm.Loads);
            Assert.Equal(LinkState.Found, row.State);
            Assert.True(row.IsFound);
            // a second lot for the same load replaces the first
            vm.NewLot();
            vm.UseForOpenLoad();
            Assert.Single(vm.Data!.Uses);
            Assert.Equal(vm.SelectedId, vm.Data!.Uses[0].Lot);
            vm.Undo();
            vm.Undo();
        }
        Assert.Equal(before, File.ReadAllBytes(path));

        // the load moves: the row offers Find it again, and finds it
        string moved = Path.Combine(TestHome.NewFolder("sheet-use-moved"), "Load U.grtload");
        File.Move(path, moved);
        sheet.Load = null;
        vm.Open(UnitSet.Metric);
        var gone = Assert.Single(vm.Loads);
        Assert.True(gone.CanFind);
        sheet.Picked = Path.GetDirectoryName(moved);   // when it is not near where it was, the user picks the folder
        await vm.FindAgain(gone);
        Assert.False(vm.Searching);
        Assert.Equal(Path.GetFullPath(moved), Assert.Single(vm.Loads).Path);
        Assert.True(vm.Loads[0].IsFound);
        Assert.Contains(Loc.F("Brass.FoundAt", Path.GetFullPath(moved)), sheet.Said);
        vm.StopUsing(vm.Loads[0]);
        Assert.False(vm.HasLoads);
    }

    [Fact]
    public async Task A_lot_exports_and_imports_through_the_sheet_and_a_wrong_file_is_refused_calmly()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewLot();
        vm.Name = "Export me";
        vm.CountText = "20";
        vm.Commit();
        vm.AddEvent();
        string file = Path.Combine(TestHome.NewFolder("sheet-export"), "Export me" + BrassLots.Extension);
        sheet.Picked = file;
        await vm.Export();
        Assert.True(File.Exists(file));
        await vm.Import();
        Assert.Equal(2, vm.Lots.Count);
        Assert.Equal("Export me", sheet.Lot.Name);
        Assert.Single(sheet.Lot.Events);
        Assert.NotEqual(vm.Lots[0].Id, vm.Lots[1].Id);
        vm.Undo();
        Assert.Single(vm.Lots);

        string bad = Path.Combine(Path.GetDirectoryName(file)!, "bad.ogivebrass");
        File.WriteAllText(bad, "{");
        vm.Import(bad);
        Assert.Contains(Loc.F("Brass.NotALot", "bad.ogivebrass"), sheet.Problems);
        Assert.Single(vm.Lots);
        Assert.Equal("{", File.ReadAllText(bad));
    }

    [Fact]
    public void Deleting_a_lot_says_undo_brings_it_back_and_it_does()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewLot();
        vm.Name = "Keep";
        vm.Commit();
        vm.DeleteLot();
        Assert.True(vm.NoLots);
        Assert.Contains(Loc.T("Brass.Deleted"), sheet.Said);
        vm.Undo();
        Assert.Equal("Keep", vm.Name);
    }

    [Fact]
    public void A_damaged_file_is_said_once_and_shown_on_the_sheet()
    {
        var store = new SideStore(TestHome.NewFolder("sheet-damaged"));
        File.WriteAllText(store.PathOf(BrassLots.Name), "{\"lots\":[{\"id\":");
        var problems = new List<string>();
        var vm = new BrassViewModel { Store = () => store, SayProblem = (t, _) => problems.Add(t) };
        vm.Open(UnitSet.Metric);
        vm.Close();
        vm.Open(UnitSet.Metric);
        Assert.Single(problems);
        Assert.True(vm.HasFileNote);
        Assert.Equal(problems[0], vm.FileNote);
        Assert.Single(Directory.GetFiles(store.Folder, "*.damaged-*"));
        Assert.True(vm.CanEdit);
    }

    // ── the shell ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_reload_does_not_open_an_unchanged_load_again_and_a_changed_one_is_checked_again()
    {
        // The sheet fills again on every edit; its link rows must not parse each load file each time
        string dir = TestHome.NewFolder("sheet-checks");
        string path = SaveLoad(dir, "Load C");
        var sheet = new Sheet();
        var vm = sheet.Vm;
        int reads = 0;
        vm.Links.Reader = p => { reads++; return LoadLinks.Read(p); };
        vm.NewLot();
        using (var s = LoadSession.Open(path))
        {
            sheet.Load = s;
            vm.Open(UnitSet.Metric);
            vm.UseForOpenLoad();
        }
        sheet.Load = null;
        Assert.Equal(LinkState.Found, Assert.Single(vm.Loads).State);
        Assert.Equal(1, reads);
        vm.Name = "renamed";
        vm.Commit();
        vm.Open(UnitSet.Metric);
        vm.SetUnits(UnitSet.Imperial);
        vm.Relocalize();
        Assert.Equal(LinkState.Found, Assert.Single(vm.Loads).State);
        Assert.Equal(1, reads);   // the same file: not read again

        // saved again with another powder (the same size, a later write): read again, and Changed
        SaveLoad(dir, "Load C", powder: "Maker P 9");
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddSeconds(2));
        vm.Open(UnitSet.Metric);
        Assert.Equal(2, reads);
        Assert.Equal(LinkState.Changed, vm.Loads[0].State);
        // gone: Moved, without a read; back as it was linked: read again, and Found
        File.Move(path, path + ".away");
        vm.Open(UnitSet.Metric);
        Assert.Equal(LinkState.Moved, vm.Loads[0].State);
        Assert.Equal(2, reads);
        File.Move(path + ".away", path);
        SaveLoad(dir, "Load C");
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddSeconds(4));
        vm.Open(UnitSet.Metric);
        Assert.Equal(3, reads);
        Assert.Equal(LinkState.Found, vm.Loads[0].State);
    }

    [Fact]
    public void A_box_that_does_not_read_keeps_the_sheet_open_on_Close_and_Escape()
    {
        // Closing would lose what was typed, so the sheet stays open with the box marked
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewLot();
        vm.Name = "kept";
        vm.CountText = "12.5";
        Assert.False(vm.Commit());
        vm.Close();
        Assert.True(vm.IsOpen);
        Assert.Equal("12.5", vm.CountText);
        Assert.Equal("kept", sheet.Lot.Name);   // what did read is written
        vm.CountText = "12";
        Assert.True(vm.Commit());
        Assert.True(vm.Commit());   // nothing left to write
        vm.Close();
        Assert.False(vm.IsOpen);
        Assert.Equal(12, sheet.Lot.Count);

        var shell = TestHome.Shell();
        shell.Brass.Store = () => new SideStore(TestHome.NewFolder("shell-brass-bad"));
        shell.OpenBrass();
        shell.Brass.NewLot();
        shell.Brass.BoughtText = "not a date";
        Assert.True(shell.Escape());
        Assert.True(shell.Brass.IsOpen);
        shell.Brass.BoughtText = "";
        Assert.True(shell.Escape());
        Assert.False(shell.Brass.IsOpen);
    }

    [Fact]
    public void Brass_opens_from_the_search_box_closes_with_Escape_and_a_draft_asks_before_quitting()
    {
        var shell = TestHome.Shell();
        shell.Brass.Store = () => new SideStore(TestHome.NewFolder("shell-brass"));
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Brass.NewLotAction");
        var item = shell.Palette.Items.First(i => i.Title == Loc.T("Brass.NewLotAction"));
        item.Run();
        Assert.True(shell.Brass.IsOpen);
        Assert.True(shell.Brass.HasSelected);
        shell.Brass.Name = "typed, not left";
        Assert.True(shell.MustAskToQuit);
        Assert.True(shell.Escape());
        Assert.False(shell.Brass.IsOpen);
        Assert.Equal("typed, not left", shell.Brass.Data!.Lots[0].Name);   // closing writes the draft
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Brass.Title");
        Assert.Contains(shell.Palette.Items, i => i.Title == Loc.T("Brass.Title"));
    }

    [Fact]
    public void Every_key_made_from_a_name_exists()
    {
        foreach (var k in BrassEvent.Kinds) Assert.True(Loc.Has("Brass.Kind." + k), k);
        Assert.True(Loc.Has("Store.Kind." + BrassLots.Name));
        foreach (var p in Enum.GetValues<SideProblem>().Where(p => p != SideProblem.None))
            Assert.False(string.IsNullOrWhiteSpace(SideBook<BrassFile>.NoticeFor(BrassLots.Name, p, "x.damaged")));
        // the store's notices name the kept file
        Assert.Contains("brass-lots.json.damaged-1", SideBook<BrassFile>.NoticeFor(BrassLots.Name, SideProblem.FromBak, "/d/brass-lots.json.damaged-1"));
        Assert.Matches(new Regex(@"\{1\}"), Loc.T("Store.DamagedReplaced"));
    }

    [Fact]
    public void In_every_language_a_store_notice_starts_with_the_file_name_and_does_not_say_its_noun_twice()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        foreach (var file in Directory.GetFiles(Path.Combine(d!.FullName, "src", "Ogive", "Lang"), "*.json"))
        {
            var keys = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            string kind = keys["Store.Kind." + BrassLots.Name];
            string first = kind.Split(' ')[0];
            foreach (var (k, v) in keys.Where(p => p.Key.StartsWith("Store.") && !p.Key.StartsWith("Store.Kind.")))
            {
                // the kind's name is a sentence start ("The brass lots file"), so it goes first, said once
                Assert.True(v.StartsWith("{0}"), $"{Path.GetFileName(file)} {k}: {v}");
                string said = string.Format(v, kind, "x.damaged-1", "16");   // The too-big notices also name the limit
                Assert.False(said.StartsWith(first + " " + first, StringComparison.OrdinalIgnoreCase), $"{Path.GetFileName(file)} {k}: {said}");
            }
        }
    }
}
