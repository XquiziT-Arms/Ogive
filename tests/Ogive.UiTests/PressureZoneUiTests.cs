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

    static bool RedAbove(Drawing d) => Fills(d, PressureBands.WithAlpha(PressureBands.Red, 0.32));
    /// <summary>A gradient in the pressure colours (the curve's own fill under the line is a gradient too).</summary>
    static bool Graded(Drawing d) => d is GeometryDrawing { Brush: ILinearGradientBrush g }
        && g.GradientStops.Any(st => st.Color.ToUInt32() % 0x1000000 is var rgb
            && (rgb == PressureBands.Silver.ToUInt32() % 0x1000000 || rgb == PressureBands.Orange.ToUInt32() % 0x1000000));

    [Fact]
    public void The_curve_chart_paints_the_pressure_colours_under_the_curve_with_a_limit_and_not_without()
    {
        HeadlessUi.Run(() =>
        {
            var drawn = Drawn(() => new CurveChart { Model = Curve(3800) with { ShotStart = 200 } }, out var chart);
            var p = Palette.Of(chart);
            // the fade-in, the two silver-to-orange-to-red ramps (graded), the flat silver and orange, red above
            Assert.Equal(3, drawn.Count(Graded));
            Assert.Contains(drawn, d => Fills(d, PressureBands.WithAlpha(PressureBands.Silver, 0.32)));
            Assert.Contains(drawn, d => Fills(d, PressureBands.WithAlpha(PressureBands.Orange, 0.42)));
            int red = drawn.FindIndex(RedAbove);
            Assert.True(red >= 0, "no red above the limit");
            // the fade-in starts at 10 × the shot start (2,000 bar), the flat silver spans −25 % to −15 %
            double top = CurveChart.Top(3800);
            var silver = ((GeometryDrawing)drawn.First(d => Fills(d, PressureBands.WithAlpha(PressureBands.Silver, 0.32)))).Geometry!.Bounds;
            var fade = drawn.OfType<GeometryDrawing>().First(Graded).Geometry!.Bounds;
            double plotH = 280 - 10 - 26;
            double Py(double v) => 10 + plotH - v / top * plotH;
            Assert.Equal(Py(3800 * 0.85), silver.Top, 6);
            Assert.Equal(Py(3800 * 0.75), silver.Bottom, 6);
            Assert.Equal(Py(2000), fade.Bottom, 6);
            // dashed lines at −25 %, −15 % and the limit
            Assert.Equal(2, drawn.Count(d => Strokes(d, ((ISolidColorBrush)PressureBands.ZonePen(p).Brush!).Color)));
            // the plot leaves room on the right for the lines' words
            Assert.True(silver.Right < 640 - 14 - 20, "no room for the words outside the plot");
            // the curve's line comes after the colours, so it passes over them
            int line = drawn.FindIndex(d => Strokes(d, CurveChart.ToneColor(p, ChartTone.Pressure)));
            Assert.True(line > red, "the curve is drawn under the colours");

            Assert.DoesNotContain(Drawn(() => new CurveChart { Model = Curve(null) }), d => RedAbove(d) || Graded(d));
            Assert.DoesNotContain(Drawn(() => new CurveChart { Model = Curve(0) }), d => RedAbove(d) || Graded(d));
        });
    }

    [Fact]
    public void The_ladder_chart_paints_the_colours_in_the_pressure_panel_only()
    {
        HeadlessUi.Run(() =>
        {
            var drawn = Drawn(() => new LadderChart { Model = Ladder(4000) }, out var made);
            var chart = (LadderChart)made;
            var silver = drawn.OfType<GeometryDrawing>().FirstOrDefault(d => Fills(d, PressureBands.WithAlpha(PressureBands.Silver, 0.32)));
            Assert.NotNull(silver);
            var rect = silver!.Geometry!.Bounds;
            Rect plot = new(58, 16, 640 - 58 - 20, 280 - 16 - 44);
            var (_, pres) = LadderChart.Panels(plot, true);
            var (_, _, _, _, p0, pStep) = LadderChart.Scales(chart.Model);
            double Pp(double v) => pres.Bottom - (v - p0) / (LadderChart.PressureRows * pStep) * pres.Height;
            Assert.Equal(Pp(3400), rect.Top, 6);
            Assert.Equal(Pp(3000), rect.Bottom, 6);

            Assert.DoesNotContain(Drawn(() => new LadderChart { Model = Ladder(null) }), d => RedAbove(d) || Graded(d));
            // velocity only (Chrono vs Sim): no pressure panel, no colours
            Assert.DoesNotContain(Drawn(() => new LadderChart { Model = Ladder(4000) with { ShowPressure = false } }), d => RedAbove(d) || Graded(d));
        });
    }

    [Fact]
    public void The_charge_slider_places_the_colours_at_their_charges_and_stops_them_at_the_limit()
    {
        HeadlessUi.Run(() =>
        {
            // 10–60 gr over 600 px of track (12 px pads): 1 gr = 12 px
            var s = new ChargeSlider { Minimum = 10, Maximum = 60, Value = 41.5, LimitAt = 50, BandAt = [30, 36, 40, 44, 47] };
            var window = new Window { Content = s, Width = 900, Height = 400 };
            window.Show();
            s.Measure(new Size(624, 52));
            s.Arrange(new Rect(0, 0, 624, 52));
            double X(double gr) => 12 + (gr - 10) * 12;
            Assert.Equal(new[] { X(30), X(36), X(40), X(44), X(47) }, s.BandXs(X(50), X(60))!.Select(x => Math.Round(x, 6)));
            // a band the sweep never reached sits at the limit; a charge past the limit stops there; order is kept
            s.BandAt = [30, double.NaN, 52, 44, double.NaN];
            Assert.Equal(new[] { X(30), X(50), X(50), X(50), X(50) }, s.BandXs(X(50), X(60))!.Select(x => Math.Round(x, 6)));
            s.BandAt = [];
            Assert.Null(s.BandXs(X(50), X(60)));
            window.Close();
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
