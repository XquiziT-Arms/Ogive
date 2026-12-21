using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>Which spread a tolerance budget shares out: the muzzle velocity's or the peak pressure's.</summary>
public enum BudgetQuantity { Velocity, Pressure }

/// <summary>What a budget keeps of one Monte Carlo run: its statistics and counts, no per-sample numbers (memory stays
/// flat however many runs a budget makes).</summary>
public sealed record BudgetRun(McStat? Velocity, McStat? Pressure, int Samples, int Ran, int Refused, int OutOfRange, int ChargeTooHigh)
{
    public static BudgetRun Of(McResult r) => new(r.VelocityStats, r.PressureStats, r.Samples, r.Ran, r.Refused, r.OutOfRange, r.ChargeTooHigh);

    public McStat? Stat(BudgetQuantity q) => q == BudgetQuantity.Velocity ? Velocity : Pressure;

    /// <summary>The quantity's SD (GMP's ChargeStats, n−1); null when too few samples ran.</summary>
    public double? Sd(BudgetQuantity q) => Stat(q)?.Sd;

    /// <summary>Samples that gave no numbers or were not run (refused, or a draw past what GMP's engine accepts).</summary>
    public int Lost => Refused + OutOfRange;
}

/// <summary>Variances (n − 1) of the muzzle velocity and the peak pressure over a budget's common samples (those that ran in
/// the full run and in every one-at-a-time run); null under 2 such samples.</summary>
public sealed record BudgetVar(double? Velocity, double? Pressure)
{
    public double? Of(BudgetQuantity q) => q == BudgetQuantity.Velocity ? Velocity : Pressure;
}

/// <summary>One run's per-sample numbers as the budget compares them (sample k of every run of a budget had the same
/// draws, so the indices line up).</summary>
public sealed record BudgetSeries(double[] Velocity, double[] Pressure, McOutcome[] Outcome)
{
    public static BudgetSeries Of(McResult r) => new(r.Velocity, r.Pressure, r.Outcome);
}

/// <summary>What a budget works out over its common samples: how many there are (<see cref="Count"/>, of
/// <see cref="Samples"/>), the full run's variance over them (<see cref="Full"/>), and the additive variance
/// (<see cref="Additive"/>): the variance over k of Σᵢ yᵢ(k), the one-at-a-time runs added up sample by sample. If the
/// model adds the inputs up, y_full(k) − own = Σᵢ (yᵢ(k) − own) sample by sample, so <see cref="Full"/> equals
/// <see cref="Additive"/> however the draws happen to line up by chance (the constant own value drops out of a variance).
/// Null with one input on (its run is the full run: nothing to compare).</summary>
public sealed record BudgetCommon(int Samples, int Count, BudgetVar Full, BudgetVar? Additive);

/// <summary>GMP's own slope at the load for one input, per base unit of the input: a finite difference of the engine run at
/// ± one and ± two SDs from the input's own value (a least-squares line through the four; ± one SD alone when two is past
/// what the engine accepts), each written the way the Monte Carlo writes a sample. <see cref="Step"/> is the widest step
/// used. <see cref="DrawSd"/> is the SD of the standard draws the run used for this input (<see cref="ToleranceBudget.CutSd"/>
/// when none are given), so the cross-check carries the same luck of the draw as the run it checks.</summary>
public sealed record BudgetSlope(double Step, double VelocityPerUnit, double PressurePerUnit, double DrawSd = ToleranceBudget.CutSd)
{
    public double PerUnit(BudgetQuantity q) => q == BudgetQuantity.Velocity ? VelocityPerUnit : PressurePerUnit;

    /// <summary>The SD the slope gives for a spread of <paramref name="sd"/> (base unit): |slope| × SD × the SD of
    /// the draws (<see cref="DrawSd"/>). A straight-line view, used only to cross-check the run.</summary>
    public double SdFor(BudgetQuantity q, double sd) => Math.Abs(PerUnit(q)) * sd * DrawSd;
}

