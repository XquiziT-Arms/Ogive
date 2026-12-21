using System.Globalization;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Editing;
using Ogive.Features.BarrelPlanner;
using Ogive.Features.Bnp1List;
using Ogive.Features.Shell;
using Ogive.Features.Typo;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests;

/// <summary>The fixes after: a "checked" model-pressure flag comes back when
/// the peak changes, whatever moved it (S1); a BNP1 file changed outside whose copy cannot be kept is never written over
/// (S2); a file that is there but cannot be hashed counts as changed (N3); a draft recovered with no hash asks on its
/// first save (N4); the barrel planner's undo leaves the other lines' typed charges alone (N6); Keep from a what-if puts
/// in only the sections the copy changed (N7).</summary>
[Collection("Language")]
public class Review540FixTests
{
    static readonly ReloadingDb NoLibrary = ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"));
    static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);
    static int _copies;

    static string CopyOfLoad()
    {
        string path = Path.Combine(TestHome.NewFolder("r540-load"), $"r540 load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        return path;
    }

    static ShellViewModel Shell(string? drafts = null)
    {
        var prefs = Prefs.Load(Path.Combine(TestHome.NewFolder("r540-prefs"), "prefs.json"));
        var shell = new ShellViewModel(prefs, NoLibrary, TestHome.NewFolder("r540-loads"), new UserDb(TestHome.NewFolder("r540-userdb")));
        shell.DraftsFolder = drafts ?? TestHome.NewFolder("r540-drafts");
        return shell;
    }

    static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 200 && !done(); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(done());
    }

    // ── S1 ───────────────────────────────────────────────────────────────────────────────────────────────────

    static TypoItem? PressureIn(IEnumerable<TypoItem> items) => items.FirstOrDefault(i => i.Flag.Kind == TypoKinds.Pressure);

    [Fact]
    public void A_checked_model_pressure_flag_comes_back_when_the_powder_bullet_seating_or_case_capacity_moves_the_peak()
    {
        Loc.Use("en");
        string path = CopyOfLoad();
        using (var s = LoadSession.Open(path))
        {
            // the cartridge's maximum (GMP's copy of the row in the load) set well below this load's peak
            double peak = Simulation.Run(s.Doc.Snapshot(), new Settings()).Result.MaxPressure;
            s.Doc.SetVar("caliberfile", "Pmax", (peak * 0.8).ToString("R", CultureInfo.InvariantCulture));
            s.Save(path);
        }
        using var load = LoadSession.Open(path);
        var store = new SideStore(TestHome.NewFolder("r540-typo"));
        var vm = new TypoViewModel { CurrentLoad = () => load, Store = () => store, Today = () => new DateOnly(2026, 12, 7) };
        vm.Refresh(load.RunNow());
        vm.Mark(PressureIn(vm.Open) ?? throw new Xunit.Sdk.XunitException("no pressure flag"), true);
        Assert.Null(PressureIn(vm.Open));
        Assert.NotNull(PressureIn(vm.Checked));

        var changes = new (string What, Action Change)[]
        {
            ("powder", () =>
            {
                var values = DbEntry.FromLoad("propellant", load.Doc).ToDictionary(x => x.Column, x => x.Value);
                values["Ba"] = (double.Parse(values["Ba"], CultureInfo.InvariantCulture) * 1.1).ToString("R", CultureInfo.InvariantCulture);
                values["pname"] = "A quicker powder";
                using (load.UndoStep()) DbEntry.Apply("propellant", c => values.GetValueOrDefault(c, ""), load.Doc);
            }),
            ("bullet", () => load.SetBase(Fields.BulletWeight, load.GetBase(Fields.BulletWeight) * 1.015)),
            ("seating", () => load.SetBase(Fields.SeatingDepth, load.GetBase(Fields.SeatingDepth) + 0.0005)),
            ("case capacity", () => load.SetBase(Fields.CaseVolume, load.GetBase(Fields.CaseVolume) * 0.97)),
        };
        string charge = load.Doc.Get(Fields.Charge.Section, Fields.Charge.Name)!;
        foreach (var (what, change) in changes)
        {
            change();
            Assert.Equal(charge, load.Doc.Get(Fields.Charge.Section, Fields.Charge.Name));   // the charge is untouched
            vm.Refresh(load.RunNow());
            Assert.True(PressureIn(vm.Open) != null, what + ": the flag is back");
            Assert.Null(PressureIn(vm.Checked));
            load.Undo();
            vm.Refresh(load.RunNow());
            Assert.True(PressureIn(vm.Checked) != null, what + ": undone, the mark holds again");
            Assert.Null(PressureIn(vm.Open));
        }
    }

    // ── S2 and N3 on the BNP1 file ───────────────────────────────────────────────────────────────────────────

    /// <summary>Folders where <see cref="OutsideCopies.Keep"/> would put its copy for the next half minute, so the copy fails.</summary>
    static void BlockCopies(string file)
    {
        var now = DateTime.Now;
        for (int s = -2; s <= 30; s++)
            Directory.CreateDirectory($"{file}.outside-{now.AddSeconds(s).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}");
    }

    [Fact]
    public async Task A_BNP1_file_changed_outside_is_never_written_over_when_its_copy_cannot_be_kept()
    {
        Loc.Use("en");
        string dir = TestHome.NewFolder("r540-bnp1");
        string file = Path.Combine(dir, "bnp1-powders.json");
        File.WriteAllText(file, "{}");
        var store = Bnp1PowderStore.Load(file);
        OutsideCopies.WatchBnp1(store, file);
        File.WriteAllText(file, "{ }");   // GMP, on the same folder
        BlockCopies(file);
        var told = new List<string>();
        void Heard(string t) => told.Add(t);
        OutsideCopies.Kept += Heard;
        string? problem;
        try
        {
            Assert.Throws<IOException>(() => OutsideCopies.BeforeBnp1Write(store));
            // the caller's way: a User line added in the Kolbe powders list says it could not be saved, and GMP's file
            // stays as GMP left it
            using var load = new LoadSession(GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])), live: false);
            var source = new Bnp1ListSource([(PowderModel.From(load.Doc.Snapshot()).Key, 3600.0)], [], new Dictionary<string, DbItem>());
            var list = new Bnp1ListViewModel { Post = a => a(), Store = store, Source = () => source };
            list.Reread = _ => Bnp1Powders.Rows(source, store, null);
            list.Open(load, Bnp1Powders.Rows(source, store, null));
            var answers = new Queue<string?>(["Mine", "0.61"]);
            list.TextAsk.Override = (_, _, _) => Task.FromResult(answers.Dequeue());
            await list.AddLine();
            Assert.Empty(answers);
            problem = list.Error;
        }
        finally { OutsideCopies.Kept -= Heard; }
        Assert.NotNull(problem);
        Assert.StartsWith(Loc.T("BurnRate.ThatCouldNotBeSaved"), problem, StringComparison.Ordinal);
        Assert.Equal("{ }", File.ReadAllText(file));
        Assert.Empty(Directory.GetFiles(dir, "*.outside-*"));
        Assert.Contains(told, t => t.StartsWith(Loc.F("Editing.OutsideNotKept", "bnp1-powders.json", "").Split('(')[0], StringComparison.Ordinal));

        // once a copy can be kept, the write goes ahead and the copy holds GMP's version
        foreach (var d in Directory.GetDirectories(dir, "*.outside-*")) Directory.Delete(d);
        OutsideCopies.BeforeBnp1Write(store);
        Assert.Equal("{ }", File.ReadAllText(Assert.Single(Directory.GetFiles(dir, "*.outside-*"))));
    }

    [Fact]
    public void A_BNP1_file_that_is_there_but_cannot_be_read_counts_as_changed()
    {
        if (OperatingSystem.IsWindows()) { Assert.Skip("Windows: file modes are not Unix modes"); return; }
        Loc.Use("en");
        string dir = TestHome.NewFolder("r540-bnp1-locked");
        string file = Path.Combine(dir, "bnp1-powders.json");
        File.WriteAllText(file, "{}");
        var store = Bnp1PowderStore.Load(file);
        OutsideCopies.WatchBnp1(store, file);
        var mode = File.GetUnixFileMode(file);
        File.SetUnixFileMode(file, UnixFileMode.None);
        try
        {
            // the hash cannot be taken, so the file is taken as changed: its copy fails too, so nothing is written
            Assert.Throws<IOException>(() => OutsideCopies.BeforeBnp1Write(store));
        }
        finally { File.SetUnixFileMode(file, mode); }
        Assert.Equal("{}", File.ReadAllText(file));
        Assert.True(OutsideCopies.Changed(Path.Combine(dir, "gone.json"), null, 1 << 20, out _) is false);   // only a missing file is quiet
    }

    // ── N3 on a load, N4 ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Saving_over_a_load_that_cannot_be_read_asks_first()
    {
        if (OperatingSystem.IsWindows()) { Assert.Skip("Windows: file modes are not Unix modes"); return; }
        Loc.Use("en");
        using var shell = Shell();
        string path = CopyOfLoad();
        shell.OpenPath(path);
        var s = shell.Session!;
        s.SetBase(Fields.Charge, s.GetBase(Fields.Charge) * 0.98);
        byte[] before = File.ReadAllBytes(path);
        var mode = File.GetUnixFileMode(path);
        File.SetUnixFileMode(path, UnixFileMode.None);   // another program holds it unreadable
        try
        {
            var saving = shell.SaveAsync();
            Assert.True(shell.ConfirmOpen);
            Assert.Equal(Loc.F("Editing.OutsideLoadTitle", Path.GetFileName(path)), shell.ConfirmTitle);
            shell.Answer("cancel");
            await saving.WaitAsync(Wait, TestContext.Current.CancellationToken);
        }
        finally { File.SetUnixFileMode(path, mode); }
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.True(s.Changed);
    }

    [Fact]
    public async Task A_draft_recovered_with_no_hash_asks_on_its_first_save()
    {
        Loc.Use("en");
        string drafts = TestHome.NewFolder("r540-drafts-nohash");
        string path = CopyOfLoad();
        double c0;
        using (var src = LoadSession.Open(path))
        {
            c0 = src.GetBase(Fields.Charge);
            src.SetBase(Fields.Charge, c0 * 0.97);
            Drafts.Write(new DraftInfo(Drafts.NewId(), path, src.Title, "", DateTime.UtcNow, false), src.Doc.Snapshot(), drafts);
        }
        using var shell = Shell(drafts);
        shell.ReadLastRun();
        shell.RecoverDrafts(Drafts.List(drafts), []);
        var back = Assert.Single(shell.Tabs).Session;
        Assert.Equal(c0 * 0.97, back.GetBase(Fields.Charge), 12);
        Assert.Equal(OutsideCopies.NotKnown, back.DiskHash);
        var saving = shell.SaveAsync();
        Assert.True(shell.ConfirmOpen);   // the file the draft was made on is not known: asked, never taken as it is now
        shell.Answer("primary");
        await saving.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.False(back.Changed);
        Assert.NotEqual(OutsideCopies.NotKnown, back.DiskHash);
    }

    // ── N6 ───────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_barrel_planners_undo_leaves_the_charges_typed_in_other_lines()
    {
        Loc.Use("en");
        using var load = LoadSession.Open(CopyOfLoad());
        PowderRow[] powders = [SynthSheetTests.Powder(load.Doc, "Slow", 0.85, maker: "Beta"), SynthSheetTests.Powder(load.Doc, "Quick", 1.15, maker: "Alpha")];
        var vm = new BarrelViewModel { CurrentLoad = () => load, Say = _ => { }, PowderRows = () => powders };
        vm.Open(UnitSet.Metric);
        Assert.True(vm.AddLine(TradeLine.Of(powders[0])));
        var slow = vm.Lines[^1];
        Assert.True(vm.AddLine(TradeLine.Of(powders[1])));
        slow.ChargeText = "2.5";   // typed after the second line was added
        vm.Undo();   // takes the second line back
        Assert.DoesNotContain(vm.Lines, l => l.Name.EndsWith("Quick", StringComparison.Ordinal));
        Assert.Equal("2.5", Assert.Single(vm.Lines, l => l.Name.EndsWith("Slow", StringComparison.Ordinal)).ChargeText);
        vm.Redo();
        Assert.Contains(vm.Lines, l => l.Name.EndsWith("Quick", StringComparison.Ordinal));
        Assert.Equal("2.5", Assert.Single(vm.Lines, l => l.Name.EndsWith("Slow", StringComparison.Ordinal)).ChargeText);
        vm.Undo();
        vm.Undo();   // takes the first line back too
        Assert.DoesNotContain(vm.Lines, l => l.Name.EndsWith("Slow", StringComparison.Ordinal));
        vm.Redo();   // and a line brought back has the charge it had
        Assert.Equal("2.5", Assert.Single(vm.Lines, l => l.Name.EndsWith("Slow", StringComparison.Ordinal)).ChargeText);
    }

    // ── N7 ───────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Keep_from_a_what_if_leaves_a_change_made_meanwhile_in_the_load()
    {
        Loc.Use("en");
        using var shell = Shell();
        shell.OpenPath(CopyOfLoad());
        var load = shell.Session!;
        double c0 = load.GetBase(Fields.Charge), w0 = load.GetBase(Fields.BulletWeight);
        shell.StartWhatIf();
        var scratch = shell.Session!;
        scratch.SetBase(Fields.Charge, c0 * 0.95);   // the copy changes the powder's section
        load.SetBase(Fields.BulletWeight, w0 * 1.01);   // the load's own tab changes the bullet's meanwhile
        shell.KeepWhatIf();
        await Until(() => shell.Tabs.Count == 1);
        Assert.Equal(c0 * 0.95, load.GetBase(Fields.Charge), 12);
        Assert.Equal(w0 * 1.01, load.GetBase(Fields.BulletWeight), 12);
        load.Undo();   // Keep is still one step
        Assert.Equal(c0, load.GetBase(Fields.Charge), 12);
        Assert.Equal(w0 * 1.01, load.GetBase(Fields.BulletWeight), 12);
    }
}
