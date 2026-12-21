using Avalonia;
using Ogive.Controls;
using Xunit;

namespace Ogive.Tests;

/// <summary>With velocity on the left scale and pressure on the right of one plot, the velocity line
/// sat beside the psi numbers (57.4 gr at 55,940 psi read as 90,000 psi) and the 63,817 psi limit line ran under it,
/// so it read as below a shot it is far above. Velocity and pressure now each get their own panel and scale, velocity
/// on top, and the limit is drawn in the pressure panel only.</summary>
public sealed class Round91SplitPanelsTests
{
    static readonly (double c, double v, double p)[] Ladder =
    [
        (56.51, 2853.9, 53100), (56.61, 2859.6, 53400), (56.71, 2864.8, 53700), (56.81, 2869.8, 54000), (56.91, 2875.3, 54319),
        (57.01, 2880.5, 54639), (57.11, 2885.7, 54962), (57.21, 2890.9, 55286), (57.31, 2895.8, 55612), (57.41, 2901.0, 55940),
    ];

    static LadderChartModel Model(bool pressure = true, double limit = 63817) =>
        new(Ladder.Select(x => new LadderChartPoint(x.c, x.v, x.p, true)).ToList(), "gr", "ft/s", "psi")
        {
            PressureLimit = limit, ShowPressure = pressure,
            Measured = [new(56.91, 2851, 8), new(57.01, 2868, 9), new(57.31, 2899, 6), new(57.41, 2905, 5)],
        };

    static double Part(double value, double min, double step, int rows) => (value - min) / (rows * step);

    [Fact]
    public void Velocity_and_pressure_get_their_own_panels_velocity_on_top()
    {
        var plot = new Rect(58, 16, 800, 300);
        var (vel, pres) = LadderChart.Panels(plot, true);
        Assert.Equal(plot.Top, vel.Top);
        Assert.Equal(plot.Bottom, pres.Bottom, 6);
        Assert.True(vel.Bottom < pres.Top, "the panels must not overlap");
        Assert.True(vel.Height > pres.Height);
        Assert.Equal(plot.Width, vel.Width);
        Assert.Equal(plot.Width, pres.Width);
    }

    [Fact]
    public void Velocity_alone_has_the_whole_plot()
    {
        var plot = new Rect(58, 16, 800, 300);
        Assert.Equal(plot, LadderChart.Panels(plot, false).velocity);
    }

    [Fact]
    public void Each_scale_holds_its_own_line_and_the_pressure_scale_the_limit()
    {
        var m = Model();
        var (_, _, v0, vs, p0, ps) = LadderChart.Scales(m);
        int vr = LadderChart.VelocityRows, pr = LadderChart.PressureRows;
        foreach (var x in Ladder) Assert.InRange(Part(x.v, v0, vs, vr), 0, 1);
        foreach (var q in m.Measured)
            Assert.InRange(Part(q.Velocity - q.Sd!.Value, v0, vs, vr), 0, Part(q.Velocity + q.Sd!.Value, v0, vs, vr));
        Assert.InRange(Part(m.Measured.Max(q => q.Velocity + q.Sd!.Value), v0, vs, vr), 0, 1);
        foreach (var x in Ladder) Assert.InRange(Part(x.p, p0, ps, pr), 0, 1);
        double limit = Part(63817, p0, ps, pr);
        Assert.InRange(limit, 0, 1);
        Assert.True(Ladder.Max(x => Part(x.p, p0, ps, pr)) < limit, "every step is under the limit, so on its scale too");
    }

    [Fact]
    public void Pressure_over_the_limit_still_crosses_the_limit_line()
    {
        var (_, _, _, _, p0, ps) = LadderChart.Scales(Model(limit: 55000));
        int pr = LadderChart.PressureRows;
        Assert.Contains(Ladder, x => Part(x.p, p0, ps, pr) > Part(55000, p0, ps, pr));
        Assert.True(Ladder.Max(x => Part(x.p, p0, ps, pr)) <= 1);
    }

    [Fact]
    public void A_flat_ladder_still_uses_its_panel()
    {
        var (_, _, v0, vs, p0, ps) = LadderChart.Scales(Model());
        double vSpan = Part(Ladder.Max(x => x.v), v0, vs, LadderChart.VelocityRows) - Part(Ladder.Min(x => x.v), v0, vs, LadderChart.VelocityRows);
        Assert.True(vSpan > 0.3, $"velocity spans {vSpan:F2} of its panel");
    }

    [Fact]
    public void The_scales_still_step_in_round_numbers()
    {
        var (_, _, v0, vs, p0, ps) = LadderChart.Scales(Model());
        foreach (var (min, step) in new[] { (v0, vs), (p0, ps) })
        {
            double mant = step / Math.Pow(10, Math.Floor(Math.Log10(step)));
            Assert.Contains(new[] { 1.0, 2.0, 2.5, 5.0, 10.0 }, x => Math.Abs(x - mant) < 1e-9);
            Assert.Equal(0, Math.Abs(Math.IEEERemainder(min, step)), 6);
        }
    }
}