/// <summary>One input of a budget: its SD (base unit), the run with only its spread on (<see cref="Alone"/>, same seed, so
/// the very draws it had in the full run), the full run again with its SD multiplied by <see cref="ToleranceBudget.WhatIfFactor"/>
/// (<see cref="WhatIf"/>, recomputed, never extrapolated), GMP's slope at the load (null when it cannot be told) and the
/// one-at-a-time run's variance over the budget's common samples (<see cref="Common"/>; what its share and SD alone come from).</summary>
public sealed record BudgetRow(McInput Input, double Sd, BudgetRun Alone, BudgetRun WhatIf, BudgetSlope? Slope, BudgetVar Common)
{
    /// <summary>The SD the input alone gives over the common samples (null when it cannot be told).</summary>
    public double? AloneSd(BudgetQuantity q) => Common.Of(q) is { } v ? Math.Sqrt(v) : null;

    /// <summary>The SD the what-if run used (base unit).</summary>
    public double WhatIfSd => Sd * ToleranceBudget.WhatIfFactor;
}

/// <summary>A tolerance budget: which spread costs the most velocity SD and pressure spread. Every number is a model
/// estimate: Monte Carlo runs through GMP's engine with the same seed. A share is a variance share, the input's variance
/// alone over the full run's variance, both over the common samples (<see cref="Common"/>). The shares are not scaled.
/// Whether the inputs work together in the model (<see cref="Interacts"/>) is judged from the full run against the
/// one-at-a-time runs added up sample by sample, not from the shares' sum: over a finite sample the different inputs'
/// draws line up a little by chance, which moves the sum off 100 % even when the model simply adds the inputs up
/// (<see cref="Chance"/>).</summary>
public sealed class BudgetResult
{
    public BudgetResult(McSpreads spreads, McOptions options, BudgetRun full, IReadOnlyList<BudgetRow> rows, BudgetCommon common)
    {
        Spreads = spreads;
        Options = options;
        Full = full;
        Rows = rows;
        Common = common;
    }

    public McSpreads Spreads { get; }
    /// <summary>How every run of the budget was made (the samples and seed held to the core's range).</summary>
    public McOptions Options { get; }
    public BudgetRun Full { get; }
    /// <summary>One row per input that varies, in <see cref="McInput"/> order.</summary>
    public IReadOnlyList<BudgetRow> Rows { get; }
    /// <summary>The common samples and the full and additive variances over them.</summary>
    public BudgetCommon Common { get; }

    /// <summary>The full run has a spread to share out in this quantity (enough samples ran and its SD is above 0).</summary>
    public bool HasFull(BudgetQuantity q) => Full.Sd(q) is > 0;

    double? FullVar(BudgetQuantity q) => HasFull(q) && Common.Full.Of(q) is > 0 and var v ? v : null;

    /// <summary>The row's variance share of the full run over the common samples (0.62 = 62 %); null when either cannot tell.</summary>
    public double? Share(BudgetRow row, BudgetQuantity q) =>
        FullVar(q) is { } f && row.Common.Of(q) is { } a ? a / f : null;

    /// <summary>The share GMP's slope gives (its straight-line SD squared over the full run's variance); null when the
    /// slope or the full run cannot tell.</summary>
    public double? SlopeShare(BudgetRow row, BudgetQuantity q) =>
        FullVar(q) is { } f && row.Slope is { } s ? Sq(s.SdFor(q, row.Sd)) / f : null;

    /// <summary>The shares added up (1 = the inputs alone give exactly the full run's variance); null when any row
    /// cannot tell.</summary>
    public double? ShareSum(BudgetQuantity q)
    {
        if (FullVar(q) == null || Rows.Count == 0) return null;
        double sum = 0;
        foreach (var r in Rows)
            if (Share(r, q) is { } s) sum += s; else return null;
        return sum;
    }

    /// <summary>The full run's variance over the additive variance (1 = the model adds the inputs up sample by sample);
    /// null with one input on, or when either cannot tell. Positive infinity when the inputs alone give no spread.</summary>
    public double? AdditiveRatio(BudgetQuantity q)
    {
        if (Rows.Count < 2 || FullVar(q) is not { } f || Common.Additive?.Of(q) is not { } a) return null;
        return a > 0 ? f / a : double.PositiveInfinity;
    }

