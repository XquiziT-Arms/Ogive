using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Explorer;
using Xunit;
using ExplorerStore = Ogive.Core.Store.Explorer;

namespace Ogive.Tests;

/// <summary>The batch runner, the charge at a limit (GMP's charge search), the powder finder and the
/// Explorer sheet. Every number is one plain run of GMP's engine; a late result never writes into a closed sheet or a
/// changed load; refused runs are counted.</summary>
public class Round16FinderTests
{
    static int _copies;
    static LoadSession OpenCopy(string example = "")
    {
        string path = Path.Combine(TestHome.NewFolder("explorer-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example.Length > 0 ? example : GmpLoads.Examples[0]), path);
        return LoadSession.Open(path);
    }

    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static XDocument Xml(string name) => XDocument.Load(GmpLoads.Path_(name));
    static double Kg(XDocument load) => GrtLoad.Parse(load).P.mc;

    /// <summary>A powder GMP's engine refuses: the load's own with a burn rate of 0 (GMP gives no numbers for it).</summary>
    static PowderRow Broken(LoadDocument doc)
    {
        var good = SynthSheetTests.Powder(doc, "Broken", maker: "Zeta");
        return good with { Get = c => c == "Ba" ? "0" : good.Get(c) };
    }

    static PowderRow[] Three(LoadDocument doc) =>
    [
        SynthSheetTests.Powder(doc, "Slow", 0.85, maker: "Beta"),
        SynthSheetTests.Powder(doc, "Own", maker: "Alpha"),
        SynthSheetTests.Powder(doc, "Quick", 1.15, maker: "Alpha"),
    ];

    // ── parity ───────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void The_loads_own_powder_at_its_own_charge_gives_GMPs_numbers_to_the_last_digit(string name)
    {
        var xml = Xml(name);
        var gmp = Interior.Run(xml, new Settings());
        Assert.True(gmp.MuzzleVelocity > 100 && gmp.MaxPressure > 500);
        // the batch runner, the load as it is
        BatchJob[] jobs = [BatchJob.AsIs(), BatchJob.Charge(Kg(xml)), BatchJob.Charge(Kg(xml) * 0.97), BatchJob.Seating(0.004)];
        var batch = Batch.Simulate(xml, new Settings(), jobs, ct: Ct);
        Assert.Equal(jobs.Length, batch.Ran);
        // each row is GMP's Interior.Run of the copy as the job changed it (a field written as the canvas writes it)
        for (int i = 0; i < jobs.Length; i++)
        {
            var row = batch.Rows[i];
            var ran = Interior.Run(jobs[i].Change(new XDocument(xml))!, new Settings());
            Assert.True(row.Ran);
            Assert.Equal(ran.MuzzleVelocity, row.VelocityMs);
            Assert.Equal(ran.MaxPressure, row.PressureBar);
            Assert.Equal(ran.LoadRatio, row.LoadRatio);
            Assert.Equal(ran.MuzzleTime, row.BarrelTimeMs);
        }
        // the load as it is: GMP's numbers for the file
        {
            var row = batch.Rows[0];
            Assert.Equal(gmp.MuzzleVelocity, row.VelocityMs);
            Assert.Equal(gmp.MaxPressure, row.PressureBar);
            Assert.Equal(gmp.LoadRatio, row.LoadRatio);
            Assert.Equal(gmp.MuzzleTime, row.BarrelTimeMs);
            Assert.Equal(gmp.BurnoutInBarrel, row.BurnoutInBarrel);
            if (gmp.BurnoutInBarrel) Assert.Equal(gmp.Points[gmp.PointIdxBurnout].xp, row.BurnoutM);
        }
        // the finder's own row
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        var run = PowderFinder.Run(session.Doc.Snapshot(), new Settings(), [], new FinderOptions(gmp.MaxPressure), ct: Ct);
        Assert.Equal(gmp.MuzzleVelocity, run.Own.VelocityMs);
        Assert.Equal(gmp.MaxPressure, run.Own.PressureBar);
        Assert.Equal(gmp.LoadRatio, run.Own.LoadRatio);
        Assert.Equal(Kg(xml), run.OwnChargeKg);
        // the load's own powder put back in through GMP's database code, at the load's own charge: GMP's numbers again
        var own = SynthSheetTests.Powder(session.Doc, "Own");
        var back = Batch.Simulate(xml, new Settings(), [new BatchJob("own", load =>
        {
            var copy = PowderSynthesis.WithPropellant(load, own.Get);
            var doc = new LoadDocument(copy);
            LoadEdit.SetBase(doc, Fields.Charge, Kg(xml));
            return doc.Snapshot();
        })], ct: Ct);
        var gmpBack = Interior.Run(PowderSynth.LoadWith(xml, own, Kg(xml)).Snapshot(), new Settings());
        Assert.Equal(gmpBack.MuzzleVelocity, back.Rows[0].VelocityMs);
        Assert.Equal(gmpBack.MaxPressure, back.Rows[0].PressureBar);
    }

    [Fact]
    public void Each_finder_row_is_GMPs_own_trial_at_the_charge_found()
    {
        using var session = OpenCopy();
        var xml = session.Doc.Snapshot();
        double p0 = Interior.Run(xml, new Settings()).MaxPressure;
        var run = PowderFinder.Run(xml, new Settings(), Three(session.Doc), new FinderOptions(p0), ct: Ct);
        Assert.Equal(3, run.Rows.Count);
        foreach (var r in run.Rows)
        {
            Assert.True(r.Hit.HasCharge, r.Name);
            var gmp = ChargeSearch.Trial(PowderSynthesis.WithPropellant(xml, r.Powder.Get), new Settings(), r.Hit.ChargeKg);
            Assert.Equal(gmp.MuzzleVelocity, r.Hit.Row.VelocityMs);
            Assert.Equal(gmp.MaxPressure, r.Hit.Row.PressureBar);
            Assert.Equal(gmp.LoadRatio, r.Hit.Row.LoadRatio);
        }
        // the quicker powder reaches the ceiling with less of it
        double Of(string n) => run.Rows.Single(r => r.Name == n).Hit.ChargeKg;
        Assert.True(Of("Quick") < Of("Own") && Of("Own") < Of("Slow"));
    }

    // ── charge at a limit ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A hand bisection over GMP's engine on the 0.01 gr grid: the smallest grid charge whose peak pressure
    /// reaches the ceiling.</summary>
    static double HandBisection(XDocument load, double ceilingBar)
    {
        double step = ChargeSearch.StepKg;
        double P(long i) => ChargeSearch.Trial(load, new Settings(), i * step).MaxPressure;
        long hi = (long)Math.Ceiling(Kg(load) / step), lo = (long)Math.Floor(Kg(load) * 0.6 / step);
        Assert.True(P(lo) < ceilingBar, "the low end is under the ceiling");
        Assert.True(P(hi) >= ceilingBar, "the high end reaches it");
        while (hi - lo > 1)
        {
            long mid = (lo + hi) / 2;
            if (P(mid) >= ceilingBar) hi = mid; else lo = mid;
        }
        return hi * step;
    }

    /// <summary>(3): the largest grid charge whose peak pressure is at or under the ceiling (the hand
    /// bisection's charge, or the step under it when that one passes the ceiling).</summary>
    static double HandUnder(XDocument load, double ceilingBar)
    {
        double first = HandBisection(load, ceilingBar);
        return ChargeSearch.Trial(load, new Settings(), first).MaxPressure > ceilingBar ? first - ChargeSearch.StepKg : first;
    }

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void The_charge_at_a_limit_is_the_hand_bisection_over_GMPs_engine_to_a_hundredth_grain(string name)
    {
        var xml = Xml(name);
        double ceiling = Interior.Run(xml, new Settings()).MaxPressure * 0.96;
        var hit = ChargeAtLimit.Find(xml, new Settings(), ceiling, Ct);
        Assert.Equal(LimitOutcome.Reached, hit.Outcome);
        Assert.True(hit.HasCharge);
        double hand = HandUnder(xml, ceiling);
        Assert.True(Math.Abs(hit.ChargeKg - hand) < ChargeAtLimit.StepKg / 2, $"{name}: {hit.ChargeKg} vs {hand}");
        // (3): the last step at or under the ceiling, the next one past it
        Assert.True(hit.Row.PressureBar <= ceiling);
        Assert.True(ChargeAtLimit.Trial(xml, new Settings(), hit.ChargeKg + ChargeAtLimit.StepKg, Ct).MaxPressure > ceiling);
        Assert.Equal(ChargeAtLimit.StepKg, UnitCatalog.Grain.ToBase(0.01), 15);
    }

    [Fact]
    public void A_ceiling_never_reached_before_GMPs_compressed_charge_limit_says_so_and_gives_that_limit()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        const double never = 100_000;
        var hit = ChargeAtLimit.Find(xml, new Settings(), never, Ct);
        Assert.Equal(LimitOutcome.FullCase, hit.Outcome);
        Assert.True(hit.HasCharge);
        // GMP's limit (Solver: PropellantChargeTooHigh = load ratio > 1.2): the largest grid charge at or under it, run
        Assert.True(hit.Row.LoadRatio is > 1.19 and <= ChargeAtLimit.MaxLoadRatio, $"{hit.Row.LoadRatio}");
        Assert.False(hit.Row.ChargeTooHigh);
        Assert.True(hit.Row.PressureBar < never);
        Assert.Equal(ChargeSearch.Trial(xml, new Settings(), hit.ChargeKg).MaxPressure, hit.Row.PressureBar);
        // one step more is past GMP's limit, and GMP's engine refuses it (no extrapolation)
        var past = ChargeAtLimit.Trial(xml, new Settings(), hit.ChargeKg + ChargeAtLimit.StepKg, Ct);
        Assert.True(past.LoadRatio > ChargeAtLimit.MaxLoadRatio && past.PropellantChargeTooHigh);
        Assert.False(BatchRow.Of(past, 0).Ran);
        using var session = OpenCopy();
        var run = PowderFinder.Run(session.Doc.Snapshot(), new Settings(), [SynthSheetTests.Powder(session.Doc, "Own")], new FinderOptions(never), ct: Ct);
        Assert.Equal(1, run.FullCase);
        Assert.Equal(0, run.Reached);
        Assert.Contains(Loc.T("Explorer.Outcome.FullCase"), FinderCsv.Note(run.Rows[0]));
    }

    [Fact]
    public void A_tiny_ceiling_is_past_at_the_first_charge_that_gives_numbers_and_no_target_gives_none()
    {
        // GMP's search counts a pressure only when the bullet leaves the barrel: under its first charge with numbers, a run
        // has none. A ceiling far under that charge's pressure is past already there: no charge, no numbers (review N2).
        var xml = Xml(GmpLoads.Examples[0]);
        var hit = ChargeAtLimit.Find(xml, new Settings(), 1, Ct);
        Assert.Equal(LimitOutcome.AtSmallest, hit.Outcome);
        Assert.False(hit.HasCharge);
        Assert.True(double.IsNaN(hit.ChargeKg) && double.IsNaN(hit.Row.PressureBar));
        // the first charge with numbers, and a ceiling at its own pressure: reached there (within a step's worth)
        var gmp = ChargeSearch.Find(xml, new Settings(), new ChargeTargets(MaxPressure: 1), Ct);   // GMP's first charge with numbers
        Assert.Equal(ChargeSearchFailure.None, gmp.Failure);
        long k = (long)Math.Round(gmp.ChargeKg / ChargeAtLimit.StepKg);
        var first = BatchRow.Of(ChargeAtLimit.Trial(xml, new Settings(), k * ChargeAtLimit.StepKg, Ct), 0);
        Assert.True(first.Ran);
        var at = ChargeAtLimit.Find(xml, new Settings(), first.PressureBar, Ct);
        Assert.Equal(LimitOutcome.Reached, at.Outcome);
        Assert.Equal(k * ChargeAtLimit.StepKg, at.ChargeKg, 15);
        Assert.False(BatchRow.Of(ChargeAtLimit.Trial(xml, new Settings(), at.ChargeKg - ChargeAtLimit.StepKg, Ct), 0).Ran);
        // no target at all: nothing found, nothing made up
        var none = ChargeAtLimit.Search(xml, new Settings(), new ChargeTargets(LoadRatio: 0.5), Ct);
        Assert.Equal(LimitOutcome.Refused, none.Outcome);
        Assert.False(none.HasCharge);
        Assert.True(double.IsNaN(none.ChargeKg));
        // cancelled before it starts
        var cancelled = ChargeAtLimit.Find(xml, new Settings(), 4000, new CancellationToken(true));
        Assert.Equal(LimitOutcome.Cancelled, cancelled.Outcome);
        Assert.False(cancelled.HasCharge);
    }

    // ── refused runs ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Refused_powders_are_counted_and_show_no_numbers()
    {
        using var session = OpenCopy();
        var xml = session.Doc.Snapshot();
        double p0 = Interior.Run(xml, new Settings()).MaxPressure;
        var powders = Three(session.Doc).Append(Broken(session.Doc)).ToArray();
        var run = PowderFinder.Run(xml, new Settings(), powders, new FinderOptions(p0), ct: Ct);
        Assert.Equal(4, run.Rows.Count);
        Assert.Equal(1, run.Refused);
        Assert.Equal(3, run.Reached);
        var broken = run.Rows.Single(r => r.Name == "Broken");
        Assert.True(broken.Refused);
        Assert.False(broken.Hit.HasCharge);
        Assert.True(double.IsNaN(broken.VelocityPerDegree));
        // the batch runner counts a refused run and a value out of range, never drops them
        var batch = Batch.Simulate(xml, new Settings(), [BatchJob.AsIs(), BatchJob.Powder(Broken(session.Doc)), BatchJob.Seating(-5)], ct: Ct);
        Assert.Equal(3, batch.Rows.Count);
        Assert.Equal(1, batch.Ran);
        Assert.Equal(1, batch.Refused);
        Assert.Equal(1, batch.OutOfRange);
        // on the sheet: the count and the row's own word
        var csv = FinderCsv.Csv(run, run.Rows, UnitSet.Metric, "t", "s", CultureInfo.InvariantCulture);
        Assert.Contains(Loc.T("Explorer.Outcome.Refused"), csv);
    }

    // ── the sheet: late results, cancel, the ceiling ─────────────────────────────────────────────────────────

    sealed class Sheet : IDisposable
    {
        public readonly ExplorerViewModel Vm = new();
        public readonly SideStore Store;
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Load;
        public PowderRow[] Powders;
        public Sheet(LoadSession? load, UnitSet? units = null)
        {
            Load = load;
            Powders = load != null ? Three(load.Doc) : [];
            Store = new SideStore(TestHome.NewFolder("explorer-sheet"));
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.PowderRows = () => Powders;
            Vm.Open(units ?? UnitSet.Metric);
        }
        public LoadExplorer? Stored => SideStore.ReadOne(ExplorerStore.Kind, Store.PathOf(ExplorerStore.Name)) is { } f && Load != null && LoadLinks.For(Load) is { } link
            ? ExplorerStore.LoadOf(f, link) : null;
        public void Dispose() => Load?.Dispose();
    }

    /// <summary>The sheet's run, held: the result is made at once on a token never cancelled (a run that finished anyway),
    /// and given to the sheet only when the test lets it go.</summary>
    static (TaskCompletionSource<FinderRun> Go, Func<Task> Release) Hold(ExplorerViewModel vm)
    {
        var go = new TaskCompletionSource<FinderRun>();
        Func<FinderRun>? work = null;
        vm.RunWork = w => { work = w; return go.Task; };
        return (go, () =>
        {
            Assert.NotNull(work);
            go.SetResult(Task.Run(() =>
            {
                // the run's own token may be cancelled by now: the same work again on a fresh one, to have a result to drop
                try { return work!(); }
                catch (OperationCanceledException) { return null!; }
            }).Result ?? throw new InvalidOperationException("no result"));
            return Task.CompletedTask;
        });
    }

    static FinderRun LateResult(LoadSession s, PowderRow[] powders, double ceiling) =>
        PowderFinder.Run(s.Doc.Snapshot(), s.Settings, powders, new FinderOptions(ceiling), ct: Ct);

    [Fact]
    public async Task A_run_shows_every_powder_with_the_ceiling_and_its_source()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        Assert.True(vm.CanRun);
        Assert.Equal("", vm.CeilingText);
        double limit = LoadEdit.GetBase(sheet.Load!.Doc, Fields.MaxPressure);
        Assert.True(limit > 0);
        Assert.Equal(limit, vm.Ceiling(out bool typed));
        Assert.False(typed);
        Assert.Contains(Loc.T("Explorer.Plain.FromCartridge"), vm.CeilingSourcePlain);
        await vm.Run();
        Assert.True(vm.HasFinder, vm.RunNote + "|" + string.Join(";", sheet.Said) + "|" + string.Join(";", sheet.Problems));
        Assert.False(vm.Running);
        Assert.Equal(3, vm.Lines.Count);
        Assert.Equal(["Own", "Quick", "Slow"], vm.Lines.Select(l => l.Row.Name));   // the default: the powder name
        Assert.All(vm.Lines, l => Assert.True(l.HasCharge));
        Assert.Equal(limit, vm.Finder!.CeilingBar);
        Assert.Equal(3, vm.MakerChoices.Count);   // all, Alpha, Beta
        Assert.False(vm.ShowSpreadColumn);
        Assert.Contains("0.0006", vm.ToleranceText.Replace(',', '.'));   // GMP's 0.01 gr grid, in grams
        vm.SetUnits(UnitSet.Imperial);
        Assert.Contains("0.01", vm.ToleranceText.Replace(',', '.'));
    }

