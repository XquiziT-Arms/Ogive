using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ogive.Core;
using Ogive.Features.Shell;
using Ogive.SelfTest;
using Page = Ogive.Features.Shell.Page;

namespace Ogive.Tests;

/// <summary>With Gordon's comparison under each step, the ladder's foot ("Each step is a
/// simulation…" and "Under each step…") ran past the edge of its column in French and Greek, because it sat in a
/// horizontal panel that never wraps. It now wraps under the shield. Headless letters are wider than Inter's, so the
/// long foot is too wide for the column here in any of these languages: unwrapped, the fit check reports it.</summary>
public sealed class LadderFootUiTests
{
    [Theory]
    [InlineData("fr")]
    [InlineData("el")]
    [InlineData("en")]
    public void The_ladder_foot_with_the_comparison_wraps_inside_its_column(string lang) => HeadlessUi.RunAsync(async () =>
    {
        Loc.Use(lang);
        try
        {
            using var shell = TestHome.Shell();
            var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
            window.Show();
            async Task Settle() { for (int i = 0; i < 8; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(10); } }
            await Settle();
            Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
            shell.Page = Page.Ladder;
            await Settle();
            // the text the ladder shows when its steps are compared with Gordon's model (LadderViewModel.Show)
            string foot = Loc.T("Ladder.EachStepIsASimulation") + " " + Loc.T("Ladder.GordonFoot");
            shell.Ladder.FootText = foot;
            await Settle();
            Assert.Equal(foot, shell.Ladder.FootText);

            var shown = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == foot);
            Assert.True(shown.IsEffectivelyVisible && shown.Bounds.Width > 0);
            var bad = FitAudit.Check(window, "ladder-" + lang).Where(l => l.Contains(foot)).ToList();
            Assert.True(bad.Count == 0, string.Join("\n", bad));
            window.Close();
        }
        finally
        {
            Loc.Use("en");
        }
    });
}
