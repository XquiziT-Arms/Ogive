using Grt.Core;
using Ogive.Core;
using Xunit;

namespace Ogive.Tests;

/// <summary>The flat-spot read checked against a reference calculation written apart from it. The
/// reference works from the raw shots (no means, no weights): plain least squares on every shot of a stretch, the pooled
/// SD from each charge's own sum of squares, and its own Student t quantile (Simpson's rule on the t density, the gamma
/// ratio by its exact recursion, then bisection). Every ladder here is MADE UP for the test.</summary>
public sealed class Round71FlatReferenceTests
{
    const double Gr = 6.479891e-5;   // kg per grain

    static Charge Of(double grains, double mean, params double[] offsets) =>
        new("", grains * Gr, "", false, offsets.Select(o => new Shot("", mean + o, 0, "")).ToList());

    static readonly double[] Eight = [-4, -2, -1, 0, 0, 1, 2, 4];
    static readonly double[] Ten = [-3, -2, -1.5, -1, 0, 0, 1, 1.5, 2, 3];

    /// <summary>Six charges, 40.0 to 42.0 gr, eight shots each, a stretch in the middle where the means barely move.</summary>
    static List<Charge> Flat() =>
    [
        Of(40.0, 800, Eight), Of(40.4, 815, Eight), Of(40.8, 830, Eight), Of(41.2, 831, Eight), Of(41.6, 832, Eight), Of(42.0, 847, Eight),
    ];

    /// <summary>The same means, two shots each, ten m/s apart: too few to tell anything.</summary>
    static List<Charge> Thin() =>
    [
        Of(40.0, 800, -5, 5), Of(40.4, 815, -5, 5), Of(40.8, 830, -5, 5), Of(41.2, 831, -5, 5), Of(41.6, 832, -5, 5), Of(42.0, 847, -5, 5),
    ];

    /// <summary>An even rise, 15 m/s per step, ten shots each: no stretch rises less.</summary>
    static List<Charge> Even() => Enumerable.Range(0, 6).Select(i => Of(40 + 0.4 * i, 800 + 15 * i, Ten)).ToList();

    /// <summary>The velocity stays where it is.</summary>
    static List<Charge> Level() => Enumerable.Range(0, 5).Select(i => Of(40 + 0.4 * i, 800 + (i % 2 == 0 ? 1 : -1), Eight)).ToList();

    /// <summary>Uneven shot counts, one charge left out (one shot), one with an excluded shot: the counts and weights differ.</summary>
    static List<Charge> Uneven() =>
    [
        Of(40.0, 800, -3, 0, 3), Of(40.3, 812, -4, -1, 1, 4, 0), Of(40.6, 823, -2, 2), new("", 40.8 * Gr, "", false, [new Shot("", 830, 0, "")]),
        Of(40.9, 826, -3, -1, 0, 1, 3, 2), Of(41.2, 829, -2, 0, 2, 1),
        new("", 41.5 * Gr, "", false, [new("", 845, 0, ""), new("", 842, 0, ""), new("", 847, 0, ""), new("", 999, 0, "", Excluded: true)]),
    ];

    public static IEnumerable<TheoryDataRow<string>> Ladders() => ["flat", "thin", "even", "level", "uneven"];

    static List<Charge> Ladder(string name) => name switch
    {
        "flat" => Flat(), "thin" => Thin(), "even" => Even(), "level" => Level(), _ => Uneven(),
    };

    // ── the reference ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Γ((ν+1)/2)/Γ(ν/2) for a whole ν: 1/√π and √π/2 for ν = 1, 2, then R(ν+2) = R(ν)·(ν+1)/ν.</summary>
    static double GammaRatio(int nu)
    {
        double r = nu % 2 == 1 ? 1 / Math.Sqrt(Math.PI) : Math.Sqrt(Math.PI) / 2;
        for (int v = nu % 2 == 1 ? 1 : 2; v < nu; v += 2) r *= (v + 1.0) / v;
        return r;
    }

    /// <summary>The t density's integral from 0 to x by Simpson's rule, plus ½.</summary>
    static double TCdf(double x, int nu)
    {
        double c = GammaRatio(nu) / Math.Sqrt(nu * Math.PI);
        double F(double t) => c * Math.Pow(1 + t * t / nu, -(nu + 1) / 2.0);
        const int n = 20000;
        double h = x / n, sum = F(0) + F(x);
        for (int i = 1; i < n; i++) sum += F(i * h) * (i % 2 == 1 ? 4 : 2);
        return 0.5 + sum * h / 3;
    }

