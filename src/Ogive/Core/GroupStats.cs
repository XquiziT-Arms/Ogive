using Grt.Core;

namespace Ogive.Core;

/// <summary>What a group's positions and sizes are in: millimetres (every group has a scale and one shooting distance),
/// milliradians (scaled groups shot at different distances: an angle is what they share) or picture pixels (no scale).</summary>
public enum GroupUnit { Mm, Mil, Px }

/// <summary>One group's hits as plain positions, from GMP's <see cref="ShotGroupStats.Of"/>: right of and up from the
/// picture's top left corner (y turned to point up), in mm when the group has a scale, else in picture pixels. Flyers and
/// the point of aim are left out, as GMP leaves them out; <see cref="Poa"/> is the point of aim when the group has one.</summary>
public sealed record GroupShots(string Sheet, string Group, IReadOnlyList<(double X, double Y)> Hits, (double X, double Y)? Poa,
    bool HasScale, double DistanceM)
{
    public int Count => Hits.Count;

    /// <summary>GMP's own mean radius of the group, about the shot-group window's weighted centre
    /// (<see cref="ShotGroupStats.MeanRadiusPx"/>), in this group's unit (mm with a scale, else pixels); NaN when not
    /// known. Group statistics shows it beside its measured one, which is about the plain average of the hits.</summary>
    public double WindowMeanRadius { get; init; } = double.NaN;

    /// <summary>The factor from this group's own unit to <paramref name="unit"/>: mm to mil divides by the distance in m.</summary>
    public double FactorTo(GroupUnit unit) => unit == GroupUnit.Mil && HasScale && DistanceM > 0 ? 1 / DistanceM : 1;

    public IReadOnlyList<(double X, double Y)> In(GroupUnit unit)
    {
        double k = FactorTo(unit);
        return k == 1 ? Hits : Hits.Select(h => (h.X * k, h.Y * k)).ToList();
    }

    public (double X, double Y)? PoaIn(GroupUnit unit) => Poa is { } p ? (p.X * FactorTo(unit), p.Y * FactorTo(unit)) : null;
}

/// <summary>A figure with its confidence interval (null ends: too few shots for one).</summary>
public readonly record struct Estimate(double Value, double? Low, double? High)
{
    public bool HasInterval => Low.HasValue && High.HasValue;
    public Estimate Times(double k) => new(Value * k, Low * k, High * k);
}

/// <summary>The spread of one group, or of several groups of one load taken together (each about its own centre).
/// <para><see cref="SdX"/> and <see cref="SdY"/>: the sample SD across and up (n − 1; pooled over the groups, N − G),
/// each with its chi-square interval. <see cref="MeanRadius"/>: the mean distance of the hits from their group's
/// arithmetic centre, as measured. <see cref="Sigma"/>: the round-normal model's σ, pooled from both axes,
/// σ̂² = (SSx + SSy) / (2 (N − G)), with its chi-square interval on 2 (N − G) degrees of freedom; the model's long-run
/// mean radius √(π/2)·σ and CEP √(2 ln 2)·σ (half the shots inside it) follow from it with the same interval.</para></summary>
public sealed record GroupSpread(GroupUnit Unit, int Shots, int Groups, int Df, Estimate SdX, Estimate SdY, double MeanRadius,
    Estimate Sigma, Estimate LongRunMeanRadius, Estimate Cep, double LargestEs, double DistanceM)
{
    /// <summary>Fewer shots than <see cref="ShotStats.FewShots"/>: the intervals are wide.</summary>
    public bool Few => Shots < ShotStats.FewShots;
}

/// <summary>Group-size ranges to expect for <see cref="Shots"/> shots: the extreme spread and the mean radius (about the
/// group's own centre), each as the low, middle and high quantile of the level (5, 50 and 95 % at 90 %).</summary>
public sealed record SizeRange(int Shots, double EsLow, double EsMid, double EsHigh, double MrLow, double MrMid, double MrHigh);

/// <summary>Plain statistics of shot groups. The hits are GMP's (<see cref="ShotGroupStats.Of"/>:
/// its picture positions, scale and the hits it counts); the figures here are textbook ones GMP's sheet does not give: SD
/// across and up, the mean radius about the arithmetic centre, the round-normal model's CEP, intervals for each, several
/// groups pooled, and the group sizes to expect for a number of shots. Records and uncertainty only: nothing here names a
/// charge to load.</summary>
public static class GroupStats
{
    /// <summary>√(π/2): the round-normal model's mean radius per σ.</summary>
    public const double MeanRadiusPerSigma = 1.2533141373155003;
    /// <summary>√(2 ln 2): the round-normal model's CEP (median radius) per σ.</summary>
    public const double CepPerSigma = 1.1774100225154747;
    /// <summary>The most shots the size ranges are drawn for.</summary>
    public const int MaxShots = 50;
    /// <summary>The draws behind each size range.</summary>
    public const int Runs = 20000;
    public const ulong Seed = 0x0617_7E57_5EEDUL;

