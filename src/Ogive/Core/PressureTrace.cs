namespace Ogive.Core;

/// <summary>A curve as the trace sheet draws it: ms from shot start against a percentage of the curve's own peak.</summary>
public sealed record TraceLine(double[] TimeMs, double[] Percent, int PeakIndex);

/// <summary>A curve's shape: the time from shot start to its peak, its rise from 10 % to 90 % of the peak, and its width at
/// half the peak (ms). NaN where the curve does not show it (a run that ends before the pressure falls to half).</summary>
public sealed record CurveShape(double PeakTimeMs, double RiseMs, double HalfWidthMs);

/// <summary>A measured trace beside the model's pressure–time curve, aligned at shot start: both lines, both shapes, and how
/// far the shapes differ (<see cref="ShapeDifferencePct"/>: the root mean square of the difference over the run, in % of the
/// peak; NaN when the trace covers less than half the run). <see cref="ModelPeakBar"/> is GMP's own peak pressure (a model
/// estimate); the trace has no pressure, only a relative reading.</summary>
public sealed record TraceComparison(TraceLine Measured, TraceLine Model, CurveShape MeasuredShape, CurveShape ModelShape,
    double ShapeDifferencePct, double PeakTimeDifferenceMs, double StartShare, bool StartedRisen, double ModelPeakBar, double Coverage);

/// <summary>A trace's place in the load's trend: its peak reading's change against the reference trace (the lowest charge)
/// beside the change of GMP's peak pressure between the same two charges, and both times to peak.</summary>
public sealed record TraceTrendRow(string Id, string Name, double ChargeKg, bool Reference, double MeasuredChange, double ModelChange,
    double MeasuredPeakTimeMs, double ModelPeakTimeMs, double ModelPeakBar);

/// <summary>A strain-gauge trace against GMP's simulated pressure–time curve. A strain gauge reads relative (its
/// scale depends on the gauge, the barrel and the fit), so nothing here turns a reading into a pressure: both curves are
/// shown as a share of their own peak, and the trend compares changes, not values. The model curve is GMP's own run
/// (<see cref="Simulation"/>: <c>Interior.Run</c>, or <c>LadderDriver.RunAt</c> at a trace's charge), never copied or
/// reworked; its time 0 is where GMP's solver starts, the bullet starting to move, so the trace is aligned there: at the
/// point before its peak where it last rises through the run's starting share of its peak (GMP's shot-start pressure).
/// Nothing is ever fitted and no load is changed.</summary>
public static class PressureTrace
{
    /// <summary>The share of the samples before the peak whose median is taken as the trace's zero.</summary>
    public const double BaselineShare = 0.1;

    /// <summary>A trace's zero (the median of its first samples before the peak), its peak (the plain highest reading: GMP's
    /// own peak rule for PressureTrace II files, 51 samples past a running maximum, is for 301-sample traces, not a 1 MHz
    /// export), and each reading as a share of peak over zero. Null when the trace does not rise above its zero.</summary>
    public static (double Zero, int Peak, double[] Share)? Relative(double[] reading)
    {
        if (reading == null || reading.Length < TraceCsv.MinSamples) return null;
        int peak = 0;
        for (int i = 1; i < reading.Length; i++) if (reading[i] > reading[peak]) peak = i;
        int m = Math.Max(1, (int)(peak * BaselineShare));
        var first = reading.Take(Math.Min(m, reading.Length)).OrderBy(v => v).ToArray();
        double zero = first.Length % 2 == 1 ? first[first.Length / 2] : (first[first.Length / 2 - 1] + first[first.Length / 2]) / 2;
        double amp = reading[peak] - zero;
        if (!(amp > 0) || !double.IsFinite(amp) || peak == 0) return null;
        var share = new double[reading.Length];
        for (int i = 0; i < share.Length; i++) share[i] = (reading[i] - zero) / amp;
        return (zero, peak, share);
    }

    /// <summary>The trace's height over its zero, in its own reading (for changes only, never shown as a value).</summary>
    public static double? Amplitude(double[] reading) => Relative(reading) is { } r ? reading[r.Peak] - r.Zero : null;

