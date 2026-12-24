using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Design;
using Xunit;

namespace Ogive.Tests;

/// <summary>The canvas's curve chart, the barrel-time strip and the charge slider draw at any size,
/// tiny, zero or not a number, and with models that have nothing sensible in them, without throwing or hanging. A NaN
/// size passed every early return written as "w &lt; 120"; a tick loop written as "v += step" never ended on a huge
/// or infinite axis; a curve with fewer values than times threw from Y.Max.</summary>
public sealed class SmallPlotUiTests
{
    public static TheoryData<double, double> Sizes() => new()
    {
        { 1, 1 }, { 0, 0 }, { double.NaN, double.NaN }, { double.NaN, 300 }, { 800, double.NaN }, { 130, 90 }, { 800, 300 },
    };

    static readonly PropertyInfo BoundsProperty = typeof(Visual).GetProperty(nameof(Visual.Bounds))!;

    /// <summary>Lays the control out at the size and renders it. Layout refuses a NaN size, so for one the control's
    /// bounds are set straight, as a mid-layout pass could leave them.</summary>
    static void Draw(Control control, double width, double height)
    {
        bool motion = Tokens.Motion;
        Tokens.Motion = false;   // the curve lands at once
        try
        {
            var window = new Window { Content = control, Width = 900, Height = 400 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            if (double.IsFinite(width) && double.IsFinite(height))
            {
                control.Measure(new Size(width, height));
                control.Arrange(new Rect(0, 0, width, height));
            }
            else BoundsProperty.SetValue(control, new Rect(0, 0, width, height));
            Render(control);
            window.Close();
        }
        finally { Tokens.Motion = motion; }
    }

    /// <summary>Renders into a bitmap's context (the headless one takes every call, rounded clips included).</summary>
    static void Render(Control control)
    {
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(16, 16));
        using var ctx = bitmap.CreateDrawingContext();
        control.Render(ctx);
    }

    static double[] Times(int n) => Enumerable.Range(0, n).Select(i => i * 0.01).ToArray();
    static double[] Hump(int n) => Enumerable.Range(0, n).Select(i => 3000 * Math.Sin(Math.PI * i / (n - 1))).ToArray();

    public static IEnumerable<TheoryDataRow<string>> ChartCases() =>
        new[] { "curve", "fewer values", "no values", "flat", "infinite end", "NaN values", "huge", "bad overlay", "NaN top" }
            .Select(n => new TheoryDataRow<string>(n));

    static ChartModel Chart(string name) => name switch
    {
        "fewer values" => new(Times(40), Hump(10), ChartTone.Pressure, "ms", "bar"),
        "no values" => new(Times(40), [], ChartTone.Pressure, "ms", "bar"),
        "flat" => new(Times(40), new double[40], ChartTone.Velocity, "ms", "m/s") { Limit = 0 },
        "infinite end" => new([0, 0.5, double.PositiveInfinity], [0, 10, 20], ChartTone.Pressure, "ms", "bar"),
        "NaN values" => new(Times(40), Enumerable.Repeat(double.NaN, 40).ToArray(), ChartTone.Burn, "ms", "%") { MarkPeak = true },
        "huge" => new([0, 1e300], [0, 1e300], ChartTone.Pressure, "ms", "bar") { Limit = double.PositiveInfinity },
        "bad overlay" => new(Times(40), Hump(40), ChartTone.Pressure, "ms", "bar")
        {
            Overlays = [new("short", Times(40), [1, 2], 0), new("empty", Times(40), [], ChartOverlay.Other), new("inf", [0, double.PositiveInfinity], [0, double.NaN], 1)],
        },
        "NaN top" => new(Times(40), Hump(40), ChartTone.Burn, "ms", "%") { YMax = double.NaN },
        _ => new(Times(40), Hump(40), ChartTone.Pressure, "ms", "bar")
        {
            Limit = 3800, MarkPeak = true, Marks = [new(0.1, "Peak"), new(0.3, "All burnt")],
            Overlays = [new("Pin", Times(40), Hump(40), 0)],
        },
    };

    [Theory]
    [MemberData(nameof(Sizes))]
    public void The_curve_chart_draws_at_any_size(double width, double height)
    {
        HeadlessUi.RunNoHang(() =>
        {
            foreach (var row in ChartCases())
            {
                var chart = new CurveChart { Model = Chart(row.Data) };
                Draw(chart, width, height);
                chart.Probe(0.5);   // the readout under a pointer too
                Render(chart);
            }
        });
    }