    /// <summary>The group's hits from GMP's statistics; null when GMP has none (no picture or no hit).</summary>
    public static GroupShots? ShotsOf(string sheetTitle, ShotGroupSheet sheet, ShotGroup g)
    {
        if (ShotGroupStats.Of(sheet, g) is not { } st) return null;
        bool scale = st.MmPerPixel > 0 && double.IsFinite(st.MmPerPixel);
        double k = scale ? st.MmPerPixel : 1;
        var hits = st.Hits.Where(h => double.IsFinite(h.X) && double.IsFinite(h.Y)).Select(h => (h.X * k, -h.Y * k)).ToList();
        if (hits.Count == 0) return null;
        (double, double)? poa = st.PoaPx is { } p && double.IsFinite(p.X) && double.IsFinite(p.Y) ? (p.X * k, -p.Y * k) : null;
        double dist = double.IsFinite(sheet.ShootDistanceM) && sheet.ShootDistanceM > 0 ? sheet.ShootDistanceM : 0;
        double window = st.MeanRadiusPx * k;
        return new GroupShots(sheetTitle, g.Name, hits, poa, scale, dist) { WindowMeanRadius = double.IsFinite(window) ? window : double.NaN };
    }

    /// <summary>The groups that can be taken together and the unit they share: the scaled ones when any group has a scale
    /// (in mm when they share one distance, else in mil, when every one has a distance), else all of them in pixels.</summary>
    public static (IReadOnlyList<GroupShots> Used, GroupUnit Unit, int LeftOut) Usable(IReadOnlyList<GroupShots> groups)
    {
        var withHits = groups.Where(g => g.Count > 0).ToList();
        var scaled = withHits.Where(g => g.HasScale).ToList();
        if (scaled.Count == 0) return (withHits, GroupUnit.Px, groups.Count - withHits.Count);
        var dists = scaled.Select(g => g.DistanceM).Distinct().ToList();
        if (dists.Count == 1) return (scaled, GroupUnit.Mm, groups.Count - scaled.Count);
        var far = scaled.Where(g => g.DistanceM > 0).ToList();
        return (far, GroupUnit.Mil, groups.Count - far.Count);
    }

    /// <summary>The spread of the groups taken together (see <see cref="Usable"/>), each about its own centre; null without
    /// a shot.</summary>
    public static GroupSpread? Of(IReadOnlyList<GroupShots> groups, double level = ShotStats.Level)
    {
        var (used, unit, _) = Usable(groups);
        if (used.Count == 0) return null;
        int n = 0;
        double ssx = 0, ssy = 0, radii = 0, es = 0;
        foreach (var g in used)
        {
            var h = g.In(unit);
            double cx = h.Average(p => p.X), cy = h.Average(p => p.Y);
            foreach (var (x, y) in h)
            {
                ssx += (x - cx) * (x - cx);
                ssy += (y - cy) * (y - cy);
                radii += Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
            }
            es = Math.Max(es, Extreme(h));
            n += h.Count;
        }
        int axisDf = n - used.Count, df = 2 * axisDf;
        Estimate Axis(double ss)
        {
            if (axisDf < 1) return new(0, null, null);
            double sd = Math.Sqrt(ss / axisDf);
            var (lo, hi) = ShotStats.SdInterval(sd, axisDf + 1, level);
            return new(sd, lo, hi);
        }
        Estimate sigma = new(0, null, null);
        if (df >= 1)
        {
            double s = Math.Sqrt((ssx + ssy) / df);
            var (lo, hi) = ShotStats.SdInterval(s, df + 1, level);
            sigma = new(s, lo, hi);
        }
        double distance = unit == GroupUnit.Mm ? used[0].DistanceM : 0;
        return new GroupSpread(unit, n, used.Count, df, Axis(ssx), Axis(ssy), radii / n, sigma,
            sigma.Times(MeanRadiusPerSigma), sigma.Times(CepPerSigma), es, distance);
    }

    /// <summary>The largest distance between two hits.</summary>
    public static double Extreme(IReadOnlyList<(double X, double Y)> h)
    {
        double es = 0;
        for (int i = 0; i < h.Count; i++)
            for (int j = i + 1; j < h.Count; j++)
                es = Math.Max(es, Math.Sqrt((h[i].X - h[j].X) * (h[i].X - h[j].X) + (h[i].Y - h[j].Y) * (h[i].Y - h[j].Y)));
        return es;
    }

