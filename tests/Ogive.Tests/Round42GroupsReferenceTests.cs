using Ogive.Core;
using Xunit;
using Stats = Ogive.Core.GroupStats;

namespace Ogive.Tests;

/// <summary>The group statistics checked against reference values worked out apart from Ogive's
/// own code: hand-worked sums, chi-square and Student t quantiles from printed tables, and the closed forms of the
/// Rayleigh and F distributions for the size ranges of two-shot groups.</summary>
public class Round42GroupsReferenceTests
{
    // printed-table quantiles (lower p)
    const double Chi3_05 = 0.3518463, Chi3_95 = 7.8147279;
    const double Chi5_05 = 1.1454762, Chi5_95 = 11.0704977;
    const double Chi6_05 = 1.6353829, Chi6_95 = 12.5915872;
    const double Chi10_05 = 3.9402991, Chi10_95 = 18.3070381;
    const double T6_95 = 1.9431803;

    static GroupShots G(string name, double distanceM, params (double X, double Y)[] hits) =>
        new("S", name, hits, null, true, distanceM);

    // a rectangle 4 × 3 mm: centre (2, 1.5), every hit 2.5 mm from it, the diagonal 5 mm
    static readonly (double, double)[] Box = [(0, 0), (4, 0), (0, 3), (4, 3)];

    [Fact]
    public void One_group_gives_the_hand_worked_SDs_mean_radius_CEP_and_their_chi_square_intervals()
    {
        var sp = Stats.Of([G("A", 100, Box)])!;
        Assert.Equal((GroupUnit.Mm, 4, 1, 6, 100.0), (sp.Unit, sp.Shots, sp.Groups, sp.Df, sp.DistanceM));
        double sdx = Math.Sqrt(16.0 / 3), sdy = Math.Sqrt(9.0 / 3), sigma = Math.Sqrt(25.0 / 6);
        Assert.Equal(sdx, sp.SdX.Value, 12);
        Assert.Equal(sdy, sp.SdY.Value, 12);
        Assert.Equal(sdx * Math.Sqrt(3 / Chi3_95), sp.SdX.Low!.Value, 5);
        Assert.Equal(sdx * Math.Sqrt(3 / Chi3_05), sp.SdX.High!.Value, 5);
        Assert.Equal(sdy * Math.Sqrt(3 / Chi3_95), sp.SdY.Low!.Value, 5);
        Assert.Equal(sdy * Math.Sqrt(3 / Chi3_05), sp.SdY.High!.Value, 5);
        Assert.Equal(2.5, sp.MeanRadius, 12);
        Assert.Equal(5.0, sp.LargestEs, 12);
        Assert.Equal(sigma, sp.Sigma.Value, 12);
        Assert.Equal(sigma * Math.Sqrt(6 / Chi6_95), sp.Sigma.Low!.Value, 5);
        Assert.Equal(sigma * Math.Sqrt(6 / Chi6_05), sp.Sigma.High!.Value, 5);
        // the round-normal model: mean radius σ√(π/2), CEP (the median radius) σ√(2 ln 2)
        Assert.Equal(sigma * Math.Sqrt(Math.PI / 2), sp.LongRunMeanRadius.Value, 12);
        Assert.Equal(sigma * Math.Sqrt(2 * Math.Log(2)), sp.Cep.Value, 12);
        Assert.Equal(sigma * Math.Sqrt(2 * Math.Log(2)) * Math.Sqrt(6 / Chi6_05), sp.Cep.High!.Value, 5);
        Assert.True(sp.Few);
    }

    [Fact]
    public void Groups_taken_together_pool_about_each_groups_own_centre()
    {
        // B is shot far away (another point of aim): centre (101, 101), ss x 2, ss y 6
        var b = G("B", 100, (100, 100), (102, 100), (101, 103));
        var sp = Stats.Of([G("A", 100, Box), b])!;
        Assert.Equal((7, 2, 10), (sp.Shots, sp.Groups, sp.Df));
        Assert.Equal(Math.Sqrt(18.0 / 5), sp.SdX.Value, 12);
        Assert.Equal(Math.Sqrt(15.0 / 5), sp.SdY.Value, 12);
        Assert.Equal(Math.Sqrt(18.0 / 5) * Math.Sqrt(5 / Chi5_95), sp.SdX.Low!.Value, 5);
        Assert.Equal(Math.Sqrt(15.0 / 5) * Math.Sqrt(5 / Chi5_05), sp.SdY.High!.Value, 5);
        double sigma = Math.Sqrt(33.0 / 10);
        Assert.Equal(sigma, sp.Sigma.Value, 12);
        Assert.Equal(sigma * Math.Sqrt(10 / Chi10_95), sp.Sigma.Low!.Value, 5);
        Assert.Equal(sigma * Math.Sqrt(10 / Chi10_05), sp.Sigma.High!.Value, 5);
        Assert.Equal((10 + 2 * Math.Sqrt(2) + 2) / 7, sp.MeanRadius, 12);
        Assert.Equal(5.0, sp.LargestEs, 12);   // A's diagonal; B's widest is √10
        // moving a group changes nothing: each is measured from its own centre
        var moved = Stats.Of([G("A", 100, Box), b with { Hits = b.Hits.Select(h => (h.X - 500, h.Y + 77)).ToList() }])!;
        Assert.Equal(sp.Sigma.Value, moved.Sigma.Value, 12);
        Assert.Equal(sp.MeanRadius, moved.MeanRadius, 12);
    }

