using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Ogive.Core;
using Ogive.Features.Canvas;
using Ogive.Tests.Journeys;
using Xunit;

namespace Ogive.Tests;

/// <summary>Help in the window: the Help button in the top bar and on the Library's first page (WN1, WN2), the Manual
/// check and Cases rows (WN4), and the canvas's view switch giving up its words before the tools' (WN12).</summary>
public sealed class Round30HelpUiTests
{
    /// <summary>WN1: the top bar's Help button is there and opens the help, on the Library and over a load.</summary>
    [Theory]
    [InlineData(1440, 900)]
    [InlineData(960, 540)]
    public void The_top_bar_has_a_Help_button_that_opens_the_help(double w, double h) => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home().Seed(p => p.TourDone = true);
        using var run = home.Start(width: w, height: h);
        await run.DatabaseReady;
        run.Settle();
        var help = run.Window.FindControl<Button>("HelpButton")!;
        Assert.True(help.IsEffectivelyVisible && help.Bounds.Width >= 24, "the Help button is not usable");
        Assert.Equal(Loc.T("Learn.Tab.Help"), AutomationProperties.GetName(help));
        Assert.NotNull(ToolTip.GetTip(help));
        var bar = run.Window.FindControl<Control>("BarGrid")!;
        Assert.True(help.TranslatePoint(new Point(help.Bounds.Width, 0), bar)!.Value.X <= bar.Bounds.Width + 0.5, "the Help button is past the bar");
        // the first page: the help tile and the Manual check and Cases rows
        foreach (var name in new[] { "HelpTile", "ManualRow", "CasesRow" })
            Assert.True(run.Window.GetVisualDescendants().OfType<Button>().Any(b => b.Name == name), name + " is missing");
        help.Command!.Execute(null);
        run.Settle();
        Assert.True(run.Shell.Learn.IsOpen && run.Shell.Learn.IsHelpTab);
        Assert.Equal(HelpPages.All[0].Id, run.Shell.Learn.PageId);
    });

    /// <summary>WN12: in Spanish the view switch's words go first, the tools keep theirs a while longer, and the tools never
    /// sit over the switch, at any width.</summary>
    [Fact]
    public void In_Spanish_the_view_switch_gives_up_its_words_before_the_tools() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home().Seed(p => { p.TourDone = true; p.Language = "es"; });
        string file = home.CopyExample(GmpLoads.Examples[0]);
        try
        {
            using var run = home.Start(width: 2600, height: 1000);
            Assert.True(run.Shell.OpenPath(file));
            await run.Computed();
            var canvas = run.Window.GetVisualDescendants().OfType<CanvasView>().Single();
            var seen = new HashSet<(bool View, bool Tools)>();
            for (double w = 2600; w >= 1280; w -= 40)
            {
                run.Window.Width = w;
                run.Settle();
                run.Settle();
                var shown = canvas.WordsShown;
                seen.Add(shown);
                var pinRow = run.Window.GetVisualDescendants().OfType<Grid>().First(g => g.Name == "PinRow");
                var seg = pinRow.GetVisualDescendants().OfType<Control>().First(c => c.Name == "ViewSeg");
                var tools = run.Window.GetVisualDescendants().OfType<StackPanel>().First(p => p.Name == "Tools");
                double left = tools.TranslatePoint(new Point(0, 0), pinRow)!.Value.X;
                Assert.True(left >= seg.Bounds.Right, $"at {w}: the tools start at {left}, over the view switch ending at {seg.Bounds.Right}");
            }
            Assert.Contains((true, true), seen);
            Assert.Contains((false, true), seen);   // the tools' words outlast the switch's
        }
        finally { Loc.Use("en"); }
    });
}