    static double TQuantile(double p, int nu)
    {
        double lo = 0, hi = 2000;
        for (int i = 0; i < 200 && hi - lo > 1e-13; i++)
        {
            double mid = (lo + hi) / 2;
            if (TCdf(mid, nu) < p) lo = mid; else hi = mid;
        }
        return (lo + hi) / 2;
    }

    /// <summary>A stretch as the reference reads it: plain least squares on every shot of charges i..j.</summary>
    static (double Slope, double Sxx) Ols(IReadOnlyList<(double Kg, double[] V)> g, int i, int j)
    {
        var pts = g.Skip(i).Take(j - i + 1).SelectMany(c => c.V.Select(v => (c.Kg, v))).ToList();
        double cBar = pts.Average(p => p.Kg), vBar = pts.Average(p => p.v);
        double sxx = pts.Sum(p => (p.Kg - cBar) * (p.Kg - cBar)), sxy = pts.Sum(p => (p.Kg - cBar) * (p.v - vBar));
        return (sxy / sxx, sxx);
    }

    sealed record Ref(double Sp, int Df, double B, bool Rising, List<(int I, int J, double Slope, double Half, bool Told)> Windows,
        List<double> MeanHalves);

    static Ref Reference(IEnumerable<Charge> charges, double level = 0.90)
    {
        var g = charges
            .Select(c => (Kg: c.MassKg, V: c.Shots.Where(s => !s.Excluded && s.VelocityMs > 0).Select(s => s.VelocityMs).ToArray()))
            .Where(c => c.Kg > 0 && c.V.Length >= 2)
            .GroupBy(c => c.Kg).Select(x => (Kg: x.Key, V: x.SelectMany(y => y.V).ToArray()))
            .OrderBy(c => c.Kg).ToList();
        int n = g.Sum(c => c.V.Length), df = n - g.Count;
        double ss = g.Sum(c => { double m = c.V.Average(); return c.V.Sum(v => (v - m) * (v - m)); });
        double sp = Math.Sqrt(ss / df), alpha = 1 - level;
        var (b, sxxAll) = Ols(g, 0, g.Count - 1);
        bool rising = b - TQuantile(1 - alpha / 2, df) * sp / Math.Sqrt(sxxAll) > 0;
        int k = g.Count * (g.Count - 1) / 2;
        double tw = TQuantile(1 - alpha / (2 * k), df), tm = TQuantile(1 - alpha / 2, df);
        var windows = new List<(int, int, double, double, bool)>();
        for (int i = 0; i < g.Count; i++)
            for (int j = i + 1; j < g.Count; j++)
            {
                var (s, sxx) = Ols(g, i, j);
                double half = tw * sp / Math.Sqrt(sxx);
                windows.Add((i, j, s, half, rising && s + half < b));
            }
        return new(sp, df, b, rising, windows, g.Select(c => tm * sp / Math.Sqrt(c.V.Length)).ToList());
    }

    static void Close(double expected, double actual, double rel = 1e-9, string what = "")
    {
        double tol = rel * Math.Max(1, Math.Abs(expected));
        Assert.True(Math.Abs(expected - actual) <= tol, $"{what}: expected {expected:R}, got {actual:R}");
    }

    // ── checks ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_reference_t_quantile_matches_the_printed_table_and_Ogives()
    {
        Assert.Equal(6.314, TQuantile(0.95, 1), 3);
        Assert.Equal(2.447, TQuantile(0.975, 6), 3);
        Assert.Equal(1.697, TQuantile(0.95, 30), 3);
        foreach (int nu in new[] { 1, 2, 5, 12, 42, 60 })
            foreach (double p in new[] { 0.95, 0.99, 0.9967, 0.9995 })
                Close(TQuantile(p, nu), ShotStats.StudentTQuantile(p, nu), 1e-7, $"t({p}; {nu})");
    }

