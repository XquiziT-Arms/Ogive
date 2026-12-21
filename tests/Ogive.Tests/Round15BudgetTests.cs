using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Spreads;
using Xunit;
using SpreadStore = Ogive.Core.Store.Spreads;

namespace Ogive.Tests;

/// <summary>The tolerance budget. Each spread's share of the full run's variance comes from a run with
/// only that spread on (the same seed, so the same draws); GMP's slope at the load cross-checks it; the what-if is a run of
/// its own, never an extrapolation; shares far from adding up to 100 % are said so, not scaled; nothing is written.</summary>
public sealed class Round15BudgetTests
{
    internal static XDocument Xml(string name) => GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static long Bits(double d) => BitConverter.DoubleToInt64Bits(d);
    static readonly double Grain = UnitCatalog.Grain.Factor;

    internal static McSpreads Spreads(double chargeGr = 0, double seatingMm = 0, double tempC = 0) =>
        McSpreads.None.With(McInput.Charge, new(chargeGr > 0, chargeGr * Grain))
            .With(McInput.Seating, new(seatingMm > 0, seatingMm * 1e-3))
            .With(McInput.Temperature, new(tempC > 0, tempC));

    // ── the core ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A big charge spread next to a tiny seating one: the charge takes nearly all of the velocity variance, the
    /// seating next to none, the charge is listed first, and the shares add up close to 100 % (no notice).</summary>
    [Fact]
    public void One_input_that_dominates_takes_nearly_all_of_the_share()
    {
        var spreads = Spreads(chargeGr: 0.2, seatingMm: 0.002);
        var b = ToleranceBudget.Run(Xml(GmpLoads.Examples[0]), new Settings(), spreads, new McOptions(200, 31), ct: Ct);
        Assert.Equal([McInput.Charge, McInput.Seating], b.Rows.Select(r => r.Input));
        foreach (var q in new[] { BudgetQuantity.Velocity, BudgetQuantity.Pressure })
        {
            Assert.True(b.HasFull(q));
            var charge = b.Rows.Single(r => r.Input == McInput.Charge);
            var seating = b.Rows.Single(r => r.Input == McInput.Seating);
            Assert.InRange(b.Share(charge, q)!.Value, 0.95, 1.05);
            Assert.InRange(b.Share(seating, q)!.Value, 0, 0.01);
            Assert.Equal(McInput.Charge, b.Sorted(q)[0].Input);
            Assert.False(b.Interacts(q));
            // the SD the charge gives alone is close to the full run's
            Assert.Equal(b.Full.Sd(q)!.Value, charge.Alone.Sd(q)!.Value, b.Full.Sd(q)!.Value * 0.03);
        }
    }

    /// <summary>The share against GMP's own slope: with one small spread on, the SD the run gives is the engine's central
    /// difference at the load times the SD of the very draws used (a straight line over a small step), and the slope
    /// share of a two-input budget is near the share the runs give.</summary>
    [Fact]
    public void Shares_agree_with_the_engines_slope_at_the_load()
    {
        var load = Xml(GmpLoads.Examples[0]);
        const int n = 300, seed = 57;
        var one = Spreads(chargeGr: 0.05);
        var b = ToleranceBudget.Run(load, new Settings(), one, new McOptions(n, seed), ct: Ct);
        var row = Assert.Single(b.Rows);
        var slope = row.Slope!;
        Assert.Equal(2 * row.Sd, slope.Step);
        // the SD of the charge's draws (input 0) in this very run
        var z = Enumerable.Range(0, n).Select(i => MonteCarlo.Draw(seed, i, 0)).ToArray();
        double mean = z.Average(), sdZ = Math.Sqrt(z.Sum(v => (v - mean) * (v - mean)) / (n - 1));
        Assert.Equal(sdZ, slope.DrawSd, 12);
        Assert.Equal(sdZ, ToleranceBudget.DrawSd(new McOptions(n, seed), McInput.Charge), 12);
        foreach (var q in new[] { BudgetQuantity.Velocity, BudgetQuantity.Pressure })
        {
            double linear = Math.Abs(slope.PerUnit(q)) * row.Sd * sdZ;
            Assert.Equal(linear, row.Alone.Sd(q)!.Value, linear * 0.03);
            Assert.InRange(b.SlopeShare(row, q)!.Value, 0.9, 1.1);
        }

        var two = Spreads(chargeGr: 0.05, seatingMm: 0.05);
        var b2 = ToleranceBudget.Run(load, new Settings(), two, new McOptions(n, seed), ct: Ct);
        foreach (var r in b2.Rows)
            foreach (var q in new[] { BudgetQuantity.Velocity, BudgetQuantity.Pressure })
                Assert.Equal(b2.Share(r, q)!.Value, b2.SlopeShare(r, q)!.Value, 0.05);
    }

