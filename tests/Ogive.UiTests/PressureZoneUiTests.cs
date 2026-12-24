using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Ogive.Controls;
using Ogive.Design;
using Xunit;

namespace Ogive.Tests;

/// <summary>Gordon's pressure zone as the charts draw it: the curve chart and the ladder chart shade it (in the zone's own
/// colour, before the curve so the curve passes over it) when a max pressure is set, and draw nothing of it without one;
/// both still draw at any size with it.</summary>
public sealed class PressureZoneUiTests
{
    static double[] Times(int n) => Enumerable.Range(0, n).Select(i => i * 0.01).ToArray();
    static double[] Hump(int n) => Enumerable.Range(0, n).Select(i => 3600 * Math.Sin(Math.PI * i / (n - 1))).ToArray();

    static ChartModel Curve(double? limit) => new(Times(60), Hump(60), ChartTone.Pressure, "ms", "bar") { Limit = limit, MarkPeak = true };

    static LadderChartModel Ladder(double? limit) => new(
        [new(40.0, 870, 3000, true), new(40.5, 880, 3200, true), new(41.0, 890, 3500, true), new(41.5, 900, 3900, true)], "gr", "m/s", "bar")
    {
        PressureLimit = limit, AxisName = "Charge",
    };

    /// <summary>Every drawing the control made, the nested groups (clips) opened up.</summary>
    static List<Drawing> Drawn(Func<Control> make, double width = 640, double height = 280) => Drawn(make, out _, width, height);

    /// <summary>Makes the control with motion off (so its curve lands at once), lays it out at the size and records what
    /// it draws.</summary>
    static List<Drawing> Drawn(Func<Control> make, out Control control, double width = 640, double height = 280)
    {
        bool motion = Tokens.Motion;
        Tokens.Motion = false;
        try
        {
            control = make();
            var window = new Window { Content = control, Width = 900, Height = 400 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            control.Measure(new Size(width, height));
            control.Arrange(new Rect(0, 0, width, height));
            var group = new DrawingGroup();
            using (var ctx = group.Open()) control.Render(ctx);
            window.Close();
            var all = new List<Drawing>();
            void Walk(Drawing d)
            {
                all.Add(d);
                if (d is DrawingGroup g) foreach (var c in g.Children) Walk(c);
            }
            Walk(group);
            return all;
        }
        finally { Tokens.Motion = motion; }
    }

    static bool Fills(Drawing d, Color c) => d is GeometryDrawing { Brush: ISolidColorBrush b } && b.Color == c;
    static bool Strokes(Drawing d, Color c) => d is GeometryDrawing { Pen.Brush: ISolidColorBrush b } && b.Color == c;

    [Fact]
    public void The_curve_chart_shades_the_zone_under_the_curve_with_a_limit_and_not_without()
    {
        HeadlessUi.Run(() =>
        {
            var drawn = Drawn(() => new CurveChart { Model = Curve(3800) }, out var chart);
            var p = Palette.Of(chart);
            int shade = drawn.FindIndex(d => Fills(d, PressureZone.Wash(p)));
            Assert.True(shade >= 0, "no zone drawn");
            var rect = ((GeometryDrawing)drawn[shade]).Geometry!.Bounds;
            // 0.85 and 0.75 of 3,800 bar on the chart's axis (its top takes in the limit)
            Rect plot = new(46, 10, 640 - 46 - 14, 280 - 10 - 26);
            double top = CurveChart.Top(3800);
            double Py(double v) => plot.Bottom - v / top * plot.Height;
            Assert.Equal(Py(3800 * 0.85), rect.Top, 6);
            Assert.Equal(Py(3800 * 0.75), rect.Bottom, 6);
            Assert.Equal(plot.Left, rect.Left, 6);
            Assert.Equal(plot.Width, rect.Width, 6);
            Assert.Equal(2, drawn.Count(d => Strokes(d, PressureZone.Edge(p))));
            // the curve's line comes after the shade, so it passes over it
            int line = drawn.FindIndex(d => Strokes(d, CurveChart.ToneColor(p, ChartTone.Pressure)));
            Assert.True(line > shade, "the curve is drawn under the zone");

            var none = Drawn(() => new CurveChart { Model = Curve(null) });
            Assert.DoesNotContain(none, d => Fills(d, PressureZone.Wash(p)) || Strokes(d, PressureZone.Edge(p)));
            var zero = Drawn(() => new CurveChart { Model = Curve(0) });
            Assert.DoesNotContain(zero, d => Fills(d, PressureZone.Wash(p)));
        });
    }

    [Fact]
    public void The_ladder_chart_shades_the_zone_in_the_pressure_panel_only()
    {
        HeadlessUi.Run(() =>
        {
            var drawn = Drawn(() => new LadderChart { Model = Ladder(4000) }, out var made);
            var chart = (LadderChart)made;
            var p = Palette.Of(chart);
            var shade = drawn.OfType<GeometryDrawing>().FirstOrDefault(d => Fills(d, PressureZone.Wash(p)));
            Assert.NotNull(shade);
            var rect = shade!.Geometry!.Bounds;
            Rect plot = new(58, 16, 640 - 58 - 20, 280 - 16 - 44);
            var (_, pres) = LadderChart.Panels(plot, true);
            Assert.True(rect.Top >= pres.Top - 1e-9 && rect.Bottom <= pres.Bottom + 1e-9, "the zone is outside the pressure panel");
            var (_, _, _, _, p0, pStep) = LadderChart.Scales(chart.Model);
            double Pp(double v) => pres.Bottom - (v - p0) / (LadderChart.PressureRows * pStep) * pres.Height;
            Assert.Equal(Math.Max(pres.Top, Pp(3400)), rect.Top, 6);
            Assert.Equal(Math.Min(pres.Bottom, Pp(3000)), rect.Bottom, 6);

            Assert.DoesNotContain(Drawn(() => new LadderChart { Model = Ladder(null) }), d => Fills(d, PressureZone.Wash(p)));
            // velocity only (Chrono vs Sim): no pressure panel, no zone
            Assert.DoesNotContain(Drawn(() => new LadderChart { Model = Ladder(4000) with { ShowPressure = false } }), d => Fills(d, PressureZone.Wash(p)));
        });
    }

    [Theory]
    [InlineData(40, 60)]
    [InlineData(130, 90)]
    [InlineData(300, 64)]
    [InlineData(1400, 500)]
    public void Both_charts_draw_the_zone_at_any_size(double width, double height)
    {
        HeadlessUi.Run(() =>
        {
            Drawn(() => new CurveChart { Model = Curve(3800) }, width, height);
            Drawn(() => new LadderChart { Model = Ladder(4000) }, width, height);
        });
    }
}
