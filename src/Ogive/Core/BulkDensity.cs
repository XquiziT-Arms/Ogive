using Grt.Core;

namespace Ogive.Core;

/// <summary>The bulk density (Pcd) from weighed cases: the maths of GMP's ★ on the Pcd row, copied from GMP's App
/// (src/Grt.App/ViewModels/PcdViewModel.cs, its PcdViewModel.Recompute and PcdCase), which Ogive does not compile.
/// Each case is weighed empty, struck level with powder, then emptied and filled with water. Pcd = average powder
/// weight ÷ average water weight × the density of water; the case volume is the average water weight as water (a
/// grain of water fills a grain H2O). Weights in kg, Pcd in kg/m³, the case volume in m³. A drift guard
/// (tests/Ogive.Tests/GmpPcd.cs) compiles GMP's own maths at test time and checks this gives its results bit
/// for bit; if GMP's changes, the guard fails and names this file.</summary>
public static class BulkDensity
{
    /// <summary>Water at room temperature (about 20 °C), kg/m³ (GMP's PcdViewModel.WaterDensity).</summary>
    public const double WaterDensity = 998;
    /// <summary>The most cases GMP's assistant takes.</summary>
    public const int MaxCases = 10;
    /// <summary>Case volume (m³) per kg of water: a grain of water fills a grain H2O (GMP's WaterVolumePerKg).</summary>
    public static readonly double WaterVolumePerKg = UnitCatalog.GrainH2O.Factor / Grt.Engine.Units.Grain;

    /// <summary>What is inside a case: filled minus empty, null when either is missing or the filled one is not
    /// heavier (GMP's PcdCase.Powder and .Water).</summary>
    public static double? Net(double? empty, double? filled) => empty is { } e && filled is { } f && f > e ? f - e : null;

    public static double Pcd(double powderKg, double waterKg) => powderKg / waterKg * WaterDensity;
    public static double CaseVolume(double waterKg) => waterKg * WaterVolumePerKg;

    /// <summary>One weighed case in kg; a null weight is a box left blank or not above 0.</summary>
    public readonly record struct Case(double? Empty, double? PowderFilled, double? WaterFilled)
    {
        public double? Powder => Net(Empty, PowderFilled);
        public double? Water => Net(Empty, WaterFilled);
        public bool IsComplete => Powder != null && Water != null;
    }

    /// <summary>The averages over the complete cases, and Pcd and the case volume from them; null without a
    /// complete case. <paramref name="anyBad"/> (a case typed in but not usable) keeps the averages and drops the
    /// results, as GMP does, so a case is never left out unseen.</summary>
    public static (int Count, double Powder, double Water, double? Pcd, double? CaseVolume)? Of(IEnumerable<Case> cases, bool anyBad)
    {
        var done = cases.Where(c => c.IsComplete).ToList();
        if (done.Count == 0) return null;
        double powder = done.Average(c => c.Powder!.Value), water = done.Average(c => c.Water!.Value);
        return (done.Count, powder, water, anyBad ? null : Pcd(powder, water), anyBad ? null : CaseVolume(water));
    }
}
