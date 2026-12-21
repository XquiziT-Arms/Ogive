using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Ogive.Features.Canvas;
using Ogive.Features.Shell;
using Ogive.Tests.Journeys;
using Xunit;
using Page = Ogive.Features.Shell.Page;

namespace Ogive.Tests;

/// <summary>The yellow caution line is there at every start; its × takes it away for the session only.</summary>
public sealed class Round88CautionUiTests
{
    [Fact]
    public void The_cross_takes_the_caution_line_away_until_the_next_start() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home();
        string a = home.CopyExample(GmpLoads.Examples[0]), b = home.CopyExample(GmpLoads.Examples[1]);
        home.Seed(p => p.TourDone = true);
        using (var run = home.Start(width: 1440, height: 900))
        {
            await run.DatabaseReady;
            run.Shell.OpenRecentCommand.Execute(a);
            await run.Until(() => run.Shell.Page == Page.Canvas, "the load");
            run.Settle();
            Assert.True(Line(run).IsEffectivelyVisible);
            run.Click(Line(run).GetVisualDescendants().OfType<Button>().Single(), "the cross");
            run.Settle();
            Assert.False(Line(run).IsEffectivelyVisible);

            run.Shell.OpenRecentCommand.Execute(b);      // another load in the same session: it stays away
            run.Settle();
            Assert.False(Line(run).IsEffectivelyVisible);
        }
        using var again = home.Start(width: 1440, height: 900);
        await again.DatabaseReady;
        again.Shell.OpenRecentCommand.Execute(a);
        await again.Until(() => again.Shell.Page == Page.Canvas, "the load again");
        again.Settle();
        Assert.True(Line(again).IsEffectivelyVisible);
    });

    /// <summary>The whole caution shows: its second line was cut off when it sat in the 36-pixel message row.</summary>
    [Theory]
    [InlineData(1440, 900)]
    [InlineData(960, 540)]
    public void The_whole_caution_shows(int width, int height) => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home();
        string a = home.CopyExample(GmpLoads.Examples[0]);
        home.Seed(p => p.TourDone = true);
        using var run = home.Start(width: width, height: height);
        await run.DatabaseReady;
        run.Shell.OpenRecentCommand.Execute(a);
        await run.Until(() => run.Shell.Page == Page.Canvas, "the load");
        run.Settle();
        var line = Line(run);
        var text = line.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "SimNote");
        // laid out without a height limit: the drawn layout drops the lines that do not fit, so it cannot tell
        using var whole = new Avalonia.Media.TextFormatting.TextLayout(text.Text, new Avalonia.Media.Typeface(text.FontFamily, text.FontStyle, text.FontWeight),
            text.FontSize, text.Foreground, textWrapping: text.TextWrapping, maxWidth: text.Bounds.Width, lineHeight: text.LineHeight);
        Assert.True(whole.Height <= text.Bounds.Height + 1, $"text {whole.Height:0} high ({whole.TextLines.Count} lines, widest {whole.Width:0}) in {text.Bounds.Height:0}");
        var view = run.Window.GetVisualDescendants().OfType<CanvasView>().Single();
        var box = line.TranslatePoint(new Point(0, 0), view)!.Value;
        Assert.True(box.Y + line.Bounds.Height <= view.Bounds.Height + 0.5, $"line ends at {box.Y + line.Bounds.Height:0}, the page at {view.Bounds.Height:0}");
    });

    static Border Line(Run run) => run.Window.GetVisualDescendants().OfType<CanvasView>().Single().FindControl<Border>("CautionLine")!;
}
