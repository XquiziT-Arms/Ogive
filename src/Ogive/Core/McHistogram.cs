namespace Ogive.Core;

/// <summary>A histogram of Monte Carlo samples, in the unit the values come in (the sheet bins the
/// shown unit, so the bin edges are round numbers on screen). Bin <c>i</c> holds the values in
/// [<see cref="Start"/> + i·<see cref="Width"/>, <see cref="Start"/> + (i+1)·<see cref="Width"/>); the largest value is in
/// the last bin. Values that are not finite are left out (a refused sample's NaN is never a bar).</summary>
public sealed record McHistogram(double Start, double Width, int[] Counts)
{
    public static readonly McHistogram Empty = new(0, 1, []);

    /// <summary>The most bins ever made, whatever the values (a huge range never makes a huge array).</summary>
    public const int MostBins = 200;

    public int Total => Counts.Sum();
    public int Tallest => Counts.Length == 0 ? 0 : Counts.Max();
    public double End => Start + Counts.Length * Width;
    public bool IsEmpty => Counts.Length == 0;

    /// <summary>The bins of <paramref name="values"/>. With no <paramref name="width"/> the width is a round step (1, 2, 2.5
    /// or 5 times a power of ten) giving about √n bins, at least 5 and at most 30; the first bin starts at a multiple of
    /// it. All values the same: one bin around them. No finite value: <see cref="Empty"/>.</summary>
    public static McHistogram Of(IEnumerable<double> values, double? width = null)
    {
        var v = values.Where(double.IsFinite).ToArray();
        if (v.Length == 0) return Empty;
        double min = v.Min(), max = v.Max();
        double w;
        if (width is { } given) w = given;
        else
        {
            int target = Math.Clamp((int)Math.Ceiling(Math.Sqrt(v.Length)), 5, 30);
            double range = max - min;
            if (!double.IsFinite(range)) range = max / 2 - min / 2;   // ±1e308: the half-range is finite
            if (range <= Math.Max(Math.Abs(max), Math.Abs(min)) * 1e-12) range = Math.Max(Math.Abs(max) * 0.01, 1e-9);
            w = NiceStep(range, target);
        }
        if (!(w > 0) || !double.IsFinite(w)) return Empty;
        // the same nudge as Index: 0.3 / 0.1 = 2.9999… starts at 0.3, not one empty bin lower
        double start = Math.Floor(min / w + 1e-9) * w;
        if (!double.IsFinite(start)) start = min;           // a width far below the values' size
        if (Quotient(min, start, w) + 1e-9 < 0) start -= w; // a rounding slip in the division
        if (!double.IsFinite(start)) return Empty;
        double span = Quotient(max, start, w);
        int n;
        if (double.IsFinite(span) && Math.Floor(span + 1e-9) + 1 <= MostBins) n = (int)(Math.Floor(span + 1e-9) + 1);
        else
        {
            // a width too fine for the values: widened so they fit in the most bins
            n = MostBins;
            w = (max - start) / (MostBins - 1);
            if (!double.IsFinite(w)) w = max / (MostBins - 1) - start / (MostBins - 1);   // ±1e308: the difference overflows
            if (!(w > 0) || !double.IsFinite(w)) return Empty;
        }
        var counts = new int[n];
        foreach (double x in v) counts[Index(x, start, w, n)]++;
        return new McHistogram(start, w, counts);
    }

    /// <summary>The bin a value falls in: values that a division puts a hair under an edge (0.3 / 0.1 = 2.9999…) count in
    /// the bin that edge opens; the ends are held to the first and last bin.</summary>
    internal static int Index(double x, double start, double width, int bins) =>
        (int)Math.Clamp(Math.Floor(Quotient(x, start, width) + 1e-9), 0, bins - 1);

    /// <summary>(x − start) / width, divided first when the difference overflows (values near ±1e308).</summary>
    static double Quotient(double x, double start, double width)
    {
        double q = (x - start) / width;
        return double.IsFinite(q) ? q : x / width - start / width;
    }

    /// <summary>Round steps: 1, 2, 2.5 or 5 times a power of ten, about <paramref name="count"/> of them in the range.</summary>
    public static double NiceStep(double range, int count)
    {
        if (!(range > 0) || !double.IsFinite(range)) return 1;
        double raw = range / Math.Max(1, count), mag = Math.Pow(10, Math.Floor(Math.Log10(raw))), n = raw / mag;
        return (n <= 1 ? 1 : n <= 2 ? 2 : n <= 2.5 ? 2.5 : n <= 5 ? 5 : 10) * mag;
    }
}

/// <summary>How many samples reach a pressure ceiling. Only samples that ran count: a refused sample
/// or one past what the engine accepts has no pressure, and is neither under nor over (the sheet says so). A sample
/// "reaches" the ceiling at or above it, as GMP's own check marks a load over its limit (<c>MaxPressure &gt;= pMaxZul</c>).</summary>
public static class McCeiling
{
    /// <summary>The samples at or past <paramref name="ceilingBar"/> and the samples that ran. (0, ran) with no ceiling
    /// (0 or less, or not a number).</summary>
    public static (int Past, int Ran) Count(McResult r, double ceilingBar) => Count(r.Pressure, r.Outcome, ceilingBar);

    public static (int Past, int Ran) Count(IReadOnlyList<double> pressureBar, IReadOnlyList<McOutcome> outcome, double ceilingBar)
    {
        int past = 0, ran = 0;
        bool has = ceilingBar > 0 && double.IsFinite(ceilingBar);
        for (int i = 0; i < pressureBar.Count && i < outcome.Count; i++)
        {
            if (outcome[i] != McOutcome.Ran || !double.IsFinite(pressureBar[i])) continue;
            ran++;
            if (has && pressureBar[i] >= ceilingBar) past++;
        }
        return (past, ran);
    }

    /// <summary>The share as a percent, to a tenth; to a hundredth under 1 % and over 99 %, so one sample in 10,000 never
    /// shows as 0 and one short of all never shows as 100 (held at 99.99 when not every sample is past).</summary>
    public static string Percent(int past, int ran)
    {
        if (ran <= 0) return "";
        double pct = 100.0 * past / ran;
        if (past < ran) pct = Math.Min(pct, 99.99);
        return Format.Number(pct, pct > 0 && pct < 1 || pct > 99 && past < ran ? 2 : 1);
    }
}