    [Theory]
    [MemberData(nameof(ChartCases))]
    public void A_chart_model_with_nothing_sensible_draws_and_never_divides_by_zero(string name)
    {
        HeadlessUi.RunNoHang(() =>
        {
            var chart = new CurveChart { Model = Chart(name) };
            Draw(chart, 800, 300);
            chart.Probe(0.3);
            Render(chart);
        });
    }

    static StripModel Strip(string name) => name switch
    {
        "one time" => new(1.2, [new("Node 3", 1.2, true, NodeTone.Normal), new("Node 4", 1.2, false, NodeTone.Normal)]),
        "huge" => new(1e17, [new("Node 3", 1e17, true, NodeTone.Normal), new("Node 4", 1e17 + 0.1, false, NodeTone.Doubtful)]),
        "infinite" => new(double.PositiveInfinity, [new("Node 3", 1.2, true, NodeTone.Normal)]),
        "NaN node" => new(1.2, [new("Node 3", double.NaN, true, NodeTone.Unreliable), new("Node 4", 1.4, false, NodeTone.Normal)]),
        "backwards" => new(1.3, [new("Node 4", 1.6, false, NodeTone.Normal), new("Node 3", 1.2, true, NodeTone.Normal)]),
        _ => new(1.31, [new("Node 2", 0.9, false, NodeTone.Normal), new("Node 3", 1.25, true, NodeTone.Normal), new("Node 4", 1.6, false, NodeTone.Doubtful)]),
    };

