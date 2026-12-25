using Avalonia.Controls;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.BulletDrag;
using Avalonia.VisualTree;
using Xunit;

namespace Ogive.Tests;

/// <summary>The bullet drag sheet's speed column was a fixed 90 px ("Geschwindigkeit (ft/s)" ran 35 past it)
/// and a twist row's speed did not wrap ("2 670 ft/s (это снаряжение)" ran 9 past it). The column takes its widest
/// text, the row's speed wraps.</summary>
public sealed class BulletDragFitUiTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("fi")]
    [InlineData("ru")]
    public void The_table_and_the_twist_rows_fit(string lang)
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use(lang);
            try
            {
                using var session = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
                var book = BulletLots.Open(new SideStore(TestHome.NewFolder("drag-fit-" + lang)));
                var vm = new BulletDragViewModel();
                vm.Open(() => session, () => book, UnitSet.Imperial);
                vm.NoseText = Format.Number(0.63, 2);
                Assert.True(vm.HasTable, vm.Problem);
                var window = new Window { Content = new BulletDragView { DataContext = vm }, Width = 960, Height = 900 };
                Avalonia.Controls.NameScope.SetNameScope(window, new Avalonia.Controls.NameScope());   // FitAudit looks for "Root"
                window.Show();
                for (int i = 0; i < 6; i++) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                // the headless font is wider than Inter, so the shape is checked, not FitAudit's every line: every
                // speed (heading and rows) has the room its text takes, and a twist row's speed wraps
                var view = (BulletDragView)window.Content!;
                var speeds = view.GetVisualDescendants().OfType<TextBlock>()
                    .Where(t => Grid.GetColumn(t) == 1 && t.Parent is Grid g && g.ColumnDefinitions.Count == 5).ToList();
                Assert.True(speeds.Count > 2);
                Assert.Contains(speeds, t => t.Text == vm.SpeedHeading);
                foreach (var t in speeds)
                {
                    var layout = new Avalonia.Media.TextFormatting.TextLayout(t.Text, new Avalonia.Media.Typeface(t.FontFamily, t.FontStyle, t.FontWeight), t.FontSize, t.Foreground);
                    Assert.True(layout.Width <= t.Bounds.Width + 1, $"\"{t.Text}\" takes {layout.Width:0}, has {t.Bounds.Width:0}");
                }
                var twists = view.GetVisualDescendants().OfType<TextBlock>().Where(t => vm.Twists.Any(r => r.Velocity == t.Text)).ToList();
                Assert.NotEmpty(twists);
                Assert.All(twists, t => Assert.Equal(Avalonia.Media.TextWrapping.Wrap, t.TextWrapping));
                window.Close();
            }
            finally { Loc.Use("en"); }
        });
    }
}
