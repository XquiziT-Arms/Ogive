using Grt.Core;

namespace Ogive.Core;

/// <summary>How sure one charge's numbers are. Shots, mean, SD and ES are GMP's (<see cref="Measurements.Summary"/>,
/// which is GMP's <see cref="ChargeStats"/>), untouched; Ogive adds the standard error of the mean (SD/√n) and a 90 %
/// interval for the SD (chi-square, n−1 degrees of freedom). Base units (m/s); null where there is nothing to say.</summary>
public sealed record ChargeSpread(int Shots, double? MeanMs, double? SdMs, double? EsMs, double? SeMs, double? SdLowMs, double? SdHighMs)
{
    /// <summary>Fewer than <see cref="ShotStats.FewShots"/> shots that count: SD and ES are rough.</summary>
    public bool Few => Shots is > 0 and < ShotStats.FewShots;
}

/// <summary>One charge of a ladder as the trend reads it: its mass (kg), shots that count, mean and the sum of squared
/// deviations about that mean (m/s, (m/s)²). Charges of the same mass are pooled into one.</summary>
public sealed record TrendCharge(double ChargeKg, int Shots, double MeanMs, double SumSquares);

/// <summary>The rise of velocity from one charge to the next: its slope (m/s per kg) and its interval, widened for the
/// number of steps looked at (Bonferroni). Flat: the interval holds zero and lies wholly below the ladder's slope.</summary>
public sealed record TrendStep(double FromKg, double ToKg, double Slope, double Low, double High, bool Flat);

public enum TrendVerdict
{
    /// <summary>Fewer than three different charges with two shots or more.</summary>
    TooFew,
    /// <summary>The ladder's slope interval holds zero or lies below it: the velocity does not rise clearly.</summary>
    NotRising,
    /// <summary>The velocity rises clearly, and no step is flat by the rule.</summary>
    NoFlatSpot,
    /// <summary>At least one flat stretch (<see cref="Trend.Flats"/>).</summary>
    FlatSpot,
}

/// <summary>A measured charge ladder read for a trend: the charges used (two shots or more, a mass), how many were left
/// out, the pooled within-charge SD and its degrees of freedom, the ladder's slope (m/s per kg) with its 90 % interval,
/// each step's slope, and the flat stretches (charge from, charge to, in kg) found by the rule.</summary>
public sealed record Trend(IReadOnlyList<TrendCharge> Charges, int LeftOut, double? PooledSdMs, int Df,
    double? Slope, double? SlopeLow, double? SlopeHigh, IReadOnlyList<TrendStep> Steps,
    IReadOnlyList<(double FromKg, double ToKg)> Flats, TrendVerdict Verdict);

/// <summary>Records and how sure they are: never a suggestion. The method, with formulas, is. GMP has no interval or trend code,
/// so this is Ogive's own; every number it starts from is GMP's.</summary>
public static class ShotStats
{
    /// <summary>The confidence of every interval Ogive shows for measured shots.</summary>
    public const double Level = 0.90;
    /// <summary>Under this many shots a charge gets the plain warning.</summary>
    public const int FewShots = 5;

    /// <summary>The spread of a charge: GMP's shots, mean, SD and ES, with the SE and the SD's 90 % interval.</summary>
    public static ChargeSpread Of(Charge c)
    {
        var m = Measurements.Summary(c);
        double? se = m.SdMs is { } sd ? sd / Math.Sqrt(m.Shots) : null;
        var (lo, hi) = m.SdMs is { } s ? SdInterval(s, m.Shots) : (null, null);
        return new(m.Shots, m.VelocityMs, m.SdMs, m.EsMs, se, lo, hi);
    }

    /// <summary>The interval for the true SD from a sample SD <paramref name="sd"/> of <paramref name="n"/> shots:
    /// [ s·√((n−1)/χ²(1−α/2; n−1)), s·√((n−1)/χ²(α/2; n−1)) ], χ²(p; k) the lower p quantile. Null under 2 shots.</summary>
    public static (double? Low, double? High) SdInterval(double sd, int n, double level = Level)
    {
        if (n < 2 || !(sd >= 0) || double.IsInfinity(sd)) return (null, null);
        int k = n - 1;
        double a = (1 - level) / 2;
        return (sd * Math.Sqrt(k / ChiSquareQuantile(1 - a, k)), sd * Math.Sqrt(k / ChiSquareQuantile(a, k)));
    }

    /// <summary>The velocities that count for a charge, as GMP's <see cref="ChargeStats"/> takes them: not excluded,
    /// a value in the column in use above zero.</summary>
    public static IReadOnlyList<double> Velocities(Charge c) =>
        c.Shots.Where(s => !s.Excluded).Select(c.Velocity).OfType<double>().Where(v => v > 0).ToList();