    internal static BudgetRun Run(double sd) =>
        new(new McStat(800, sd, 4 * sd, 790, 810, 795, 800, 805, 100), new McStat(3000, sd * 10, 40 * sd, 2900, 3100, 2950, 3000, 3050, 100),
            100, 100, 0, 0, 0);

    static BudgetVar Var(double sd) => new(sd * sd, sd * 10 * sd * 10);

    /// <summary>A hand-built budget whose one-at-a-time runs add up, sample by sample, to the full run (no interaction).</summary>
    internal static BudgetResult HandBuilt(double fullSd, params double[] alone) => HandBuiltAdding(fullSd, fullSd, alone);

    /// <summary>A hand-built budget whose one-at-a-time runs added up sample by sample give an SD of <paramref name="additiveSd"/>.</summary>
    internal static BudgetResult HandBuiltAdding(double fullSd, double additiveSd, double[] alone)
    {
        var inputs = new[] { McInput.Charge, McInput.Seating, McInput.Temperature };
        var rows = alone.Select((a, i) => new BudgetRow(inputs[i], 1, Run(a), Run(fullSd * 0.8), null, Var(a))).ToList();
        return new BudgetResult(Spreads(0.1, 0.05, 2), new McOptions(100, 1), Run(fullSd), rows,
            new BudgetCommon(100, 100, Var(fullSd), rows.Count < 2 ? null : Var(additiveSd)));
    }

    /// <summary>Shares far from adding up to the full run's variance are never scaled. The interaction notice follows the
    /// full run against the one-at-a-time runs added up sample by sample: 50 % and 200 % with the runs
    /// adding up give the chance note, not the notice; with the added-up runs far from the full run they give the notice;
    /// 98 % gives neither; each share is shown as it came out.</summary>
    [Fact]
    public void Shares_far_from_adding_up_are_not_scaled_and_the_notice_follows_the_added_up_runs()
    {
        var under = HandBuilt(10, 5, 5);
        Assert.Equal(0.5, under.ShareSum(BudgetQuantity.Velocity)!.Value, 12);
        Assert.False(under.Interacts(BudgetQuantity.Velocity));
        Assert.True(under.Chance(BudgetQuantity.Velocity));
        Assert.Equal(0.25, under.Share(under.Rows[0], BudgetQuantity.Velocity)!.Value, 12);
        var underTogether = HandBuiltAdding(10, 5 * Math.Sqrt(2), [5, 5]);
        Assert.True(underTogether.Interacts(BudgetQuantity.Velocity));
        Assert.False(underTogether.Chance(BudgetQuantity.Velocity));
        var near = HandBuilt(10, 7, 7);
        Assert.False(near.Interacts(BudgetQuantity.Velocity));
        Assert.False(near.Chance(BudgetQuantity.Velocity));
        var over = HandBuiltAdding(10, 10 * Math.Sqrt(2), [10, 10]);
        Assert.Equal(2.0, over.ShareSum(BudgetQuantity.Pressure)!.Value, 12);
        Assert.True(over.Interacts(BudgetQuantity.Pressure));
        Assert.Equal(1.0, over.Share(over.Rows[1], BudgetQuantity.Pressure)!.Value, 12);
        // a row that cannot tell its share: no sum, and so no chance note
        var lost = new BudgetResult(under.Spreads, under.Options, under.Full,
            [under.Rows[0], under.Rows[1] with { Alone = new BudgetRun(null, null, 100, 3, 97, 0, 0), Common = new BudgetVar(null, null) }], under.Common);
        Assert.Null(lost.ShareSum(BudgetQuantity.Velocity));
        Assert.False(lost.Chance(BudgetQuantity.Velocity));
        Assert.Equal(McInput.Seating, lost.Sorted(BudgetQuantity.Velocity)[^1].Input);

        // on the sheet: the notice and the unscaled shares, in words
        using var sheet = new Sheet(OpenCopy());
        var budget = sheet.Vm.Budget;
        budget.Show(over);
        Assert.Equal(Loc.T("Spreads.Budget.Interact"), budget.InteractNote);
        Assert.Equal(Loc.F("Spreads.Budget.Sum", Loc.F("Common.Percent", Format.Percent(2.0, 0))), budget.SumText);
        Assert.Equal(Loc.F("Common.Percent", Format.Percent(1.0, 0)), budget.Lines[0].ShareText);
        Assert.Equal(1.0, budget.Lines[0].Bar);
        Assert.Equal(Loc.T("Spreads.Budget.NoSlope"), budget.Lines[0].SlopeText);
        budget.Show(near);
        Assert.Equal("", budget.InteractNote);
        Assert.False(budget.HasInteractNote);
        budget.Show(lost);
        Assert.Equal(Loc.T("Spreads.Budget.AloneTooFew"), budget.Lines[^1].AloneText);
        Assert.Equal(Loc.F("Spreads.Budget.Lost", Format.Number(97, 0), Format.Number(100, 0)), budget.Lines[^1].Note);
        Assert.Equal(Loc.T("Spreads.Budget.NoSum"), budget.SumText);
    }

