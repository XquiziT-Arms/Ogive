using System.Globalization;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>One powder of the finder: the charge where the model reaches the ceiling (<see cref="Hit"/>), GMP's numbers there,
/// the velocity change per degree of powder temperature (m/s per °C; NaN: the powder has no temperature data of its own for
/// that span, or a run was refused) and, with "with spread", the velocity SD from the Monte Carlo core at the load's saved
/// spreads (m/s; NaN when not asked or too few samples ran). All are model estimates.</summary>
public sealed record FinderRow(PowderRow Powder, string Maker, string Name, LimitHit Hit, double VelocityPerDegree, double VelocitySd)
{
    public string Text => PowderSynth.Text(Powder);
    public bool Refused => Hit.Outcome == LimitOutcome.Refused;
}

/// <summary>What the finder is asked: the ceiling in bar, and the spread run (null: no spread).</summary>
public sealed record FinderOptions(double CeilingBar, McSpreads? Spreads = null, McOptions? SpreadOptions = null, int Workers = 0);

/// <summary>A finished finder run: the load as it is (GMP's own numbers, the parity row), one row per powder in the order
/// given, and the counts. A powder GMP's engine refuses is counted in <see cref="Refused"/> and keeps its row, saying so.</summary>
public sealed class FinderRun
{
    internal FinderRun(BatchRow own, double ownChargeKg, double ceilingBar, IReadOnlyList<FinderRow> rows, bool withSpread)
    {
        Own = own;
        OwnChargeKg = ownChargeKg;
        CeilingBar = ceilingBar;
        Rows = rows;
        WithSpread = withSpread;
        Reached = rows.Count(r => r.Hit.Outcome == LimitOutcome.Reached);
        FullCase = rows.Count(r => r.Hit.Outcome == LimitOutcome.FullCase);
        AtSmallest = rows.Count(r => r.Hit.Outcome == LimitOutcome.AtSmallest);
        Refused = rows.Count(r => r.Hit.Outcome == LimitOutcome.Refused);
    }

    public BatchRow Own { get; }
    public double OwnChargeKg { get; }
    public double CeilingBar { get; }
    public IReadOnlyList<FinderRow> Rows { get; }
    public bool WithSpread { get; }
    public int Reached { get; }
    public int FullCase { get; }
    public int AtSmallest { get; }
    public int Refused { get; }
}

/// <summary>The columns the finder sorts by.</summary>
public enum FinderColumn { Powder, Maker, Charge, Velocity, Pressure, Fill, Burnout, PerDegree, Spread }

/// <summary>The powder finder. Every powder of GMP's database (and the user's own) goes into a copy of the load
/// through GMP's database code (<see cref="PowderSynthesis.WithPropellant"/>), and GMP's charge search finds where the
/// model's peak pressure reaches the ceiling (<see cref="ChargeAtLimit"/>). The powders run on the batch runner's threads
/// (<see cref="Batch.Map"/>). Nothing here changes the load or a database. It never ranks: the order is the user's sort.</summary>
public static class PowderFinder
{
    /// <summary>The span of powder temperature the velocity per degree is taken over: this many °C each side of the load's own.</summary>
    public const double TempSpanC = 5;

    /// <summary>GMP's reference powder temperature (°C) its temperature coefficients are taken from (Solver.BaPt): below it the
    /// cold coefficient (tcc) applies, above it the hot one (tch).</summary>
    public const double ReferenceC = 21;

