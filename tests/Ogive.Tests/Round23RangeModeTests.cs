using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Design;
using Ogive.Features.RangeMode;
using Xunit;
using WorkupStore = Ogive.Core.Store.Workups;

namespace Ogive.Tests;

/// <summary>The workup at the bench. Every shot and tap is in the range journal on the disk before
/// the tap returns, a crash or a flat battery loses none of them (a torn last line is skipped, the newest whole line
/// wins), and they land in workups.json as one undo step and never twice; the live numbers are GMP's ChargeStats; a stop
/// rule met says STOP AND CHECK and never names a charge to load; the sunlight theme reads at 7:1 or more; nothing in it
/// touches the network.</summary>
[Collection("Language")]
public class Round23RangeModeTests
{
    sealed class Bench : IDisposable
    {
        public readonly SideStore Store;
        public SideBook<WorkupFile> Book;
        public readonly RangeModeViewModel Vm = new();
        public readonly List<string> Said = [], Problems = [];
        public readonly List<bool> Screens = [];
        public int ClosedCount;

        public Bench(SideStore? store = null, StopRules? rules = null, int steps = 3)
        {
            Loc.Use("en");
            Store = store ?? new SideStore(TestHome.NewFolder("range-mode"));
            Book = WorkupStore.Open(Store);
            if (WorkupStore.Find(Book.Data, "w1") == null)
                Assert.True(Book.Change(f =>
                {
                    var w = new Workup { Id = "w1", Name = "Ladder", Created = "2026-12-06", Rules = rules ?? new StopRules(),
                        Load = LoadLinks.Of("/loads/ladder.grtload", new LoadIdentity("6.5 Test", "B", "P", "ladder")) };
                    for (int i = 0; i < steps; i++) w.Strings.Add(new WorkupString { Id = "s" + i, MassKg = 0.0025 + 0.0001 * i });
                    f.Workups.Add(w);
                }, out _));
            Wire(Vm);
        }

        public void Wire(RangeModeViewModel vm)
        {
            vm.Book = () => Book;
            vm.Store = () => Store;
            vm.Today = () => new DateOnly(2026, 12, 6);
            vm.Say = Said.Add;
            vm.SayProblem = (t, _) => Problems.Add(t);
            vm.FullScreen = Screens.Add;
            vm.Closed = () => ClosedCount++;
        }

        public Workup Stored => WorkupStore.Find(SideStore.ReadOne(WorkupStore.Kind, Store.PathOf(WorkupStore.Name))!, "w1")!;
        public string Journal => RangeJournal.PathOf(Store, "w1");
        public void Type(RangeModeViewModel vm, string text) { foreach (char c in text) vm.Key(c.ToString()); vm.Enter(); }
        public void Dispose() { }
    }

    // ── the keypad ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_keypad_types_a_velocity_in_the_users_units_and_refuses_one_that_does_not_read()
    {
        using var b = new Bench();
        Assert.True(b.Vm.Open("w1", UnitSet.Metric));
        Assert.Equal([true], b.Screens);
        b.Vm.Key("8"); b.Vm.Key("1"); b.Vm.Key("2"); b.Vm.Key("."); b.Vm.Key("5"); b.Vm.Key("."); b.Vm.Key("0");
        Assert.Equal("812.50", b.Vm.Entry);   // one decimal point only
        b.Vm.Back();
        Assert.Equal("812.5", b.Vm.Entry);
        b.Vm.Enter();
        Assert.Equal("", b.Vm.Entry);
        Assert.Equal(812.5, b.Vm.State.Strings.Single().Shots.Single().VelocityMs);
        // nothing typed, or nothing that reads as a velocity: refused, nothing added
        b.Vm.Enter();
        Assert.Equal(1, b.Vm.PendingCount);
        b.Type(b.Vm, "0");
        Assert.True(b.Vm.EntryBad);
        Assert.Equal(1, b.Vm.PendingCount);
        b.Vm.ClearEntry();
        Assert.False(b.Vm.EntryBad);
        // a decimal point first reads as "0."
        b.Vm.Key(".");
        Assert.Equal("0.", b.Vm.Entry);
        b.Vm.ClearEntry();

        // feet per second: typed in the user's units, kept in m/s
        using var us = new Bench();
        Assert.True(us.Vm.Open("w1", UnitSet.Imperial));
        us.Type(us.Vm, "2800");
        var def = UnitSet.Imperial.Result(Quantity.Velocity);
        Assert.Equal(def.ToBase(2800), us.Vm.State.Strings.Single().Shots.Single().VelocityMs);
        Assert.Equal(Format.Label(def), us.Vm.SpeedUnit);
    }

    [Fact]
    public void The_keypad_uses_the_languages_decimal_mark()
    {
        using var b = new Bench();
        Loc.Use("de");
        try
        {
            Assert.True(b.Vm.Open("w1", UnitSet.Metric));
            Assert.Equal(",", b.Vm.DecimalKey);
            b.Vm.Key("8"); b.Vm.Key("0"); b.Vm.Key("0"); b.Vm.Key(","); b.Vm.Key("5");
            b.Vm.Enter();
            Assert.Equal(800.5, b.Vm.State.Strings.Single().Shots.Single().VelocityMs);
        }
        finally { Loc.Use("en"); }
    }