    /// <summary>The what-if is recomputed: the full spreads again with that one SD halved, the same seed, to the last bit;
    /// and the full run given is used as it is (no second run, the same numbers either way).</summary>
    [Fact]
    public void The_what_if_is_a_run_of_its_own_and_the_given_full_run_is_reused()
    {
        var load = Xml(GmpLoads.Examples[0]);
        var settings = new Settings();
        var spreads = Spreads(chargeGr: 0.1, tempC: 3);
        var options = new McOptions(150, 99);
        var full = MonteCarlo.Run(load, settings, spreads, options, null, Ct);
        int last = 0, totalSeen = 0;
        var b = ToleranceBudget.Run(load, settings, spreads, options, full, (d, t) => { last = Math.Max(last, d); totalSeen = t; }, Ct);
        Assert.Equal(ToleranceBudget.RunsFor(spreads, true) * 150, totalSeen);
        Assert.Equal(totalSeen, last);
        Assert.Equal(4, ToleranceBudget.RunsFor(spreads, true));
        Assert.Equal(5, ToleranceBudget.RunsFor(spreads, false));
        Assert.Equal(1, ToleranceBudget.RunsFor(Spreads(chargeGr: 0.1), true));
        Assert.Equal(0, ToleranceBudget.RunsFor(McSpreads.None, true));
        Assert.Equal(Bits(full.VelocityStats!.Sd!.Value), Bits(b.Full.Sd(BudgetQuantity.Velocity)!.Value));
        foreach (var row in b.Rows)
        {
            var halved = MonteCarlo.Run(load, settings, spreads.With(row.Input, spreads[row.Input] with { Sd = spreads[row.Input].Sd / 2 }), options, null, Ct);
            Assert.Equal(Bits(halved.VelocityStats!.Sd!.Value), Bits(row.WhatIf.Sd(BudgetQuantity.Velocity)!.Value));
            Assert.Equal(Bits(halved.PressureStats!.Sd!.Value), Bits(row.WhatIf.Sd(BudgetQuantity.Pressure)!.Value));
            var alone = MonteCarlo.Run(load, settings, spreads.Only(row.Input), options, null, Ct);
            Assert.Equal(Bits(alone.VelocityStats!.Sd!.Value), Bits(row.Alone.Sd(BudgetQuantity.Velocity)!.Value));
            Assert.Equal(spreads[row.Input].Sd / 2, row.WhatIfSd);
        }
        // without the full run it is run again, to the same numbers
        var again = ToleranceBudget.Run(load, settings, spreads, options, ct: Ct);
        Assert.Equal(Bits(b.Full.Sd(BudgetQuantity.Pressure)!.Value), Bits(again.Full.Sd(BudgetQuantity.Pressure)!.Value));
        Assert.Equal(b.Rows.Select(r => Bits(r.WhatIf.Sd(BudgetQuantity.Velocity)!.Value)), again.Rows.Select(r => Bits(r.WhatIf.Sd(BudgetQuantity.Velocity)!.Value)));
        // a full run for other options is not used
        Assert.False(ToleranceBudget.Matches(full, spreads, options with { Seed = 98 }));
        Assert.False(ToleranceBudget.Matches(full, spreads.With(McInput.Charge, new(true, 0.2 * Grain)), options));
        Assert.True(ToleranceBudget.Matches(full, spreads, options));
    }

    // ── the sheet ─────────────────────────────────────────────────────────────────────────────────────────────────

