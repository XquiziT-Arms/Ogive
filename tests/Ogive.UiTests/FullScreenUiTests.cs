using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Xunit;
using static Ogive.Tests.FocusTests;

namespace Ogive.Tests;

/// <summary>Full screen always has a way back. F11 goes in and out, and Esc leaves it once
/// nothing else is open; a sheet over it takes the first Esc.</summary>
public sealed class FullScreenUiTests
{
    static void Press(Window w, PhysicalKey key)
    {
        w.KeyPressQwerty(key, RawInputModifiers.None);
        w.KeyReleaseQwerty(key, RawInputModifiers.None);
        Settle();
    }

    [Fact]
    public void F11_goes_in_and_out_of_full_screen()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            Assert.NotEqual(WindowState.FullScreen, window.WindowState);
            var before = window.WindowState;
            Press(window, PhysicalKey.F11);
            Assert.Equal(WindowState.FullScreen, window.WindowState);
            Press(window, PhysicalKey.F11);
            Assert.Equal(before, window.WindowState);
            window.Close();
        });
    }

    [Fact]
    public void Esc_leaves_full_screen_after_closing_what_is_open()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var before = window.WindowState;
            Press(window, PhysicalKey.F11);
            Assert.Equal(WindowState.FullScreen, window.WindowState);
            shell.ShowAboutCommand.Execute(null);
            Settle();
            Assert.True(shell.AboutOpen);
            Press(window, PhysicalKey.Escape);   // the first Esc closes About; full screen stays
            Assert.False(shell.AboutOpen);
            Assert.Equal(WindowState.FullScreen, window.WindowState);
            // the keys go back to the About button, whose keyboard tip opens; it takes an Esc of its own first
            if (window.FocusManager?.GetFocusedElement() is Control c && ToolTip.GetIsOpen(c))
            {
                Press(window, PhysicalKey.Escape);
                Assert.Equal(WindowState.FullScreen, window.WindowState);
            }
            Press(window, PhysicalKey.Escape);   // the next one leaves full screen
            Assert.Equal(before, window.WindowState);
            window.Close();
        });
    }
}