    /// <summary>GMP's run as the sheet draws it: its own points' times (ms from the bullet starting to move) and pressures as a
    /// share of its own peak pressure; the peak is GMP's (<c>Result.PointIdxPmax</c>). Null when the run has no numbers.</summary>
    public static TraceLine? ModelLine(Simulation s)
    {
        if (!s.HasNumbers || s.TimeMs.Length < 2 || !(s.Result.MaxPressure > 0)) return null;
        double peak = s.Result.MaxPressure;
        var pct = new double[s.PressureBar.Length];
        for (int i = 0; i < pct.Length; i++) pct[i] = s.PressureBar[i] / peak * 100;
        int idx = s.Result.PointIdxPmax is int k && k >= 0 && k < pct.Length ? k : Array.IndexOf(s.PressureBar, s.PressureBar.Max());
        return new((double[])s.TimeMs.Clone(), pct, idx);
    }

    /// <summary>The share of its peak the model's curve starts at (GMP's first point: shot start), held between 0.5 % and
    /// 50 % so a trace can always be placed.</summary>
    public static double StartShare(Simulation s) =>
        s.HasNumbers && s.PressureBar.Length > 0 && s.Result.MaxPressure > 0
            ? Math.Clamp(s.PressureBar[0] / s.Result.MaxPressure, 0.005, 0.5) : 0.05;

    /// <summary>The trace aligned at shot start: the time before its peak where it last rises through
    /// <paramref name="startShare"/> of its peak (between two samples, by a straight line) is time 0. When the trace is above
    /// that share everywhere past the first samples its zero is taken from (it was already rising when the export starts), its
    /// first sample is time 0 (<c>StartedRisen</c>).</summary>
    public static (TraceLine Line, bool StartedRisen)? Align(double[] timeMs, double[] reading, double startShare)
    {
        if (timeMs == null || reading == null || timeMs.Length != reading.Length) return null;
        if (Relative(reading) is not { } rel) return null;
        var (_, peak, share) = rel;
        // the zero is the median of the first samples: a rise found among them means the trace was already rising there
        int baseline = Math.Max(1, (int)(peak * BaselineShare));
        double t0 = timeMs[0];
        bool risen = true;
        for (int j = peak - 1; j >= baseline; j--)
            if (share[j] < startShare)
            {
                double a = share[j], b = share[j + 1];
                double f = b > a ? (startShare - a) / (b - a) : 0;
                t0 = timeMs[j] + f * (timeMs[j + 1] - timeMs[j]);
                risen = false;
                break;
            }
        var t = new double[timeMs.Length];
        var pct = new double[timeMs.Length];
        for (int i = 0; i < t.Length; i++) { t[i] = timeMs[i] - t0; pct[i] = share[i] * 100; }
        return (new(t, pct, peak), risen);
    }

    /// <summary>A curve's shape (<see cref="CurveShape"/>), by straight lines between its points.</summary>
    public static CurveShape Shape(TraceLine l)
    {
        var (t, p, k) = (l.TimeMs, l.Percent, l.PeakIndex);
        double peakT = t[k];
        double r10 = CrossBefore(t, p, k, 10), r90 = CrossBefore(t, p, k, 90);
        double up = CrossBefore(t, p, k, 50), down = CrossAfter(t, p, k, 50);
        return new(peakT, r90 - r10, down - up);
    }

    /// <summary>The last time before the peak the curve rises through <paramref name="pct"/>; NaN when it starts above it.</summary>
    static double CrossBefore(double[] t, double[] p, int peak, double pct)
    {
        for (int j = peak - 1; j >= 0; j--)
            if (p[j] < pct)
            {
                double f = p[j + 1] > p[j] ? (pct - p[j]) / (p[j + 1] - p[j]) : 0;
                return t[j] + f * (t[j + 1] - t[j]);
            }
        return double.NaN;
    }

    /// <summary>The first time after the peak the curve falls through <paramref name="pct"/>; NaN when it never does.</summary>
    static double CrossAfter(double[] t, double[] p, int peak, double pct)
    {
        for (int j = peak + 1; j < p.Length; j++)
            if (p[j] < pct)
            {
                double f = p[j - 1] > p[j] ? (p[j - 1] - pct) / (p[j - 1] - p[j]) : 0;
                return t[j - 1] + f * (t[j] - t[j - 1]);
            }
        return double.NaN;
    }