    static int _copies;
    internal static LoadSession OpenCopy()
    {
        string path = Path.Combine(TestHome.NewFolder("budget-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        return LoadSession.Open(path);
    }

    internal sealed class Sheet : IDisposable
    {
        public readonly SpreadsViewModel Vm = new();
        public readonly SideStore Store;
        public readonly List<string> Said = [];
        public readonly LoadSession Load;
        public Sheet(LoadSession load)
        {
            Load = load;
            Store = new SideStore(TestHome.NewFolder("budget-sheet"));
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (_, _) => { };
            Vm.NewSeed = () => 4242;
            Vm.RunWork = work => Task.FromResult(work());
            Vm.Budget.RunWork = work => Task.FromResult(work());
            Vm.Open(UnitSet.Imperial);
        }
        public SpreadRow Row(McInput input) => Vm.Rows.Single(r => r.Input == input);
        public async Task WithResult()
        {
            Row(McInput.Charge).On = true;
            Row(McInput.Charge).SdText = "0.1";
            Row(McInput.Seating).On = true;
            Row(McInput.Seating).SdText = "0.002";
            Vm.SamplesText = "150";
            Assert.True(Vm.Commit());
            await Vm.Run();
            Assert.True(Vm.HasResult);
        }
        public void Dispose() => Load.Dispose();
    }

    static string[] Texts(BudgetViewModel b) =>
        b.Lines.SelectMany(l => new[] { l.Title, l.SdText, l.ShareText, l.AloneText, l.WhatIfText, l.SlopeText, l.Note }).Append(b.SumText).ToArray();

    /// <summary>On the sheet: the Budget tab shows once there is a result, the budget is worked out from it in the sheet's
    /// units, a model estimate, biggest share first, and writes nothing to the load or to spreads.json.</summary>
    [Fact]
    public async Task The_budget_shows_on_the_sheet_and_writes_nothing()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        var budget = vm.Budget;
        Assert.False(vm.HasBudget);
        Assert.False(budget.CanRun);
        await sheet.WithResult();
        Assert.True(vm.HasBudget && vm.HasTabs && vm.Tabs[2].Shown);
        Assert.True(budget.CanRun);
        Assert.Equal(Loc.F("Spreads.Budget.Plan", Format.Number(4, 0), Format.Number(150, 0)), budget.PlanText);
        string file = sheet.Store.PathOf(SpreadStore.Name);
        var before = File.ReadAllBytes(file);
        await budget.Run();
        Assert.True(budget.HasBudget);
        Assert.False(budget.Running);
        Assert.Equal(2, budget.Lines.Count);
        Assert.Equal(Loc.T("Spreads.Input.Charge"), budget.Lines[0].Title);
        Assert.Equal(Loc.F("Spreads.Budget.YourSd", "0.1 gr"), budget.Lines[0].SdText);
        var top = budget.Result!.Sorted(BudgetQuantity.Velocity)[0];
        double share = budget.Result.Share(top, BudgetQuantity.Velocity)!.Value;
        Assert.Equal(Loc.F("Common.Percent", Format.Percent(share, share >= 0.095 ? 0 : 1)), budget.Lines[0].ShareText);
        Assert.Equal(McInput.Charge, top.Input);
        var full = budget.Result!.Full.Sd(BudgetQuantity.Velocity)!.Value;
        var row = budget.Result.Sorted(BudgetQuantity.Velocity)[0];
        var speed = UnitSet.Imperial.Result(Quantity.Velocity);
        string Spread(double sd) => $"{Format.Number(sd / speed.Factor, 1)} {Format.Label(speed)}";
        Assert.Equal(Loc.F("Spreads.Budget.WhatIfVelocity", "0.05 gr", Spread(row.WhatIf.Sd(BudgetQuantity.Velocity)!.Value), Spread(full)), budget.Lines[0].WhatIfText);
        Assert.Equal(Loc.F("Spreads.Budget.Alone", Spread(row.AloneSd(BudgetQuantity.Velocity)!.Value)), budget.Lines[0].AloneText);
        Assert.StartsWith(Loc.F("Spreads.Budget.Spoken", budget.Lines[0].Title, ""), sheet.Said[^1]);
        Assert.Equal("", budget.InteractNote);
        // pressure: the same rows, in the pressure unit
        budget.ChooseQuantity(budget.Choices[1]);
        Assert.True(budget.Choices[1].On && !budget.Choices[0].On);
        Assert.Contains(Format.Label(UnitSet.Imperial.Result(Quantity.Pressure)), budget.Lines[0].AloneText);
        // nothing written
        Assert.Equal(before, File.ReadAllBytes(file));
        Assert.False(sheet.Load.Changed);
        Assert.True(vm.HasResult);
    }

    /// <summary>A change of a spread clears the result and the budget with it (the tab goes back to the result); its undo
    /// clears them too, and the result and budget made again come out the same to the last bit.</summary>
    [Fact]
    public async Task A_spread_change_or_its_undo_clears_the_budget_and_a_new_one_is_the_same()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        var budget = vm.Budget;
        await sheet.WithResult();
        await budget.Run();
        var first = budget.Result!;
        var shown = Texts(budget);
        vm.ChooseTab(vm.Tabs[2]);
        Assert.True(vm.IsBudgetTab);

        sheet.Row(McInput.Seating).SdText = "0.004";
        Assert.True(vm.Commit());
        Assert.False(vm.HasResult);
        Assert.Null(budget.Result);
        Assert.False(budget.HasBudget);
        Assert.Empty(budget.Lines);
        Assert.False(vm.HasBudget || vm.Tabs[2].Shown);
        Assert.True(vm.IsResultTab);
        Assert.False(budget.CanRun);
        Assert.Equal("", budget.PlanText);

        // a budget for the changed spread is a different one
        await vm.Run();
        await budget.Run();
        Assert.NotEqual(shown, Texts(budget));

        vm.Undo();
        Assert.Equal("0.002", sheet.Row(McInput.Seating).SdText);
        Assert.False(vm.HasResult);
        Assert.Null(budget.Result);
        await vm.Run();
        await budget.Run();
        var again = budget.Result!;
        Assert.Equal(shown, Texts(budget));
        Assert.Equal(Bits(first.Full.Sd(BudgetQuantity.Velocity)!.Value), Bits(again.Full.Sd(BudgetQuantity.Velocity)!.Value));
        Assert.Equal(first.Rows.Select(r => Bits(r.Alone.Sd(BudgetQuantity.Pressure)!.Value)), again.Rows.Select(r => Bits(r.Alone.Sd(BudgetQuantity.Pressure)!.Value)));
        Assert.Equal(first.Rows.Select(r => Bits(r.WhatIf.Sd(BudgetQuantity.Velocity)!.Value)), again.Rows.Select(r => Bits(r.WhatIf.Sd(BudgetQuantity.Velocity)!.Value)));
        Assert.False(sheet.Load.Changed);
    }