    // ── the live numbers ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_live_numbers_are_GMPs_ChargeStats_on_the_saved_and_the_new_shots_to_the_last_digit()
    {
        using var b = new Bench();
        Assert.True(b.Book.Change(f => WorkupStore.Find(f, "w1")!.Strings[0].Shots.AddRange([new WorkupShot { VelocityMs = 812.3 }, new WorkupShot { VelocityMs = 815.9 }]), out _));
        Assert.True(b.Vm.Open("w1", UnitSet.Metric));
        Assert.Equal("s1", b.Vm.Strings.Single(s => s.On).Id);   // the first step with no shot yet
        b.Vm.Pick(b.Vm.Strings[0]);
        foreach (var v in new[] { "809.1", "818.4", "811.0" }) b.Type(b.Vm, v);
        var all = new[] { 812.3, 815.9, 809.1, 818.4, 811.0 };
        var gmp = ChargeStats.For(new Charge("", 0.0025, "", true, all.Select(v => new Shot("", v, 0, "")).ToList()), null)!;
        Assert.Equal("5", b.Vm.ShotsText);
        Assert.Equal(Format.Velocity(gmp.Velocity.Avg, UnitSet.Metric), b.Vm.MeanText);
        Assert.Equal(Format.Number(gmp.Velocity.Sd!.Value, 1), b.Vm.SdText);
        Assert.Equal(Format.Number(gmp.Velocity.Es, 0), b.Vm.EsText);
        // the saved shots are shown as saved, the new ones as not saved yet (newest first)
        Assert.Equal([true, true, true, false, false], b.Vm.Shots.Select(s => s.Pending).ToArray());
        Assert.Equal("5", b.Vm.Shots[0].Number);
        Assert.Contains("3", b.Vm.PendingText);
    }

    // ── the signs and the stop ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_sign_tap_marks_the_last_new_shot_and_a_stop_rule_met_says_stop_and_check_without_naming_a_charge()
    {
        using var b = new Bench(rules: new StopRules { Primer = Signs.Cratered, Ejector = true, Bolt = Signs.Hard });
        Assert.True(b.Vm.Open("w1", UnitSet.Metric));
        Assert.False(b.Vm.CanTap);
        b.Vm.TapPrimer(Signs.Pierced);   // no shot yet: nothing to mark
        Assert.Equal(0, b.Vm.PendingCount);
        b.Type(b.Vm, "800");
        Assert.True(b.Vm.CanTap);
        b.Vm.TapPrimer(Signs.Flattened);
        b.Vm.TapBolt(Signs.Sticky);
        b.Vm.TapPrimer("melted");   // a word it does not know is ignored
        Assert.False(b.Vm.Stopped);
        var shot = b.Vm.State.Strings.Single().Shots.Single();
        Assert.Equal((Signs.Flattened, false, Signs.Sticky), (shot.Primer, shot.Ejector, shot.Bolt));
        Assert.True(b.Vm.PrimerFlattened && b.Vm.BoltSticky);

        // the next step: an ejector mark meets a rule
        b.Vm.NextString();
        b.Type(b.Vm, "815");
        b.Vm.TapEjector();
        Assert.True(b.Vm.Stopped);
        Assert.Contains("ejector mark", b.Vm.StopText);
        Assert.Contains("Stop and check", b.Vm.StopText);
        Assert.Contains(Format.Charge(0.0026, UnitSet.Metric), b.Vm.StopText);   // where the rule was met, not a charge to load
        Assert.True(b.Vm.Strings[1].Flagged);
        Assert.True(b.Vm.Strings[2].PastStop);
        Assert.True(b.Vm.Shots[0].Flagged);
        // the step above is past the stop: still says so there
        b.Vm.NextString();
        Assert.True(b.Vm.Stopped);
        // the step below is not
        b.Vm.Pick(b.Vm.Strings[0]);
        Assert.False(b.Vm.Stopped);
        // the tap goes back off
        b.Vm.Pick(b.Vm.Strings[1]);
        b.Vm.TapEjector();
        Assert.False(b.Vm.Stopped);
        // undo takes back the last new shot of the string
        b.Vm.UndoShot();
        Assert.Equal(1, b.Vm.PendingCount);
        Assert.Equal("0", b.Vm.ShotsText);
    }