    /// <summary>The curve's value at <paramref name="x"/> by a straight line between its points; NaN outside it.</summary>
    public static double At(double[] t, double[] v, double x)
    {
        if (t.Length == 0 || x < t[0] || x > t[^1]) return double.NaN;
        int i = Array.BinarySearch(t, x);
        if (i >= 0) return v[i];
        i = ~i;
        double f = (x - t[i - 1]) / (t[i] - t[i - 1]);
        return v[i - 1] + f * (v[i] - v[i - 1]);
    }

    /// <summary>A trace (ms, reading) beside GMP's run; null when the run has no numbers or the trace does not rise.</summary>
    public static TraceComparison? Compare(double[] timeMs, double[] reading, Simulation sim)
    {
        if (ModelLine(sim) is not { } model) return null;
        double start = StartShare(sim);
        if (Align(timeMs, reading, start) is not { } aligned) return null;
        var m = aligned.Line;
        // the root mean square of the difference at the model's own points, each weighted by its share of the run's time
        double sum = 0, span = 0;
        var mt = model.TimeMs;
        for (int i = 0; i + 1 < mt.Length; i++)
        {
            double a = At(m.TimeMs, m.Percent, mt[i]), b = At(m.TimeMs, m.Percent, mt[i + 1]);
            if (double.IsNaN(a) || double.IsNaN(b)) continue;
            double da = a - model.Percent[i], db = b - model.Percent[i + 1], dt = mt[i + 1] - mt[i];
            sum += (da * da + db * db) / 2 * dt;
            span += dt;
        }
        double run = mt[^1] - mt[0];
        double coverage = run > 0 ? span / run : 0;
        double rms = coverage >= 0.5 && span > 0 ? Math.Sqrt(sum / span) : double.NaN;
        var ms = Shape(m);
        var ss = Shape(model);
        return new(m, model, ms, ss, rms, ms.PeakTimeMs - ss.PeakTimeMs, start, aligned.StartedRisen, sim.Result.MaxPressure, coverage);
    }

    /// <summary>The load's trend: every trace with a charge, against the one with the lowest (the first of them when two
    /// share it). <paramref name="runAt"/> gives GMP's run at a charge. Empty when fewer than two traces have a charge and a
    /// rise, or GMP's reference run has no numbers.</summary>
    public static IReadOnlyList<TraceTrendRow> Trend(IEnumerable<(string Id, string Name, double ChargeKg, double[] TimeMs, double[] Reading)> traces,
        Func<double, Simulation> runAt)
    {
        var withCharge = traces.Where(t => t.ChargeKg > 0 && Amplitude(t.Reading) is > 0).OrderBy(t => t.ChargeKg).ToList();
        if (withCharge.Count < 2) return [];
        var runs = new Dictionary<double, Simulation>();
        Simulation Run(double kg) => runs.TryGetValue(kg, out var s) ? s : runs[kg] = runAt(kg);
        var reference = withCharge[0];
        var refRun = Run(reference.ChargeKg);
        if (!refRun.HasNumbers || !(refRun.Result.MaxPressure > 0)) return [];
        double refAmp = Amplitude(reference.Reading)!.Value;
        var rows = new List<TraceTrendRow>();
        foreach (var t in withCharge)
        {
            var sim = Run(t.ChargeKg);
            var cmp = Compare(t.TimeMs, t.Reading, sim);
            double amp = Amplitude(t.Reading)!.Value;
            bool ok = sim.HasNumbers && sim.Result.MaxPressure > 0;
            rows.Add(new(t.Id, t.Name, t.ChargeKg, t.Id == reference.Id,
                amp / refAmp - 1,
                ok ? sim.Result.MaxPressure / refRun.Result.MaxPressure - 1 : double.NaN,
                cmp?.MeasuredShape.PeakTimeMs ?? double.NaN,
                cmp?.ModelShape.PeakTimeMs ?? double.NaN,
                ok ? sim.Result.MaxPressure : double.NaN));
        }
        return rows;
    }
}
