using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>What a trade-off chart's y axis shows. Every one is a number GMP's engine gives for a
/// run (<see cref="BatchRow"/>): the muzzle velocity, the peak pressure, the fill (GMP's load ratio), where the powder is
/// all burnt, and the barrel time. The barrel time is GMP's bullet lead time from 10 % of peak pressure
/// (<see cref="BatchRow.LeadTimeMs"/>, its "BLT"), the time GMP's OBT node table is defined against, so the chart and the
/// Goal seek region's node search show the same time; it is labelled that way, apart from the canvas's total barrel time
/// from shot start. No point where the shot starts at or above 10 % of peak pressure (GMP lists no nodes then).</summary>
public enum TradeAxis { Velocity, Pressure, Fill, Burnout, BarrelTime }

/// <summary>One line of a trade-off chart: a powder. <see cref="Powder"/> null is the load's own powder, run as the load
/// has it (only the charge written); any other is put in through GMP's database code
/// (<see cref="PowderSynthesis.WithPropellant"/>), as the powder finder does.</summary>
public sealed record TradeLine(string Key, string Text, string Maker, PowderRow? Powder)
{
    public bool Own => Powder == null;

    /// <summary>The run of this line at one charge (kg): one plain run of GMP's engine on a changed copy of the load.</summary>
    public BatchJob Job(double chargeKg) => Powder is not { } row
        ? BatchJob.Charge(chargeKg, Key)
        : new BatchJob(Key, load =>
        {
            if (!double.IsFinite(chargeKg) || !(chargeKg > 0)) return null;
            var doc = new LoadDocument(PowderSynthesis.WithPropellant(load, row.Get));
            LoadEdit.SetBase(doc, Fields.Charge, chargeKg);
            return doc.Snapshot();
        });

    /// <summary>The copy the line's BNP1 powder is resolved from, once for all its charges: the load with this line's powder
    /// at the load's own charge (GMP's database code changes no charge), as the powder finder's charge search resolves it.</summary>
    public XDocument PinSource(XDocument load) => Powder is not { } row ? load : PowderSynthesis.WithPropellant(load, row.Get);

    /// <summary>The line for a powder row of GMP's database or the user's own.</summary>
    public static TradeLine Of(PowderRow row) => new(KeyOf(row), PowderSynth.Text(row), row.Info.Maker, row);

    /// <summary>The line for the load's own powder.</summary>
    public static TradeLine OfLoad(XDocument load)
    {
        var info = PowderSearch.OfLoad(new LoadDocument(new XDocument(load)));
        string text = string.Join(" ", new[] { info.Maker, info.Name }.Where(s => s.Length > 0));
        return new(OwnKey, text, info.Maker, null);
    }

    public const string OwnKey = "\u0001own";

    /// <summary>A powder's key: maker, name and lot, with the user's own apart from the database's.</summary>
    public static string KeyOf(PowderRow row) => (row.User ? "u:" : "d:") + PowderSynth.Text(row).ToUpperInvariant();
}

/// <summary>A finished trade-off run: for each line, one <see cref="BatchRow"/> per charge (in the charges' order, NaN where
/// GMP's engine refused or the charge was out of what it takes), and the ceiling it was drawn against (bar, 0 for none).
/// Nothing is dropped or made up.</summary>
public sealed class TradeRun
{
    internal TradeRun(IReadOnlyList<TradeLine> lines, IReadOnlyList<double> charges, BatchRow[][] rows, double ceilingBar)
    {
        Lines = lines;
        ChargesKg = charges;
        Rows = rows;
        CeilingBar = ceilingBar;
        var all = rows.SelectMany(r => r).ToList();
        Ran = all.Count(r => r.Ran);
        Refused = all.Count(r => r.Outcome == BatchOutcome.Refused);
        OutOfRange = all.Count(r => r.Outcome == BatchOutcome.OutOfRange);
        Past = all.Count(r => Tradeoff.IsPast(r, ceilingBar));
    }

    public IReadOnlyList<TradeLine> Lines { get; }
    public IReadOnlyList<double> ChargesKg { get; }
    /// <summary>Rows[line][charge].</summary>
    public IReadOnlyList<IReadOnlyList<BatchRow>> Rows { get; }
    public double CeilingBar { get; }
    public int Ran { get; }
    public int Refused { get; }
    public int OutOfRange { get; }
    /// <summary>Runs whose peak pressure is at or over the ceiling (drawn hollow, never hidden).</summary>
    public int Past { get; }

    /// <summary>The same runs with only some lines (by index, in that order) and drawn against another ceiling (bar, 0 for
    /// none): a ceiling changed after the run, or a line removed, needs no new run.</summary>
    public TradeRun Only(IReadOnlyList<int> lines, double ceilingBar) =>
        new([.. lines.Select(i => Lines[i])], ChargesKg, [.. lines.Select(i => Rows[i].ToArray())], ceilingBar);
}

/// <summary>The trade-off runner. Each line (a powder) over a range of charges, every point one
/// plain run of GMP's engine on its own changed copy of the load, through the batch runner (<see cref="Batch.Simulate"/>).
/// In BNP1 mode a line's powder is resolved once, from the line's copy at the load's own charge, so a point is the number
/// the charge search's trial and the ladder give at that charge. Blocks: call it on a background thread. The load is
/// never changed.</summary>
public static class Tradeoff
{
    /// <summary>The most lines one chart holds.</summary>
    public const int MaxLines = 6;
    /// <summary>The fewest and most charges a range runs (the ladder's bounds, <see cref="LadderSweep.Charges"/>).</summary>
    public const int MinSteps = 2, MaxSteps = 61, DefaultSteps = 11;

