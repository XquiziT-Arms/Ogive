using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Ogive.Controls;
using Ogive.Core;
using Xunit;

namespace Ogive.Tests;

/// <summary>The Distribution region's histogram draws at any size, tiny, zero or not a number, and
/// with bins and marks that hold nothing sensible, without throwing or hanging; its legend swatch too.</summary>
public sealed class HistogramChartUiTests
{
    public static TheoryData<double, double> Sizes() => new()
    {
        { 1, 1 }, { 0, 0 }, { double.NaN, double.NaN }, { double.NaN, 220 }, { 400, double.NaN }, { 119, 89 }, { 120, 90 }, { 400, 220 },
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

    static HistogramModel Pressure => new(McHistogram.Of(Enumerable.Range(0, 300).Select(i => 3900 + 2.0 * (i % 97))), true)
    {
        Marks = [new(HistMarkKind.Own, 3990), new(HistMarkKind.Mean, 3995), new(HistMarkKind.P5, 3910), new(HistMarkKind.P95, 4080), new(HistMarkKind.Ceiling, 4100)],
        AxisName = "Peak pressure", Unit = "bar", CeilingLabel = "ceiling 4,100 bar",
    };

    [Theory, MemberData(nameof(Sizes))]
    public void The_histogram_draws_at_any_size(double width, double height)
    {
        HeadlessUi.RunNoHang(() =>
        {
            Draw(new HistogramChart { Model = Pressure }, width, height);
            Draw(new HistogramChart(), width, height);
            foreach (var kind in Enum.GetValues<HistMarkKind>()) Draw(new HistSwatch { Kind = kind, Pressure = true }, width, height);
        });
        if (double.IsFinite(width) && double.IsFinite(height) && (width < 120 || height < 90)) Assert.Null(HistogramChart.PlotIn(new Size(width, height)));
    }

    public static IEnumerable<TheoryDataRow<string>> Cases() =>
        new[] { "empty", "one bin", "NaN marks", "infinite marks", "ceiling far off", "huge", "zero width" }.Select(n => new TheoryDataRow<string>(n));

    static HistogramModel Model(string name) => name switch
    {
        "empty" => HistogramModel.Empty with { Marks = [new(HistMarkKind.Ceiling, 4000)] },
        "one bin" => new(new McHistogram(2850, 5, [40]), false) { Marks = [new(HistMarkKind.Own, 2850), new(HistMarkKind.Mean, 2850)] },
        "NaN marks" => Pressure with { Marks = [new(HistMarkKind.Mean, double.NaN), new(HistMarkKind.Ceiling, double.NaN)] },
        "infinite marks" => Pressure with { Marks = [new(HistMarkKind.P5, double.NegativeInfinity), new(HistMarkKind.Ceiling, double.PositiveInfinity)] },
        "ceiling far off" => Pressure with { Marks = [new(HistMarkKind.Ceiling, 9_000)] },
        "huge" => new(new McHistogram(0, 1e300, [1, 2]), true) { Marks = [new(HistMarkKind.Ceiling, 1e300)] },
        _ => new(new McHistogram(100, 0, [3, 4]), false),
    };

    [Theory, MemberData(nameof(Cases))]
    public void A_histogram_with_nothing_sensible_draws_and_never_divides_by_zero(string name)
    {
        var m = Model(name);
        var (x0, x1) = HistogramGeometry.Range(m);
        Assert.True(x1 > x0 && double.IsFinite(x0) && double.IsFinite(x1), $"{name}: {x0}..{x1}");
        var (step, rows) = HistogramGeometry.Counts(m);
        Assert.True(step > 0 && double.IsFinite(step) && rows >= 1, name);
        HeadlessUi.RunNoHang(() => Draw(new HistogramChart { Model = m }, 400, 220));
    }

    [Fact]
    public void A_ceiling_off_the_range_is_shown_at_the_edge_it_lies_past()
    {
        var m = Pressure with { Marks = [new(HistMarkKind.Ceiling, 9_000)] };
        var (x0, x1) = HistogramGeometry.Range(m);
        Assert.True(x1 < 9_000);   // a far ceiling does not squash the bars
        Assert.Equal(1, HistogramGeometry.At(9_000, x0, x1, out int off), 9);
        Assert.Equal(1, off);
        Assert.Equal(0, HistogramGeometry.At(10, x0, x1, out off), 9);
        Assert.Equal(-1, off);
        HistogramGeometry.At((x0 + x1) / 2, x0, x1, out off);
        Assert.Equal(0, off);
        // a near one widens the range so its line is drawn where it is
        var near = Pressure with { Marks = [new(HistMarkKind.Ceiling, 4120)] };
        Assert.True(HistogramGeometry.Range(near).X1 > 4120);
    }
}