    /// <summary>The ladder's trend from a sheet's charges. Charges without a mass or under 2 shots are left out (and
    /// counted); charges of the same mass are pooled.</summary>
    public static Trend TrendOf(IEnumerable<Charge> charges, double level = Level)
    {
        var used = new List<(double Kg, IReadOnlyList<double> V)>();
        int leftOut = 0;
        foreach (var c in charges)
        {
            var v = Velocities(c);
            if (v.Count == 0) continue;   // nothing measured: not part of the ladder at all
            if (!(c.MassKg > 0) || v.Count < 2) { leftOut++; continue; }
            used.Add((c.MassKg, v));
        }
        var groups = used.GroupBy(x => Math.Round(x.Kg, 12)).OrderBy(g => g.Key)
            .Select(g =>
            {
                var all = g.SelectMany(x => x.V).ToList();
                double mean = all.Average();
                return new TrendCharge(g.First().Kg, all.Count, mean, all.Sum(x => (x - mean) * (x - mean)));
            }).ToList();
        return Read(groups, leftOut, level);
    }

    /// <summary>The trend of charges already grouped (sorted by charge, each with two shots or more).</summary>
    public static Trend Read(IReadOnlyList<TrendCharge> g, int leftOut = 0, double level = Level)
    {
        int n = g.Sum(x => x.Shots);
        int df = n - g.Count;
        if (g.Count < 3 || df < 1) return new(g, leftOut, null, Math.Max(df, 0), null, null, null, [], [], TrendVerdict.TooFew);
        double sp = Math.Sqrt(g.Sum(x => x.SumSquares) / df);
        double alpha = 1 - level;

        // the ladder's slope: least squares on every shot (= the n-weighted fit of the means), pure-error SE
        double cBar = g.Sum(x => x.Shots * x.ChargeKg) / n, vBar = g.Sum(x => x.Shots * x.MeanMs) / n;
        double sxx = g.Sum(x => x.Shots * (x.ChargeKg - cBar) * (x.ChargeKg - cBar));
        double b = g.Sum(x => x.Shots * (x.ChargeKg - cBar) * (x.MeanMs - vBar)) / sxx;
        double tAll = StudentTQuantile(1 - alpha / 2, df) * sp / Math.Sqrt(sxx);
        double lo = b - tAll, hi = b + tAll;
        bool rising = lo > 0;

        // each step between neighbours, its interval widened for the number of steps (Bonferroni)
        int m = g.Count - 1;
        double tStep = StudentTQuantile(1 - alpha / (2 * m), df);
        var steps = new List<TrendStep>();
        for (int i = 0; i < m; i++)
        {
            var (a, z) = (g[i], g[i + 1]);
            double dc = z.ChargeKg - a.ChargeKg;
            double s = (z.MeanMs - a.MeanMs) / dc;
            double half = tStep * sp * Math.Sqrt(1.0 / a.Shots + 1.0 / z.Shots) / dc;
            bool flat = rising && s - half <= 0 && s + half >= 0 && s + half < b;
            steps.Add(new(a.ChargeKg, z.ChargeKg, s, s - half, s + half, flat));
        }
        var flats = new List<(double, double)>();
        foreach (var st in steps.Where(x => x.Flat))
        {
            if (flats.Count > 0 && flats[^1].Item2 == st.FromKg) flats[^1] = (flats[^1].Item1, st.ToKg);
            else flats.Add((st.FromKg, st.ToKg));
        }
        var verdict = !rising ? TrendVerdict.NotRising : flats.Count > 0 ? TrendVerdict.FlatSpot : TrendVerdict.NoFlatSpot;
        return new(g, leftOut, sp, df, b, lo, hi, steps, flats, verdict);
    }

    // ── distributions ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>ln Γ(x), x &gt; 0 (Lanczos, g = 7, 9 terms; about 15 digits).</summary>
    public static double LogGamma(double x)
    {
        if (x < 0.5) return Math.Log(Math.PI / Math.Sin(Math.PI * x)) - LogGamma(1 - x);
        x -= 1;
        double a = Lanczos[0], t = x + 7.5;
        for (int i = 1; i < 9; i++) a += Lanczos[i] / (x + i);
        return 0.5 * Math.Log(2 * Math.PI) + (x + 0.5) * Math.Log(t) - t + Math.Log(a);
    }

    static readonly double[] Lanczos =
    [
        0.99999999999980993, 676.5203681218851, -1259.1392167224028, 771.32342877765313, -176.61502916214059,
        12.507343278686905, -0.13857109526572012, 9.9843695780195716e-6, 1.5056327351493116e-7,
    ];