    /// <summary>The inputs work together in the model: the full run's variance is far from the one-at-a-time runs added up
    /// sample by sample (outside <see cref="ToleranceBudget.InteractLow"/> to <see cref="ToleranceBudget.InteractHigh"/>).</summary>
    public bool Interacts(BudgetQuantity q) => AdditiveRatio(q) is { } r && Far(r);

    /// <summary>The shares add up to far more or less than 100 % only because the inputs' draws line up a little by chance at
    /// this sample count: the model adds the inputs up sample by sample (no <see cref="Interacts"/>).</summary>
    public bool Chance(BudgetQuantity q) => AdditiveRatio(q) is { } r && !Far(r) && ShareSum(q) is { } s && Far(s);

    /// <summary>The rows, the biggest share first; rows that cannot tell last, in input order.</summary>
    public IReadOnlyList<BudgetRow> Sorted(BudgetQuantity q) =>
        Rows.OrderBy(r => Share(r, q) is null ? 1 : 0).ThenByDescending(r => Share(r, q) ?? 0).ThenBy(r => r.Input).ToList();

    static bool Far(double ratio) => ratio < ToleranceBudget.InteractLow || ratio > ToleranceBudget.InteractHigh;
    static double Sq(double x) => x * x;
}

/// <summary>The tolerance budget. For each input with a spread, a Monte Carlo run with only that
/// spread on (<see cref="McSpreads.Only"/>; the same seed draws exactly what the full run drew for it), the full run
/// again with that spread halved (the what-if), and GMP's own slope at the load as a cross-check. Every run is
/// <see cref="MonteCarlo.Run"/>, each sample one plain run of GMP's engine. Nothing is written to the load.</summary>
public static class ToleranceBudget
{
    /// <summary>The SD of a standard normal cut at ±<see cref="MonteCarlo.Cut"/> SD: √(1 − 2cφ(c)/(2Φ(c) − 1)) at c = 4.</summary>
    public const double CutSd = 0.9994645018070796;
    /// <summary>The what-if: the row's SD times this.</summary>
    public const double WhatIfFactor = 0.5;
    /// <summary>"Far": a ratio under this or over <see cref="InteractHigh"/> (reciprocal limits, so 1/1.25 = 0.8 either way).
    /// The full run's variance over the additive variance outside them means the inputs work together in the model; a ratio
    /// inside them is not moved by the draws lining up by chance (both variances are over the same samples and draws), so
    /// only an interaction worth about a fifth of the spread or more is called one. The shares' sum outside them, with the
    /// ratio inside, is the draws' chance (<see cref="BudgetResult.Chance"/>).</summary>
    public const double InteractLow = 0.8, InteractHigh = 1.25;

    /// <summary>How many Monte Carlo runs a budget makes (the full run counted only when it is not given).</summary>
    public static int RunsFor(McSpreads spreads, bool haveFull)
    {
        int k = McSpreads.Inputs.Count(i => spreads[i].Varies);
        return (haveFull ? 0 : 1) + (k > 1 ? k : 0) + k;
    }

    /// <summary>The run <paramref name="full"/> is the full run for these spreads and options (and can be used as it is).
    /// It compares only the spreads, samples, seed and centre temperature, not the load or the settings: the caller must give
    /// the load and settings the full run was made with (the sheet does: it is modal and holds the load, and any change to its
    /// result drops the budget).</summary>
    public static bool Matches(McResult? full, McSpreads spreads, McOptions options) =>
        full != null && full.Spreads == spreads && full.Samples == MonteCarlo.ClampSamples(options.Samples)
        && full.Seed == RangePlans.TidySeed(options.Seed) && full.CentreTempC == options.CentreTempC;