    /// <summary>The group sizes to expect for <paramref name="shots"/> shots from a round-normal spread of σ
    /// <paramref name="sigma"/>, drawn <paramref name="runs"/> times with a fixed seed (the same answer every time).
    /// With <paramref name="df"/> (σ estimated from that many degrees of freedom) each draw first draws σ from its
    /// uncertainty, σ·√(df/χ²_df), so the ranges carry how little the groups so far tell; without it σ is taken as known.
    /// Null for fewer than 2 or more than <see cref="MaxShots"/> shots, or no spread.</summary>
    public static SizeRange? Expected(double sigma, int? df, int shots, double level = ShotStats.Level, int runs = Runs, ulong seed = Seed)
    {
        if (shots < 2 || shots > MaxShots || !(sigma > 0) || !double.IsFinite(sigma) || runs < 10) return null;
        if (df is { } k && k < 1) return null;
        var rng = new Draws(seed);
        var es = new double[runs];
        var mr = new double[runs];
        var x = new double[shots];
        var y = new double[shots];
        for (int r = 0; r < runs; r++)
        {
            double s = df is { } d ? sigma * Math.Sqrt(d / rng.ChiSquare(d)) : sigma;
            double cx = 0, cy = 0;
            for (int i = 0; i < shots; i++)
            {
                x[i] = s * rng.Normal();
                y[i] = s * rng.Normal();
                cx += x[i];
                cy += y[i];
            }
            cx /= shots;
            cy /= shots;
            double big = 0, sum = 0;
            for (int i = 0; i < shots; i++)
            {
                sum += Math.Sqrt((x[i] - cx) * (x[i] - cx) + (y[i] - cy) * (y[i] - cy));
                for (int j = i + 1; j < shots; j++)
                {
                    double d2 = (x[i] - x[j]) * (x[i] - x[j]) + (y[i] - y[j]) * (y[i] - y[j]);
                    if (d2 > big) big = d2;
                }
            }
            es[r] = Math.Sqrt(big);
            mr[r] = sum / shots;
        }
        Array.Sort(es);
        Array.Sort(mr);
        double a = (1 - level) / 2;
        return new SizeRange(shots, Quantile(es, a), Quantile(es, 0.5), Quantile(es, 1 - a),
            Quantile(mr, a), Quantile(mr, 0.5), Quantile(mr, 1 - a));
    }

    /// <summary>The p quantile of sorted values, between neighbours.</summary>
    public static double Quantile(double[] sorted, double p)
    {
        if (sorted.Length == 0) return double.NaN;
        double at = Math.Clamp(p, 0, 1) * (sorted.Length - 1);
        int i = (int)Math.Floor(at);
        if (i >= sorted.Length - 1) return sorted[^1];
        return sorted[i] + (at - i) * (sorted[i + 1] - sorted[i]);
    }

    /// <summary>A small seeded random source of its own (SplitMix64; Box–Muller normals; Marsaglia–Tsang gammas), so the
    /// ranges are the same on every machine and every run.</summary>
    internal sealed class Draws(ulong seed)
    {
        ulong _state = seed;
        double? _spare;

        public ulong Next()
        {
            ulong z = _state += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>Uniform on (0, 1): never 0, never 1.</summary>
        public double Uniform() => ((Next() >> 11) + 0.5) / (1UL << 53);

        public double Normal()
        {
            if (_spare is { } s) { _spare = null; return s; }
            double r = Math.Sqrt(-2 * Math.Log(Uniform())), t = 2 * Math.PI * Uniform();
            _spare = r * Math.Sin(t);
            return r * Math.Cos(t);
        }

        /// <summary>Gamma of shape <paramref name="a"/>, scale 1.</summary>
        public double Gamma(double a)
        {
            if (a < 1) return Gamma(a + 1) * Math.Pow(Uniform(), 1 / a);
            double d = a - 1.0 / 3, c = 1 / Math.Sqrt(9 * d);
            while (true)
            {
                double z, v;
                do { z = Normal(); v = 1 + c * z; } while (v <= 0);
                v = v * v * v;
                double u = Uniform();
                if (u < 1 - 0.0331 * z * z * z * z || Math.Log(u) < 0.5 * z * z + d * (1 - v + Math.Log(v))) return d * v;
            }
        }

        public double ChiSquare(double k) => 2 * Gamma(k / 2);
    }
}