    public static TradeRun Run(XDocument load, Settings settings, IReadOnlyList<TradeLine> lines, IReadOnlyList<double> chargesKg,
        double ceilingBar, int workers = 0, Action<int>? progress = null, CancellationToken ct = default)
    {
        if (lines.Count > MaxLines) throw new ArgumentException($"At most {MaxLines} lines.", nameof(lines));
        var jobs = new List<BatchJob>(lines.Count * chargesKg.Count);
        foreach (var line in lines)
            foreach (var kg in chargesKg) jobs.Add(line.Job(kg));
        // BNP1: each line's powder is resolved once, from its copy at the load's own charge, for all its charges
        var byKey = lines.GroupBy(l => l.Key).ToDictionary(g => g.Key, g => g.First());
        var run = Batch.Simulate(load, settings, jobs, workers, progress, ct, (key, doc) => byKey[key].PinSource(doc));
        var rows = new BatchRow[lines.Count][];
        for (int i = 0; i < lines.Count; i++)
        {
            rows[i] = new BatchRow[chargesKg.Count];
            for (int j = 0; j < chargesKg.Count; j++)
            {
                var r = run.Rows[i * chargesKg.Count + j];
                // a refused or out-of-range run still sits at its charge, so a table and the CSV say which charge it was
                rows[i][j] = double.IsFinite(r.ChargeKg) ? r : r with { ChargeKg = chargesKg[j] };
            }
        }
        return new TradeRun(lines, chargesKg, rows, ceilingBar);
    }

    /// <summary>The run's peak pressure is at or over the ceiling (none: never), as goal seek, the ladder and the
    /// histogram count it (GMP's MaxPressure &gt;= pMaxZul).</summary>
    public static bool IsPast(BatchRow r, double ceilingBar) => r.Ran && ceilingBar > 0 && r.PressureBar >= ceilingBar;

    /// <summary>A run's value on an axis in the shown units (the charge's own unit set): NaN where there is none. Burnout is
    /// NaN for a powder still burning at the muzzle (GMP shows no burnout point then).</summary>
    public static double Shown(BatchRow r, TradeAxis axis, UnitSet units)
    {
        if (!r.Ran) return double.NaN;
        return axis switch
        {
            TradeAxis.Velocity => units.Result(Quantity.Velocity).FromBase(r.VelocityMs),
            TradeAxis.Pressure => units.Result(Quantity.Pressure).FromBase(r.PressureBar),
            TradeAxis.Fill => r.LoadRatio * 100,
            TradeAxis.Burnout => r.BurnoutInBarrel ? units.Result(Quantity.Length).FromBase(r.BurnoutM) : double.NaN,
            TradeAxis.BarrelTime => r.LeadTimeMs,   // GMP's lead time from 10 % of peak pressure, the time of its node table
            _ => double.NaN,
        };
    }

    /// <summary>An axis's unit as shown: GMP's result units (never CUP), "%" for the fill, "ms" for the barrel time.</summary>
    public static string Unit(TradeAxis axis, UnitSet units) => axis switch
    {
        TradeAxis.Velocity => Format.Label(units.Result(Quantity.Velocity)),
        TradeAxis.Pressure => Format.Label(units.Result(Quantity.Pressure)),
        TradeAxis.Fill => "%",
        TradeAxis.Burnout => Format.Label(units.Result(Quantity.Length)),
        _ => "ms",
    };

    /// <summary>An axis's decimals as the finder's table and GMP's result view show them (barrel time: GMP's 0.0000 ms).</summary>
    public static int Decimals(TradeAxis axis, UnitSet units) => axis switch
    {
        TradeAxis.Velocity => FinderCsv.VelocityDecimals,
        TradeAxis.Pressure => FinderCsv.PressureDecimals,
        TradeAxis.Fill => FinderCsv.FillDecimals,
        TradeAxis.Burnout => FinderCsv.BurnoutDecimals(units.Result(Quantity.Length)),
        _ => BarrelTimeDecimals,
    };

    public const int BarrelTimeDecimals = 4;

    /// <summary>The digits a number is shown with on screen (a point's readout, a line's spoken range): as the finder's table
    /// and the canvas, so velocity is whole. The .csv keeps <see cref="Decimals"/>.</summary>
    public static int ShownDecimals(TradeAxis axis, UnitSet units) => axis == TradeAxis.Velocity ? 0 : Decimals(axis, units);

    /// <summary>The charges (kg) of a typed range: <paramref name="steps"/> evenly from one end to the other (2 to 61). Null
    /// when an end is not above 0 or not finite, or the ends are the same.</summary>
    public static IReadOnlyList<double>? Range(double fromKg, double toKg, int steps)
    {
        if (!double.IsFinite(fromKg) || !double.IsFinite(toKg) || !(fromKg > 0) || !(toKg > 0) || fromKg == toKg) return null;
        if (fromKg > toKg) (fromKg, toKg) = (toKg, fromKg);
        return LadderSweep.Charges(fromKg, toKg, Math.Clamp(steps, MinSteps, MaxSteps));
    }

    /// <summary>The range a load starts with when it has no saved ladder: the ladder page's default charge range (92 % to
    /// 105 % of the load's charge). Null when the load has no charge.</summary>
    public static (double FromKg, double ToKg)? DefaultRange(XDocument load)
    {
        double c = LadderSweep.OwnValue(load, LadderAxis.Charge);
        return c > 0 && double.IsFinite(c) ? (c * 0.92, c * 1.05) : null;
    }
}
