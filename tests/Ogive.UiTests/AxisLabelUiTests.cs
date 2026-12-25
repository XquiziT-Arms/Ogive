using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Ogive.Controls;
using Ogive.Design;
using Xunit;

namespace Ogive.Tests;

/// <summary>The curve chart's Y labels fit inside it: a pressure axis up to 100,000 psi showed "00,000" when the left
/// edge was a fixed 46 px, and a small axis keeps that 46.</summary>
public sealed class AxisLabelUiTests
{
    static ChartModel Curve(double peak, string unit) => new(
        Enumerable.Range(0, 60).Select(i => i * 0.01).ToArray(),
        Enumerable.Range(0, 60).Select(i => peak * Math.Sin(Math.PI * i / 59)).ToArray(),
        ChartTone.Pressure, "ms", unit);

    static IReadOnlyList<(string Text, double Left)> Labels(ChartModel model, double width = 640) => Labels(model, out _, width);

    static IReadOnlyList<(string Text, double Left)> Labels(ChartModel model, out double plotLeft, double width = 640)
    {
        bool motion = Tokens.Motion;
        Tokens.Motion = false;
        try
        {
            var chart = new CurveChart { Model = model };
            var window = new Window { Content = chart, Width = 900, Height = 400 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            chart.Measure(new Size(width, 280));
            chart.Arrange(new Rect(0, 0, width, 280));
            var labels = chart.YLabelLefts();
            plotLeft = chart.PlotLeft;
            window.Close();
            return labels;
        }
        finally { Tokens.Motion = motion; }
    }

    [Theory]
    [InlineData(98000, "psi")]
    [InlineData(140000, "psi")]
    [InlineData(1200000, "kPa")]
    public void Every_Y_label_starts_inside_the_chart(double peak, string unit)
    {
        HeadlessUi.Run(() =>
        {
            var labels = Labels(Curve(peak, unit));
            Assert.NotEmpty(labels);
            Assert.All(labels, l => Assert.True(l.Left >= 0, $"\"{l.Text}\" starts at {l.Left:F1}"));
        });
    }

    [Fact]
    public void A_small_axis_keeps_the_usual_left_edge_and_a_big_one_widens_it()
    {
        HeadlessUi.Run(() =>
        {
            // short labels ("0" to "40") fit in the usual 46 px, so the plot doesn't move (the headless test font is
            // wider than Inter, so a four-digit axis already widens it here)
            Labels(Curve(36, "%"), out double small);
            Assert.Equal(46, small);
            Labels(Curve(98000, "psi"), out double big);
            Assert.True(big > 46, $"plot left {big}");
        });
    }
}