    /// <summary>A budget that comes after the sheet closed is dropped, and nothing is said.</summary>
    [Fact]
    public async Task A_budget_that_comes_after_the_sheet_closed_is_dropped()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        var budget = vm.Budget;
        await sheet.WithResult();
        var gate = new TaskCompletionSource();
        budget.RunWork = async work => { await gate.Task; return work(); };
        int said = sheet.Said.Count;
        var run = budget.Run();
        Assert.True(budget.Running);
        Assert.False(budget.CanRun);
        vm.Close();
        Assert.False(vm.IsOpen);
        Assert.False(budget.Running);
        gate.SetResult();
        await run;
        Assert.Null(budget.Result);
        Assert.False(budget.HasBudget);
        Assert.Empty(budget.Lines);
        Assert.Equal("", budget.RunNote);
        Assert.Equal(said, sheet.Said.Count);
    }

    /// <summary>A budget whose result was replaced while it ran (here: a spread changed) is dropped; one cancelled shows
    /// nothing from it and says so.</summary>
    [Fact]
    public async Task A_budget_for_an_old_result_or_a_cancelled_one_shows_nothing()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        var budget = vm.Budget;
        await sheet.WithResult();
        var gate = new TaskCompletionSource();
        budget.RunWork = async work => { await gate.Task; return work(); };
        var run = budget.Run();
        sheet.Row(McInput.Charge).SdText = "0.2";
        Assert.True(vm.Commit());
        Assert.False(vm.HasResult);
        gate.SetResult();
        await run;
        Assert.Null(budget.Result);
        Assert.Empty(budget.Lines);
        Assert.False(budget.Running);

        await vm.Run();
        vm.SamplesText = "2000";
        Assert.True(vm.Commit());
        await vm.Run();
        var started = new TaskCompletionSource();
        budget.RunWork = work => Task.Run(() => { started.SetResult(); return work(); });
        var run2 = budget.Run();
        await started.Task;
        budget.Cancel();
        await run2;
        Assert.False(budget.Running);
        Assert.Null(budget.Result);
        Assert.Equal(Loc.T("Spreads.Cancelled"), budget.RunNote);
        Assert.Equal(Loc.T("Spreads.Cancelled"), sheet.Said[^1]);
        Assert.True(budget.CanRun);
        Assert.True(vm.HasResult);
    }
}
