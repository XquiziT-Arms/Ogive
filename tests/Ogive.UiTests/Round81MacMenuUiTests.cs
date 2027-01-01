using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Ogive.Core;
using Ogive.Features.Shell;
using Ogive.Platform;

namespace Ogive.Tests;

/// <summary>The Mac's app menu holds About Ogive and Make it yours…, in the language in use, and each opens
/// its page (Avalonia adds the system's Hide and Quit Ogive after them), renamed in a new language. Make it yours… runs
/// the window's own "yours" command, shows the key the user gave it, and one press that reaches both the menu and the
/// window opens it once.</summary>
public sealed class Round81MacMenuUiTests
{
    static void Click(NativeMenuItem item) =>
        typeof(NativeMenuItem).GetMethod("Avalonia.Controls.INativeMenuItemExporterEventsImplBridge.RaiseClicked",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(item, null);   // what the Mac's menu calls on a click

    static void Settle() { for (int i = 0; i < 4; i++) Dispatcher.UIThread.RunJobs(); }

    static RawInputModifiers Cmd => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    [Fact]
    public void The_app_menu_has_About_and_Make_it_yours_and_each_opens_its_page()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            long now = 0;
            shell.PressClock = () => now;
            var menu = MacApp.AppMenu(shell);
            Assert.Equal(3, menu.Menu.Items.Count);
            Assert.Same(menu.About, menu.Menu.Items[0]);
            Assert.IsType<NativeMenuItemSeparator>(menu.Menu.Items[1]);
            Assert.Same(menu.Yours, menu.Menu.Items[2]);
            Assert.Equal(Loc.T("Shell.AboutOgive"), menu.About.Header);
            Assert.Equal(Loc.T("Yours.Title") + "…", menu.Yours.Header);
            Assert.Equal(new KeyGesture(Key.OemComma, KeyModifiers.Meta), menu.Yours.Gesture);
            Assert.False(shell.AboutOpen);
            Click(menu.About);
            Assert.True(shell.AboutOpen);
            shell.AboutOpen = false;
            Assert.False(shell.Yours.IsOpen);
            Click(menu.Yours);
            Assert.True(shell.Yours.IsOpen);
            now += 5000;
            Click(menu.Yours);   // a later choice of the item: the same command as the key, which closes it
            Assert.False(shell.Yours.IsOpen);
            // a new language: the menu's words follow it (the items are held, not looked up by place)
            string english = menu.About.Header!;
            menu.Menu.Items.Add(new NativeMenuItem("Avalonia's own"));   // what Avalonia may add does not move them
            Loc.Use("de");
            try
            {
                MacApp.Retitle(menu);
                Assert.Equal(Loc.T("Shell.AboutOgive"), menu.About.Header);
                Assert.Equal(Loc.T("Yours.Title") + "…", menu.Yours.Header);
                Assert.NotEqual(english, menu.About.Header);
            }
            finally { Loc.Use("en"); }
        });
    }

    [Fact]
    public void One_press_of_the_key_that_reaches_the_window_and_the_menu_opens_Make_it_yours_once()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 800 };
            window.Show();
            Settle();
            try
            {
                var menu = MacApp.AppMenu(shell);
                // a held clock: a slow machine must not turn one press into two
                long now = 0;
                shell.PressClock = () => now;
                // the window's key, then the Mac menu's key equivalent of the same press: open, and still open
                window.KeyPressQwerty(PhysicalKey.Comma, Cmd);
                window.KeyReleaseQwerty(PhysicalKey.Comma, Cmd);
                Click(menu.Yours);
                Settle();
                Assert.True(shell.Yours.IsOpen);
                // the other order (the menu first) is one press too
                shell.Yours.Close();
                Settle();
                now += 1000;
                Click(menu.Yours);
                now += 20;
                window.KeyPressQwerty(PhysicalKey.Comma, Cmd);
                window.KeyReleaseQwerty(PhysicalKey.Comma, Cmd);
                Settle();
                Assert.True(shell.Yours.IsOpen);
                // a second press, a moment later: the key closes it, as it always did in the window
                now += 1000;
                window.KeyPressQwerty(PhysicalKey.Comma, Cmd);
                window.KeyReleaseQwerty(PhysicalKey.Comma, Cmd);
                Settle();
                Assert.False(shell.Yours.IsOpen);
                // two presses of the window's key alone are two presses
                now += 1000;
                Assert.True(shell.RunPressed("yours", fromMenu: false));
                Assert.True(shell.Yours.IsOpen);
                now += 10;
                Assert.True(shell.RunPressed("yours", fromMenu: false));
                Assert.False(shell.Yours.IsOpen);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void The_menu_shows_the_key_the_user_gave_Make_it_yours_and_none_when_they_took_it_away()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            var menu = MacApp.AppMenu(shell);
            shell.SetKeys("yours", [new KeyChord(Key.Y, Shift: true)]);
            Assert.Equal(new KeyGesture(Key.Y, KeyModifiers.Meta | KeyModifiers.Shift), menu.Yours.Gesture);
            shell.SetKeys("yours", []);
            Assert.Null(menu.Yours.Gesture);   // no fixed ⌘, that another command may now have
            shell.SetKeys("palette", [new KeyChord(Key.OemComma)]);
            Assert.Null(menu.Yours.Gesture);
            shell.SetKeys("yours", null);   // back to the default
            shell.SetKeys("palette", null);
            Assert.Equal(new KeyGesture(Key.OemComma, KeyModifiers.Meta), menu.Yours.Gesture);
        });
    }
}
