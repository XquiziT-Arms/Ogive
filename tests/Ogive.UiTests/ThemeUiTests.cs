using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ogive.Controls;
using Ogive.Design;
using Ogive.Features.Shell;
using Page = Ogive.Features.Shell.Page;

namespace Ogive.Tests;

/// <summary>Switching the theme kept a little every time: a pen and a listener per
/// dashed legend line (<c>StrokeDashArray</c>), and a value on the window (Avalonia adds one at each change of the
/// application's theme and never removes it). The legends draw with <see cref="DashedLine"/> and the theme is set on
/// the window; the window, its tooltips and its legends still follow it.</summary>
public sealed class ThemeUiTests
{
    static void Settle() { for (int i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs(); }

    /// <summary>How many value frames Avalonia keeps on an object (its private ValueStore).</summary>
    static int Frames(AvaloniaObject o)
    {
        var store = typeof(AvaloniaObject).GetFields(BindingFlags.Instance | BindingFlags.NonPublic).Select(f => f.GetValue(o)).FirstOrDefault(v => v?.GetType().Name == "ValueStore");
        var frames = store?.GetType().GetField("_frames", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(store) as System.Collections.ICollection;
        Assert.True(frames != null, "Avalonia's ValueStore changed: update this count");
        return frames!.Count;
    }

    [Fact]
    public void Switching_the_theme_twenty_times_keeps_nothing_and_everything_follows()
    {
        HeadlessUi.Run(() =>
        {
            var was = Application.Current!.RequestedThemeVariant;
            using var shell = TestHome.Shell();
            var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
            window.Show();
            try
            {
                Settle();
                Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
                shell.Page = Page.Ladder;
                Settle();
                shell.Page = Page.Canvas;
                Settle();
                var legends = window.GetVisualDescendants().OfType<DashedLine>().ToList();
                Assert.Equal(2, legends.Count);   // the canvas's Gordon's line and the ladder's barrel nodes
                Assert.DoesNotContain(window.GetVisualDescendants().OfType<Shape>(), s => s.StrokeDashArray is { Count: > 0 });

                shell.Dark = !shell.Dark;
                Settle();
                shell.Dark = !shell.Dark;
                Settle();
                int frames = Frames(window);
                for (int i = 0; i < 20; i++) { shell.Dark = !shell.Dark; Settle(); }
                Assert.InRange(Frames(window), 0, frames + 1);

                // the window, its legends and its tooltips follow the theme
                var button = window.FindControl<Button>("SearchButton")!;
                var tipProperty = (AvaloniaProperty)typeof(ToolTip).GetField("ToolTipProperty", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(null)!;
                foreach (bool dark in new[] { false, true })
                {
                    shell.Dark = dark;
                    Settle();
                    var theme = dark ? ThemeVariant.Dark : ThemeVariant.Light;
                    var colours = dark ? Palette.Dark : Palette.Light;
                    Assert.Equal(theme, window.ActualThemeVariant);
                    Assert.All(legends, l => Assert.Equal(colours.TextMuted, Assert.IsAssignableFrom<ISolidColorBrush>(l.Stroke).Color));
                    ToolTip.SetIsOpen(button, true);
                    Settle();
                    Assert.Equal(theme, Assert.IsType<ToolTip>(button.GetValue(tipProperty)).ActualThemeVariant);
                    ToolTip.SetIsOpen(button, false);
                    Settle();
                }
            }
            finally
            {
                window.Close();
                Application.Current.RequestedThemeVariant = was;
            }
        });
    }
}