    [Theory]
    [MemberData(nameof(Sizes))]
    public void The_node_strip_draws_at_any_size(double width, double height)
    {
        HeadlessUi.RunNoHang(() =>
        {
            foreach (var name in new[] { "nodes", "one time", "huge", "infinite", "NaN node", "backwards" })
                Draw(new NodeStrip { Model = Strip(name) }, width, height);
            // and at a size that draws everything
            foreach (var name in new[] { "nodes", "one time", "huge", "infinite", "NaN node", "backwards" })
                Draw(new NodeStrip { Model = Strip(name) }, 700, 260);
        });
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void The_charge_slider_draws_at_any_size(double width, double height)
    {
        HeadlessUi.RunNoHang(() =>
        {
            var sliders = new Func<ChargeSlider>[]
            {
                () => new() { Minimum = 10, Maximum = 60, Value = 41.5, TickStep = 5, NearAt = 44, LimitAt = 47 },
                () => new() { Minimum = 10, Maximum = 60, Value = 41.5, TickStep = 5, LimitAt = 47, BandAt = [30, 36, 40, 44, 46] },
                () => new() { Minimum = 10, Maximum = 60, Value = 55, LimitAt = double.NaN, BandAt = [double.NaN, 70, double.NaN, 5, double.NaN] },
                () => new() { Minimum = 10, Maximum = 60, Value = double.NaN, TickStep = double.NaN },
                () => new() { Minimum = 1e17, Maximum = 1e17 + 64, Value = 1e17, TickStep = 1 },   // v += 8 never moved
                () => new() { Minimum = 0, Maximum = double.PositiveInfinity, Value = 3, TickStep = 1 },
                () => new() { Minimum = double.NegativeInfinity, Maximum = 5, Value = 3, LimitAt = 4 },
                () => new() { Minimum = 5, Maximum = 5, Value = 5 },
            };
            foreach (var make in sliders) Draw(make(), width, height);
        });
    }

    [Fact]
    public void Ticks_are_counted_so_a_huge_or_infinite_axis_ends()
    {
        Assert.Equal([0, 0.5, 1.0, 1.5, 2.0], Ogive.Controls.Draw.Ticks(0, 2, 0.5));
        Assert.Equal(32, Ogive.Controls.Draw.Ticks(1e17, 1e17 + 1e6, 8, most: 32).Count());
        Assert.Empty(Ogive.Controls.Draw.Ticks(0, double.PositiveInfinity, 1));
        Assert.Empty(Ogive.Controls.Draw.Ticks(0, 10, double.NaN));
        Assert.Empty(Ogive.Controls.Draw.Ticks(0, 10, 0));
        Assert.False(Ogive.Controls.Draw.AtLeast(double.NaN, 120));
        Assert.False(Ogive.Controls.Draw.AtLeast(double.PositiveInfinity, 120));
        Assert.True(Ogive.Controls.Draw.AtLeast(120, 120));
    }

    // ---- the other drawn controls ----

    static LadderChartModel Ladder(string name)
    {
        static LadderChartPoint P(double c, bool valid = true) => new(c, 800, 3500, valid);
        return name switch
        {
            "huge single charge" => new([P(1e308)], "gr", "m/s", "bar") { LoadCharge = 1e308, PressureLimit = 3800 },
            "huge charges" => new([P(1e300), P(1e300 + 1e284), P(1e301)], "gr", "m/s", "bar"),
            "huge near 2^53" => new([P(1e17), P(1e17 + 8), P(1e17 + 16)], "gr", "m/s", "bar"),
            "one charge" => new([P(41)], "gr", "m/s", "bar") { LoadCharge = 41 },
            "one invalid" => new([P(41, false)], "gr", "m/s", "bar"),
            "infinite" => new([P(40), P(double.PositiveInfinity)], "gr", "m/s", "bar"),
            "NaN" => new([P(double.NaN), P(41)], "gr", "m/s", "bar") { LoadCharge = double.NaN },
            "NaN values" => new([new(40, double.NaN, double.NaN, true), new(41, double.PositiveInfinity, 1e308, true)], "gr", "m/s", "bar") { PressureLimit = double.NaN },
            "backwards" => new([P(42), P(40)], "gr", "m/s", "bar"),
            _ => new([P(40), P(40.5), P(41)], "gr", "m/s", "bar") { PressureLimit = 3600, LoadCharge = 40.5 },
        };
    }

    public static IEnumerable<TheoryDataRow<string>> LadderCases() =>
        new[] { "huge single charge", "huge charges", "huge near 2^53", "one charge", "one invalid", "infinite", "NaN", "NaN values", "backwards", "plain" }
            .Select(n => new TheoryDataRow<string>(n));

    [Theory]
    [MemberData(nameof(LadderCases))]
    public void The_ladder_chart_draws_a_huge_one_charge_or_odd_model_and_returns(string name)
    {
        HeadlessUi.RunNoHang(() =>
        {
            foreach (var (w, h) in new[] { (800.0, 300.0), (90.0, 90.0), (double.NaN, 300.0) })
                Draw(new LadderChart { Model = Ladder(name), Selected = 0 }, w, h);
        });
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void The_ladder_chart_draws_at_any_size(double width, double height)
    {
        HeadlessUi.RunNoHang(() =>
        {
            foreach (var row in LadderCases()) Draw(new LadderChart { Model = Ladder(row.Data) }, width, height);
        });
    }

    static HeatGridModel Heat(string name) => name switch
    {
        "empty" => HeatGridModel.Empty,
        "NaN" => new(["a", "b"], ["x", "y"], [new(double.NaN, "?", false, false, "n"), new(double.PositiveInfinity, "i", true, false, "i"), new(1e308, "h", false, true, "h"), new(null, "", false, false, "")], "r", "c") { Diverging = false },
        "huge" => new(["a", "b"], ["x"], [new(1e308, "h", false, false, "h"), new(-1e308, "l", false, false, "l")], "r", "c"),
        "short cells" => new(["a", "b", "c"], ["x", "y"], [new(1, "1", false, false, "1")], "r", "c") { LoadCell = 99 },
        "no columns" => new([], ["x"], [new(1, "1", false, false, "1")], "r", "c"),
        _ => new(["a", "b"], ["x", "y"], [new(1, "1", false, false, "1"), new(-1, "2", false, true, "2"), new(0, "3", true, false, "3"), new(2, "4", false, false, "4")], "r", "c") { LoadCell = 1 },
    };

    [Theory]
    [MemberData(nameof(Sizes))]
    public void The_heat_grid_draws_at_any_size(double width, double height)
    {
        HeadlessUi.RunNoHang(() =>
        {
            foreach (var name in new[] { "empty", "NaN", "huge", "short cells", "no columns", "plain" })
                Draw(new HeatGrid { Model = Heat(name), Selected = 1, Pickable = true }, width, height);
        });
    }

    static readonly double[] Awkward = [0, 1, -1, double.NaN, double.PositiveInfinity, double.NegativeInfinity, 1e308, -1e308, 0.5];

    [Theory]
    [MemberData(nameof(Sizes))]
    public void The_pressure_gauge_and_meter_draw_any_value_at_any_size_and_recover(double width, double height)
    {
        HeadlessUi.RunNoHang(() =>
        {
            foreach (var level in Enum.GetValues<PressureLevel>())
            {
                foreach (double v in Awkward)
                {
                    Draw(new PressureGauge { Level = level, Ratio = v }, width, height);
                    Draw(new Meter { Value = v }, width, height);
                }
            }
        });
    }

    [Fact]
    public void A_value_that_is_not_a_number_does_not_leave_the_gauge_or_meter_blank_afterwards()
    {
        HeadlessUi.RunNoHang(() =>
        {
            bool motion = Tokens.Motion;
            Tokens.Motion = false;
            try
            {
                var gauge = new PressureGauge { Level = PressureLevel.Near };
                var meter = new Meter { Width = 100 };
                var window = new Window { Content = new StackPanel { Children = { gauge, meter } }, Width = 300, Height = 300 };
                window.Show();
                gauge.Ratio = double.NaN; meter.Value = double.NaN;
                Dispatcher.UIThread.RunJobs();
                gauge.Ratio = 0.8; meter.Value = 0.6;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(0.8, Shown(gauge), 6);
                Assert.Equal(0.6, Shown(meter), 6);
                window.Close();
            }
            finally { Tokens.Motion = motion; }
        });
        static double Shown(Control c) => (double)c.GetType().GetField("_shown", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c)!;
    }

    [Fact]
    public void The_gauge_and_meter_tell_a_screen_reader_their_value()
    {
        HeadlessUi.RunNoHang(() =>
        {
            var gauge = new PressureGauge { Ratio = 0.9 };
            var meter = new Meter { Value = double.NaN };
            var g = Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(gauge);
            var m = Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(meter);
            var gv = Assert.IsAssignableFrom<Avalonia.Automation.Provider.IRangeValueProvider>(g);
            var mv = Assert.IsAssignableFrom<Avalonia.Automation.Provider.IRangeValueProvider>(m);
            Assert.Equal(0.9, gv.Value, 6);
            Assert.Equal(PressureGauge.Span, gv.Maximum);
            Assert.Equal(0, mv.Value);
            meter.Value = 2;
            Assert.Equal(1, mv.Value);
            Assert.True(gv.IsReadOnly && mv.IsReadOnly);
            Assert.Equal(Avalonia.Automation.Peers.AutomationControlType.ProgressBar, g.GetAutomationControlType());
        });
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void The_sparkline_draws_any_values_at_any_size(double width, double height)
    {
        HeadlessUi.RunNoHang(() =>
        {
            var sets = new double[]?[]
            {
                null, [], [1], [0, 0], [1, 2, 3], [1, double.NaN, 3], [double.NaN, double.NaN], [1, double.PositiveInfinity],
                [double.NegativeInfinity, 2], [1e308, 1e308], [-1, -2], Enumerable.Range(0, 400).Select(i => Math.Sin(i / 20.0) + 1).ToArray(),
            };
            foreach (var values in sets) Draw(new Sparkline { Values = values }, width, height);
        });
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void The_shot_target_draws_odd_pictures_at_any_size(double width, double height)
    {
        HeadlessUi.RunNoHang(() =>
        {
            var pictures = new TargetPicture?[]
            {
                null,
                new([], 0, 0, [], -1),
                new([], 1000, 1000, [new(0, [], null, null, 0)], 0),
                new([1, 2, 3], int.MaxValue, int.MaxValue, [], 5),
                new([], 800, 600, [new(0, [new(0.5, 0.5), new(double.NaN, double.NaN), new(1e308, -1e308)], double.NaN, double.PositiveInfinity, double.NaN)], 0)
                {
                    RefPoints = [(double.NaN, 0), (1e308, 0.5)], Rings = new(double.NaN, 0.5, double.PositiveInfinity, int.MaxValue / 2),
                    Notes = [new(double.NaN, 0, double.PositiveInfinity, -1, "note", "#fff", "#000", double.NaN)],
                },
                new([], 800, 600, [new(0, [new(0.5, 0.5)], 0.5, 0.5, 0.05)], 0) { Rings = new(0.5, 0.5, 0, 12) },
            };
            foreach (var picture in pictures)
                Draw(new ShotTargetView { Picture = picture, Interactive = true }, width, height);
        });
    }
}