    [Fact]
    public void Groups_at_different_distances_are_taken_as_angles_in_mil()
    {
        // the same 4 × 3 mm box at 100 m and at 200 m: 0.04 × 0.03 and 0.02 × 0.015 mil
        var sp = Stats.Of([G("A", 100, Box), G("B", 200, Box)])!;
        Assert.Equal(GroupUnit.Mil, sp.Unit);
        Assert.Equal(0.0, sp.DistanceM);
        double ssx = 16 / 1e4 + 16 / 4e4, ssy = 9 / 1e4 + 9 / 4e4;
        Assert.Equal(Math.Sqrt(ssx / 6), sp.SdX.Value, 12);
        Assert.Equal(Math.Sqrt(ssy / 6), sp.SdY.Value, 12);
        Assert.Equal(0.05, sp.LargestEs, 12);
        // one without a distance is left out; one without a scale is left out while others have one
        var (used, unit, left) = Stats.Usable([G("A", 100, Box), G("B", 200, Box), G("C", 0, Box), new GroupShots("S", "D", Box, null, false, 100)]);
        Assert.Equal((GroupUnit.Mil, 2, 2), (unit, used.Count, left));
        var (pxUsed, pxUnit, pxLeft) = Stats.Usable([new GroupShots("S", "D", Box, null, false, 100), new GroupShots("S", "E", Box, null, false, 0)]);
        Assert.Equal((GroupUnit.Px, 2, 0), (pxUnit, pxUsed.Count, pxLeft));
    }

    [Fact]
    public void Single_shots_give_no_spread_and_no_interval()
    {
        var sp = Stats.Of([G("A", 100, (1, 1)), G("B", 100, (5, 5))])!;
        Assert.Equal(0, sp.Df);
        Assert.False(sp.SdX.HasInterval);
        Assert.False(sp.Sigma.HasInterval);
        Assert.Equal(0.0, sp.MeanRadius);
        Assert.Null(Stats.Of([]));
        Assert.Null(Stats.Expected(1, 0, 5));
        Assert.Null(Stats.Expected(1, null, 1));
        Assert.Null(Stats.Expected(1, null, Stats.MaxShots + 1));
        Assert.Null(Stats.Expected(double.NaN, null, 5));
    }

    [Fact]
    public void Two_shot_groups_with_a_known_spread_follow_the_Rayleigh_law()
    {
        // two hits from a round normal of σ: their distance is Rayleigh with scale σ√2, so its p quantile is 2σ√(−ln(1−p));
        // each hit lies half of it from the centre, so the mean radius is half
        const double sigma = 1.7;
        var r = Stats.Expected(sigma, null, 2)!;
        double Q(double p) => 2 * sigma * Math.Sqrt(-Math.Log(1 - p));
        Assert.Equal(1, r.EsLow / Q(0.05), 0.05);
        Assert.Equal(1, r.EsMid / Q(0.5), 0.02);
        Assert.Equal(1, r.EsHigh / Q(0.95), 0.02);
        Assert.Equal(r.EsLow / 2, r.MrLow, 9);
        Assert.Equal(r.EsMid / 2, r.MrMid, 9);
        Assert.Equal(r.EsHigh / 2, r.MrHigh, 9);
    }

    [Fact]
    public void Two_shot_groups_with_a_spread_from_few_shots_follow_the_F_law()
    {
        // σ drawn as s·√(ν/χ²_ν): the squared distance over 4s² is then χ²₂/2 ÷ χ²_ν/ν, an F(2, ν), whose quantile is
        // (ν/2)((1−p)^(−2/ν) − 1); the distance's quantile is 2s√(that)
        const double s = 1.0;
        const int nu = 4;
        var r = Stats.Expected(s, nu, 2)!;
        double Q(double p) => 2 * s * Math.Sqrt(nu / 2.0 * (Math.Pow(1 - p, -2.0 / nu) - 1));
        Assert.Equal(1, r.EsLow / Q(0.05), 0.05);
        Assert.Equal(1, r.EsMid / Q(0.5), 0.02);
        Assert.Equal(1, r.EsHigh / Q(0.95), 0.04);
        // the uncertainty in σ widens the range against the known-σ one
        var known = Stats.Expected(s, null, 2)!;
        Assert.True(r.EsHigh > known.EsHigh * 1.2);
    }

