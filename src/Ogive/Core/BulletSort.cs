using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>What a lot is sorted and charted by.</summary>
public enum BulletMeasure { Weight, Bto, Bearing, Length }

/// <summary>Sorting a bullet lot by one of the user's own measurements. It is the case
/// sort (<see cref="CaseSort"/>) on bullets: the same suggested width, the same lettered bins (the <see
/// cref="McHistogram"/> bins, made in the shown unit so the edges are round numbers on screen) and the same stats; a
/// sort group is a bin.</summary>
public static class BulletSort
{
    public static double? ValueOf(BulletPiece p, BulletMeasure m) => m switch
    {
        BulletMeasure.Weight => p.WeightKg,
        BulletMeasure.Bto => p.BtoM,
        BulletMeasure.Bearing => p.BearingM,
        _ => p.LengthM,
    };

    /// <summary>The measurement over the lot (base unit); null when no bullet has it. the stats (SD null under two).</summary>
    public static MeasureStats? Stats(IEnumerable<BulletPiece> lot, BulletMeasure m) => CaseSort.Stats(lot.Select(p => ValueOf(p, m)).OfType<double>());

    /// <summary>The lot's bullets that have the measurement, by number, with it in the shown unit.</summary>
    public static IReadOnlyList<SortedCase> Values(IReadOnlyList<BulletPiece> lot, BulletMeasure m, Func<double, double> shown) =>
        lot.Select(p => ValueOf(p, m) is { } b ? new SortedCase(p.No, shown(b)) : new SortedCase(p.No, double.NaN))
            .Where(x => double.IsFinite(x.Value)).ToList();

    /// <summary>The lot's bins in the shown unit (<paramref name="shown"/> turns a base value into it), with the given bin
    /// width or the suggested one, and the bullets of each lettered bin by number. Bullets without the measurement
    /// are left out.</summary>
    public static (McHistogram Bins, IReadOnlyList<CaseBin> Groups) Sort(IReadOnlyList<BulletPiece> lot, BulletMeasure m,
        Func<double, double> shown, double? width = null)
    {
        var measured = Values(lot, m, shown);
        if (width is { } w && !(w > 0 && double.IsFinite(w))) width = null;
        if ((width ?? CaseSort.SuggestWidth(measured.Select(x => x.Value).ToList())) is not { } use) return (McHistogram.Of([]), []);
        return (CaseSort.Histogram(measured, use), CaseSort.Bins(measured, use));
    }

    /// <summary>The lot's means of the lengths a drawing needs (base unit); null where no bullet has the measurement.</summary>
    public static (double? Bto, double? Bearing, double? Length, double? Weight) Means(IEnumerable<BulletPiece> lot)
    {
        var l = lot.ToList();
        return (Stats(l, BulletMeasure.Bto)?.Mean, Stats(l, BulletMeasure.Bearing)?.Mean, Stats(l, BulletMeasure.Length)?.Mean,
            Stats(l, BulletMeasure.Weight)?.Mean);
    }
}