    /// <summary>Works out the budget. Blocks; call it on a background thread. <paramref name="full"/>, when it is the full
    /// run for these spreads and options (the sheet's result), is used and not run again. <paramref name="progress"/> is
    /// told the samples done of all runs and their total. Cancelling throws <see cref="OperationCanceledException"/>.</summary>
    public static BudgetResult Run(XDocument load, Settings settings, McSpreads spreads, McOptions options, McResult? full = null,
        Action<int, int>? progress = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        options = options with { Samples = MonteCarlo.ClampSamples(options.Samples), Seed = RangePlans.TidySeed(options.Seed) };
        if (!Matches(full, spreads, options)) full = null;
        var varied = McSpreads.Inputs.Where(i => spreads[i].Varies).ToList();
        int n = options.Samples, total = RunsFor(spreads, full != null) * n, before = 0;
        McResult Mc(McSpreads s)
        {
            int offset = before;
            var r = MonteCarlo.Run(load, settings, s, options, progress == null ? null : d => progress(offset + d, total), ct);
            before += n;
            return r;
        }
        full ??= Mc(spreads);
        var fullRun = BudgetRun.Of(full);
        var fullSeries = BudgetSeries.Of(full);

        var start = MonteCarlo.Base(load, options.CentreTempC);
        var pinned = LadderSweep.Pinned(start, settings);
        var made = new List<(McInput Input, double Sd, BudgetRun Alone, BudgetSeries Series, BudgetRun WhatIf, BudgetSlope? Slope)>();
        foreach (var input in varied)
        {
            double sd = spreads[input].Sd;
            // one input varied: its one-at-a-time run is the full run itself (the same draws, nothing else written)
            var aloneMc = varied.Count == 1 ? full : Mc(spreads.Only(input));
            var whatIf = BudgetRun.Of(Mc(spreads.With(input, spreads[input] with { Sd = sd * WhatIfFactor })));
            ct.ThrowIfCancellationRequested();
            made.Add((input, sd, BudgetRun.Of(aloneMc), BudgetSeries.Of(aloneMc), whatIf, Slope(start, pinned, input, sd, DrawSd(options, input))));
        }
        var common = Common(fullSeries, made.Select(m => m.Series).ToList(), out var aloneVars);
        var rows = made.Select((m, i) => new BudgetRow(m.Input, m.Sd, m.Alone, m.WhatIf, m.Slope, aloneVars[i])).ToList();
        return new BudgetResult(spreads, options, fullRun, rows, common);
    }

    /// <summary>The budget's common samples: the indices k that ran in the full run and in every one-at-a-time run (sample
    /// k had the same draws in all of them). Over those it works out the full run's variance, each one-at-a-time run's
    /// variance (<paramref name="alone"/>, one per run given, in order) and, with two runs or more, the additive variance:
    /// the variance over k of Σᵢ yᵢ(k). Variances are n − 1; null under 2 common samples.</summary>
    public static BudgetCommon Common(BudgetSeries full, IReadOnlyList<BudgetSeries> alone, out BudgetVar[] aloneVars)
    {
        int n = full.Outcome.Length;
        var keep = new List<int>(n);
        for (int k = 0; k < n; k++)
            if (full.Outcome[k] == McOutcome.Ran && alone.All(a => k < a.Outcome.Length && a.Outcome[k] == McOutcome.Ran)) keep.Add(k);
        BudgetVar Of(Func<int, double> v, Func<int, double> p) => new(Var(keep, v), Var(keep, p));
        aloneVars = alone.Select(a => Of(k => a.Velocity[k], k => a.Pressure[k])).ToArray();
        var additive = alone.Count < 2 ? null
            : Of(k => alone.Sum(a => a.Velocity[k]), k => alone.Sum(a => a.Pressure[k]));
        return new BudgetCommon(n, keep.Count, Of(k => full.Velocity[k], k => full.Pressure[k]), additive);
    }

    /// <summary>The variance (n − 1, two passes) of <paramref name="y"/> over the indices; null under 2.</summary>
    static double? Var(List<int> keep, Func<int, double> y)
    {
        if (keep.Count < 2) return null;
        double mean = 0;
        foreach (int k in keep) mean += y(k);
        mean /= keep.Count;
        double m2 = 0;
        foreach (int k in keep) { double d = y(k) - mean; m2 += d * d; }
        return m2 / (keep.Count - 1);
    }