    /// <summary>The regularized lower incomplete gamma P(a, x): a series below a+1, a continued fraction above.</summary>
    public static double GammaP(double a, double x)
    {
        if (x <= 0) return 0;
        double lnPre = a * Math.Log(x) - x - LogGamma(a);
        if (x < a + 1)
        {
            double sum = 1 / a, term = sum;
            for (int i = 1; i < 1000; i++)
            {
                term *= x / (a + i);
                sum += term;
                if (Math.Abs(term) < Math.Abs(sum) * 1e-16) break;
            }
            return Math.Min(1, sum * Math.Exp(lnPre));
        }
        // Lentz's continued fraction for Q(a, x)
        const double tiny = 1e-300;
        double bb = x + 1 - a, c = 1 / tiny, d = 1 / bb, h = d;
        for (int i = 1; i < 1000; i++)
        {
            double an = -i * (i - a);
            bb += 2;
            d = an * d + bb; if (Math.Abs(d) < tiny) d = tiny;
            c = bb + an / c; if (Math.Abs(c) < tiny) c = tiny;
            d = 1 / d;
            double del = d * c;
            h *= del;
            if (Math.Abs(del - 1) < 1e-16) break;
        }
        return Math.Max(0, 1 - Math.Exp(lnPre) * h);
    }

    /// <summary>The regularized incomplete beta I_x(a, b) (continued fraction, Numerical Recipes' betacf).</summary>
    public static double BetaI(double a, double b, double x)
    {
        if (x <= 0) return 0;
        if (x >= 1) return 1;
        double front = Math.Exp(LogGamma(a + b) - LogGamma(a) - LogGamma(b) + a * Math.Log(x) + b * Math.Log(1 - x));
        return x < (a + 1) / (a + b + 2) ? front * BetaCf(a, b, x) / a : 1 - front * BetaCf(b, a, 1 - x) / b;
    }

    static double BetaCf(double a, double b, double x)
    {
        const double tiny = 1e-300;
        double qab = a + b, qap = a + 1, qam = a - 1, c = 1, d = 1 - qab * x / qap;
        if (Math.Abs(d) < tiny) d = tiny;
        d = 1 / d;
        double h = d;
        for (int m = 1; m < 1000; m++)
        {
            int m2 = 2 * m;
            double aa = m * (b - m) * x / ((qam + m2) * (a + m2));
            d = 1 + aa * d; if (Math.Abs(d) < tiny) d = tiny;
            c = 1 + aa / c; if (Math.Abs(c) < tiny) c = tiny;
            d = 1 / d; h *= d * c;
            aa = -(a + m) * (qab + m) * x / ((a + m2) * (qap + m2));
            d = 1 + aa * d; if (Math.Abs(d) < tiny) d = tiny;
            c = 1 + aa / c; if (Math.Abs(c) < tiny) c = tiny;
            d = 1 / d;
            double del = d * c;
            h *= del;
            if (Math.Abs(del - 1) < 1e-16) break;
        }
        return h;
    }

    public static double ChiSquareCdf(double x, double k) => GammaP(k / 2, x / 2);

    public static double StudentTCdf(double t, double df)
    {
        double tail = 0.5 * BetaI(df / 2, 0.5, df / (df + t * t));
        return t >= 0 ? 1 - tail : tail;
    }

    /// <summary>The lower p quantile of chi-square with k degrees of freedom (bisection on the CDF).</summary>
    public static double ChiSquareQuantile(double p, double k)
    {
        if (!(p > 0 && p < 1) || !(k > 0)) throw new ArgumentOutOfRangeException(nameof(p));
        double lo = 0, hi = Math.Max(1, k);
        while (ChiSquareCdf(hi, k) < p) hi *= 2;
        return Bisect(x => ChiSquareCdf(x, k), p, lo, hi);
    }

    /// <summary>The lower p quantile of Student's t with df degrees of freedom (bisection on the CDF).</summary>
    public static double StudentTQuantile(double p, double df)
    {
        if (!(p > 0 && p < 1) || !(df > 0)) throw new ArgumentOutOfRangeException(nameof(p));
        if (p == 0.5) return 0;
        if (p < 0.5) return -StudentTQuantile(1 - p, df);
        double hi = 1;
        while (StudentTCdf(hi, df) < p) hi *= 2;
        return Bisect(x => StudentTCdf(x, df), p, 0, hi);
    }

    static double Bisect(Func<double, double> cdf, double p, double lo, double hi)
    {
        for (int i = 0; i < 200 && hi - lo > 1e-14 * Math.Max(1, hi); i++)
        {
            double mid = 0.5 * (lo + hi);
            if (cdf(mid) < p) lo = mid; else hi = mid;
        }
        return 0.5 * (lo + hi);
    }
}
