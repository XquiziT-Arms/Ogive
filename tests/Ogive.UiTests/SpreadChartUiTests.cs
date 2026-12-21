using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Ogive.Controls;
using Xunit;

namespace Ogive.Tests;

/// <summary>The spread chart (mean ± standard error per measured charge) draws at any size, tiny, zero or not
/// a number, and with points that hold nothing sensible, without throwing or hanging.</summary>
public sealed class SpreadChartUiTests
{
    public static TheoryData<double, double> Sizes() => new()
    {
        { 1, 1 }, { 0, 0 }, { double.NaN, double.NaN }, { double.NaN, 300 }, { 800, double.NaN }, { 120, 90 }, { 800, 300 },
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

    static SpreadChartModel Ladder => new(
        [new(40.0, 800, 3, 3, true), new(40.5, 820, 1.2, 10, true), new(41.0, 821, 1.1, 10, true), new(41.5, 842, null, 1, false)], "gr", "fps")
    {
        Flats = [(40.5, 41.0)], AxisName = "Charge", FlatName = "flat",
    };

    [Theory, MemberData(nameof(Sizes))]
    public void The_spread_chart_draws_at_any_size(double width, double height)
    {
        HeadlessUi.RunNoHang(() =>
        {
            Draw(new SpreadChart { Model = Ladder }, width, height);
            Draw(new SpreadChart(), width, height);
        });
    }

    public static IEnumerable<TheoryDataRow<string>> Cases() =>
        new[] { "one point", "same charge", "NaN", "infinite", "huge", "zero se" }.Select(n => new TheoryDataRow<string>(n));

    static SpreadChartModel Model(string name) => name switch
    {
        "one point" => new([new(40, 800, 2, 5, true)], "gr", "fps"),
        "same charge" => new([new(40, 800, 2, 5, true), new(40, 810, 2, 5, true)], "gr", "fps") { Flats = [(40, 40)] },
        "NaN" => new([new(double.NaN, 800, 2, 5, true), new(40, double.NaN, double.NaN, 5, true)], "gr", "fps") { Flats = [(double.NaN, 1)] },
        "infinite" => new([new(40, double.PositiveInfinity, 2, 5, true), new(41, 810, double.PositiveInfinity, 5, true)], "gr", "fps"),
        "huge" => new([new(0, 0, 1e300, 5, true), new(1e300, 1e300, 1, 5, true)], "gr", "fps"),
        _ => new([new(40, 800, 0, 5, true), new(41, 800, 0, 5, true), new(42, 800, 0, 5, true)], "gr", "fps"),
    };

    [Theory, MemberData(nameof(Cases))]
    public void A_spread_model_with_nothing_sensible_draws_and_never_divides_by_zero(string name)
    {
        var m = Model(name);
        var (c0, c1, _, step) = SpreadChart.Scales(m);
        Assert.True(c1 > c0, name);
        Assert.True(step > 0 && double.IsFinite(step), name);
        HeadlessUi.RunNoHang(() => Draw(new SpreadChart { Model = m }, 800, 300));
    }
}