    [Fact]
    public void Size_ranges_are_the_same_every_time_and_grow_with_the_shots()
    {
        var a = Stats.Expected(2, 8, 5)!;
        Assert.Equal(a, Stats.Expected(2, 8, 5));
        var b = Stats.Expected(2, 8, 10)!;
        Assert.True(b.EsMid > a.EsMid);
        Assert.True(a.EsLow < a.EsMid && a.EsMid < a.EsHigh);
        Assert.True(a.MrLow < a.MrMid && a.MrMid < a.MrHigh);
        // with σ known and many shots the mean radius settles near σ√(1−1/N)·√(π/2)
        var big = Stats.Expected(1, null, 50)!;
        Assert.Equal(Math.Sqrt(1 - 1 / 50.0) * Math.Sqrt(Math.PI / 2), big.MrMid, 0.03);
    }

    [Fact]
    public void The_random_source_draws_uniforms_normals_and_chi_squares_with_the_right_moments()
    {
        var d = new Stats.Draws(42);
        const int n = 200000;
        double su = 0, sn = 0, sn2 = 0;
        for (int i = 0; i < n; i++)
        {
            double u = d.Uniform();
            Assert.InRange(u, double.Epsilon, 1 - 1e-17);
            su += u;
            double z = d.Normal();
            sn += z;
            sn2 += z * z;
        }
        Assert.Equal(0.5, su / n, 0.005);
        Assert.Equal(0, sn / n, 0.01);
        Assert.Equal(1, sn2 / n, 0.015);
        foreach (double k in new[] { 0.6, 3, 10 })
        {
            double s = 0, s2 = 0;
            for (int i = 0; i < n; i++) { double c = d.ChiSquare(k); s += c; s2 += c * c; }
            double mean = s / n, var = s2 / n - mean * mean;
            Assert.Equal(1, mean / k, 0.02);           // mean k
            Assert.Equal(1, var / (2 * k), 0.05);      // variance 2k
        }
    }

    [Fact]
    public void The_ladders_points_of_impact_carry_pooled_t_half_widths()
    {
        // two steps of four hits, each a 2 × 2 square: pooled over 8 − 2 = 6 degrees of freedom, SD √(8/6) on each axis
        var lo = new GroupShots("L", "lo", [(0, 0), (2, 0), (0, 2), (2, 2)], (1, 0), true, 100);
        var hi = new GroupShots("L", "hi", [(10, 5), (12, 5), (10, 7), (12, 7)], (1, 0), true, 100);
        var read = GroupLadder.Of([new GroupStep(0.0026, lo), new GroupStep(0.0025, hi)])!;
        Assert.True(read.FromPoa);
        Assert.Equal(6, read.Df);
        double sd = Math.Sqrt(8.0 / 6);
        Assert.Equal(sd, read.SdX!.Value, 12);
        Assert.Equal(sd, read.SdY!.Value, 12);
        Assert.Equal(["hi", "lo"], read.Rows.Select(r => r.Group));   // by charge
        var first = read.Rows[0];
        Assert.Equal((10.0, 6.0), (first.Right, first.Up));
        Assert.Equal(sd * T6_95 / 2, first.RightHalf!.Value, 5);
        Assert.Equal(sd * T6_95 / 2, first.UpHalf!.Value, 5);
        Assert.Null(first.Shift);
        Assert.Equal((0.0, 1.0), (read.Rows[1].Right, read.Rows[1].Up));
        Assert.Equal(1.0 - 6.0, read.Rows[1].Shift!.Value, 12);
        Assert.Equal(Math.Sqrt(8), first.Es, 12);
        Assert.Equal(Math.Sqrt(2), first.MeanRadius, 12);
        // without a point of aim on every step, from the average of the centres: (1, 1) and (11, 6) → (6, 3.5)
        var noPoa = GroupLadder.Of([new GroupStep(0.0026, lo with { Poa = null }), new GroupStep(0.0025, hi)])!;
        Assert.False(noPoa.FromPoa);
        Assert.Equal((5.0, 2.5), (noPoa.Rows[0].Right, noPoa.Rows[0].Up));
        Assert.Equal((-5.0, -2.5), (noPoa.Rows[1].Right, noPoa.Rows[1].Up));
    }

    [Theory]
    [InlineData("42.5 gr", 43.0, true, 42.5, true)]
    [InlineData("2,75 g", 43.0, true, 2.75, false)]
    [InlineData("Step 3 - 41.8", 41.8, false, 41.8, true)]   // the number nearest the load's charge, not the first
    [InlineData("Group 1", 43.0, true, 0, true)]
    [InlineData("80 gr", 43.0, true, 0, true)]                // outside half to one and a half times the load's
    public void A_charge_in_a_groups_name_is_read_in_grains_or_grams(string name, double loadGr, bool grainsFirst, double expect, bool grains)
    {
        const double grain = 64.79891e-6;
        double? kg = GroupLadder.ChargeFromName(name, loadGr * grain, grainsFirst);
        if (expect == 0) Assert.Null(kg);
        else Assert.Equal(grains ? expect * grain : expect / 1000, kg!.Value, 12);
        Assert.Null(GroupLadder.ChargeFromName(name, 0, true));
        Assert.Null(GroupLadder.ChargeFromName(new string('4', 201), loadGr * grain, true));
    }
}
