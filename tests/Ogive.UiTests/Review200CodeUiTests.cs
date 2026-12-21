using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Design;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>(code), in the window: the message moves off Help when Help opens over it (N8), the keyboard
/// tip by a ceiling box leaves its unit and caption in view (N6), and the trade-off chart draws its past points in the
/// colours the contrast test checks (N9).</summary>
public sealed class Review200CodeUiTests
{
    static void Settle(int rounds = 3)
    {
        for (int i = 0; i < rounds; i++) Dispatcher.UIThread.RunJobs();
    }

    static Rect At(Control c, Visual to) => new(c.TranslatePoint(default, to)!.Value, c.Bounds.Size);

    static List<Rect> Cards(Window window) => window.GetVisualDescendants().OfType<Border>()
        .Where(b => b.Classes.Contains("overlay") && b.IsEffectivelyVisible && b.Bounds.Width > 0).Select(b => At(b, window)).ToList();

    /// <summary>N8: a message showing when Help opens (from the bar, or by F1 inside a sheet) is placed again, off Help's card.</summary>
    [Fact]
    public void The_message_moves_off_Help_when_Help_opens_over_it()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var shell = TestHome.Shell();
            using var _shell = shell;
            var window = new MainWindow { DataContext = shell, Width = 960, Height = 540 };
            window.Show();
            Settle();
            Assert.True(shell.OpenPath(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")));
            Settle();
            var toast = window.FindControl<Border>("ToastBox")!;

            void Check(string how)
            {
                Assert.True(shell.Learn.IsOpen, how + ": Help did not open");
                var cards = Cards(window);
                Assert.NotEmpty(cards);
                var shown = At(toast, window);
                Assert.True(shown.Height > 0 && shown.Top >= 0 && shown.Bottom <= window.ClientSize.Height, $"{how}: the message is in the window ({shown})");
                foreach (var card in cards) Assert.False(card.Intersects(shown), $"{how}: the message ({shown}) covers Help ({card})");
            }

            // from the bar, with no sheet open: the message sits by the foot, then Help opens over it
            shell.Say("Saved.");
            Settle(6);
            Assert.True(At(toast, window).Bottom > window.ClientSize.Height - 40);
            shell.OpenHelp("days");
            Settle(6);
            Check("from the bar");
            shell.Learn.Close();
            Settle(6);

            // F1 inside a sheet: the sheet closes and Help opens in one go
            var store = new Ogive.Core.Store.SideStore(TestHome.NewFolder("rv200-toast-days"));
            shell.Conditions.Store = () => store;
            shell.OpenConditions();
            Settle(6);
            shell.Say("Saved.");
            Settle(6);
            Assert.True(shell.OpenHelpFromSheet());
            Settle(6);
            Check("by F1");
            shell.Learn.Close();
            window.Close();
        });
    }

    /// <summary>N6: Tab to a ceiling box shows its tip above the box, so the unit and the caption beside it stay in view.</summary>
    [Fact]
    public void The_keyboard_tip_of_a_ceiling_box_leaves_its_unit_and_caption_in_view()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var shell = TestHome.Shell();
            using var _shell = shell;
            var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
            window.Show();
            Settle();
            Assert.True(shell.OpenPath(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")));
            for (int waited = 0; waited < 20_000 && shell.Session?.Latest is not { HasNumbers: true }; waited += 20) { Thread.Sleep(20); Settle(); }
            var tipProperty = (AvaloniaProperty)typeof(ToolTip).GetField("ToolTipProperty", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(null)!;

            void Check(string sheet, TextBox box)
            {
                Assert.True(box.IsEffectivelyEnabled, sheet + ": the box is off");
                Assert.NotNull(ToolTip.GetTip(box));
                var away = window.GetVisualDescendants().OfType<Button>().First(c => c.IsEffectivelyVisible && c.IsEffectivelyEnabled && c.Focusable && ToolTip.GetTip(c) == null);
                away.Focus(NavigationMethod.Pointer);   // the sheet may have put the focus in the box already
                Settle();
                box.Focus(NavigationMethod.Tab);
                Settle(6);
                Assert.Same(box, window.FocusManager!.GetFocusedElement());
                Assert.True(ToolTip.GetIsOpen(box), sheet + ": Tab did not show the tip");
                Assert.Contains(ToolTip.GetPlacement(box), new[] { PlacementMode.Top, PlacementMode.TopEdgeAlignedLeft, PlacementMode.TopEdgeAlignedRight });
                var row = (Grid)box.Parent!;
                var field = At(box, window);
                var beside = row.Children.OfType<TextBlock>().Where(t => Grid.GetRow(t) == Grid.GetRow(box) && Grid.GetColumn(t) > Grid.GetColumn(box) && t.IsEffectivelyVisible).ToList();
                Assert.Equal(2, beside.Count);   // the unit and where the ceiling comes from
                // the tip itself, where the window shows it: above the box, clear of the unit and the caption
                var tip = Assert.IsType<ToolTip>(box.GetValue(tipProperty));
                var top = TopLevel.GetTopLevel(tip);
                Assert.NotNull(top);
                Rect shown;
                if (top == window) shown = At(tip, window);   // the window's overlay layer holds it
                else
                {
                    var (p0, w0) = (top!.PointToScreen(default), window.PointToScreen(default));
                    shown = new Rect(new Point(p0.X - w0.X, p0.Y - w0.Y) / window.RenderScaling, top.ClientSize);
                }
                Assert.True(shown.Width > 0 && shown.Height > 0, $"{sheet}: the tip has no size ({shown})");
                Assert.True(shown.Bottom <= field.Top + 1, $"{sheet}: the tip ({shown}) is not above the box ({field})");
                foreach (var t in beside) Assert.False(At(t, window).Intersects(shown), $"{sheet}: the tip ({shown}) covers \"{t.Text}\" ({At(t, window)})");
                window.FindControl<Button>("SearchButton")!.Focus(NavigationMethod.Tab);
                Settle();
                Assert.False(ToolTip.GetIsOpen(box));
            }

            var explorer = new Ogive.Core.Store.SideStore(TestHome.NewFolder("rv200-tip-explorer"));
            shell.Explorer.Store = () => explorer;
            shell.OpenExplorer();
            Settle(6);
            Check("explorer", window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "CeilingText" && t.IsEffectivelyVisible));
            shell.Explorer.Close();
            Settle();

            var spreads = new Ogive.Core.Store.SideStore(TestHome.NewFolder("rv200-tip-spreads"));
            shell.Spreads.Store = () => spreads;
            shell.OpenSpreads();
            Settle(6);
            shell.Spreads.Tab = Ogive.Features.Spreads.SpreadsViewModel.DistributionTab;   // the ceiling is on the Distribution tab
            Settle(6);
            var ceiling = window.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "CeilingBox" && t.IsEffectivelyVisible);
            Assert.NotNull(ceiling);
            Check("spreads", ceiling!);
            shell.Spreads.Close();
            window.Close();
        });
    }

    static IEnumerable<Drawing> Flat(Drawing d) => d is DrawingGroup g ? g.Children.SelectMany(Flat) : [d];

    static Color? ColorOf(IBrush? b) => (b as ISolidColorBrush)?.Color;

    /// <summary>N9: the contrast test checks the line colours and the shade; this checks the chart draws with them: the
    /// shade past the ceiling, and every past point's cross and dotted line in its line's full colour.</summary>
    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void The_trade_off_chart_draws_past_points_in_the_full_line_colour_on_the_shade(string theme)
    {
        HeadlessUi.Run(() =>
        {
            var p = theme == "dark" ? Palette.Dark : Palette.Light;
            static TradeSeries Line(int ink, string name, int pastFrom) => new(ink, name, name,
                Enumerable.Range(0, 7).Select(i => new TradePoint(40 + i * 0.5, 2700 + i * 30, 3800 + i * 120, i >= pastFrom, name)).ToList());
            var model = new TradeChartModel([Line(0, "Own", 5), Line(1, "Quick", 3), Line(2, "Slow", 99)])
            {
                XName = "Charge", XUnit = "gr", YName = "Velocity", YUnit = "ft/s", Y2Name = "Peak pressure", Y2Unit = "bar",
                Ceiling = 4300, CeilingAxis = 2, CeilingLabel = "Ceiling",
            };
            var chart = new TradeoffChart { Model = model };
            var window = new Window { Content = chart, Width = 900, Height = 500, RequestedThemeVariant = theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light };
            window.Show();
            Settle();
            chart.Measure(new Size(700, 400));
            chart.Arrange(new Rect(0, 0, 700, 400));
            Assert.Equal(p, Palette.Of(chart));
            var group = new DrawingGroup();
            using (var ctx = group.Open()) chart.Render(ctx);
            var drawn = Flat(group).OfType<GeometryDrawing>().ToList();
            Assert.NotEmpty(drawn);

            // the shade past the ceiling
            Assert.Contains(drawn, d => d.Geometry is { Bounds: { Width: > 0, Height: > 0 } } && ColorOf(d.Brush) == TradeGeometry.Wash(p));
            var dotted = drawn.Where(d => d.Pen?.DashStyle?.Dashes is { Count: 2 } ds && ds[0] < 0.1).ToList();
            var crosses = drawn.Where(d => d.Pen is { Thickness: 1.5 } && d.Pen.DashStyle == null).ToList();
            foreach (var (ink, pastFrom) in new[] { (0, 5), (1, 3) })
            {
                var full = TradeGeometry.Ink(p, ink).Color;
                // the line past the ceiling: dotted, in the full colour (both axes)
                Assert.Contains(dotted, d => ColorOf(d.Pen!.Brush) == full);
                // each past point: crossed in the full colour, two strokes a point, on both axes
                int past = 7 - pastFrom;
                Assert.True(crosses.Count(d => ColorOf(d.Pen!.Brush) == full) >= past * 2 * 2, $"{theme}: line {ink} has too few crosses in {full}");
            }
            // nothing past the ceiling is drawn dimmed: every dotted line and cross is one of the six full colours
            var inks = Enumerable.Range(0, 6).Select(i => TradeGeometry.Ink(p, i).Color).ToHashSet();
            Assert.All(dotted.Concat(crosses), d => Assert.Contains(ColorOf(d.Pen!.Brush) ?? default, inks));
            Assert.DoesNotContain(dotted, d => ColorOf(d.Pen!.Brush) == TradeGeometry.Ink(p, 2).Color);   // the line never past has none
            window.Close();
        });
    }
}
