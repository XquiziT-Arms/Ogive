using System.Text.Json;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.RangeMode;
using Ogive.Features.Workup;
using Xunit;
using WorkupStore = Ogive.Core.Store.Workups;

namespace Ogive.Tests;

/// <summary>A journal that is on the disk but cannot be read is never written over or
/// removed, and is said (W1); a full string says how many shots a string holds and names no other string (W3); a tab is
/// read out with its shot count and the stop (A5); the Range mode button has an icon of its own (U6); and the whole task
/// runs through the real view models: from the Workup guide, shots, signs, undo, a crash, the shots back, Done.</summary>
[Collection("Language")]
public class Round25RangeTests
{
    static (SideStore Store, SideBook<WorkupFile> Book) NewStore(string name, StopRules? rules = null, int steps = 3)
    {
        Loc.Use("en");
        var store = new SideStore(TestHome.NewFolder(name));
        var book = WorkupStore.Open(store);
        Assert.True(book.Change(f =>
        {
            var w = new Workup { Id = "w1", Name = "Ladder", Created = "2026-12-06", Rules = rules ?? new StopRules(),
                Load = LoadLinks.Of("/loads/ladder.grtload", new LoadIdentity("6.5 Test", "B", "P", "ladder")) };
            for (int i = 0; i < steps; i++) w.Strings.Add(new WorkupString { Id = "s" + i, MassKg = 0.0025 + 0.0001 * i });
            f.Workups.Add(w);
        }, out _));
        return (store, book);
    }

    static RangeModeViewModel Vm(SideStore store, SideBook<WorkupFile> book, List<string>? said = null, List<string>? problems = null) => new()
    {
        Book = () => book, Store = () => store, Today = () => new DateOnly(2026, 12, 6),
        Say = t => said?.Add(t), SayProblem = (t, _) => problems?.Add(t), FullScreen = _ => { },
    };

    static Workup Stored(SideStore store) => WorkupStore.Find(SideStore.ReadOne(WorkupStore.Kind, store.PathOf(WorkupStore.Name))!, "w1")!;

    static void Type(RangeModeViewModel vm, string text) { foreach (char c in text) vm.Key(c.ToString()); vm.Enter(); }