    [Fact]
    public void The_range_mode_words_give_no_advice_and_are_in_every_language()
    {
        var banned = new Regex(@"\b(safe|safely|best|recommend\w*|optimal|ideal|better|good|suggest\w*|should)\b", RegexOptions.IgnoreCase);
        string dir = SourceLang();
        var en = Lang(Path.Combine(dir, "en.json"));
        var mine = en.Where(e => e.Key.StartsWith("RangeMode.") || e.Key.StartsWith("Workup.Barrel") || e.Key is "Workup.NoBarrel" or "Workup.RangeLanded" or "Workup.OpenRangeMode" or "Workup.OpenRangeModeTip").ToList();
        Assert.True(mine.Count > 55);
        foreach (var (k, v) in mine)
        {
            Assert.False(banned.IsMatch(v), $"{k}: {v}");
            Assert.DoesNotContain("CUP", v);
            Assert.DoesNotContain("GRT", v);
        }
        Assert.Contains("Stop and check", en["RangeMode.StopText"]);
        Assert.Contains("survive a crash", en["RangeMode.PendingDisk"]);
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var t = Lang(file);
            foreach (var (k, v) in mine)
            {
                Assert.True(t.ContainsKey(k), $"{Path.GetFileName(file)}: {k}");
                Assert.DoesNotContain("GRT", t[k]);
                Assert.DoesNotContain("CUP", t[k]);
                foreach (Match m in Regex.Matches(v, @"\{\d\}")) Assert.Contains(m.Value, t[k]);
            }
            Assert.Equal(t["RangeMode.Title"], t["Workup.OpenRangeMode"]);
            if (!file.EndsWith("en.json")) Assert.NotEqual(en["RangeMode.PendingDisk"], t["RangeMode.PendingDisk"]);
        }
    }

    // ── never losing a shot ──────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_shot_and_tap_is_on_the_disk_before_the_tap_returns_and_comes_back_after_a_crash()
    {
        using var b = new Bench();
        Assert.True(b.Vm.Open("w1", UnitSet.Metric));
        b.Type(b.Vm, "801");
        b.Type(b.Vm, "803");
        b.Vm.TapBolt(Signs.Sticky);
        // read straight off the disk, as after a crash: everything is there
        var kept = RangeJournal.Read(b.Journal)!;
        Assert.Equal([801.0, 803.0], kept.Strings.Single().Shots.Select(x => x.VelocityMs!.Value).ToArray());
        Assert.Equal(Signs.Sticky, kept.Strings.Single().Shots[1].Bolt);
        // nothing is in workups.json yet
        Assert.All(b.Stored.Strings, s => Assert.Empty(s.Shots));

        // the app dies (the view model is dropped without Close); range mode opens again on the same workup
        var again = new RangeModeViewModel();
        b.Wire(again);
        b.Book = WorkupStore.Open(b.Store);
        Assert.True(again.Open("w1", UnitSet.Metric));
        Assert.Equal(2, again.PendingCount);
        Assert.Contains(b.Said, s => s.Contains("not saved last time"));
        Assert.Equal("s0", again.Strings.Single(s => s.On).Id);   // where the shots were
        again.Close();
        Assert.Equal([801.0, 803.0], b.Stored.Strings[0].Shots.Select(x => x.VelocityMs!.Value).ToArray());
        Assert.False(File.Exists(b.Journal));
        Assert.Equal(1, b.ClosedCount);
        Assert.False(b.Screens[^1]);
    }

    [Fact]
    public void Shots_left_in_a_journal_land_when_the_Workup_guide_opens_and_only_once()
    {
        using var b = new Bench();
        Assert.True(b.Vm.Open("w1", UnitSet.Metric));
        b.Type(b.Vm, "790");
        b.Type(b.Vm, "792");
        // a flat battery: the Workup guide opens next time and lands them
        var sheet = new Ogive.Features.Workup.WorkupViewModel { Store = () => b.Store, Today = () => new DateOnly(2026, 12, 6), CurrentLoad = () => null };
        var said = new List<string>();
        sheet.Say = said.Add;
        sheet.Open(UnitSet.Metric);
        Assert.Contains(said, s => s.Contains('2'));
        Assert.Equal(2, b.Stored.Strings[0].Shots.Count);
        Assert.False(File.Exists(b.Journal));
        // opened again: nothing lands twice
        sheet.Close();
        sheet.Open(UnitSet.Metric);
        Assert.Equal(2, b.Stored.Strings[0].Shots.Count);
        // and it was one undo step
        Assert.True(sheet.Book().Undo());
        Assert.Empty(b.Stored.Strings[0].Shots);
    }

    [Fact]
    public void Save_lands_the_shots_as_one_undo_step_and_the_journal_goes_only_after()
    {
        using var b = new Bench();
        Assert.True(b.Vm.Open("w1", UnitSet.Metric));
        b.Type(b.Vm, "800");
        b.Vm.NextString();
        b.Type(b.Vm, "810");
        b.Vm.TapPrimer(Signs.Flattened);
        Assert.True(b.Vm.SaveShots());
        Assert.Equal(0, b.Vm.PendingCount);
        Assert.False(File.Exists(b.Journal));
        Assert.Equal(800, b.Stored.Strings[0].Shots.Single().VelocityMs);
        Assert.Equal(Signs.Flattened, b.Stored.Strings[1].Shots.Single().Primer);
        Assert.Equal(b.Vm.Shots.Count, b.Stored.Strings[1].Shots.Count);
        Assert.All(b.Vm.Shots, s => Assert.False(s.Pending));
        Assert.Contains("1", b.Vm.ShotsText);
        // one undo step takes both strings' shots back
        Assert.True(b.Book.Undo());
        Assert.All(b.Stored.Strings, s => Assert.Empty(s.Shots));
        // shots that are saved can no longer be undone from range mode
        Assert.True(b.Book.Redo());
        b.Vm.UndoShot();
        Assert.Single(b.Stored.Strings[1].Shots);
    }

    [Fact]
    public void A_file_that_cannot_be_written_keeps_the_shots_in_the_journal_and_a_journal_that_cannot_be_written_keeps_them_in_memory()
    {
        using var b = new Bench();
        Assert.True(b.Vm.Open("w1", UnitSet.Metric));
        b.Type(b.Vm, "800");
        // workups.json cannot be written (a folder in its place stops the write on every system, as
        // any user): the shots stay pending, on the disk
        string main = b.Store.PathOf(WorkupStore.Name);
        File.Delete(main);
        Directory.CreateDirectory(main);
        Assert.False(b.Vm.SaveShots());
        Assert.Equal(1, b.Vm.PendingCount);
        Assert.Contains(b.Problems, p => p.Contains("still kept on the disk"));
        Assert.Equal(1, RangeJournal.Count(RangeJournal.Read(b.Journal)));
        Directory.Delete(main);

        // the journal cannot be written: the shot is kept in memory and the screen says to save now
        using var c = new Bench();
        Assert.True(c.Vm.Open("w1", UnitSet.Metric));
        c.Vm.Append = (_, _) => throw new IOException("disk gone");
        c.Type(c.Vm, "805");
        Assert.True(c.Vm.JournalFailed);
        Assert.Equal(1, c.Vm.PendingCount);
        Assert.Contains("only in memory", c.Vm.PendingText);
        Assert.Single(c.Problems);
        c.Type(c.Vm, "806");
        Assert.Single(c.Problems);   // said once
        // the disk comes back: the next tap writes everything
        c.Vm.Append = RangeJournal.Append;
        c.Vm.TapBolt(Signs.Sticky);
        Assert.False(c.Vm.JournalFailed);
        Assert.Equal(2, RangeJournal.Count(RangeJournal.Read(c.Journal)));
        c.Vm.Close();
        Assert.Equal(2, c.Stored.Strings[0].Shots.Count);
    }

    [Fact]
    public void A_torn_last_line_is_skipped_and_the_newest_whole_line_wins()
    {
        var store = new SideStore(TestHome.NewFolder("range-journal"));
        var s = new RangeJournalState { Workup = "w1", Name = "Ladder" };
        s.Strings.Add(new RangeJournalString { Id = "s0", MassKg = 0.0025 });
        for (int i = 0; i < 4; i++)
        {
            s.Seq++;
            s.Strings[0].Shots.Add(new WorkupShot { VelocityMs = 800 + i });
            RangeJournal.Append(store, s);
        }
        string path = RangeJournal.PathOf(store, "w1");
        // the battery dies in the middle of the fifth line
        s.Seq++;
        s.Strings[0].Shots.Add(new WorkupShot { VelocityMs = 804 });
        string line = System.Text.Json.JsonSerializer.Serialize(s, new System.Text.Json.JsonSerializerOptions(SideStore.Json) { WriteIndented = false });
        File.AppendAllText(path, "\n" + line[..(line.Length / 2)]);
        var read = RangeJournal.Read(path)!;
        Assert.Equal(4, read.Seq);
        Assert.Equal(4, RangeJournal.Count(read));
        // lines out of order: the highest count wins, not the last line
        var older = new RangeJournalState { Workup = "w1", Seq = 1, Strings = [new RangeJournalString { Id = "s0", MassKg = 0.0025, Shots = [new WorkupShot { VelocityMs = 1 }] }] };
        File.AppendAllText(path, "\n" + System.Text.Json.JsonSerializer.Serialize(older, SideStore.Json).Replace("\n", "").Replace("\r", "") + "\n");
        Assert.Equal(4, RangeJournal.Read(path)!.Seq);
        // a journal that grows past its size is rewritten as its last line, whole
        var big = new RangeJournalState { Workup = "w2", Strings = [new RangeJournalString { Id = "s0", MassKg = 0.0025, Shots = [new WorkupShot { VelocityMs = 800, Note = new string('x', 2000) }] }] };
        for (int i = 0; i < 200; i++) { big.Seq++; RangeJournal.Append(store, big); }
        Assert.True(new FileInfo(RangeJournal.PathOf(store, "w2")).Length <= RangeJournal.CompactBytes + 8192);
        Assert.Equal(200, RangeJournal.Read(RangeJournal.PathOf(store, "w2"))!.Seq);
    }

    [Fact]
    public void Landing_never_drops_a_shot_a_full_string_or_workup_goes_on_in_a_new_one_and_a_missing_workup_comes_back()
    {
        var f = new WorkupFile();
        var w = new Workup { Id = "w1", Name = "Ladder", Rules = new StopRules { Primer = Signs.Cratered, VelocityMaxMs = 900 } };
        for (int i = 0; i < WorkupStore.MaxStrings; i++) w.Strings.Add(new WorkupString { Id = "s" + i, MassKg = 0.0025 + 1e-6 * i });
        w.Strings[0].Shots.AddRange(Enumerable.Range(0, WorkupStore.MaxShots - 2).Select(i => new WorkupShot { VelocityMs = 700 + i % 100 }));
        f.Workups.Add(w);
        var s = new RangeJournalState { Workup = "w1", Name = "Ladder" };
        s.Strings.Add(new RangeJournalString { Id = "s0", MassKg = 0.0025, Shots = Enumerable.Range(0, 5).Select(i => new WorkupShot { VelocityMs = 900 + i }).ToList() });
        RangeJournal.Land(f, s, "2026-12-06");
        int total = f.Workups.Sum(x => x.Strings.Sum(y => y.Shots.Count));
        Assert.Equal(WorkupStore.MaxShots - 2 + 5, total);
        Assert.Equal(WorkupStore.MaxShots, w.Strings[0].Shots.Count);
        var more = f.Workups.Single(x => x.Id != "w1");
        Assert.Equal(3, more.Strings.Single().Shots.Count);
        Assert.Equal(0.0025, more.Strings.Single().MassKg);
        Assert.Equal(Signs.Cratered, more.Rules.Primer);
        Assert.NotSame(w.Rules, more.Rules);

        // the workup was deleted while its shots were in the journal: it comes back with them
        var empty = new WorkupFile();
        var lost = new RangeJournalState { Workup = "gone", Name = "Old ladder", Strings = [new RangeJournalString { Id = "x", MassKg = 0.0026, Shots = [new WorkupShot { VelocityMs = 810, Bolt = Signs.Hard }] }] };
        var back = RangeJournal.Land(empty, lost, "2026-12-06");
        Assert.Equal(("gone", "Old ladder"), (back.Id, back.Name));
        Assert.Equal(Signs.Hard, back.Strings.Single().Shots.Single().Bolt);
        // a string that is gone is found again by its charge
        var f2 = new WorkupFile { Workups = [new Workup { Id = "w1", Strings = [new WorkupString { Id = "new", MassKg = 0.0026 }] }] };
        var again = new RangeJournalState { Workup = "w1", Strings = [new RangeJournalString { Id = "old", MassKg = 0.0026, Shots = [new WorkupShot { VelocityMs = 811 }] }] };
        RangeJournal.Land(f2, again, "2026-12-06");
        Assert.Equal(811, f2.Workups.Single().Strings.Single().Shots.Single().VelocityMs);
    }

    // ── the shell, the theme and no network ──────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_Workup_guide_opens_range_mode_on_its_workup_and_range_mode_goes_back_to_it()
    {
        Loc.Use("en");
        string path = Path.Combine(TestHome.NewFolder("range-shell"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        var store = new SideStore(TestHome.NewFolder("range-shell-store"));
        var prefs = new Prefs { RangeSunlight = false };
        using var shell = new Ogive.Features.Shell.ShellViewModel(prefs, ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db")),
            TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
        shell.Workup.Store = () => store;
        shell.Workup.RunWork = work => Task.FromResult(work());
        shell.Rifles.Store = () => store;
        shell.OpenPath(path);
        shell.OpenWorkup();
        shell.Workup.NewWorkup();
        string id = shell.Workup.SelectedId;
        Assert.True(shell.Workup.Book().Change(f => WorkupStore.Find(f, id)!.Strings.Add(new WorkupString { Id = "a", MassKg = 0.0025 }), out _));
        shell.Workup.Close();
        shell.OpenWorkup();
        shell.Workup.OpenRangeMode();
        Assert.False(shell.Workup.IsOpen);
        Assert.True(shell.RangeMode.IsOpen);
        Assert.Equal(id, shell.RangeMode.WorkupId);
        Assert.False(shell.RangeMode.Sunlight);
        Assert.True(shell.AnyOverlay);
        Assert.True(shell.SheetHoldsLoad);
        shell.RangeMode.ToggleSunlight();
        Assert.True(prefs.RangeSunlight);
        shell.RangeMode.Key("8"); shell.RangeMode.Key("0"); shell.RangeMode.Key("0"); shell.RangeMode.Enter();
        // Esc: the shots land and the Workup guide is back on the same workup
        Assert.True(shell.Escape());
        Assert.False(shell.RangeMode.IsOpen);
        Assert.True(shell.Workup.IsOpen);
        Assert.Equal(id, shell.Workup.SelectedId);
        Assert.Equal(shell.Units.Result(Quantity.Velocity).ToBase(800), WorkupStore.Find(shell.Workup.Book().Data, id)!.Strings.Single().Shots.Single().VelocityMs);
        // the search box has it too; quitting closes range mode and the guide
        shell.Workup.OpenRangeMode();
        Assert.True(shell.RangeMode.IsOpen);
        shell.CloseSheets();
        Assert.False(shell.RangeMode.IsOpen);
        Assert.False(shell.Workup.IsOpen);
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("RangeMode.Title");
        shell.Palette.Items.First(i => i.Title == Loc.T("RangeMode.Title")).Run();
        Assert.True(shell.RangeMode.IsOpen);
    }

    [Fact]
    public void A_workup_with_no_steps_or_a_file_that_can_only_be_read_does_not_open()
    {
        using var b = new Bench(steps: 0);
        Assert.False(b.Vm.Open("w1", UnitSet.Metric));
        Assert.False(b.Vm.IsOpen);
        Assert.False(b.Vm.Open("nope", UnitSet.Metric));
        Assert.Empty(b.Screens);
    }

    [Fact]
    public void The_sunlight_theme_reads_at_seven_to_one_or_more()
    {
        var p = Palette.For(Palette.SunlightVariant);
        Assert.Same(Palette.Sunlight, p);
        foreach (var (name, c) in new[] { ("Text", p.Text), ("TextMuted", p.TextMuted), ("TextFaint", p.TextFaint), ("Danger", p.Danger), ("Warn", p.Warn), ("Ok", p.Ok), ("AccentInk", p.AccentInk), ("Velocity", p.Velocity) })
        {
            Assert.True(Palette.Contrast(c, p.Bg) >= 7, $"{name} on Bg: {Palette.Contrast(c, p.Bg):0.0}");
            Assert.True(Palette.Contrast(c, p.Raised) >= 7, $"{name} on Raised: {Palette.Contrast(c, p.Raised):0.0}");
        }
        Assert.True(Palette.Contrast(p.AccentText, p.Accent) >= 7);
        Assert.True(Palette.Contrast(p.Bg, p.Danger) >= 7);
        Assert.True(Palette.Contrast(p.Text, Palette.Over(p.DangerSoft, p.Bg)) >= 7);
        Assert.True(Palette.Contrast(p.Text, Palette.Over(p.WarnSoft, p.Bg)) >= 7);
        Assert.True(Palette.Contrast(p.BorderStrong, p.Bg) >= 7);
        Assert.Equal(Avalonia.Styling.ThemeVariant.Light, Palette.SunlightVariant.InheritVariant);
    }

    [Fact]
    public void Range_mode_needs_no_network()
    {
        string src = Path.GetDirectoryName(SourceLang())!;
        foreach (var file in Directory.GetFiles(Path.Combine(src, "Features", "RangeMode")).Append(Path.Combine(src, "Core", "Store", "RangeJournal.cs")))
        {
            string text = File.ReadAllText(file);
            foreach (var word in new[] { "System.Net", "Http", "WebSocket", "Socket", "Dns", "Uri(" })
                Assert.DoesNotContain(word, text);
        }
    }

    // ── review ──────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Review240_M1_range_mode_stays_open_while_its_shots_are_only_in_memory_and_says_so()
    {
        using var b = new Bench();
        Assert.True(b.Vm.Open("w1", UnitSet.Metric));
        b.Vm.Append = (_, _) => throw new IOException("disk gone");
        b.Type(b.Vm, "805");
        Assert.True(b.Vm.JournalFailed);
        // workups.json cannot be written either: closing would drop the shots, so range mode stays open and says why
        var book = b.Book;
        b.Vm.Book = () => null;
        b.Vm.Close();
        Assert.True(b.Vm.IsOpen);
        Assert.Equal(0, b.ClosedCount);
        Assert.DoesNotContain(false, b.Screens);
        Assert.Equal(1, b.Vm.PendingCount);
        Assert.Equal(Loc.T("RangeMode.NotSavedMemory"), b.Problems[^1]);
        Assert.DoesNotContain(Loc.T("RangeMode.NotSaved"), b.Problems);   // never "still kept on the disk" when it is not
        // Save says the same
        Assert.False(b.Vm.SaveShots());
        Assert.Equal(Loc.T("RangeMode.NotSavedMemory"), b.Problems[^1]);
        // the disk comes back: the journal is written on the way out and the shots wait there for the workups
        b.Vm.Append = RangeJournal.Append;
        b.Vm.Close();
        Assert.False(b.Vm.IsOpen);
        Assert.Equal(1, RangeJournal.Count(RangeJournal.Read(b.Journal)));
        Assert.Equal(Loc.T("RangeMode.NotSaved"), b.Problems[^1]);
        // and the workups can be written again: they land
        b.Vm.Book = () => book;
        Assert.True(b.Vm.Open("w1", UnitSet.Metric));
        b.Vm.Close();
        Assert.Equal(805, b.Stored.Strings[0].Shots.Single().VelocityMs);
        Assert.False(File.Exists(b.Journal));
    }

    [Fact]
    public async Task Review240_M2_quitting_with_range_shots_pending_asks_and_lands_them_or_stays()
    {
        Loc.Use("en");
        string path = Path.Combine(TestHome.NewFolder("range-quit"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        var store = new SideStore(TestHome.NewFolder("range-quit-store"));
        using var shell = new Ogive.Features.Shell.ShellViewModel(new Prefs(), ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db")),
            TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
        shell.Workup.Store = () => store;
        shell.Workup.RunWork = work => Task.FromResult(work());
        shell.Rifles.Store = () => store;
        shell.OpenPath(path);
        shell.OpenWorkup();
        shell.Workup.NewWorkup();
        string id = shell.Workup.SelectedId;
        Assert.True(shell.Workup.Book().Change(f => WorkupStore.Find(f, id)!.Strings.Add(new WorkupString { Id = "a", MassKg = 0.0025 }), out _));
        shell.Workup.OpenRangeMode();
        Assert.False(shell.MustAskToQuit);   // nothing typed yet
        // the journal cannot be written: the shot is only in memory
        shell.RangeMode.Append = (_, _) => throw new IOException("disk gone");
        shell.RangeMode.Key("8"); shell.RangeMode.Key("0"); shell.RangeMode.Key("0"); shell.RangeMode.Enter();
        Assert.True(shell.MustAskToQuit);
        // the workups cannot be written either: the quit stops and range mode keeps the shot
        var book = shell.RangeMode.Book;
        shell.RangeMode.Book = () => null;
        Assert.False(await shell.CanQuitAsync());
        Assert.True(shell.RangeMode.IsOpen);
        Assert.Equal(1, shell.RangeMode.PendingCount);
        // they can: quitting lands it
        shell.RangeMode.Book = book;
        Assert.True(await shell.CanQuitAsync());
        Assert.False(shell.RangeMode.IsOpen);
        Assert.Single(WorkupStore.Find(shell.Workup.Book().Data, id)!.Strings.Single().Shots);
    }

    [Fact]
    public void Review240_M3_a_torn_journal_never_makes_a_backup_unrestorable_and_is_moved_aside()
    {
        using var b = new Bench();
        // power lost during a session's first tap: the file is there with no whole line
        Directory.CreateDirectory(RangeJournal.FolderOf(b.Store));
        string torn = RangeJournal.PathOf(b.Store, "w2");
        File.WriteAllText(torn, "\n{\"Seq\":1,\"Workup\":\"w2\",\"Stri");
        // a journal left with no shots (an empty state written over one that could not be deleted)
        RangeJournal.Append(b.Store, new RangeJournalState { Seq = 3, Workup = "w3" });
        var day = new DateTime(2026, 12, 6, 9, 0, 0, DateTimeKind.Local);
        string backup = Backups.Make(b.Store, day)!;
        Assert.NotNull(Backups.Check(backup, out var problem));
        Assert.Equal("", problem);
        Assert.NotNull(Backups.Restore(b.Store, backup, out problem, day.AddMinutes(1)));
        // a backup made before the fix, which carries the torn journal, still restores: the torn entry is checked
        // against the manifest and left out
        string old = Backups.Make(b.Store, day.AddMinutes(2))!;
        using (var zip = ZipFile.Open(old, ZipArchiveMode.Update))
        {
            var m = zip.GetEntry("manifest.json")!;
            BackupManifest manifest;
            using (var s = m.Open()) manifest = JsonSerializer.Deserialize<BackupManifest>(s, SideStore.Json)!;
            m.Delete();
            byte[] bytes = File.ReadAllBytes(torn);
            manifest.Files.Add(new BackupEntry { Name = RangeJournal.Folder + "/" + Path.GetFileName(torn), Bytes = bytes.LongLength, Sha256 = LoadHistory.HashOf(bytes) });
            using (var s = zip.CreateEntry("manifest.json").Open()) JsonSerializer.Serialize(s, manifest, SideStore.Json);
            using (var s = zip.CreateEntry(RangeJournal.Folder + "/" + Path.GetFileName(torn)).Open()) s.Write(bytes);
        }
        var parts = Backups.Check(old, out problem);
        Assert.NotNull(parts);
        Assert.DoesNotContain(parts!, p => p.Name.EndsWith(Path.GetFileName(torn)));
        // but a torn entry the manifest does not vouch for still marks the backup damaged
        using (var zip = ZipFile.Open(old, ZipArchiveMode.Update))
        {
            var e = zip.GetEntry(RangeJournal.Folder + "/" + Path.GetFileName(torn))!;
            e.Delete();
            using var s = zip.CreateEntry(RangeJournal.Folder + "/" + Path.GetFileName(torn)).Open();
            s.Write("\n{\"Seq\":1,\"Wor"u8);
        }
        Assert.Null(Backups.Check(old, out problem));
        // the next time the journals are landed, the torn one is moved aside and the empty one goes
        Assert.Equal(0, RangeJournal.LandAll(b.Book, b.Store, "2026-12-06", out _));
        Assert.False(File.Exists(torn));
        Assert.True(File.Exists(torn + ".bad"));
        Assert.False(File.Exists(RangeJournal.PathOf(b.Store, "w3")));
        Assert.Empty(Backups.JournalFiles(b.Store));
    }

    [Fact]
    public void Review240_S1_a_journal_that_cannot_be_deleted_after_landing_never_lands_twice()
    {
        using var b = new Bench();
        RangeJournal.Append(b.Store, new RangeJournalState
        {
            Seq = 4, Workup = "w1", Strings = [new RangeJournalString { Id = "s0", MassKg = 0.0025, Shots = [new WorkupShot { VelocityMs = 801 }, new WorkupShot { VelocityMs = 802 }] }],
        });
        string dir = RangeJournal.FolderOf(b.Store);
        FileStream? hold = null;
        try
        {
            // the journal cannot be removed (a read-only folder; on Windows, another program holding the file)
            if (OperatingSystem.IsWindows()) hold = new FileStream(b.Journal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            else File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            Assert.Equal(2, RangeJournal.LandAll(b.Book, b.Store, "2026-12-06", out var problem));
            Assert.Null(problem);   // the shots are in and the journal now says none are pending
            Assert.True(File.Exists(b.Journal));
            Assert.Equal(0, RangeJournal.Count(RangeJournal.Read(b.Journal)));
            Assert.Equal(0, RangeJournal.LandAll(b.Book, b.Store, "2026-12-06", out _));
        }
        finally
        {
            hold?.Dispose();
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        Assert.Equal([801.0, 802.0], b.Stored.Strings[0].Shots.Select(s => s.VelocityMs!.Value).ToArray());
        Assert.Equal(0, RangeJournal.LandAll(b.Book, b.Store, "2026-12-06", out _));
        Assert.Equal(2, b.Stored.Strings[0].Shots.Count);
    }

    [Fact]
    public void Review240_S2_switching_units_clears_a_velocity_being_typed()
    {
        using var b = new Bench();
        Assert.True(b.Vm.Open("w1", UnitSet.Metric));
        b.Vm.Key("8"); b.Vm.Key("7"); b.Vm.Key("0");
        b.Vm.SetUnits(UnitSet.Imperial);
        Assert.Equal("", b.Vm.Entry);
        Assert.Equal(Loc.F("RangeMode.EntryUnits", Format.Label(UnitSet.Imperial.Result(Quantity.Velocity))), b.Vm.EntryNote);
        b.Vm.Enter();
        Assert.Equal(0, b.Vm.PendingCount);   // nothing stored in the wrong units
        // typed again in the new units, it is stored as typed
        b.Type(b.Vm, "2850");
        Assert.Equal(UnitSet.Imperial.Result(Quantity.Velocity).ToBase(2850), b.Vm.State.Strings.Single().Shots.Single().VelocityMs!.Value, 6);
        // nothing typed: nothing to say
        b.Vm.SetUnits(UnitSet.Metric);
        Assert.Equal("", b.Vm.EntryNote);
    }

    static string SourceLang([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive", "Lang"));

    static Dictionary<string, string> Lang(string path) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;

    // ── The Hands-free range sheet's keys, waits, cool-down and voice in range mode ───────────────

    sealed class FakeVoice : IVoice
    {
        public readonly List<string> Said = [];
        public int Stops;
        public VoiceCheck Check(System.Globalization.CultureInfo culture) => new(VoiceGap.None, "Fake");
        public void Speak(string text, System.Globalization.CultureInfo culture, int rate) => Said.Add(text);
        public void Stop() => Stops++;
        public void Dispose() { }
    }

    [Fact]
    public void Range_mode_takes_the_hands_free_keys_logs_its_waits_under_its_own_key_runs_the_cool_down_and_speaks()
    {
        using var b = new Bench();
        var hands = RangeHandsStore.Open(b.Store);
        Assert.True(hands.Change(f => { f.Voice = true; f.CoolShotS = 60; f.CoolStringS = 300; }, out _));
        var waits = RangeWaitsStore.Open(b.Store);
        var voice = new FakeVoice();
        var now = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
        b.Vm.Hands = () => hands;
        b.Vm.Waits = () => waits;
        b.Vm.Voice = () => voice;
        b.Vm.Now = () => now;
        Assert.False(b.Vm.Press("Add", HandsMods.None));   // closed: no key is used
        Assert.True(b.Vm.Open("w1", UnitSet.Metric));

        b.Type(b.Vm, "812.5");
        var str = Assert.Single(Assert.Single(waits.Data.Loads).Strings);
        Assert.Equal(RangeModeViewModel.WaitKey("s0"), str.Key);
        Assert.StartsWith(RangeModeViewModel.WaitKeyPrefix, str.Key);
        Assert.Equal(812.5, Assert.Single(str.Shots).VelocityMs);
        Assert.Single(voice.Said);   // the shot, read out
        Assert.True(b.Vm.CoolRunning);
        Assert.Equal(60, b.Vm.CoolLeftS);

        now = now.AddSeconds(61);
        b.Vm.Tick();
        Assert.False(b.Vm.CoolRunning);
        Assert.Equal(Loc.T("RangeHands.CoolDone"), b.Vm.CoolText);
        Assert.Equal(Loc.T("RangeHands.SayReady"), voice.Said[^1]);

        // the default keys: − takes the shot back (from the waits too), × says the stats, + the next string and its cool-down
        Assert.True(b.Vm.Press("Subtract", HandsMods.None));
        Assert.Empty(Assert.Single(Assert.Single(waits.Data.Loads).Strings).Shots);
        b.Type(b.Vm, "815");
        int said = voice.Said.Count;
        Assert.True(b.Vm.Press("Multiply", HandsMods.None));
        Assert.Equal(said + 1, voice.Said.Count);
        Assert.True(b.Vm.Press("Add", HandsMods.None));
        Assert.True(b.Vm.CoolRunning);
        Assert.Equal(300, b.Vm.CoolLeftS);
        Assert.False(b.Vm.Press("F9", HandsMods.None));   // a key no action has
        Assert.True(b.Vm.Press("Divide", HandsMods.None));   // the cool-down between shots, started by hand
        Assert.Equal(60, b.Vm.CoolLeftS);
        b.Vm.StopCool();
        Assert.False(b.Vm.CoolRunning);
        Assert.Equal(0, b.Vm.CoolLeftS);
    }

    [Fact]
    public void Range_mode_without_the_hands_free_books_works_as_round_23_made_it()
    {
        using var b = new Bench();
        Assert.True(b.Vm.Open("w1", UnitSet.Metric));
        Assert.False(b.Vm.Press("Add", HandsMods.None));
        b.Type(b.Vm, "812.5");
        Assert.Equal(812.5, b.Vm.State.Strings.Single().Shots.Single().VelocityMs);
        Assert.False(b.Vm.CoolRunning);
        Assert.False(File.Exists(b.Store.PathOf(RangeWaitsStore.Name)));
    }
}
