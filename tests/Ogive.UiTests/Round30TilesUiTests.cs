using Avalonia.Controls;
using Avalonia.VisualTree;
using Ogive.Core;
using Ogive.Features.Canvas;
using Xunit;
using static Ogive.Tests.FocusTests;

namespace Ogive.Tests;

/// <summary>GMP's other result tiles on the canvas. Today's row stays one line; with all ten tiles
/// the five cards take two lines and every tile shows (the fit itself is checked by Shots: headless fonts differ).</summary>
public sealed class Round30TilesUiTests
{
    [Fact]
    public void All_ten_tiles_show_on_two_lines_and_today_comes_back_on_one() =>
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var view = Find<CanvasView>(window)!;
            var hero = view.FindControl<Grid>("HeroRow")!;
            Assert.Empty(hero.RowDefinitions);

            shell.SetCanvasLayout(CanvasLayout.From([.. ResultTiles.Offered], null, [], false));
            Settle();
            Assert.Equal(3, hero.RowDefinitions.Count);   // two lines and the gap between them
            var cards = hero.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("card") && b.IsEffectivelyVisible).ToList();
            Assert.Equal(5, cards.Count);
            foreach (var name in new[] { "FillTile", "BurntTile", "TimeTile", "EfficiencyTile", "OutflowTile", "SpinTile", "RecoilTile", "FactorsTile" })
            {
                var tile = view.FindControl<Control>(name)!;
                Assert.True(tile.IsEffectivelyVisible && tile.Bounds.Width > 40, name);
                Assert.True(hero.IsVisualAncestorOf(tile), name);
            }

            shell.SetCanvasLayout(CanvasLayout.Today);
            Settle();
            Assert.Empty(hero.RowDefinitions);
            Assert.Equal(3, hero.Children.Count);
            window.Close();
        });
}
