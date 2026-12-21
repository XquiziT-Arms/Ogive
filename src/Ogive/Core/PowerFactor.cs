using System.Xml.Linq;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>What the model gives at the coldest temperature the user expects, against the speed
/// they measured. GMP's engine runs the load at the temperature the speed was measured at and at the coldest, both by GMP's
/// calculator's own powder-temperature step (<see cref="RangeRun.At"/>); <see cref="Change"/> is the difference of the two
/// runs and <see cref="VelocityMs"/> the measured speed moved by it. Every speed in m/s; null where the engine gives none.</summary>
public sealed record ColdEstimate(double MeasuredAtC, double ColdC, double OwnTempC, double? ModelAtMeasuredMs, double? ModelAtColdMs,
    double? Change, double? VelocityMs, RangeOutcome Outcome);

/// <summary>A handgun load's power factor, from the speed the user measured and the bullet's weight in the load,
/// against a threshold the user types. The arithmetic is GMP's own (its engine's IPSC factor, Solver.Summarize: grains ×
/// ft/s ÷ 1000, through GMP's Units.Grain and Units.Foot); no match's rules are built in, and nothing here is load advice.</summary>
public static class PowerFactor
{
    /// <summary>The highest threshold kept: a slip is held without overflowing anything.</summary>
    public const double MaxThreshold = 10000;
    /// <summary>The highest measured speed kept (m/s).</summary>
    public const double MaxVelocityMs = 3000;

    /// <summary>The power factor of a bullet of <paramref name="massKg"/> at <paramref name="velocityMs"/>, as GMP's engine
    /// works out its IPSC factor (the same expression, so the same bits).</summary>
    public static double Of(double massKg, double velocityMs)
    {
        double grains = massKg / Units.Grain, fps = velocityMs / Units.Foot;
        return grains * fps / 1000;
    }

    /// <summary>The power factor less the threshold the user typed: above it when positive.</summary>
    public static double Margin(double pf, double threshold) => pf - threshold;

    public static bool ThresholdOk(double t) => double.IsFinite(t) && t > 0 && t <= MaxThreshold;
    public static bool VelocityOk(double v) => double.IsFinite(v) && v > 0 && v <= MaxVelocityMs;

    /// <summary>The muzzle speed GMP's calculator gives for the load at <paramref name="tempC"/> (its own run at the load's
    /// own temperature, or when the powder does not answer to temperature in GMP's engine); null when it has none.</summary>
    public static double? SpeedOf(RangeRun r) => r.Outcome switch
    {
        RangeOutcome.Ran => r.Day!.Result.MuzzleVelocity,
        RangeOutcome.SameTemperature or RangeOutcome.NoChange => r.Own.Result.MuzzleVelocity,
        _ => null,
    };

    /// <summary>The measured speed <paramref name="measuredMs"/> (taken at <paramref name="measuredAtC"/>, or at the load's
    /// own powder temperature when null) carried to <paramref name="coldC"/> by GMP's engine: two runs of the load (a
    /// snapshot) through <see cref="RangeRun.At"/>, never changed. The outcome is NoResult when either run has no numbers,
    /// SameTemperature when the two temperatures are one, NoChange when the engine gives the same speed at both.</summary>
    public static ColdEstimate Cold(XDocument load, Settings settings, double measuredMs, double? measuredAtC, double coldC)
    {
        var atCold = RangeRun.At(load, settings, coldC);
        double at = measuredAtC ?? atCold.OwnTempC;
        var atMeasured = Math.Abs(at - coldC) < 1e-9 ? atCold : RangeRun.At(load, settings, at);
        double? vCold = SpeedOf(atCold), vAt = SpeedOf(atMeasured);
        if (vCold is not { } c || vAt is not { } m)
            return new(at, coldC, atCold.OwnTempC, vAt, vCold, null, null, RangeOutcome.NoResult);
        double change = c - m;
        var outcome = Math.Abs(at - coldC) < 1e-9 ? RangeOutcome.SameTemperature : change == 0 ? RangeOutcome.NoChange : RangeOutcome.Ran;
        return new(at, coldC, atCold.OwnTempC, m, c, change, measuredMs + change, outcome);
    }
}
