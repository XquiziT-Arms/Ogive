using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Ogive.Controls;
using Ogive.Design;
using Xunit;

namespace Ogive.Tests;

/// <summary>The trade-off chart draws at any size, tiny, zero or not a number, and with points that
/// hold nothing sensible, without throwing or hanging; the keys move along and between its lines; a screen reader sees one
/// item per line, named with what it shows.</summary>
public sealed class TradeoffChartUiTests
{
    public static TheoryData<double, double> Sizes() => new()
    {
        { 1, 1 }, { 0, 0 }, { double.NaN, double.NaN }, { double.NaN, 220 }, { 400, double.NaN }, { 159, 109 }, { 160, 110 }, { 600, 340 },
    };

    static readonly PropertyInfo BoundsProperty = typeof(Visual).GetProperty(nameof(Visual.Bounds))!;

    static void Draw(Control control, double width, double height)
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
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(16, 16));
        using (var ctx = bitmap.CreateDrawingContext()) control.Render(ctx);
        window.Close();
    }

    static TradeSeries Line(int ink, string name, double scale, int pastFrom = 99) => new(ink, name, $"{name}: spoken",
        Enumerable.Range(0, 7).Select(i => new TradePoint(40 + i * 0.5, (2700 + i * 30) * scale, 3800 + i * 120, i >= pastFrom, $"{name} {i}\nModel estimate")).ToList());

    static TradeChartModel Model => new([Line(0, "Own", 1, 5), Line(1, "Quick", 1.03, 3), Line(2, "Slow", 0.97)])
    {
        XName = "Charge", XUnit = "gr", YName = "Velocity", YUnit = "ft/s", Y2Name = "Peak pressure", Y2Unit = "bar",
        Ceiling = 4300, CeilingAxis = 2, CeilingLabel = "Ceiling 4300 bar",
    };

    [Theory, MemberData(nameof(Sizes))]
    public void The_chart_draws_at_any_size(double width, double height)
    {
        HeadlessUi.RunNoHang(() =>
        {
            Draw(new TradeoffChart { Model = Model }, width, height);
            Draw(new TradeoffChart { Model = Model with { Y2Name = "", CeilingAxis = 0 } }, width, height);
            Draw(new TradeoffChart(), width, height);
            for (int i = 0; i < 6; i++) Draw(new TradeSwatch { Ink = i }, width, height);
        });
        if (double.IsFinite(width) && double.IsFinite(height) && (width < 160 || height < 110)) Assert.Null(TradeoffChart.PlotIn(new Size(width, height), true));
        if (width >= 160 && height >= 110) Assert.NotNull(TradeoffChart.PlotIn(new Size(width, height), true));
    }

    public static IEnumerable<TheoryDataRow<string>> Cases() =>
        new[] { "empty", "one point", "all NaN", "infinite", "one charge", "huge", "NaN ceiling", "ceiling far off" }.Select(n => new TheoryDataRow<string>(n));

    static TradeChartModel Odd(string name) => name switch
    {
        "empty" => TradeChartModel.Empty with { Ceiling = 4000, CeilingAxis = 1 },
        "one point" => new([new TradeSeries(0, "a", "a", [new TradePoint(40, 2800, double.NaN, false, "r")])]),
        "all NaN" => new([new TradeSeries(0, "a", "a", [new TradePoint(double.NaN, double.NaN, double.NaN, false, "r"), new TradePoint(41, double.NaN, double.NaN, true, "r")])]),
        "infinite" => new([new TradeSeries(0, "a", "a", [new TradePoint(double.PositiveInfinity, double.NegativeInfinity, double.PositiveInfinity, false, "r"), new TradePoint(41, 2800, 3900, false, "r")])]) { Y2Name = "p" },
        "one charge" => new([new TradeSeries(0, "a", "a", [new TradePoint(40, 2800, double.NaN, false, "r"), new TradePoint(40, 2900, double.NaN, false, "r")])]),
        "huge" => new([new TradeSeries(0, "a", "a", [new TradePoint(-1e300, 1e300, double.NaN, false, "r"), new TradePoint(1e300, -1e300, double.NaN, false, "r")])]) { Ceiling = 1e300, CeilingAxis = 1 },
        "NaN ceiling" => Model with { Ceiling = double.NaN },
        _ => Model with { Ceiling = 90_000 },
    };

    [Theory, MemberData(nameof(Cases))]
    public void A_chart_with_nothing_sensible_draws_and_never_divides_by_zero(string name)
    {
        var m = Odd(name);
        var (x0, x1) = TradeGeometry.XRange(m);
        Assert.True(x1 > x0 && double.IsFinite(x0) && double.IsFinite(x1), $"{name}: {x0}..{x1}");
        foreach (int axis in new[] { 1, 2 })
        {
            var (min, step) = TradeGeometry.YAxis(m, axis);
            Assert.True(double.IsFinite(min) && step > 0 && double.IsFinite(step), $"{name} {axis}: {min} {step}");
        }
        HeadlessUi.RunNoHang(() => Draw(new TradeoffChart { Model = m }, 600, 340));
    }

    [Fact]
    public void The_pressure_axis_takes_in_the_ceiling_and_a_past_point_is_kept()
    {
        var m = Model;
        var (min, step) = TradeGeometry.YAxis(m, 2);
        Assert.True(min + TradeGeometry.Rows * step >= 4300);
        Assert.Equal(7, m.Lines[1].Points.Count);
        Assert.Equal(4, m.Lines[1].Points.Count(p => p.Past));
        // six inks, six markers, none the same
        var p = Palette.Light;
        Assert.Equal(6, Enumerable.Range(0, 6).Select(i => TradeGeometry.Ink(p, i).Marker).Distinct().Count());
        Assert.Equal(6, Enumerable.Range(0, 6).Select(i => TradeGeometry.Ink(p, i).Color).Distinct().Count());
        Assert.DoesNotContain(Enumerable.Range(0, 6), i => TradeGeometry.Ink(p, i).Color == p.Danger);
    }

    [Fact]
    public void A_screen_reader_sees_one_item_per_line_and_the_keys_move_along_and_between_lines()
    {
        HeadlessUi.Run(() =>
        {
            var chart = new TradeoffChart { Model = Model, Width = 600, Height = 340 };
            AutomationProperties.SetName(chart, "Trade-off chart");
            var window = new Window { Content = chart, Width = 700, Height = 400 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var peer = ControlAutomationPeer.CreatePeerForElement(chart);
            Assert.Equal(AutomationControlType.List, peer.GetAutomationControlType());
            var items = peer.GetChildren();
            Assert.Equal(["Own: spoken", "Quick: spoken", "Slow: spoken"], items.Select(i => i.GetName()));
            Assert.All(items, i => Assert.Equal(AutomationControlType.ListItem, i.GetAutomationControlType()));

            chart.Focus(NavigationMethod.Tab);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((0, 0), chart.Chosen);
            Assert.Contains("Model estimate", chart.ChosenReadout);
            Assert.Contains("Own 0", peer.GetName());
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            Assert.Equal((0, 2), chart.Chosen);
            window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            Assert.Equal((1, 2), chart.Chosen);
            window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.None);
            Assert.Equal((1, 6), chart.Chosen);
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);   // the end: stays
            Assert.Equal((1, 6), chart.Chosen);
            window.KeyPressQwerty(PhysicalKey.Home, RawInputModifiers.None);
            Assert.Equal((1, 0), chart.Chosen);
            Assert.Same(chart, window.FocusManager!.GetFocusedElement());

            // the reader focusing a line puts the keys on its first point
            items[2].SetFocus();
            Assert.Equal((2, 0), chart.Chosen);

            // a new run: the old items name nothing, the new ones are the new lines
            chart.Model = Model with { Lines = [Line(0, "Only", 1)] };
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("", items[0].GetName());
            Assert.False(items[0].IsKeyboardFocusable());
            Assert.Equal(["Only: spoken"], peer.GetChildren().Select(i => i.GetName()));
            Assert.Equal((-1, -1), chart.Chosen);
            window.Close();
        });
    }
}
