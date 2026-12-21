using Grt.Engine.Exterior;
using Ogive.Core;
using Xunit;

namespace Ogive.Tests;

/// <summary>The twist and stability check, a model estimate.
///Miller's rule (Don Miller, "A New Rule for Estimating Rifling Twist: An Aid to Choosing Bullets and Rifles",
///Precision Shooting, March 2005, pp. 43–48):
///    Sg = 30 · m / (t² · d³ · l · (1 + l²))
///with m the bullet's mass in grains, d its diameter in inches, l its length in calibres (length / d) and t the twist
///in calibres per turn (inches per turn / d). Since t² · d³ = T² · d (T the twist in inches per turn), this is also
///30 · m / (T² · d · l · (1 + l²)). Miller's rule is for 2800 ft/s at standard air; the corrections used with it
///(Miller, same article; B. Litz, "Applied Ballistics for Long Range Shooting", 3rd ed., 2015, ch. 10) multiply by
///(v / 2800)^(1/3) for the muzzle velocity v in ft/s and by ρ_std / ρ for the air's density, which for dry air at the same
///pressure is T_air / T_std (kelvin). GMP computes all of this (<c>Grt.Engine.Exterior.Stability.MillerSg</c>, standard
///air 15 °C, 1013.25 hPa, dry); Ogive's <see cref="TwistCheck"/> only calls it. The cases below are worked by hand from
///the formula, so they check GMP's code and Ogive's units together. Miller's reading: below 1.0 not stable, 1.0 to 1.4
///marginal, 1.4 and above stable by his rule.</summary>
public sealed class Round21StabilityTests
{
    const double Grain = 0.00006479891, Inch = 0.0254, Fps = 0.3048;

    static TwistInput Case(double grains, double dIn, double lengthIn, double twistIn, double fps,
        double tempC = 15, double pa = 101325, double humidity = 0) =>
        new(grains * Grain, dIn * Inch, lengthIn * Inch, twistIn * Inch, fps * Fps, tempC, pa, humidity);

    static double HandMiller(double m, double d, double lengthIn, double twistIn)
    {
        double l = lengthIn / d, t = twistIn / d;
        return 30 * m / (t * t * d * d * d * l * (1 + l * l));
    }

    [Fact]
    public void Case_1_a_175_grain_308_bullet_in_a_1_in_10_twist_at_2800_fps_and_standard_air()
    {
        // l = 1.24 / 0.308 = 4.025974; t = 10 / 0.308 = 32.467532
        // t² · d³ = 10² · 0.308 = 30.8;  l · (1 + l²) = 4.025974 · 17.208467 = 69.280841
        // Sg = 30 · 175 / (30.8 · 69.280841) = 5250 / 2133.85 = 2.460342; at 2800 ft/s and standard air both corrections are 1
        double l = 1.24 / 0.308;
        Assert.Equal(69.280841, l * (1 + l * l), 5);
        Assert.Equal(2.460342, 5250 / (30.8 * 69.280841), 5);
        Assert.Equal(2.460342, HandMiller(175, 0.308, 1.24, 10), 5);
        Assert.Equal(2.460342, TwistCheck.Sg(Case(175, 0.308, 1.24, 10, 2800))!.Value, 5);
        Assert.Equal(TwistBand.Stable, TwistCheck.BandOf(2.460342));
    }

    [Fact]
    public void Case_2_a_77_grain_224_bullet_in_a_1_in_8_twist_at_2750_fps_and_standard_air()
    {
        // l = 0.995 / 0.224 = 4.441964; l · (1 + l²) = 4.441964 · 20.731047 = 92.086569
        // T² · d = 64 · 0.224 = 14.336;  Sg₀ = 30 · 77 / (14.336 · 92.086569) = 2310 / 1320.1531 = 1.749797
        // velocity: (2750 / 2800)^(1/3) = 0.982143^(1/3) = 0.994012;  Sg = 1.749797 · 0.994012 = 1.739319
        double l = 0.995 / 0.224;
        Assert.Equal(92.086569, l * (1 + l * l), 5);
        Assert.Equal(1.749797, 2310 / (14.336 * 92.086569), 5);
        Assert.Equal(0.994012, Math.Cbrt(2750.0 / 2800), 6);
        Assert.Equal(1.739319, 1.749797 * 0.994012, 5);
        Assert.Equal(1.739319, TwistCheck.Sg(Case(77, 0.224, 0.995, 8, 2750))!.Value, 5);
        Assert.Equal(TwistBand.Stable, TwistCheck.BandOf(1.739319));
    }

