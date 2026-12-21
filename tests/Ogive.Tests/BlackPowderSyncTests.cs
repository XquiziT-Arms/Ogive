using Grt.Engine;

namespace Ogive.Tests;

/// <summary>Ogive builds GMP's engine from GMP's checkout, so GMP's black powder settings (BNP1's final
/// ones) are Ogive's too. Ogive has no black powder sheet (the search box sends it to GMP); this holds the
/// build to the engine it says it matches.</summary>
public class BlackPowderSyncTests
{
    const double Inch = 0.0254, Grain = 0.00006479891, Pound = 0.45359237, PoundForce = 4.4482216152605, Psi = 6894.757293168, Fps = 0.3048;

    [Fact]
    public void The_engine_carries_GMP_0_1_441_settings()
    {
        Assert.Equal(1.1e6, BlackPowderModel.Force / (Inch * PoundForce / Pound), 6);
        Assert.Equal(0.033, BlackPowderModel.BulkDensity / (Pound / (Inch * Inch * Inch)), 9);
        Assert.Equal(1053, BlackPowderModel.FlameTemperature);
        Assert.Equal(288.7, BlackPowderModel.WallTemperature);
        Assert.Equal(500, BlackPowderModel.ShotStartPressure / Psi, 6);
        Assert.Equal(203.72, BlackPowderModel.FrictionPressure / Psi, 2);   // 40 lbf over the .50 bore
    }

    [Fact]
    public void The_70_grain_FFg_load_gives_GMPs_velocity()
    {
        // BNP1's table: .50 bore, 29 in barrel, 177 gr ball, FFg (0.047 in kernel), 70 gr: GMP gives 1590 ft/s
        var shot = BlackPowderModel.Run(70 * Grain, 177 * Grain, 0.5 * Inch, 29 * Inch, 0.047 * Inch);
        Assert.NotNull(shot);
        Assert.Equal(1590, Math.Round(shot.MuzzleVelocity / Fps));
    }
}
