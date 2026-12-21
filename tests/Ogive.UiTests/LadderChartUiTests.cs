using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Ogive.Controls;
using Xunit;

namespace Ogive.Tests;

/// <summary>The ladder chart draws at any width. Its labels are kept inside the plot; on a chart
/// narrower than a label that used to throw from <c>Math.Clamp</c> and take the screen down.</summary>
public sealed class LadderChartUiTests
{
    static LadderChartModel Model() => new(
        [new(40.0, 870, 3600, true), new(40.5, 880, 3700, true), new(41.0, 890, 3800, true), new(41.5, 900, 3900, true)],
        "gr", "m/s", "bar")
    {
        PressureLimit = 3850, LoadCharge = 41.3, AxisName = "Charge",
        Nodes = [new(40.7, "Node 6", Grt.Core.ObtTool.NodeLevel.Normal)],
    };

    [Fact]
    public void Labels_wider_than_the_plot_are_kept_in_without_throwing()
    {
        Assert.Equal(10, LadderChart.Within(5, 10, 3));      // the bounds cross: the low one wins
        Assert.Equal(12, LadderChart.Within(12, 10, 30));
        Assert.Equal(30, LadderChart.Within(40, 10, 30));
    }

    [Theory]
    [InlineData(40, 60)]
    [InlineData(90, 90)]
    [InlineData(800, 300)]
    public void The_chart_draws_at_any_size(double width, double height)
    {
        HeadlessUi.Run(() =>
        {
            var chart = new LadderChart { Model = Model(), Selected = 1, Width = width, Height = height };
            var window = new Window { Content = chart, Width = Math.Max(width, 100), Height = Math.Max(height, 100) };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            chart.Measure(new Size(width, height));
            chart.Arrange(new Rect(0, 0, width, height));
            using (var ctx = new DrawingGroup().Open()) chart.Render(ctx);
            window.Close();
        });
    }
}