    public static FinderRun Run(XDocument load, Settings settings, IReadOnlyList<PowderRow> powders, FinderOptions options,
        Action<int>? progress = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var plain = Batch.Plain(settings, ct);
        var (_, p) = GrtLoad.Parse(load);
        BatchRow own;
        try { var sim = Simulation.Run(load, LadderSweep.Pinned(load, plain)); own = BatchRow.Of(sim.Result, sim.ChargeKg, sim.ShotStartBar); }
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException) { own = BatchRow.Refused(p.mc); }
        bool spread = options.Spreads != null;
        var rows = Batch.Map(powders, row => One(load, plain, row, options, ct),
            (row, _) => new FinderRow(row, row.Info.Maker, row.Info.Name, new LimitHit(LimitOutcome.Refused, double.NaN, BatchRow.Refused()), double.NaN, double.NaN),
            options.Workers, progress, ct);
        return new FinderRun(own, p.mc, options.CeilingBar, rows, spread);
    }

    /// <summary>One powder: its charge at the ceiling, then (at that charge) the velocity per degree and the spread.</summary>
    static FinderRow One(XDocument load, Settings plain, PowderRow powder, FinderOptions options, CancellationToken ct)
    {
        var copy = PowderSynthesis.WithPropellant(load, powder.Get);
        // BNP1: the powder is resolved once, from the copy at the load's own charge, for the search, the slope and the
        // spread alike (re-resolving at the charge found would seed it anew from the other model's velocity there)
        var pinned = LadderSweep.Pinned(copy, plain);
        var hit = ChargeAtLimit.Search(copy, pinned, new ChargeTargets(MaxPressure: options.CeilingBar), ct);
        ct.ThrowIfCancellationRequested();
        double perDegree = double.NaN, sd = double.NaN;
        if (hit.HasCharge)
        {
            perDegree = PerDegree(copy, pinned, hit.ChargeKg, ct);
            if (options.Spreads is { } spreads)
            {
                var at = new LoadDocument(new XDocument(copy));
                LoadEdit.SetBase(at, Fields.Charge, hit.ChargeKg);
                var mc = MonteCarlo.Run(at.Snapshot(), pinned, spreads, (options.SpreadOptions ?? new McOptions()) with { Workers = 1 }, null, ct);
                sd = mc.VelocityStats?.Sd ?? double.NaN;
            }
        }
        return new FinderRow(powder, powder.Info.Maker, powder.Info.Name, hit, perDegree, sd);
    }

    /// <summary>The powder's own temperature data (GMP's tcc below <see cref="ReferenceC"/>, tch above) covers the span: GMP
    /// uses a standard coefficient for a 0, which is not this powder's data.</summary>
    public static bool HasTemperatureData(XDocument load, double fromC, double toC)
    {
        var (_, p) = GrtLoad.Parse(load);
        return (fromC >= ReferenceC || p.tcc != 0) && (toC <= ReferenceC || p.tch != 0);
    }

    /// <summary>The span of powder temperature around the load's own, inside GMP's −60 to 80 °C.</summary>
    public static (double From, double To) Span(XDocument load)
    {
        var (_, p) = GrtLoad.Parse(load);
        double t = double.IsFinite(p.pt) ? p.pt : ReferenceC;
        return (Math.Clamp(t - TempSpanC, RangeDays.PowderMinC, RangeDays.PowderMaxC), Math.Clamp(t + TempSpanC, RangeDays.PowderMinC, RangeDays.PowderMaxC));
    }

    /// <summary>Velocity per °C at this charge: the slope between two plain engine runs at the span's ends (GMP's write of
    /// the powder temperature, <see cref="RangeRun.AtTemperature"/>). NaN without the powder's own data or a run refused.</summary>
    public static double PerDegree(XDocument load, Settings plain, double chargeKg, CancellationToken ct = default)
    {
        var (from, to) = Span(load);
        if (!(to > from) || !HasTemperatureData(load, from, to)) return double.NaN;
        var a = BatchRow.Of(ChargeSearch.Trial(RangeRun.AtTemperature(load, from), LadderSweep.Pinned(load, plain), chargeKg), chargeKg);
        ct.ThrowIfCancellationRequested();
        var b = BatchRow.Of(ChargeSearch.Trial(RangeRun.AtTemperature(load, to), LadderSweep.Pinned(load, plain), chargeKg), chargeKg);
        return a.Ran && b.Ran ? (b.VelocityMs - a.VelocityMs) / (to - from) : double.NaN;
    }

    // ── showing ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The rows a filter keeps: the maker ("" for all) and a text found in the powder's maker, name or lot (any case).</summary>
    public static IEnumerable<FinderRow> Filter(IEnumerable<FinderRow> rows, string maker, string text)
    {
        text = (text ?? "").Trim();
        return rows.Where(r => (maker.Length == 0 || string.Equals(r.Maker, maker, StringComparison.CurrentCultureIgnoreCase))
            && (text.Length == 0 || r.Text.Contains(text, StringComparison.CurrentCultureIgnoreCase)));
    }

    /// <summary>The makers of the rows, each once, in name order.</summary>
    public static IReadOnlyList<string> Makers(IEnumerable<FinderRow> rows) =>
        rows.Select(r => r.Maker).Where(m => m.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>The rows sorted by a column. A row without a number for it goes last either way; ties keep the powder name
    /// order. The default is the powder name: no order by judgement.</summary>
    public static IReadOnlyList<FinderRow> Sort(IEnumerable<FinderRow> rows, FinderColumn column, bool descending, CultureInfo? culture = null)
    {
        var cmp = StringComparer.Create(culture ?? CultureInfo.CurrentCulture, true);
        var byName = rows.OrderBy(r => r.Name, cmp).ThenBy(r => r.Maker, cmp).ThenBy(r => r.Powder.Info.LotId, cmp).ToList();
        if (column is FinderColumn.Powder or FinderColumn.Maker)
        {
            var keyed = column == FinderColumn.Powder ? byName : byName.OrderBy(r => r.Maker, cmp).ToList();
            if (descending) keyed.Reverse();
            return keyed;
        }
        var with = byName.Where(r => double.IsFinite(Value(r, column))).ToList();
        var without = byName.Where(r => !double.IsFinite(Value(r, column)));
        var sorted = descending ? with.OrderByDescending(r => Value(r, column)) : with.OrderBy(r => Value(r, column));
        return sorted.Concat(without).ToList();
    }

    /// <summary>A row's number for a column (base units); NaN for none.</summary>
    public static double Value(FinderRow r, FinderColumn column)
    {
        var row = r.Hit.HasCharge ? r.Hit.Row : BatchRow.Refused();
        return column switch
        {
            FinderColumn.Charge => r.Hit.HasCharge ? r.Hit.ChargeKg : double.NaN,
            FinderColumn.Velocity => row.VelocityMs,
            FinderColumn.Pressure => row.PressureBar,
            FinderColumn.Fill => row.LoadRatio,
            FinderColumn.Burnout => row.BurnoutM,
            FinderColumn.PerDegree => r.VelocityPerDegree,
            FinderColumn.Spread => r.VelocitySd,
            _ => double.NaN,
        };
    }

    /// <summary>A new load: the original with this row's powder at its charge (GMP's database code; the measurements and shot
    /// groups of the original powder left out). Never the original itself.</summary>
    public static LoadDocument LoadWith(XDocument load, FinderRow row) => PowderSynth.LoadWith(load, row.Powder, row.Hit.ChargeKg);
}
