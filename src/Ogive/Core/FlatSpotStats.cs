using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>A stretch of a measured ladder, from charge <see cref="From"/> to <see cref="To"/> (indices into the read's
/// charges; one step when they are neighbours): its slope (m/s per kg, least squares on every shot in it) ± the half width
/// of its interval, widened for the number of stretches looked at. <see cref="Told"/>: the interval lies wholly below the
/// whole ladder's slope, so these shots show the velocity rising less here than across the ladder.</summary>
public sealed record FlatWindow(int From, int To, double FromKg, double ToKg, double Slope, double Half, bool Told)
{
    public double Low => Slope - Half;
    public double High => Slope + Half;
    /// <summary>Charge steps in the stretch.</summary>
    public int Steps => To - From;
    /// <summary>The velocity change across the stretch the slope gives (m/s).</summary>
    public double ChangeMs => Slope * (ToKg - FromKg);
    public bool Overlaps(FlatWindow o) => From < o.To && o.From < To;
}

public enum FlatVerdict
{
    /// <summary>Fewer than three different charges with two shots or more: can't tell.</summary>
    TooFew,
    /// <summary>The velocity does not rise clearly across the ladder: can't tell.</summary>
    NotRising,
    /// <summary>No stretch is told apart and the step intervals are too wide to tell one: can't tell.</summary>
    CantTell,
    /// <summary>No stretch is told apart although the step intervals are narrow: the velocity rose about evenly.</summary>
    NoneLess,
    /// <summary>At least one stretch rose clearly less than the ladder (<see cref="FlatRead.Stretches"/>).</summary>
    Found,
}

/// <summary>A measured ladder read for its flat stretches: the trend it starts from (<see cref="ShotStats.TrendOf"/>: the
/// charges, the pooled SD, the ladder's slope), each charge's mean ± the half width of its interval, the number of
/// stretches looked at, every neighbour step, the stretches told apart (no two share a step), the step whose velocity
/// changed least, and the verdict.</summary>
public sealed record FlatRead(Trend Trend, IReadOnlyList<double> MeanHalfMs, int Windows, IReadOnlyList<FlatWindow> Steps,
    IReadOnlyList<FlatWindow> Stretches, FlatWindow? Least, FlatVerdict Verdict)
{
    public IReadOnlyList<TrendCharge> Charges => Trend.Charges;
    /// <summary>"Can't tell with this many shots".</summary>
    public bool Thin => Verdict is FlatVerdict.TooFew or FlatVerdict.NotRising or FlatVerdict.CantTell;
}

/// <summary>The model beside a measured ladder, from GMP's engine: its velocity curve over the charges (GMP's ladder step,
/// <see cref="LadderSweep.Run(XDocument, Settings, double, double, int, CancellationToken)"/>) and its velocity at each measured
/// charge (GMP's <c>LadderDriver.RunAt</c>, as GMP's Chrono vs Sim runs it; null where the run has no numbers).</summary>
public sealed record FlatModel(IReadOnlyList<(double ChargeKg, double VelocityMs)> Curve, IReadOnlyList<double?> AtCharges, string Label)
{
    public static readonly FlatModel None = new([], [], "");
}

/// <summary>Where a measured ladder's velocity changes least per charge step. Statistics only: no
/// charge is picked or named as one to load. The method, with formulas, is.
/// Every measured number starts from GMP's (<see cref="ShotStats.TrendOf"/> takes GMP's shots); the model's numbers are GMP's
/// engine's.</summary>
public static class FlatSpotStats
{
    /// <summary>The read of a sheet's charges.</summary>
    public static FlatRead Of(IEnumerable<Charge> charges, double level = ShotStats.Level) => Read(ShotStats.TrendOf(charges, level), level);

    /// <summary>The read of a trend. Each charge's interval: x̄ᵢ ± t(1 − α/2; df)·s_p/√nᵢ. Each stretch of neighbouring
    /// charges i..j (j &gt; i): the n-weighted least-squares slope of its means, SE = s_p/√Sxx, interval ± t(1 − α/(2K); df)·SE
    /// with K = G(G − 1)/2 stretches looked at (Bonferroni). A stretch is told apart when the velocity rises clearly
    /// across the ladder and its interval's top lies below the ladder's slope.</summary>
    public static FlatRead Read(Trend trend, double level = ShotStats.Level)
    {
        var g = trend.Charges;
        if (trend.Verdict == TrendVerdict.TooFew || trend.PooledSdMs is not { } sp || trend.Slope is not { } b || trend.Df < 1)
            return new(trend, [], 0, [], [], null, FlatVerdict.TooFew);
        double alpha = 1 - level;
        int df = trend.Df;
        double tMean = ShotStats.StudentTQuantile(1 - alpha / 2, df);
        var halves = g.Select(c => tMean * sp / Math.Sqrt(c.Shots)).ToList();
        int count = g.Count, k = count * (count - 1) / 2;
        double tWin = ShotStats.StudentTQuantile(1 - alpha / (2 * k), df);
        bool rising = trend.SlopeLow > 0;

        var windows = new List<FlatWindow>(k);
        for (int i = 0; i < count - 1; i++)
            for (int j = i + 1; j < count; j++)
            {
                var (slope, sxx) = SlopeOf(g, i, j);
                double half = tWin * sp / Math.Sqrt(sxx);
                windows.Add(new(i, j, g[i].ChargeKg, g[j].ChargeKg, slope, half, rising && slope + half < b));
            }
        var steps = windows.Where(w => w.Steps == 1).OrderBy(w => w.From).ToList();
        var least = steps.OrderBy(w => w.Slope).ThenBy(w => w.From).FirstOrDefault();
        if (!rising) return new(trend, halves, k, steps, [], least, FlatVerdict.NotRising);

        // the stretches told apart, the lowest top of interval first (the stretch the shots show flattest for sure; a longer
        // stretch wins only when its steeper steps still leave it below), none sharing a step with one already taken
        var chosen = new List<FlatWindow>();
        foreach (var w in windows.Where(w => w.Told).OrderBy(w => w.High).ThenBy(w => w.From))
            if (!chosen.Any(c => c.Overlaps(w))) chosen.Add(w);
        chosen.Sort((x, y) => x.From.CompareTo(y.From));
        var verdict = chosen.Count > 0 ? FlatVerdict.Found
            : steps.Min(w => w.Half) >= b / 2 ? FlatVerdict.CantTell
            : FlatVerdict.NoneLess;
        return new(trend, halves, k, steps, chosen, least, verdict);
    }

    /// <summary>The n-weighted least-squares slope of the means of charges <paramref name="i"/>..<paramref name="j"/> (the same
    /// as least squares on every shot in them) and Sxx = Σnᵢ(cᵢ − c̄)².</summary>
    internal static (double Slope, double Sxx) SlopeOf(IReadOnlyList<TrendCharge> g, int i, int j)
    {
        double n = 0, sc = 0, sv = 0;
        for (int a = i; a <= j; a++) { n += g[a].Shots; sc += g[a].Shots * g[a].ChargeKg; sv += g[a].Shots * g[a].MeanMs; }
        double cBar = sc / n, vBar = sv / n, sxx = 0, sxy = 0;
        for (int a = i; a <= j; a++)
        {
            double dc = g[a].ChargeKg - cBar;
            sxx += g[a].Shots * dc * dc;
            sxy += g[a].Shots * dc * (g[a].MeanMs - vBar);
        }
        return (sxy / sxx, sxx);
    }

    /// <summary>The model's slope over a stretch: the same n-weighted least squares on the model's velocity at the stretch's
    /// charges; null when a run there has no numbers.</summary>
    public static double? ModelSlope(FlatRead read, FlatModel model, FlatWindow w)
    {
        if (model.AtCharges.Count != read.Charges.Count) return null;
        var g = new List<TrendCharge>();
        for (int a = 0; a < read.Charges.Count; a++)
        {
            var c = read.Charges[a];
            if (a < w.From || a > w.To) { g.Add(c); continue; }
            if (model.AtCharges[a] is not { } v) return null;
            g.Add(c with { MeanMs = v });
        }
        return SlopeOf(g, w.From, w.To).Slope;
    }

    /// <summary>Runs GMP's engine for the model: the curve from a little under the lowest measured charge to a little over the
    /// highest (<paramref name="points"/> steps), and each measured charge.</summary>
    public static FlatModel Model(XDocument load, Settings settings, IReadOnlyList<double> chargesKg, int points = 31, CancellationToken ct = default)
    {
        if (chargesKg.Count == 0) return FlatModel.None;
        double lo = chargesKg.Min(), hi = chargesKg.Max();
        double pad = hi > lo ? (hi - lo) * 0.04 : lo * 0.02;
        var sweep = LadderSweep.Run(load, settings, Math.Max(lo - pad, lo * 0.5), hi + pad, points, ct);
        var curve = sweep.Points.Where(p => Usable(p.Sim)).Select(p => (p.ChargeKg, p.VelocityMs)).ToList();
        var at = new List<double?>(chargesKg.Count);
        string label = "";
        foreach (double kg in chargesKg)
        {
            ct.ThrowIfCancellationRequested();
            var sim = Simulation.RunAt(load, settings, kg);
            if (label.Length == 0) label = sim.Result.ModelLabel;
            at.Add(Usable(sim) ? sim.Result.MuzzleVelocity : null);
        }
        return new(curve, at, label);
    }

    /// <summary>A run with numbers, as GMP's Chrono vs Sim takes one: no invalid flag and a muzzle velocity above zero.</summary>
    static bool Usable(Simulation s) => s.HasNumbers && s.Result.MuzzleVelocity > 0 && double.IsFinite(s.Result.MuzzleVelocity);

    // ── the measured sheet read, per open load ──────────────────────────────────────────────────────────────────────

    static readonly ConditionalWeakTable<LoadSession, StrongBox<long>> Chosen = new();

    /// <summary>The measured sheet the Flat spots sheet shows for an open load: the one chosen there in this run, else the
    /// sheet with the most charges the read can use (two shots or more and a mass; the first on a tie). Null without one.</summary>
    public static MeasureSheet? SheetFor(LoadSession s)
    {
        var sheets = Measurements.Sheets(s.Doc);
        if (Chosen.TryGetValue(s, out var box) && sheets.FirstOrDefault(x => x.Id == box.Value) is { } kept) return kept;
        return sheets.Where(x => Usable(x) > 0).OrderByDescending(Usable).ThenBy(x => x.Position).FirstOrDefault();
    }

    /// <summary>Keeps the sheet chosen for an open load (in memory, for this run).</summary>
    public static void Choose(LoadSession s, long id) => Chosen.AddOrUpdate(s, new StrongBox<long>(id));

    /// <summary>The charges of a sheet the read can use: a mass and two shots or more that count.</summary>
    public static int Usable(MeasureSheet sheet) => sheet.Charges.Count(c => c.MassKg > 0 && ShotStats.Velocities(c).Count >= 2);

    /// <summary>The stretches told apart for an open load's chosen sheet (charge from, to; kg), for the ladder target view.</summary>
    public static IReadOnlyList<(double FromKg, double ToKg)> StretchesFor(LoadSession s) =>
        SheetFor(s) is { } sheet ? Of(sheet.Charges).Stretches.Select(w => (w.FromKg, w.ToKg)).ToList() : [];
}