    [Theory, MemberData(nameof(Ladders))]
    public void Every_stretch_matches_the_reference(string name)
    {
        var charges = Ladder(name);
        var read = FlatSpotStats.Of(charges);
        var r = Reference(charges);
        Close(r.Sp, read.Trend.PooledSdMs!.Value, 1e-12, "pooled SD");
        Assert.Equal(r.Df, read.Trend.Df);
        Close(r.B, read.Trend.Slope!.Value, 1e-9, "ladder slope");
        Assert.Equal(r.Windows.Count, read.Windows);
        Assert.Equal(r.MeanHalves.Count, read.MeanHalfMs.Count);
        for (int i = 0; i < r.MeanHalves.Count; i++) Close(r.MeanHalves[i], read.MeanHalfMs[i], 1e-7, $"charge {i} half");
        // the steps are the one-step stretches
        var steps = r.Windows.Where(w => w.J == w.I + 1).ToList();
        Assert.Equal(steps.Count, read.Steps.Count);
        for (int a = 0; a < steps.Count; a++)
        {
            Close(steps[a].Slope, read.Steps[a].Slope, 1e-9, $"step {a} slope");
            Close(steps[a].Half, read.Steps[a].Half, 1e-7, $"step {a} half");
            Assert.Equal(steps[a].Told, read.Steps[a].Told);
        }
        // every stretch the read marks is one the reference tells apart, with the same slope and half width, and no two share a step
        foreach (var w in read.Stretches)
        {
            var x = r.Windows.Single(v => v.I == w.From && v.J == w.To);
            Assert.True(x.Told, $"{w.From}..{w.To}");
            Close(x.Slope, w.Slope, 1e-9, "stretch slope");
            Close(x.Half, w.Half, 1e-7, "stretch half");
        }
        for (int a = 1; a < read.Stretches.Count; a++) Assert.True(read.Stretches[a - 1].To <= read.Stretches[a].From);
        // and every stretch the reference tells apart is inside or overlaps one the read marks (none is lost)
        foreach (var x in r.Windows.Where(v => v.Told))
            Assert.Contains(read.Stretches, w => w.From < x.J && x.I < w.To);
    }

    [Fact]
    public void The_made_up_ladders_read_as_worked_out()
    {
        var flat = FlatSpotStats.Of(Flat());
        Assert.Equal(FlatVerdict.Found, flat.Verdict);
        var s = Assert.Single(flat.Stretches);
        Assert.Equal((2, 4), (s.From, s.To));                       // 40.8 to 41.6 gr: 830, 831, 832 m/s
        Assert.Equal(40.8 * Gr, s.FromKg, 15);
        Assert.Equal(1.0 / (0.4 * Gr), s.Slope, 6);                   // 1 m/s per 0.4 gr, worked by hand
        Assert.False(flat.Thin);
        Assert.Equal(2, flat.Least!.From);                            // the first of the two 1 m/s steps

        var thin = FlatSpotStats.Of(Thin());
        Assert.True(thin.Thin);
        Assert.Empty(thin.Stretches);
        Assert.Contains(thin.Verdict, new[] { FlatVerdict.CantTell, FlatVerdict.NotRising });

        var even = FlatSpotStats.Of(Even());
        Assert.Equal(FlatVerdict.NoneLess, even.Verdict);
        Assert.Empty(even.Stretches);
        Assert.False(even.Thin);

        var level = FlatSpotStats.Of(Level());
        Assert.Equal(FlatVerdict.NotRising, level.Verdict);
        Assert.Empty(level.Stretches);

        var two = FlatSpotStats.Of([Of(40, 800, Eight), Of(40.4, 815, Eight)]);
        Assert.Equal(FlatVerdict.TooFew, two.Verdict);
        Assert.True(two.Thin);

        var uneven = FlatSpotStats.Of(Uneven());
        Assert.Equal(1, uneven.Trend.LeftOut);
        Assert.Equal(6, uneven.Charges.Count);
    }

    [Fact]
    public void Adding_shots_narrows_every_interval_and_can_only_tell_more()
    {
        // the thin ladder's means with eight shots each at the same spread as Flat: the read goes from "can't tell" to a stretch
        Assert.True(FlatSpotStats.Of(Thin()).Thin);
        var more = FlatSpotStats.Of(Flat());
        Assert.True(more.Steps.Zip(FlatSpotStats.Of(Thin()).Steps).All(p => p.First.Half < p.Second.Half));
        Assert.NotEmpty(more.Stretches);
    }

    [Fact]
    public void A_wider_spread_never_tells_more()
    {
        // the flat ladder's shots spread three times as far: the intervals triple and fewer stretches (or none) are told
        var wide = Flat().Select(c => c with { Shots = c.Shots.Select(s => s with { VelocityMs = c.Shots.Average(x => x.VelocityMs) + 3 * (s.VelocityMs - c.Shots.Average(x => x.VelocityMs)) }).ToList() }).ToList();
        var a = FlatSpotStats.Of(Flat());
        var b = FlatSpotStats.Of(wide);
        for (int i = 0; i < a.Steps.Count; i++) Close(3 * a.Steps[i].Half, b.Steps[i].Half, 1e-9, "tripled");
        Assert.True(b.Steps.Count(w => w.Told) <= a.Steps.Count(w => w.Told));
    }
}
