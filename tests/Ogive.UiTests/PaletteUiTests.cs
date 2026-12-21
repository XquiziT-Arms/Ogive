using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ogive.Core;
using Ogive.Features.Palette;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>The command box on screen. Ctrl+K (⌘K) opens it from the window, each command shows
/// its keys in a chip, the count is a polite live region a screen reader says as the list changes, and the box fits
/// the least window (960×540) and the default one.</summary>
public sealed class PaletteUiTests
{
    static void Settle(int rounds = 4) { for (int i = 0; i < rounds; i++) Dispatcher.UIThread.RunJobs(); }

    static Rect In(Control c, Visual to) => new(c.TranslatePoint(default, to)!.Value, c.Bounds.Size);

    [Theory]
    [InlineData(960, 540)]
    [InlineData(1280, 672)]
    [InlineData(1440, 900)]
    public void The_box_opens_with_the_key_shows_keys_says_its_count_and_fits(int width, int height)
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var shell = TestHome.Shell();
            using var _shell = shell;
            var window = new MainWindow { DataContext = shell, Width = width, Height = height };
            window.Show();
            Settle();
            Assert.True(shell.OpenPath(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")));
            Settle();

            var command = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
            window.KeyPress(Key.K, command, PhysicalKey.K, "k");
            Settle();
            Assert.True(shell.Palette.IsOpen);
            shell.Palette.Query = "save";
            Settle(6);

            var view = window.GetVisualDescendants().OfType<PaletteView>().Single();
            var card = view.FindControl<Border>("Card")!;
            var box = view.FindControl<TextBox>("Box")!;
            var list = view.FindControl<ListBox>("List")!;
            var count = view.FindControl<TextBlock>("Count")!;

            Assert.Equal(Loc.T("Commands.BoxName"), AutomationProperties.GetName(box));
            Assert.Equal(Loc.T("Commands.ListName"), AutomationProperties.GetName(list));
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(count));
            Assert.Equal(shell.Palette.CountText, AutomationProperties.GetName(count));
            Assert.Equal(shell.Palette.CountText, count.Text);
            Assert.Equal(shell.Palette.CountText, AutomationProperties.GetHelpText(box));
            Assert.True(count.IsEffectivelyVisible);

            // the chip of Save shows its keys
            string keys = CommandKeys.TextOf("save", OperatingSystem.IsMacOS());
            Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == keys);

            // the count follows the list
            shell.Palette.Query = "qqqqqqqqqqqq";
            Settle();
            Assert.Equal(Loc.F("Commands.Count", 0), shell.Palette.CountText);
            shell.Palette.Query = "";
            Settle(6);
            Assert.Equal(shell.Palette.CountText, AutomationProperties.GetName(count));

            // inside the window, with room for a few lines
            var r = In(card, window);
            Assert.True(r.X >= 0 && r.Y >= 0 && r.Right <= window.ClientSize.Width + 0.5 && r.Bottom <= window.ClientSize.Height + 0.5, $"{r} in {window.ClientSize}");
            Assert.True(card.Bounds.Height >= 200, card.Bounds.ToString());

            window.KeyPress(Key.K, command, PhysicalKey.K, "k");   // the same key closes it
            Settle();
            Assert.False(shell.Palette.IsOpen);
            window.Close();
        });
    }
}