    /// <summary>Makes a file unreadable to Ogive while it is held: no read permission (macOS, Linux), or another program
    /// holding it with no sharing (Windows).</summary>
    internal static IDisposable Unreadable(string path)
    {
        if (OperatingSystem.IsWindows()) return new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        else
        {
            File.SetUnixFileMode(path, UnixFileMode.UserWrite);
            return new Undo(() => { if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); });
        }
    }

    sealed class Undo(Action a) : IDisposable { public void Dispose() => a(); }

    // ── W1: a journal that is there but cannot be read ───────────────────────────────────────────────────────────

    [Fact]
    public void W1_a_journal_that_cannot_be_read_is_kept_as_it_is_said_once_and_lands_once_it_reads()
    {
        var (store, book) = NewStore("r25-unread");
        RangeJournal.Append(store, new RangeJournalState
        {
            Seq = 3, Workup = "w1", Name = "Ladder",
            Strings = [new RangeJournalString { Id = "s0", MassKg = 0.0025, Shots = [new() { VelocityMs = 801 }, new() { VelocityMs = 802 }, new() { VelocityMs = 803, Bolt = Signs.Sticky }] }],
        });
        string path = RangeJournal.PathOf(store, "w1");
        byte[] before = File.ReadAllBytes(path);
        var problems = new List<string>();
        var guide = new List<string>();
        var sheet = new WorkupViewModel { Store = () => store, Today = () => new DateOnly(2026, 12, 6), CurrentLoad = () => null, SayProblem = (t, _) => guide.Add(t) };
        using (Unreadable(path))
        {
            // the store says which it was: no journal, or one it could not read
            Assert.Null(RangeJournal.Read(path, out var e));
            Assert.NotNull(e);
            Assert.Null(RangeJournal.Read(RangeJournal.PathOf(store, "nope"), out var none));
            Assert.Null(none);

            // range mode does not open on it (it would have written over it and removed it on Done)
            var vm = Vm(store, book, problems: problems);
            Assert.False(vm.Open("w1", UnitSet.Metric));
            Assert.False(vm.IsOpen);
            Assert.Equal([Loc.T("RangeMode.Unread")], problems);

            // the Workup guide leaves it where it is and says so, once a session
            sheet.Open(UnitSet.Metric);
            Assert.Equal([Loc.F("Workup.RangeUnread", "1")], guide);
            sheet.Close();
            sheet.Open(UnitSet.Metric);
            Assert.Single(guide);
            sheet.Close();
            Assert.All(Stored(store).Strings, s => Assert.Empty(s.Shots));
            // the old call never passes it over in silence either
            Assert.Equal(0, RangeJournal.LandAll(WorkupStore.Open(store), store, "2026-12-06", out var problem));
            Assert.NotNull(problem);
            Assert.Equal(0, RangeJournal.LandAll(WorkupStore.Open(store), store, "2026-12-06", out _, out var unread));
            Assert.Equal([path], unread.Paths);
            // its own range mode leaves it out of what the guide lands (range mode has it open)
            Assert.Equal(0, RangeJournal.LandAll(WorkupStore.Open(store), store, "2026-12-06", out _, out var mine, except: "w1"));
            Assert.Equal(0, mine.Count);
        }
        Assert.Equal(before, File.ReadAllBytes(path));

        // it reads again: the guide lands its shots, and range mode opens
        sheet.Open(UnitSet.Metric);
        Assert.Equal([801.0, 802.0, 803.0], Stored(store).Strings[0].Shots.Select(s => s.VelocityMs!.Value).ToArray());
        Assert.Equal(Signs.Sticky, Stored(store).Strings[0].Shots[2].Bolt);
        Assert.False(File.Exists(path));
        Assert.Single(guide);
        sheet.Close();
        Assert.True(Vm(store, WorkupStore.Open(store)).Open("w1", UnitSet.Metric));
    }

    /// <summary>A bundle made while a range mode file cannot be read counts it, so the export names it
    /// in the Workup guide's words, and the file is left as it was.</summary>
    [Fact]
    public void A_bundle_counts_a_range_mode_file_it_could_not_read()
    {
        var (store, _) = NewStore("r25-unread-bundle");
        RangeJournal.Append(store, new RangeJournalState
        {
            Seq = 1, Workup = "w1", Name = "Ladder",
            Strings = [new RangeJournalString { Id = "s0", MassKg = 0.0025, Shots = [new() { VelocityMs = 801 }] }],
        });
        string path = RangeJournal.PathOf(store, "w1");
        byte[] before = File.ReadAllBytes(path);
        var id = new LoadIdentity("6.5 Test", "B", "P", "ladder");
        using (Unreadable(path))
            Assert.Equal(1, Bundles.Gather(store, [1, 2, 3], "/loads/ladder.grtload", id).UnreadJournals);
        Assert.Equal(before, File.ReadAllBytes(path));
        var c = Bundles.Gather(store, [1, 2, 3], "/loads/ladder.grtload", id);
        Assert.Equal(0, c.UnreadJournals);
        Assert.Equal([801.0], Assert.Single(c.Workups.Workups).Strings[0].Shots.Select(s => s.VelocityMs!.Value));
    }

    [Fact]
    public void W1_the_unread_words_are_in_every_language_with_their_count()
    {
        string dir = SourceLang();
        var en = Lang(Path.Combine(dir, "en.json"));
        var banned = new Regex(@"\b(safe|safely|best|recommend\w*|optimal)\b", RegexOptions.IgnoreCase);
        string[] mine = ["RangeMode.Unread", "Workup.RangeUnread", "RangeMode.StringHolds", "RangeMode.TabSpoken", "RangeMode.TabSpokenStop"];
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var t = Lang(file);
            Assert.False(t.ContainsKey("RangeMode.StringFull"), file);   // W3: the old words named "the next string"
            foreach (var k in mine)
            {
                Assert.True(t.ContainsKey(k), $"{Path.GetFileName(file)}: {k}");
                Assert.False(banned.IsMatch(t[k]), $"{Path.GetFileName(file)}: {k}");
                Assert.DoesNotContain("GRT", t[k]);
                Assert.DoesNotContain("CUP", t[k]);
                foreach (Match m in Regex.Matches(en[k], @"\{\d\}")) Assert.Contains(m.Value, t[k]);
                if (!file.EndsWith("en.json") && k is "RangeMode.Unread" or "Workup.RangeUnread") Assert.NotEqual(en[k], t[k]);
            }
            Assert.Contains(t["Workup.State.Flagged"], t["RangeMode.TabSpokenStop"]);
            Assert.StartsWith(t["RangeMode.TabSpoken"], t["RangeMode.TabSpokenStop"]);
        }
        // counts use the colon form
        Assert.Contains(": {0}", en["Workup.RangeUnread"]);
        Assert.Contains(": {0}", en["RangeMode.StringHolds"]);
    }

    // ── W3: a full string ────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void W3_a_full_string_says_how_many_shots_a_string_holds_and_names_no_other_string()
    {
        var (store, book) = NewStore("r25-full");
        Assert.True(book.Change(f => WorkupStore.Find(f, "w1")!.Strings[2].Shots.AddRange(Enumerable.Range(0, WorkupStore.MaxShots - 1).Select(i => new WorkupShot { VelocityMs = 800 + i % 50 })), out _));
        var vm = Vm(store, book);
        Assert.True(vm.Open("w1", UnitSet.Metric));
        vm.Pick(vm.Strings[2]);
        Type(vm, "830");
        Assert.Equal(1, vm.PendingCount);
        Type(vm, "831");
        Assert.Equal(1, vm.PendingCount);   // refused: nothing dropped, nothing moved to another string
        Assert.Equal(Loc.F("RangeMode.StringHolds", WorkupStore.MaxShots.ToString(Loc.Culture)), vm.EntryNote);
        // the top step is full and there is no next one: the words name none, nor any charge
        foreach (var s in vm.Strings) Assert.DoesNotContain(Format.Charge(s.MassKg, UnitSet.Metric), vm.EntryNote);
        Assert.DoesNotContain("next", vm.EntryNote);
    }

    // ── A5: what a tab is read out as ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A5_a_tab_is_read_out_with_its_charge_its_shot_count_and_the_stop()
    {
        var (store, book) = NewStore("r25-spoken", new StopRules { Ejector = true });
        var vm = Vm(store, book);
        Assert.True(vm.Open("w1", UnitSet.Metric));
        Assert.All(vm.Strings, s => Assert.Equal(s.Charge + ", shots: 0", s.Spoken));
        Type(vm, "800");
        Type(vm, "801");
        Assert.Equal(vm.Strings[0].Charge + ", shots: 2", vm.Strings[0].Spoken);
        vm.NextString();
        Type(vm, "815");
        vm.TapEjector();
        // the step where the rule was met and the step above it both say stop and check
        Assert.Equal(vm.Strings[1].Charge + ", shots: 1, stop and check", vm.Strings[1].Spoken);
        Assert.EndsWith("stop and check", vm.Strings[2].Spoken);
        Assert.DoesNotContain("stop", vm.Strings[0].Spoken);
        // read out in the language in use
        Loc.Use("de");
        try
        {
            vm.Relocalize();
            Assert.Contains("Schüsse: 2", vm.Strings[0].Spoken);
        }
        finally { Loc.Use("en"); }
    }

    // ── U6: an icon of its own ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void U6_range_mode_has_an_icon_of_its_own_and_no_longer_the_burn_flame()
    {
        Assert.Contains("keypad", Ogive.Design.Icons.Names);
        Assert.NotEqual(Ogive.Design.Icons.Data("flame"), Ogive.Design.Icons.Data("keypad"));
        string src = Path.GetFullPath(Path.Combine(SourceLang(), ".."));
        var uses = Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".axaml") || f.EndsWith(".cs")) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.EndsWith("Icons.cs"))
            .Where(f => File.ReadAllText(f).Contains("\"keypad\""))
            .Select(f => Path.GetFileName(f)!).Order().ToArray();
        Assert.Equal(["ShellViewModel.RangeMode.cs", "WorkupView.axaml"], uses);
        string view = File.ReadAllText(Path.Combine(src, "Features", "Workup", "WorkupView.axaml"));
        string button = view[view.IndexOf("x:Name=\"RangeModeButton\"", StringComparison.Ordinal)..];
        button = button[..button.IndexOf("</Button>", StringComparison.Ordinal)];
        Assert.Contains("Kind=\"keypad\"", button);
        Assert.DoesNotContain("flame", button);
    }

    // ── the whole task through the real view models ──────────────────────────────────────────────────────────────

    [Fact]
    public void The_whole_task_from_the_guide_shots_signs_undo_a_crash_the_shots_back_and_Done()
    {
        Loc.Use("en");
        string load = Path.Combine(TestHome.NewFolder("r25-task"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), load);
        var store = new SideStore(TestHome.NewFolder("r25-task-store"));
        Ogive.Features.Shell.ShellViewModel NewShell() => new(new Prefs { RangeSunlight = false }, ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db")),
            TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
        void Wire(Ogive.Features.Shell.ShellViewModel s)
        {
            s.Workup.Store = () => store;
            s.Workup.RunWork = work => Task.FromResult(work());
            s.Rifles.Store = () => store;
        }

        var shell = NewShell();
        Wire(shell);
        shell.OpenPath(load);
        shell.OpenWorkup();
        shell.Workup.NewWorkup();
        string id = shell.Workup.SelectedId;
        Assert.True(shell.Workup.Book().Change(f =>
        {
            var w = WorkupStore.Find(f, id)!;
            w.Rules = new StopRules { Primer = Signs.Cratered };
            w.Strings.Add(new WorkupString { Id = "a", MassKg = 0.0025 });
            w.Strings.Add(new WorkupString { Id = "b", MassKg = 0.0026 });
        }, out _));
        var speed = shell.Units.Result(Quantity.Velocity);
        WorkupString OnDisk(string s) => WorkupStore.Find(SideStore.ReadOne(WorkupStore.Kind, store.PathOf(WorkupStore.Name))!, id)!.Strings.Single(x => x.Id == s);

        // open from the guide
        shell.Workup.OpenRangeMode();
        Assert.True(shell.RangeMode.IsOpen);
        Assert.True(shell.Workup.BackFromRangeMode);   // A9: the guide gives the keys back to its Range mode button
        var rm = shell.RangeMode;
        Assert.Equal("a", rm.Strings.Single(s => s.On).Id);
        // shots and signs
        Type(rm, "800");
        rm.TapPrimer(Signs.Flattened);
        Type(rm, "802");
        rm.TapEjector();
        Type(rm, "999");
        // undo takes back the last shot only
        rm.UndoShot();
        Assert.Equal(2, rm.PendingCount);
        rm.NextString();
        Type(rm, "810");
        rm.TapPrimer(Signs.Cratered);
        Assert.True(rm.Stopped);
        Assert.Contains("Stop and check", rm.StopText);
        Assert.Empty(OnDisk("a").Shots);   // nothing in workups.json yet: all in the journal

        // the app dies here: no Done, no Save. Next time the Workup guide lands the shots, once
        var again = NewShell();
        Wire(again);
        again.OpenPath(load);
        again.OpenWorkup();
        Assert.Contains("3", again.Toast);
        Assert.Equal([speed.ToBase(800), speed.ToBase(802)], OnDisk("a").Shots.Select(s => s.VelocityMs!.Value).ToArray());
        Assert.Equal((Signs.Flattened, false), (OnDisk("a").Shots[0].Primer, OnDisk("a").Shots[0].Ejector));
        Assert.True(OnDisk("a").Shots[1].Ejector);
        Assert.Equal(Signs.Cratered, OnDisk("b").Shots.Single().Primer);
        Assert.False(File.Exists(RangeJournal.PathOf(store, id)));

        // range mode again: the saved shots are there, one more, and Done lands it
        Assert.Equal(id, again.Workup.SelectedId);   // the guide is on the open load's workup
        again.Workup.OpenRangeMode();
        Assert.True(again.RangeMode.IsOpen);
        Assert.Equal(0, again.RangeMode.PendingCount);
        again.RangeMode.Pick(again.RangeMode.Strings[0]);
        Assert.Equal("2", again.RangeMode.ShotsText);
        Type(again.RangeMode, "805");
        again.RangeMode.Close();
        Assert.False(again.RangeMode.IsOpen);
        Assert.True(again.Workup.IsOpen);   // back in the guide
        Assert.Equal(3, OnDisk("a").Shots.Count);
        Assert.Equal(speed.ToBase(805), OnDisk("a").Shots[2].VelocityMs);
        Assert.False(File.Exists(RangeJournal.PathOf(store, id)));
        again.Dispose();
        shell.Dispose();
    }

    static string SourceLang([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive", "Lang"));

    static Dictionary<string, string> Lang(string path) => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
}
