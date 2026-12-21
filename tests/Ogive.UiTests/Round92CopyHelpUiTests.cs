using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Learn;
using Xunit;
using static Ogive.Tests.FocusTests;

namespace Ogive.Tests;

/// <summary>The help's words can be selected and copied (Ctrl+C, Cmd+C on a Mac, or right-click ▸ Copy), and a
/// click on a search hit still opens its page.</summary>
public sealed class Round92CopyHelpUiTests
{
    [Fact]
    public void A_help_paragraph_selects_and_has_a_Copy_item_and_a_clicked_hit_still_opens_its_page()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var (window, shell, _) = Start();
            using var _shell = shell;
            shell.OpenHelp(HelpPages.All[0].Id);
            Settle();
            var view = Find<LearnView>(window)!;
            var paragraph = view.FindControl<ItemsControl>("ParagraphList")!.GetVisualDescendants().OfType<MarkedText>().First();
            Assert.IsAssignableFrom<SelectableTextBlock>(paragraph);
            paragraph.SelectAll();
            Assert.Equal(shell.Learn.Marked[0].Text, paragraph.SelectedText);
            var menu = Assert.IsType<MenuFlyout>(paragraph.ContextFlyout);
            Assert.Equal(Loc.T("KeysR79.Copy"), Assert.IsType<MenuItem>(Assert.Single(menu.Items)).Header);

            shell.Learn.HelpQuery = "comparator";
            Settle();
            var hits = view.FindControl<ItemsControl>("HitList")!;
            var button = hits.GetVisualDescendants().OfType<Button>().First();
            var excerpt = button.GetVisualDescendants().OfType<MarkedText>().Single();
            Assert.False(excerpt.IsHitTestVisible);
            var first = shell.Learn.Hits[0].Hit;
            var at = excerpt.TranslatePoint(new Point(excerpt.Bounds.Width / 2, excerpt.Bounds.Height / 2), window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Settle();
            Assert.Equal(first.PageId, shell.Learn.PageId);
            window.Close();
        });
    }
}