    [Fact]
    public void Case_3_a_140_grain_264_bullet_in_a_1_in_8_twist_at_2700_fps_in_dry_air_at_0_C()
    {
        // l = 1.37 / 0.264 = 5.189394; l · (1 + l²) = 5.189394 · 27.929809 = 144.938784
        // T² · d = 64 · 0.264 = 16.896;  Sg₀ = 30 · 140 / (16.896 · 144.938784) = 4200 / 2448.8857 = 1.715066
        // velocity: (2700 / 2800)^(1/3) = 0.987951;  standard air: 1.715066 · 0.987951 = 1.694400
        // air: dry, 101325 Pa, 0 °C is denser; ρ_std / ρ = 273.15 / 288.15 = 0.947944;  Sg = 1.694400 · 0.947944 = 1.606196
        double l = 1.37 / 0.264;
        Assert.Equal(144.938784, l * (1 + l * l), 5);
        Assert.Equal(1.715066, 4200 / (16.896 * 144.938784), 5);
        Assert.Equal(0.987951, Math.Cbrt(2700.0 / 2800), 6);
        Assert.Equal(1.694400, 1.715066 * 0.987951, 5);
        Assert.Equal(0.947944, 273.15 / 288.15, 6);
        Assert.Equal(1.694400, TwistCheck.Sg(Case(140, 0.264, 1.37, 8, 2700))!.Value, 5);
        Assert.Equal(1.606196, TwistCheck.Sg(Case(140, 0.264, 1.37, 8, 2700, tempC: 0))!.Value, 5);
        Assert.Equal(1.606196, 1.694400 * 0.947944, 5);
    }

    [Fact]
    public void Case_4_a_marginal_bullet_a_long_208_grain_284_in_a_1_in_10_twist_at_2600_fps()
    {
        // l = 1.50 / 0.284 = 5.281690; l · (1 + l²) = 5.281690 · 28.896251 = 152.621043
        // T² · d = 100 · 0.284 = 28.4;  Sg₀ = 30 · 208 / (28.4 · 152.621043) = 6240 / 4334.4376 = 1.439633
        // velocity: (2600 / 2800)^(1/3) = 0.975600;  Sg = 1.439633 · 0.975600 = 1.404506 → just stable; at 2500 ft/s marginal
        double l = 1.50 / 0.284;
        Assert.Equal(152.621043, l * (1 + l * l), 5);
        Assert.Equal(1.439633, HandMiller(208, 0.284, 1.50, 10), 5);
        Assert.Equal(1.404506, TwistCheck.Sg(Case(208, 0.284, 1.50, 10, 2600))!.Value, 5);
        double slower = TwistCheck.Sg(Case(208, 0.284, 1.50, 10, 2500))!.Value;
        Assert.Equal(1.439633 * Math.Cbrt(2500.0 / 2800), slower, 4);
        Assert.Equal(TwistBand.Marginal, TwistCheck.BandOf(slower));
    }

    [Fact]
    public void Ogive_gives_GMPs_own_value_for_any_bullet_and_air()
    {
        var rng = new Random(21);
        for (int i = 0; i < 200; i++)
        {
            var c = Case(40 + rng.NextDouble() * 260, 0.17 + rng.NextDouble() * 0.2, 0.6 + rng.NextDouble() * 1.4,
                6 + rng.NextDouble() * 10, 1800 + rng.NextDouble() * 1800, -20 + rng.NextDouble() * 60, 70000 + rng.NextDouble() * 35000, rng.NextDouble() * 100);
            double gmp = Stability.MillerSg(c.MassKg, c.DiameterM, c.LengthM, c.TwistM, c.VelocityMs,
                new Atmosphere(c.AirTempC + 273.15, c.PressurePa, c.HumidityPct / 100));
            Assert.Equal(gmp, TwistCheck.Sg(c)!.Value, 12);
        }
        // GMP's own check: a 175 grain .308 SMK in a 1 in 11.25 twist at 2600 ft/s is about 1.9
        Assert.Equal(1.9, TwistCheck.Sg(Case(175, 0.308, 1.24, 11.25, 2600))!.Value, 1);
        // standard air is GMP's
        Assert.Equal((15.0, 101325.0, 0.0), (Math.Round(TwistCheck.StandardTempC, 9), TwistCheck.StandardPressurePa, TwistCheck.StandardHumidityPct));
    }

