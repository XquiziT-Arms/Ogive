using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Spreads;
using Xunit;
using static Ogive.Tests.Round15BudgetTests;

namespace Ogive.Tests;

/// <summary>Fixes for the tolerance budget and the sheet around it (S4, S5, N3, N4, N9, N10, N11, N12).
/// </summary>
public sealed class Round15BudgetFixTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static readonly double Grain = UnitCatalog.Grain.Factor;
    const BudgetQuantity V = BudgetQuantity.Velocity;

    // ── S4: the interaction notice is judged against the runs added up sample by sample ─────────────────────────────

    /// <summary>The reviewer's case: 100 samples, charge and temperature of equal weight in velocity (the temperature SD
    /// set from GMP's slopes at the load). Seed 343 gives shares adding up to 134 % and seed 322 to 80 %, only because the
    /// two inputs' draws line up by chance: the sheet gives the plain-words chance note, not the interaction notice.</summary>
    [Theory]
    [InlineData(343, 1.30, 1.40)]
    [InlineData(322, 0.75, 0.80)]
    public void A_sum_off_only_by_the_draws_gives_the_chance_note_not_the_interaction_notice(int seed, double low, double high)
    {
        var load = Xml(GmpLoads.Examples[0]);
        var start = MonteCarlo.Base(load, null);
        var pinned = LadderSweep.Pinned(start, new Settings());
        double charge = 0.1 * Grain;
        var sc = ToleranceBudget.Slope(start, pinned, McInput.Charge, charge)!;
        var st = ToleranceBudget.Slope(start, pinned, McInput.Temperature, 3)!;
        double temp = charge * Math.Abs(sc.VelocityPerUnit) / Math.Abs(st.VelocityPerUnit);
        var spreads = McSpreads.None.With(McInput.Charge, new(true, charge)).With(McInput.Temperature, new(true, temp));
        var b = ToleranceBudget.Run(load, new Settings(), spreads, new McOptions(100, seed), ct: Ct);
        Assert.InRange(b.ShareSum(V)!.Value, low, high);
        Assert.False(b.Interacts(V));

        using var sheet = new Sheet(OpenCopy());
        sheet.Vm.Budget.Show(b);
        Assert.NotEqual(Loc.T("Spreads.Budget.Interact"), sheet.Vm.Budget.InteractNote);
        Assert.Equal(Loc.T("Spreads.Budget.Chance"), sheet.Vm.Budget.InteractNote);
    }

    static double[] Draws(int seed, int input, int n) => Enumerable.Range(0, n).Select(i => MonteCarlo.Draw(seed, i, input)).ToArray();

    static BudgetResult FromSeries(BudgetSeries full, params BudgetSeries[] alone)
    {
        var common = ToleranceBudget.Common(full, alone, out var vars);
        var inputs = new[] { McInput.Charge, McInput.Temperature };
        var rows = alone.Select((_, i) => new BudgetRow(inputs[i], 1, Run(1), Run(1), null, vars[i])).ToList();
        return new BudgetResult(Spreads(0.1, 0, 2), new McOptions(100, 1), Run(Math.Sqrt(common.Full.Velocity!.Value)), rows, common);
    }

    static BudgetSeries Series(double[] v) => new(v, v.Select(x => x * 4).ToArray(), v.Select(_ => McOutcome.Ran).ToArray());

    /// <summary>A hand-built model where the inputs genuinely work together (y = a·z₁ + b·z₂ + c·z₁·z₂): the full run's
    /// variance is half as big again as the one-at-a-time runs added up, and the interaction notice still shows. The same
    /// draws through a model that simply adds the inputs give a ratio of 1 to rounding, whatever the share sum.</summary>
    [Fact]
    public void A_model_where_the_inputs_work_together_still_gives_the_interaction_notice()
    {
        const int n = 100;
        var z1 = Draws(343, 0, n);
        var z2 = Draws(343, 3, n);
        var y1 = z1.Select(z => 800 + 10 * z).ToArray();
        var y2 = z2.Select(z => 800 + 10 * z).ToArray();
        var together = FromSeries(Series(z1.Select((z, k) => 800 + 10 * z + 10 * z2[k] + 10 * z * z2[k]).ToArray()), Series(y1), Series(y2));
        Assert.True(together.AdditiveRatio(V) > ToleranceBudget.InteractHigh);
        Assert.True(together.Interacts(V));
        Assert.False(together.Chance(V));

        var adds = FromSeries(Series(z1.Select((z, k) => 800 + 10 * z + 10 * z2[k]).ToArray()), Series(y1), Series(y2));
        Assert.Equal(1.0, adds.AdditiveRatio(V)!.Value, 9);
        Assert.False(adds.Interacts(V));

        using var sheet = new Sheet(OpenCopy());
        sheet.Vm.Budget.Show(together);
        Assert.Equal(Loc.T("Spreads.Budget.Interact"), sheet.Vm.Budget.InteractNote);
        sheet.Vm.Budget.Show(adds);
        Assert.NotEqual(Loc.T("Spreads.Budget.Interact"), sheet.Vm.Budget.InteractNote);
    }

    // ── S5 and N4: the sheet waits while a run goes on ────────────────────────────────────────────────────────────

    /// <summary>While the budget runs, the sheet's Run, its spread boxes, Undo and Redo are disabled and Run does nothing; when
    /// it ends they come back and the budget is shown.</summary>
    [Fact]
    public async Task The_sheet_is_locked_while_the_budget_runs()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        await sheet.WithResult();
        Assert.True(vm.CanRun && vm.CanEdit && vm.CanUndo);
        var gate = new TaskCompletionSource();
        vm.Budget.RunWork = async work => { await gate.Task; return work(); };
        var run = vm.Budget.Run();
        Assert.True(vm.Budget.Running);
        Assert.False(vm.CanRun);
        Assert.False(vm.CanEdit);
        Assert.All(vm.Rows, r => Assert.False(r.CanEdit));
        Assert.False(vm.CanUndo);
        Assert.False(vm.CanRedo);
        await vm.Run();
        Assert.False(vm.Running);
        Assert.True(vm.Budget.Running);
        gate.SetResult();
        await run;
        Assert.True(vm.Budget.HasBudget);
        Assert.True(vm.CanRun && vm.CanEdit && vm.CanUndo);
        Assert.All(vm.Rows, r => Assert.True(r.CanEdit));
    }

    /// <summary>While the sheet's own run goes on, Undo and Redo are disabled (N4), and enabled again after it.</summary>
    [Fact]
    public async Task Undo_and_redo_are_disabled_while_the_sheet_runs()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        await sheet.WithResult();
        Assert.True(vm.CanUndo);
        var gate = new TaskCompletionSource();
        vm.RunWork = async work => { await gate.Task; return work(); };
        var run = vm.Run();
        Assert.True(vm.Running);
        Assert.False(vm.CanUndo);
        Assert.False(vm.CanRedo);
        gate.SetResult();
        await run;
        Assert.True(vm.CanUndo);
    }

    // ── N3: no "load as it is" line without GMP's result for it ───────────────────────────────────────────────────

    /// <summary>When GMP gives no result for the load as it is but samples ran, the "load as it is" line is hidden and a
    /// note says why.</summary>
    [Fact]
    public async Task Without_a_result_for_the_load_as_it_is_its_line_is_hidden()
    {
        var load = Xml(GmpLoads.Examples[0]);
        var settings = new Settings();
        var start = MonteCarlo.Base(load, null);
        var stuck = new LoadDocument(new XDocument(start));
        LoadEdit.SetBase(stuck, MonteCarlo.Field(McInput.Charge), 1e-7);
        var none = Simulation.Run(stuck.Snapshot(), LadderSweep.Pinned(start, settings));
        Assert.False(RangeRun.Valid(none));
        var options = new McOptions(150, 4242);
        var real = MonteCarlo.Run(load, settings, Spreads(chargeGr: 0.1, seatingMm: 0.002), options, null, Ct);
        var noOwn = new McResult(real.Spreads, options, none, real.Inputs.ToArray(), real.Velocity, real.Pressure, real.Outcome, 0);
        Assert.Null(noOwn.Own);

        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        await sheet.WithResult();
        Assert.True(vm.ShowOwn);
        vm.RunWork = _ => Task.FromResult(noOwn);
        await vm.Run();
        Assert.True(vm.HasStats);
        Assert.False(vm.ShowOwn);
        Assert.Contains(Loc.T("Spreads.NoOwn"), vm.CountsNote);
    }

    // ── N9: the shares over the common samples ────────────────────────────────────────────────────────────────────

    /// <summary>A seating SD near the load's depth makes the full run lose samples that the charge's own run keeps: each SD
    /// alone is worked out over the samples that ran in both, and the sheet says the full run's lost samples and the common
    /// count.</summary>
    [Fact]
    public void The_shares_are_over_the_samples_common_to_every_run()
    {
        var load = Xml(GmpLoads.Examples[0]);
        var settings = new Settings();
        double depth = MonteCarlo.OwnValue(MonteCarlo.Base(load, null), McInput.Seating);
        var spreads = Spreads(chargeGr: 0.1).With(McInput.Seating, new(true, 0.8 * depth));
        var options = new McOptions(200, 77);
        var b = ToleranceBudget.Run(load, settings, spreads, options, ct: Ct);
        Assert.True(b.Full.Lost > 0);
        var chargeRow = b.Rows.Single(r => r.Input == McInput.Charge);
        Assert.Equal(0, chargeRow.Alone.Lost);

        var full = MonteCarlo.Run(load, settings, spreads, options, null, Ct);
        var alone = MonteCarlo.Run(load, settings, spreads.Only(McInput.Charge), options, null, Ct);
        var seat = MonteCarlo.Run(load, settings, spreads.Only(McInput.Seating), options, null, Ct);
        var common = Enumerable.Range(0, 200).Where(k => full.Outcome[k] == McOutcome.Ran && alone.Outcome[k] == McOutcome.Ran
            && seat.Outcome[k] == McOutcome.Ran).ToArray();
        Assert.True(common.Length < 200);
        double mean = common.Average(k => alone.Velocity[k]);
        double sd = Math.Sqrt(common.Sum(k => (alone.Velocity[k] - mean) * (alone.Velocity[k] - mean)) / (common.Length - 1));
        Assert.NotEqual(sd, chargeRow.Alone.Sd(V)!.Value, 6);

        using var sheet = new Sheet(OpenCopy());
        var budget = sheet.Vm.Budget;
        budget.Show(b);
        var speed = UnitSet.Imperial.Result(Quantity.Velocity);
        var line = budget.Lines.Single(l => l.Input == McInput.Charge);
        Assert.Equal(Loc.F("Spreads.Budget.Alone", $"{Format.Number(sd / speed.Factor, 1)} {Format.Label(speed)}"), line.AloneText);
        Assert.Contains(Loc.F("Spreads.Budget.FullLost", Format.Number(b.Full.Lost, 0), Format.Number(200, 0)), budget.SamplesNote);
        Assert.Contains(Loc.F("Spreads.Budget.Common", Format.Number(common.Length, 0), Format.Number(200, 0)), budget.SamplesNote);
    }

    // ── N10: no total, said ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A row with too few results leaves no total, and the sheet says why instead of hiding the line.</summary>
    [Fact]
    public void A_row_that_cannot_tell_its_share_says_there_is_no_total()
    {
        var b = HandBuilt(10, 5, 5);
        var lost = new BudgetResult(b.Spreads, b.Options, b.Full,
            [b.Rows[0], b.Rows[1] with { Alone = new BudgetRun(null, null, 100, 1, 99, 0, 0), Common = new BudgetVar(null, null) }], b.Common);
        Assert.Null(lost.ShareSum(V));
        using var sheet = new Sheet(OpenCopy());
        sheet.Vm.Budget.Show(lost);
        Assert.Equal(Loc.T("Spreads.Budget.NoSum"), sheet.Vm.Budget.SumText);
        Assert.True(sheet.Vm.Budget.HasSumText);
    }

    // ── N11: a one-sided slope ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A seating SD 1.1 times the load's depth puts − one SD past what the engine takes; the slope is still told,
    /// one-sided, with the same sign as the two-sided slope at a small SD.</summary>
    [Fact]
    public void The_slope_falls_back_to_one_side_when_the_other_is_past_what_the_engine_takes()
    {
        var start = MonteCarlo.Base(Xml(GmpLoads.Examples[0]), null);
        var pinned = LadderSweep.Pinned(start, new Settings());
        double depth = MonteCarlo.OwnValue(start, McInput.Seating);
        Assert.False(MonteCarlo.Accepts(McInput.Seating, depth - 1.1 * depth));
        var oneSided = ToleranceBudget.Slope(start, pinned, McInput.Seating, 1.1 * depth);
        Assert.NotNull(oneSided);
        Assert.True(oneSided.Step > 0);
        Assert.True(double.IsFinite(oneSided.VelocityPerUnit) && double.IsFinite(oneSided.PressurePerUnit));
        var small = ToleranceBudget.Slope(start, pinned, McInput.Seating, 0.05e-3)!;
        Assert.Equal(Math.Sign(small.PressurePerUnit), Math.Sign(oneSided.PressurePerUnit));
    }

    // ── N12: the halved SD reads differently from the SD ──────────────────────────────────────────────────────────

    /// <summary>A seating SD of 0.0001 in: the what-if's halved SD shows as 0.00005 in, not as 0.0001 in again.</summary>
    [Fact]
    public void A_tiny_sds_half_shows_enough_decimals_to_differ()
    {
        var b = HandBuilt(10, 5, 5);
        var tiny = new BudgetResult(b.Spreads, b.Options, b.Full,
            [b.Rows[0], b.Rows[1] with { Input = McInput.Seating, Sd = 0.0001 * 0.0254 }], b.Common);
        using var sheet = new Sheet(OpenCopy());
        sheet.Vm.Budget.Show(tiny);
        var line = sheet.Vm.Budget.Lines.Single(l => l.Input == McInput.Seating);
        Assert.Equal(Loc.F("Spreads.Budget.YourSd", "0.0001 in"), line.SdText);
        Assert.Contains("(0.00005 in)", line.WhatIfText);
    }
}