    [Fact]
    public async Task A_result_after_the_sheet_closed_is_never_written_into_it()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        var go = new TaskCompletionSource<FinderRun>();
        vm.RunWork = _ => go.Task;
        var run = vm.Run();
        Assert.True(vm.Running);
        Assert.False(vm.CanRun);
        vm.Close();
        Assert.False(vm.IsOpen);
        go.SetResult(LateResult(sheet.Load!, sheet.Powders, vm.Ceiling(out _)));
        await run;
        Assert.Null(vm.Finder);
        Assert.Empty(vm.Lines);
        Assert.False(vm.HasFinder);
        Assert.Empty(sheet.Said);
        // opened again: nothing from that run
        vm.Open(UnitSet.Metric);
        Assert.False(vm.HasFinder);
        Assert.False(vm.Running);
        Assert.True(vm.CanRun);
    }

    [Fact]
    public async Task Cancel_stops_the_run_and_shows_nothing_from_it()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        var go = new TaskCompletionSource<FinderRun>();
        vm.RunWork = _ => go.Task;
        var run = vm.Run();
        vm.Cancel();
        go.SetResult(LateResult(sheet.Load!, sheet.Powders, vm.Ceiling(out _)));
        await run;
        Assert.False(vm.HasFinder);
        Assert.Equal(Loc.T("Explorer.Cancelled"), vm.RunNote);
        Assert.True(vm.IsOpen);
        Assert.True(vm.CanRun);
        // and a real run's token is cancelled: the work stops
        var started = new TaskCompletionSource();
        vm.RunWork = work => Task.Run(() => { started.SetResult(); return work(); });
        var real = vm.Run();
        await started.Task;
        vm.Cancel();
        await real;
        Assert.False(vm.Running);
        Assert.Equal(Loc.T("Explorer.Cancelled"), vm.RunNote);
        Assert.False(vm.HasFinder);
    }

    [Fact]
    public async Task A_result_for_a_changed_load_or_ceiling_is_dropped()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        var go = new TaskCompletionSource<FinderRun>();
        vm.RunWork = _ => go.Task;
        var run = vm.Run();
        var late = LateResult(sheet.Load!, sheet.Powders, vm.Ceiling(out _));
        LoadEdit.SetBase(sheet.Load!.Doc, Fields.Charge, Kg(sheet.Load.Doc.Snapshot()) * 0.98);   // the load is edited while it runs
        go.SetResult(late);
        await run;
        Assert.False(vm.HasFinder);
        Assert.Equal(Loc.T("Explorer.Changed"), vm.RunNote);

        // the ceiling changed while it ran
        go = new TaskCompletionSource<FinderRun>();
        vm.RunWork = _ => go.Task;
        run = vm.Run();
        late = LateResult(sheet.Load!, sheet.Powders, vm.Ceiling(out _));
        // the box, Undo and Redo wait while it runs, so the ceiling cannot change under it
        Assert.False(vm.CanEdit);
        vm.CeilingText = "3000";
        Assert.True(vm.Commit());   // put back, not written
        Assert.Equal("", vm.CeilingText);
        Assert.False(vm.CanUndo);
        go.SetResult(late);
        await run;
        Assert.True(vm.HasFinder);
        Assert.True(vm.CanEdit);

        // another load in front
        using var other = OpenCopy(GmpLoads.Examples[1]);
        go = new TaskCompletionSource<FinderRun>();
        vm.RunWork = _ => go.Task;
        run = vm.Run();
        late = LateResult(sheet.Load!, sheet.Powders, vm.Ceiling(out _));
        var first = sheet.Load;
        sheet.Load = other;
        go.SetResult(late);
        await run;
        Assert.False(vm.HasFinder);
        sheet.Load = first;
    }

    [Fact]
    public async Task A_shown_result_is_cleared_when_the_ceiling_changes()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        await vm.Run();
        Assert.True(vm.HasFinder);
        vm.CeilingText = "3000";
        Assert.True(vm.Commit());
        Assert.False(vm.HasFinder);
        Assert.Empty(vm.Lines);
    }

    [Fact]
    public void A_typed_ceiling_is_kept_per_load_in_explorer_json_with_one_undo_step()
    {
        using var sheet = new Sheet(OpenCopy(), UnitSet.Imperial);
        var vm = sheet.Vm;
        Assert.Equal("psi", vm.PressureUnit);
        vm.CeilingText = "58000";
        Assert.True(vm.Commit());
        var bar = UnitSet.Imperial.Result(Quantity.Pressure).ToBase(58000);
        Assert.Equal(bar, sheet.Stored!.Ceiling, 9);
        Assert.Equal(LoadLinks.FingerprintOf(LoadLinks.For(sheet.Load!)!), LoadLinks.FingerprintOf(sheet.Stored!.Load));
        Assert.Equal(bar, vm.Ceiling(out bool typed), 9);
        Assert.True(typed);
        Assert.Contains("58", vm.CeilingSource.Replace(",", "").Replace(" ", "").Replace(" ", "").Replace(" ", ""));
        Assert.True(vm.CanUndo);
        vm.Undo();
        Assert.Equal("", vm.CeilingText);
        Assert.Equal(0, sheet.Stored?.Ceiling ?? 0);   // no ceiling of its own: the record goes
        vm.Redo();
        Assert.Equal("58000", vm.CeilingText);
        // nothing is written into the .grtload
        Assert.DoesNotContain("58000", File.ReadAllText(LoadLinks.For(sheet.Load!)!.Path));
        // a box that does not read keeps the sheet open and is not written
        vm.CeilingText = "-3";
        Assert.True(vm.CeilingBad);
        vm.Close();
        Assert.True(vm.IsOpen);
        Assert.Equal(bar, sheet.Stored!.Ceiling, 9);
        vm.CeilingText = "";
        vm.Close();
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public void Step_Bs_regions_show_their_tabs_only_when_built()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        Assert.Equal([ExplorerViewModel.PowdersTab, ExplorerViewModel.SeekTab, ExplorerViewModel.TradeoffTab], vm.Tabs.Select(t => t.Id));
        // a region shows its tab once its builder lands; the tab row shows with more than one.
        // Both have landed, so every tab shows, each against its own flag
        Assert.True(vm.HasSeek);
        Assert.True(vm.HasTradeoff);
        Assert.Equal([true, vm.HasSeek, vm.HasTradeoff], vm.Tabs.Select(t => t.Shown));
        Assert.Equal(vm.HasSeek || vm.HasTradeoff, vm.HasTabs);
        Assert.True(vm.HasTabs);
        Assert.True(vm.IsPowdersTab);
    }

    [Fact]
    public async Task A_row_opens_as_a_new_unsaved_load_and_the_open_one_is_not_changed()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        string before = sheet.Load!.Doc.Snapshot().ToString();
        LoadDocument? opened = null;
        string? powder = null;
        vm.OpenLoad = (doc, p) => { opened = doc; powder = p; };
        await vm.Run();
        var line = vm.Lines.Single(l => l.Row.Name == "Quick");
        vm.OpenRow(line);
        Assert.NotNull(opened);
        Assert.Equal(line.Powder, powder);
        Assert.Equal(before, sheet.Load.Doc.Snapshot().ToString());
        Assert.False(sheet.Load.Changed);
        // GMP's numbers for the new load are the row's
        var gmp = Interior.Run(opened!.Snapshot(), new Settings());
        Assert.Equal(line.Row.Hit.Row.VelocityMs, gmp.MuzzleVelocity);
        Assert.Equal(line.Row.Hit.Row.PressureBar, gmp.MaxPressure);
    }

    // ── sort and filter ──────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_rows_sort_by_any_column_and_filter_by_maker_and_text()
    {
        using var sheet = new Sheet(OpenCopy());
        sheet.Powders = sheet.Powders.Append(Broken(sheet.Load!.Doc)).ToArray();
        var vm = sheet.Vm;
        await vm.Run();
        Assert.Equal(4, vm.Lines.Count);
        Assert.Equal(["Broken", "Own", "Quick", "Slow"], vm.Lines.Select(l => l.Row.Name));
        // by charge: ascending, then the same column again turns it round; the row without a number stays last
        vm.SortBy(FinderColumn.Charge);
        Assert.Equal(["Quick", "Own", "Slow", "Broken"], vm.Lines.Select(l => l.Row.Name));
        Assert.Equal("▴", vm.Headers.Single(h => h.Column == FinderColumn.Charge).Arrow);
        vm.SortBy(FinderColumn.Charge);
        Assert.Equal(["Slow", "Own", "Quick", "Broken"], vm.Lines.Select(l => l.Row.Name));
        Assert.Equal("▾", vm.Headers.Single(h => h.Column == FinderColumn.Charge).Arrow);
        Assert.Equal("", vm.Headers.Single(h => h.Column == FinderColumn.Powder).Arrow);
        // every column sorts by its own numbers
        foreach (var column in Enum.GetValues<FinderColumn>())
        {
            var sorted = PowderFinder.Sort(vm.Finder!.Rows, column, false, CultureInfo.InvariantCulture);
            var values = sorted.Select(r => PowderFinder.Value(r, column)).Where(double.IsFinite).ToList();
            Assert.Equal(values.OrderBy(v => v), values);
            Assert.True(sorted.SkipWhile(r => double.IsFinite(PowderFinder.Value(r, column)) || column is FinderColumn.Powder or FinderColumn.Maker)
                .All(r => !double.IsFinite(PowderFinder.Value(r, column))), column.ToString());
        }
        // by maker, then a text
        vm.MakerPick = vm.MakerChoices.Single(m => m.Key == "Alpha");
        Assert.Equal(["Quick", "Own"], vm.Lines.Select(l => l.Row.Name).OrderByDescending(n => n.Length).ThenBy(n => n));
        vm.SearchText = "qui";
        Assert.Equal(["Quick"], vm.Lines.Select(l => l.Row.Name));
        vm.MakerPick = vm.MakerChoices[0];
        vm.SearchText = "zeta";   // the maker counts in the text search
        Assert.Equal(["Broken"], vm.Lines.Select(l => l.Row.Name));
        Assert.Contains(Loc.T("Explorer.Outcome.Refused"), vm.Lines[0].Note);
        Assert.Equal(Loc.T("Explorer.None"), vm.Lines[0].Charge);
        vm.SearchText = "";
        // the counts say what was refused
        Assert.Contains(Loc.F("Explorer.RefusedNote", Format.Number(1, 0)), vm.CountsNote);
    }

    // ── the CSV ──────────────────────────────────────────────────────────────────────────────────────────────

    static List<List<string>> ParseCsv(string text, char sep)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else cell.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == sep) { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n') { row.Add(cell.ToString()); cell.Clear(); rows.Add(row); row = []; }
            else if (c != '\r') cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows;
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    public async Task The_csv_reads_back_in_the_systems_number_format(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        using var sheet = new Sheet(OpenCopy(), UnitSet.Imperial);
        sheet.Powders = sheet.Powders.Append(Broken(sheet.Load!.Doc)).ToArray();
        var vm = sheet.Vm;
        await vm.Run();
        var run = vm.Finder!;
        var rows = vm.ShownRows();
        string text = FinderCsv.Csv(run, rows, UnitSet.Imperial, vm.LoadTitle, vm.CeilingSourcePlain, culture);
        char sep = culture.TextInfo.ListSeparator == ";" ? ';' : ',';
        var table = ParseCsv(text, sep);
        Assert.Contains("Model estimate", table[0][0] + string.Join(sep, table[0]));
        Assert.Equal(Loc.T("Explorer.NotALoad"), string.Join(sep, table[1]));
        var head = table[2];
        Assert.Equal(Loc.T("Explorer.Col.Powder"), head[0]);
        Assert.Contains("(gr)", head[2]);
        Assert.Contains("(psi)", head[4]);
        Assert.DoesNotContain(head, h => h.Contains("CUP"));
        Assert.Equal(rows.Count, table.Count - 3);
        var cu = Format.ChargeUnit(UnitSet.Imperial);
        var pu = UnitSet.Imperial.Result(Quantity.Pressure);
        var vu = UnitSet.Imperial.Result(Quantity.Velocity);
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var cells = table[i + 3];
            Assert.Equal(r.Text, cells[0]);
            Assert.Equal(r.Maker, cells[1]);
            if (!r.Hit.HasCharge)
            {
                Assert.All(cells.Skip(2).Take(6), c => Assert.Equal("", c));
                Assert.Contains(Loc.T("Explorer.Outcome.Refused"), cells[^1]);
                continue;
            }
            double Read(string c) => double.Parse(c, NumberStyles.Float, culture);
            Assert.Equal(Math.Round(cu.FromBase(r.Hit.ChargeKg), FinderCsv.ChargeDecimals(cu)), Read(cells[2]), 9);
            Assert.Equal(Math.Round(vu.FromBase(r.Hit.Row.VelocityMs), FinderCsv.VelocityDecimals), Read(cells[3]), 9);
            Assert.Equal(Math.Round(pu.FromBase(r.Hit.Row.PressureBar), FinderCsv.PressureDecimals), Read(cells[4]), 9);
            Assert.Equal(Math.Round(r.Hit.Row.LoadRatio * 100, FinderCsv.FillDecimals), Read(cells[5]), 9);
            foreach (var c in cells.Skip(2).Take(6).Where(c => c.Length > 0))
            {
                Assert.NotEqual("-0", c);
                Assert.DoesNotContain(culture.NumberFormat.NumberGroupSeparator, c, StringComparison.Ordinal);   // no thousands marks
            }
        }
        // the export: the system's culture, a BOM, written whole
        string path = Path.Combine(TestHome.NewFolder("explorer-csv"), "powders.csv");
        vm.PickSave = (_, _, _) => Task.FromResult<string?>(path);
        var was = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = culture;
            await vm.ExportCsv();
        }
        finally { CultureInfo.CurrentCulture = was; }
        var bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length > 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        Assert.Equal(text, new UTF8Encoding(false).GetString(bytes, 3, bytes.Length - 3));
    }

    [Fact]
    public void A_text_a_spreadsheet_would_run_is_made_text_and_a_negative_zero_is_written_as_zero()
    {
        using var session = OpenCopy();
        var xml = session.Doc.Snapshot();
        double p0 = Interior.Run(xml, new Settings()).MaxPressure;
        var evil = SynthSheetTests.Powder(session.Doc, "=HYPERLINK(\"x\")", maker: "+Maker");
        var run = PowderFinder.Run(xml, new Settings(), [evil], new FinderOptions(p0), ct: Ct);
        string text = FinderCsv.Csv(run, run.Rows, UnitSet.Metric, "=title", "s", CultureInfo.InvariantCulture);
        var table = ParseCsv(text, ',');
        Assert.StartsWith("'", table[3][0]);
        Assert.StartsWith("'", table[3][1]);
        Assert.DoesNotContain(",-0,", text);
        Assert.DoesNotContain("\n=", text);
    }
}