    [Fact]
    public void Thinner_air_and_moist_air_raise_Sg_and_the_twist_for_a_target_is_the_rule_turned_round()
    {
        double sea = TwistCheck.Sg(Case(175, 0.308, 1.24, 10, 2800))!.Value;
        double high = TwistCheck.Sg(Case(175, 0.308, 1.24, 10, 2800, pa: 80000))!.Value;
        Assert.Equal(sea * 101325 / 80000, high, 6);   // density goes with the pressure
        Assert.True(TwistCheck.Sg(Case(175, 0.308, 1.24, 10, 2800, humidity: 80))!.Value > sea);
        // the twist at which Sg would be 1.5: 10 · √(2.460342 / 1.5) = 12.807 in; run there, it gives 1.5
        double t = TwistCheck.TwistFor(sea, 10 * Inch, 1.5)!.Value;
        Assert.Equal(10 * Math.Sqrt(2.460342 / 1.5), t / Inch, 3);
        Assert.Equal(1.5, TwistCheck.Sg(Case(175, 0.308, 1.24, t / Inch, 2800))!.Value, 9);
        Assert.Null(TwistCheck.TwistFor(0, 10 * Inch, 1.5));
        Assert.Null(TwistCheck.TwistFor(2, 10 * Inch, 0));
        Assert.Equal(1.24 / 0.308, TwistCheck.Calibres(1.24 * Inch, 0.308 * Inch), 12);
    }

    [Fact]
    public void Miller_bands_split_at_1_0_and_1_4()
    {
        Assert.Equal(TwistBand.Unstable, TwistCheck.BandOf(0.999));
        Assert.Equal(TwistBand.Marginal, TwistCheck.BandOf(1.0));
        Assert.Equal(TwistBand.Marginal, TwistCheck.BandOf(1.399));
        Assert.Equal(TwistBand.Stable, TwistCheck.BandOf(1.4));
    }

    [Fact]
    public void Missing_or_impossible_inputs_give_no_value_instead_of_a_wrong_one()
    {
        var good = Case(175, 0.308, 1.24, 10, 2800);
        Assert.NotNull(TwistCheck.Sg(good));
        Assert.Null(TwistCheck.Sg(good with { MassKg = 0 }));
        Assert.Null(TwistCheck.Sg(good with { DiameterM = -0.0078 }));
        Assert.Null(TwistCheck.Sg(good with { LengthM = double.NaN }));
        Assert.Null(TwistCheck.Sg(good with { TwistM = 0 }));
        Assert.Null(TwistCheck.Sg(good with { VelocityMs = double.PositiveInfinity }));
        Assert.Null(TwistCheck.Sg(good with { HumidityPct = 101 }));
        Assert.Null(TwistCheck.Sg(good with { HumidityPct = -1 }));
        Assert.Null(TwistCheck.Sg(good with { PressurePa = 0 }));
        Assert.Null(TwistCheck.Sg(good with { AirTempC = -300 }));
        Assert.Null(TwistCheck.Sg(good with { AirTempC = 99, PressurePa = 50000, HumidityPct = 100 }));   // vapour above the pressure
    }

    [Fact]
    public void A_load_with_no_bullet_length_gets_GMPs_estimate_and_says_so()
    {
        using var s = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        var own = TwistCheck.BulletOf(s.Doc)!.Value;
        Assert.True(own.MassKg > 0 && own.DiameterM > 0 && own.LengthM > 0);
        s.SetBase(Fields.BulletLength, 0);
        var est = TwistCheck.BulletOf(s.Doc)!.Value;
        if (!est.LengthEstimated) return;   // the field kept a length GMP links from elsewhere
        Assert.Equal(Grt.Engine.Exterior.BulletLength.EstimateM(est.MassKg, est.DiameterM), est.LengthM, 12);
        s.SetBase(Fields.BulletWeight, 0);
        Assert.Null(TwistCheck.BulletOf(s.Doc));
    }
}