    /// <summary>GMP's slope at the load for one input: a least-squares line through its engine at ± one and ± two SDs from the
    /// own value (the range nearly all draws fall in), or the central difference over ± one SD when ± two is past what
    /// the engine accepts or gives no numbers. When one side of ± one SD is past what the engine takes (a seating SD
    /// near the load's depth), a one-sided line on the other side: through the own value, one and two SDs (a least-squares
    /// line through three equally spaced points is the difference of the outer two), or the own value and one SD. Null
    /// when none of these can be run. Steps are not made smaller than one SD: the engine's time stepping makes its result
    /// move in small jumps, so a difference over a much smaller step says more about those jumps than about the slope.</summary>
    public static BudgetSlope? Slope(XDocument start, Settings pinned, McInput input, double sd, double drawSd = CutSd)
    {
        if (!(sd > 0) || !double.IsFinite(sd)) return null;
        double own = MonteCarlo.OwnValue(start, input);
        Result? Side(double h) => MonteCarlo.Accepts(input, own + h) ? At(start, pinned, input, own + h) : null;
        var up1 = Side(sd);
        var down1 = Side(-sd);
        if (up1 == null && down1 == null) return null;
        if (up1 == null || down1 == null)
        {
            // one-sided: the side that runs, in the direction of its sign
            double dir = up1 != null ? 1 : -1;
            var one = up1 ?? down1!;
            if (At(start, pinned, input, own) is not { } at) return null;
            if (Side(dir * 2 * sd) is { } two)
                return new BudgetSlope(2 * sd, dir * (two.MuzzleVelocity - at.MuzzleVelocity) / (2 * sd), dir * (two.MaxPressure - at.MaxPressure) / (2 * sd), drawSd);
            return new BudgetSlope(sd, dir * (one.MuzzleVelocity - at.MuzzleVelocity) / sd, dir * (one.MaxPressure - at.MaxPressure) / sd, drawSd);
        }
        var up2 = Side(2 * sd);
        var down2 = Side(-2 * sd);
        if (up2 != null && down2 != null)
        {
            // offsets −2, −1, 1, 2 SD (the own value would add nothing to the slope): slope = Σ x·y / Σ x², Σ x² = 10 SD²
            double Line(Func<Result, double> y) => (2 * (y(up2) - y(down2)) + (y(up1) - y(down1))) / (10 * sd);
            return new BudgetSlope(2 * sd, Line(r => r.MuzzleVelocity), Line(r => r.MaxPressure), drawSd);
        }
        return new BudgetSlope(sd, (up1.MuzzleVelocity - down1.MuzzleVelocity) / (2 * sd), (up1.MaxPressure - down1.MaxPressure) / (2 * sd), drawSd);
    }

    /// <summary>The SD (n − 1) of the standard draws a run with these options makes for one input: the same ones in the full
    /// run, its one-at-a-time run and its what-if.</summary>
    public static double DrawSd(McOptions options, McInput input)
    {
        int n = MonteCarlo.ClampSamples(options.Samples), k = McSpreads.Inputs.ToList().IndexOf(input);
        int seed = RangePlans.TidySeed(options.Seed);
        double mean = 0, m2 = 0;
        for (int i = 0; i < n; i++)
        {
            double z = MonteCarlo.Draw(seed, i, k), d = z - mean;
            mean += d / (i + 1);
            m2 += d * (z - mean);
        }
        return Math.Sqrt(m2 / (n - 1));
    }

    /// <summary>GMP's result with one input at a value, written as the Monte Carlo writes a sample; null without numbers.</summary>
    static Result? At(XDocument start, Settings pinned, McInput input, double value)
    {
        var doc = new LoadDocument(new XDocument(start));
        LoadEdit.SetBase(doc, MonteCarlo.Field(input), value);
        try
        {
            var sim = Simulation.Run(doc.Snapshot(), pinned);
            return RangeRun.Valid(sim) ? sim.Result : null;
        }
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException) { return null; }
    }
}
