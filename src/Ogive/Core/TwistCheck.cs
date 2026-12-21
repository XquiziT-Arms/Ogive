using Grt.Core;
using Grt.Engine.Exterior;

namespace Ogive.Core;

/// <summary>What the twist check runs on, in base units: the bullet's mass (kg), diameter and length (m), the length of
/// one turn of the rifling (m), the muzzle velocity (m/s) and the air (°C, station pressure in Pa, relative humidity in
/// %).</summary>
public sealed record TwistInput(double MassKg, double DiameterM, double LengthM, double TwistM, double VelocityMs,
    double AirTempC, double PressurePa, double HumidityPct);

/// <summary>Where a stability factor falls by Miller's own reading of it.</summary>
public enum TwistBand { Unstable, Marginal, Stable }

/// <summary>The twist and stability check. The Miller stability factor Sg is GMP's own
/// (<see cref="Stability.MillerSg"/>, with GMP's <see cref="Atmosphere"/> for the air); nothing of it is worked out here.
/// What this adds: reading the bullet from the load (GMP's length estimate when the load has none, as GMP's ballistic
/// page does), the reading bands Miller gives, and the twist at which the same bullet would reach a given Sg (Sg goes
/// as one over the twist squared in Miller's rule, so this is the same rule turned round). A model estimate.</summary>
public static class TwistCheck
{
    /// <summary>Miller's bands: below 1.0 the bullet is not gyroscopically stable; 1.0 to 1.4 is marginal; 1.4 and above
    /// is stable by his rule.</summary>
    public const double UnstableBelow = 1.0, MarginalBelow = 1.4;

    /// <summary>The standard air of GMP's Miller correction: 15 °C, 1013.25 hPa, dry (<see cref="Atmosphere.Standard"/>).</summary>
    public static double StandardTempC => Atmosphere.Standard.TemperatureK - 273.15;
    public static double StandardPressurePa => Atmosphere.Standard.PressurePa;
    public static double StandardHumidityPct => Atmosphere.Standard.RelativeHumidity * 100;

    /// <summary>The bullet as the load has it: mass, diameter and length in base units. A load with no bullet length gets
    /// GMP's estimate from the mass and diameter (<see cref="BulletLength.EstimateM"/>), and says so. Null when the load
    /// has no bullet mass or diameter.</summary>
    public static (double MassKg, double DiameterM, double LengthM, bool LengthEstimated)? BulletOf(LoadDocument doc)
    {
        double m = LoadEdit.GetBase(doc, Fields.BulletWeight), d = LoadEdit.GetBase(doc, Fields.BulletDiameter), l = LoadEdit.GetBase(doc, Fields.BulletLength);
        if (!(m > 0) || !double.IsFinite(m) || !(d > 0) || !double.IsFinite(d)) return null;
        if (l > 0 && double.IsFinite(l)) return (m, d, l, false);
        double est = BulletLength.EstimateM(m, d);
        return double.IsFinite(est) && est > 0 ? (m, d, est, true) : null;
    }

    /// <summary>The load's own twist (gun/twistlen, the length of one turn), or null when it has none.</summary>
    public static double? TwistOf(LoadDocument doc) => LoadEdit.GetBase(doc, Fields.Twist) is var t && t > 0 && double.IsFinite(t) ? t : null;

    /// <summary>The load's own barrel length (gun/xe), or null when it has none.</summary>
    public static double? BarrelLengthOf(LoadDocument doc) => LoadEdit.GetBase(doc, Fields.BarrelLength) is var x && x > 0 && double.IsFinite(x) ? x : null;

    /// <summary>The Miller stability factor by GMP's <see cref="Stability.MillerSg"/>, in the air given. Null when an input
    /// is missing or out of range, or the air cannot be (GMP's <see cref="Atmosphere"/> refuses it).</summary>
    public static double? Sg(TwistInput i)
    {
        if (!Positive(i.MassKg) || !Positive(i.DiameterM) || !Positive(i.LengthM) || !Positive(i.TwistM) || !Positive(i.VelocityMs)) return null;
        if (!double.IsFinite(i.AirTempC) || !double.IsFinite(i.PressurePa) || !double.IsFinite(i.HumidityPct) || i.HumidityPct < 0 || i.HumidityPct > 100) return null;
        Atmosphere air;
        try { air = new Atmosphere(i.AirTempC + 273.15, i.PressurePa, i.HumidityPct / 100); }
        catch (ArgumentOutOfRangeException) { return null; }
        double sg = Stability.MillerSg(i.MassKg, i.DiameterM, i.LengthM, i.TwistM, i.VelocityMs, air);
        return double.IsFinite(sg) && sg > 0 ? sg : null;
    }

    static bool Positive(double v) => v > 0 && double.IsFinite(v);

    public static TwistBand BandOf(double sg) => sg < UnstableBelow ? TwistBand.Unstable : sg < MarginalBelow ? TwistBand.Marginal : TwistBand.Stable;

    /// <summary>The twist (length of one turn) at which the same bullet, speed and air give <paramref name="target"/>: Sg
    /// goes as 1/twist² in Miller's rule, so twist × √(Sg / target).</summary>
    public static double? TwistFor(double sg, double twistM, double target) =>
        Positive(sg) && Positive(twistM) && Positive(target) && Math.Sqrt(sg / target) * twistM is var t && double.IsFinite(t) ? t : null;

    /// <summary>The length in calibres (bullet length over diameter) Miller's rule uses, for the readout.</summary>
    public static double Calibres(double lengthM, double diameterM) => lengthM / diameterM;
}
