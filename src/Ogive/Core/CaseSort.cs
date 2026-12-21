using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>What a case is sorted by. Weight is the empty case; capacity is the water it holds as a
/// volume, by the bulk density assistant's own sums (<see cref="BulkDensity.Net"/>, <see cref="BulkDensity.CaseVolume"/>).</summary>
public enum CaseSortBy { Weight, Capacity }

/// <summary>A case and the value it is sorted by (in the unit asked for).</summary>
public readonly record struct SortedCase(int Number, double Value);

/// <summary>A bin of cases: its letter, its range [<see cref="Low"/>, <see cref="High"/>) in the shown unit (the last bin
/// takes its top edge too), and its cases in number order.</summary>
public sealed record CaseBin(string Letter, double Low, double High, IReadOnlyList<int> Cases);

/// <summary>A run of measurements: count, mean, sample standard deviation (null under two), lowest, highest and extreme
/// spread.</summary>
public readonly record struct MeasureStats(int Count, double Mean, double? Sd, double Min, double Max)
{
    public double Spread => Max - Min;
}

/// <summary>Sorting a lot's cases into bins by weight or capacity, from the weights the bulk density
/// assistant kept (<see cref="BrassCases"/>). The bins are worked out from the data: the Freedman–Diaconis width (twice
/// the interquartile range over the cube root of the count; Scott's when the middle half is all one value), rounded to a
/// round step in the shown unit, so a label reads "180.2–180.4 gr"; between <see cref="FewestBins"/> and
/// <see cref="MostBins"/> bins. Pure sums, no Avalonia.</summary>
public static class CaseSort
{
    public const int FewestBins = 2, MostBins = 8;

    /// <summary>The lot's cases (as weighed last) with the value they sort by, in base units (kg; m³); a case without the
    /// weights for it is left out.</summary>
    public static IReadOnlyList<SortedCase> Values(LotCases? lot, CaseSortBy by)
    {
        var list = new List<SortedCase>();
        foreach (var c in BrassCases.Latest(lot))
        {
            double? v = by == CaseSortBy.Weight ? c.EmptyKg
                : BulkDensity.Net(c.EmptyKg, c.WaterKg) is { } water ? BulkDensity.CaseVolume(water) : null;
            if (v is { } x && double.IsFinite(x)) list.Add(new(c.Number, x));
        }
        return list;
    }

    /// <summary>A suggested bin width for values in the shown unit; null with no value. All values the same: a step that
    /// holds them in one bin.</summary>
    public static double? SuggestWidth(IReadOnlyList<double> values)
    {
        var v = values.Where(double.IsFinite).OrderBy(x => x).ToArray();
        if (v.Length == 0) return null;
        double min = v[0], max = v[^1], range = max - min;
        if (!(range > Math.Max(Math.Abs(max), 1e-300) * 1e-12)) return McHistogram.NiceStep(Math.Max(Math.Abs(max) * 1e-3, 1e-9), 1);
        double cube = Math.Cbrt(v.Length);
        double h = 2 * (Quantile(v, 0.75) - Quantile(v, 0.25)) / cube;
        if (!(h > 0)) h = 3.49 * Sd(v) / cube;
        if (!(h > 0) || !double.IsFinite(h)) h = range;
        int k = Math.Clamp((int)Math.Ceiling(range / h), FewestBins, MostBins);
        k = Math.Min(k, Math.Max(1, v.Length));
        // round steps from the count asked, fewer until the bins (started on a whole step) are no more than the most
        for (int want = k; want >= 1; want--)
        {
            double w = McHistogram.NiceStep(range, want);
            if (BinCount(min, max, w) <= MostBins) return w;
        }
        return McHistogram.NiceStep(range, 1) * 2;
    }

    static int BinCount(double min, double max, double w) => McHistogram.Of([min, max], w).Counts.Length;

    /// <summary>The bins of the cases (values in the shown unit) at a width, as <see cref="McHistogram"/> makes them (the
    /// first starts on a whole step); only bins with cases get a letter, A, B, C in order.</summary>
    public static IReadOnlyList<CaseBin> Bins(IReadOnlyList<SortedCase> shown, double width)
    {
        var h = McHistogram.Of(shown.Select(c => c.Value), width);
        if (h.IsEmpty) return [];
        var members = new List<int>[h.Counts.Length];
        foreach (var c in shown.Where(c => double.IsFinite(c.Value)))
            (members[McHistogram.Index(c.Value, h.Start, h.Width, h.Counts.Length)] ??= []).Add(c.Number);
        var bins = new List<CaseBin>();
        for (int i = 0; i < members.Length; i++)
        {
            if (members[i] is not { Count: > 0 } m) continue;
            bins.Add(new CaseBin(Letter(bins.Count), h.Start + i * h.Width, h.Start + (i + 1) * h.Width, m.OrderBy(n => n).ToList()));
        }
        return bins;
    }

    /// <summary>The histogram the bins are drawn from (the same bins).</summary>
    public static McHistogram Histogram(IReadOnlyList<SortedCase> shown, double width) => McHistogram.Of(shown.Select(c => c.Value), width);

    /// <summary>A, B … Z, then AA, AB …</summary>
    public static string Letter(int i)
    {
        string s = "";
        for (i++; i > 0; i = (i - 1) / 26) s = (char)('A' + (i - 1) % 26) + s;
        return s;
    }

    /// <summary>The numbers in a short form: "1–4, 7, 9–10".</summary>
    public static string Ranges(IEnumerable<int> numbers, IFormatProvider culture)
    {
        var n = numbers.Distinct().OrderBy(x => x).ToList();
        var parts = new List<string>();
        for (int i = 0; i < n.Count;)
        {
            int j = i;
            while (j + 1 < n.Count && n[j + 1] == n[j] + 1) j++;
            parts.Add(j == i ? n[i].ToString(culture) : $"{n[i].ToString(culture)}–{n[j].ToString(culture)}");
            i = j + 1;
        }
        return string.Join(", ", parts);
    }

    public static MeasureStats? Stats(IEnumerable<double> values)
    {
        var v = values.Where(double.IsFinite).ToArray();
        if (v.Length == 0) return null;
        return new MeasureStats(v.Length, v.Average(), v.Length >= 2 ? Sd(v) : null, v.Min(), v.Max());
    }

    /// <summary>The sample standard deviation (n − 1); 0 under two values.</summary>
    static double Sd(IReadOnlyList<double> v)
    {
        if (v.Count < 2) return 0;
        double mean = v.Average(), sum = 0;
        foreach (double x in v) sum += (x - mean) * (x - mean);
        return Math.Sqrt(sum / (v.Count - 1));
    }

    /// <summary>A quantile of sorted values, by linear interpolation between ranks.</summary>
    internal static double Quantile(IReadOnlyList<double> sorted, double p)
    {
        if (sorted.Count == 1) return sorted[0];
        double at = p * (sorted.Count - 1);
        int lo = (int)Math.Floor(at), hi = Math.Min(lo + 1, sorted.Count - 1);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (at - lo);
    }
}
