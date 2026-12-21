using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Access;
using Ogive.SelfTest;
using Xunit;
using static Ogive.Tests.FocusTests;

namespace Ogive.Tests;

/// <summary>The Accessibility page in the real window, its options on the window, a chart's table
/// in place of its drawing (shown, read, hidden), and Tab reaching every control on the main screen and the sheets.</summary>
public sealed class W56AccessUiTests
{
    static void Key(Window w, PhysicalKey key)
    {
        w.KeyPressQwerty(key, RawInputModifiers.None);
        w.KeyReleaseQwerty(key, RawInputModifiers.None);
        Settle();
    }

    [Fact]
    public void The_page_takes_the_keys_names_every_control_Tab_reaches_them_all_and_Escape_gives_the_keys_back()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var was = Application.Current!.RequestedThemeVariant;
            var (window, shell, anchor) = Start();
            using var _shell = shell;
            try
            {
                shell.ShowAccessCommand.Execute(null);
                Settle();
                Assert.True(shell.Access.IsOpen);
                Assert.True(shell.AnyOverlay);
                var view = Find<AccessView>(window)!;
                Assert.True(Inside(window, view), "the keys are not on the page; focus is on " + window.FocusManager!.GetFocusedElement());
                foreach (bool dark in new[] { false, true })
                {
                    shell.Dark = dark;
                    Settle();
                    Assert.Empty(NameAudit.Check(window, "access"));
                    Assert.Empty(KeyAudit.Check(window, "access"));
                    var swatches = view.GetVisualDescendants().OfType<InkSwatch>().ToList();
                    Assert.Equal(Design.ChartInk.Count, swatches.Count);
                    Assert.All(swatches, s => Assert.False(string.IsNullOrWhiteSpace(ControlAutomationPeer.CreatePeerForElement(s).GetName())));
                }
                Key(window, PhysicalKey.Escape);
                Assert.False(shell.Access.IsOpen);
                Assert.False(shell.AnyOverlay);
                Assert.Same(anchor, window.FocusManager!.GetFocusedElement());
            }
            finally
            {
                shell.Access.Close();
                Application.Current.RequestedThemeVariant = was;
                window.Close();
            }
        });
    }

    [Fact]
    public void The_reading_options_change_the_whole_window_and_go_when_switched_off()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var (window, shell, _) = Start();
            using var _shell = shell;
            try
            {
                var shown = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text) && t.LetterSpacing == 0).ToList();
                var text = shown.First(t => t.TextWrapping == Avalonia.Media.TextWrapping.NoWrap);   // a label
                var para = shown.First(t => t.TextWrapping == Avalonia.Media.TextWrapping.Wrap && t.MaxLines == 0 && !t.Classes.Contains("keepspacing"));   // running text
                // The caution line left the 36-pixel message row for a line of its own, so it spreads out too
                var caution = shown.Single(t => t.Name == "SimNote");
                Assert.DoesNotContain(shown, t => t.Classes.Contains("keepspacing"));
                var button = window.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Classes.Contains("o") && b.Classes.Contains("icon"));
                var plainFont = text.FontFamily;
                Assert.Equal(0, text.LetterSpacing);
                Assert.True(button.Bounds.Height < 34);

                shell.Access.EasyRead = shell.Access.WideSpacing = shell.Access.BigTargets = true;
                Settle();
                Assert.True(window.Classes.Contains("easyread") && window.Classes.Contains("widespace") && window.Classes.Contains("bigtargets"));
                Assert.NotEqual(plainFont, text.FontFamily);
                Assert.Contains("Atkinson Hyperlegible", text.FontFamily.ToString());
                Assert.True(para.LetterSpacing > 0 && para.LineSpacing > 0);   // running text spreads out
                Assert.Equal(0, text.LetterSpacing);   // labels, values and fixed strips keep their room
                Assert.True(caution.LetterSpacing > 0);
                Assert.True(button.Bounds.Height >= 34, $"an icon button is {button.Bounds.Height} px tall");
                Assert.True(button.Bounds.Width >= 34);

                shell.Access.EasyRead = shell.Access.WideSpacing = shell.Access.BigTargets = false;
                Settle();
                Assert.False(window.Classes.Contains("easyread") || window.Classes.Contains("widespace") || window.Classes.Contains("bigtargets"));
                Assert.Equal(plainFont, text.FontFamily);
                Assert.Equal(0, para.LetterSpacing);
            }
            finally
            {
                shell.Access.EasyRead = shell.Access.WideSpacing = shell.Access.BigTargets = false;
                window.Close();
            }
        });
    }

    static ManualChartModel Three => new([new(40, 41, false), new(42, 43.5, true), new(44, 44.2, false)], "gr")
    {
        PublishedName = "Published", ModelName = "Model estimate",
    };

    [Fact]
    public void A_chart_shows_its_table_reads_it_out_and_hides_it_again()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            bool was = DrawnChart.TablesAlways;
            var chart = new ManualChart { Model = Three };
            var window = new Window { Content = chart, Width = 600, Height = 400 };
            window.Show();
            Settle();
            try
            {
                Assert.False(chart.ShowTable);
                Assert.Null(chart.TablePanel);
                var peer = ControlAutomationPeer.CreatePeerForElement(chart);
                Assert.Equal(AutomationControlType.Table, peer.GetAutomationControlType());
                Assert.Contains("points: 3", peer.GetHelpText());
                Assert.Equal(3, peer.GetChildren().Count);   // a row each while drawn
                Assert.Equal("Published: 42.0 gr, Model estimate: 43.5 gr, Difference: 1.5 gr", peer.GetChildren()[1].GetName());

                // the menu says what it does, and does it
                var item = Assert.IsType<MenuItem>(Assert.Single(chart.ContextMenu!.Items));
                chart.ContextMenu.Open(chart);
                Settle();
                Assert.Equal("Show as table", item.Header);
                chart.ContextMenu.Close();
                chart.ShowTable = true;
                Settle();
                var panel = Assert.IsAssignableFrom<Border>(chart.TablePanel);
                Assert.True(panel.IsEffectivelyVisible);
                Assert.Equal("Chart as a table", AutomationProperties.GetName(panel));
                var cells = panel.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("chart-table-cell")).Select(t => t.Text).ToList();
                Assert.Equal(9, cells.Count);
                Assert.Contains("43.5 gr", cells);
                chart.ContextMenu.Open(chart);
                Settle();
                Assert.Equal("Show as chart", item.Header);
                chart.ContextMenu.Close();

                // its own button puts the drawing back and the keys on the chart's window, not lost
                var hide = panel.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("chart-table-hide"));
                hide.Focus(NavigationMethod.Tab);
                hide.Command?.Execute(null);
                hide.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Settle();
                Assert.False(chart.ShowTable);
                Assert.Null(chart.TablePanel);

                // the page's switch shows every chart's table; one's own choice still wins
                DrawnChart.TablesAlways = true;
                Settle();
                Assert.True(chart.ShowTable);
                Assert.NotNull(chart.TablePanel);
                chart.ShowTable = false;
                Settle();
                Assert.Null(chart.TablePanel);
                DrawnChart.TablesAlways = false;
                Settle();
                Assert.False(chart.ShowTable);

                // new data while the keys are on the table's button: they go to the new table's button
                chart.ShowTable = true;
                Settle();
                var first = chart.TablePanel!.GetVisualDescendants().OfType<Button>().Single();
                first.Focus(NavigationMethod.Tab);
                chart.Model = Three with { PublishedName = "Again" };
                Settle();
                var focused = Assert.IsType<Button>(window.FocusManager!.GetFocusedElement());
                Assert.NotSame(first, focused);
                Assert.Same(chart, focused.GetVisualAncestors().OfType<ManualChart>().FirstOrDefault());

                // new data, new table
                chart.ShowTable = true;
                chart.Model = Three with { Points = [new(50, 51, false)] };
                Settle();
                Assert.Equal(3, chart.TablePanel!.GetVisualDescendants().OfType<TextBlock>().Count(t => t.Classes.Contains("chart-table-cell")));
                chart.Model = ManualChartModel.Empty;
                Settle();
                Assert.Contains(chart.TablePanel!.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "No data to show yet.");
            }
            finally
            {
                DrawnChart.TablesAlways = was;
                window.Close();
            }
        });
    }

    [Fact]
    public void Tab_reaches_every_control_on_the_main_screen_and_its_sheets_in_both_themes()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var was = Application.Current!.RequestedThemeVariant;
            var (window, shell, _) = Start();
            using var _shell = shell;
            try
            {
                foreach (bool dark in new[] { true, false })
                {
                    shell.Dark = dark;
                    Settle();
                    Assert.Empty(KeyAudit.Check(window, "canvas"));
                    foreach (var which in new[] { "about", "shortcuts", "lessons", "access", "equipment" })
                    {
                        var (open, close, _) = OpenSheet(which, window, shell);
                        Settle();
                        Assert.True(open(), which);
                        Assert.Empty(KeyAudit.Check(window, which));
                        close();
                        Settle();
                    }
                }
            }
            finally
            {
                Application.Current.RequestedThemeVariant = was;
                window.Close();
            }
        });
    }

    [Fact]
    public void The_check_names_a_button_Tab_cannot_reach()
    {
        HeadlessUi.Run(() =>
        {
            var reached = new Button { Content = "One" };
            var lost = new Button { Content = "Two", Name = "Lost" };
            var panel = new StackPanel { Children = { reached, new Border { Child = lost } } };
            var window = new Window { Content = panel, Width = 300, Height = 200 };
            window.Show();
            Settle();
            try
            {
                Assert.Empty(KeyAudit.Check(window, "test"));
                var walk = KeyAudit.Walk(window, null, window);
                Assert.Contains(reached, walk);
                Assert.Contains(lost, walk);
                walk.Remove(lost);   // as if Tab had passed it by
                Assert.Equal(["NO KEY test: Button#Lost 'Two'"], KeyAudit.Unreached(window, walk, "test").ToList());
            }
            finally { window.Close(); }
        });
    }
}
