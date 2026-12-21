using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.RangeMode;
using Ogive.Features.Shell;
using Ogive.Features.Workup;
using Xunit;
using WorkupStore = Ogive.Core.Store.Workups;

namespace Ogive.Tests;

/// <summary>(range mode fixes) on the real main window: every key, Add shot and Undo show without scrolling
/// on every window from 1440×900 down to the least one, with the stop banner up (U2, A1); the bolt's Hard shows
/// without scrolling from 1280×800 (U3); Enter with a velocity typed adds the shot even when a sign button has the keys
/// (U1); Tab stays inside range mode (A2); the ring shows in sunlight (A3); the toggles and choices say what they are
/// (A5); the keys go to Add shot when it opens (A8), and back to the guide's Range mode button when it closes (A9).</summary>
public sealed class Round25RangeModeUiTests
{
    static void Settle(int rounds = 4) { for (int i = 0; i < rounds; i++) Dispatcher.UIThread.RunJobs(); }

    sealed record Bench(MainWindow Window, ShellViewModel Shell, RangeModeView View, string Id) : IDisposable
    {
        public RangeModeViewModel Vm => Shell.RangeMode;
        public T Named<T>(string name) where T : Control => View.FindControl<T>(name) ?? throw new Xunit.Sdk.XunitException("no " + name);
        public IInputElement? Focused => Window.FocusManager!.GetFocusedElement();
        public void Press(PhysicalKey key, RawInputModifiers mods = RawInputModifiers.None)
        {
            Window.KeyPressQwerty(key, mods);
            Window.KeyReleaseQwerty(key, mods);
            Settle();
        }
        public void Dispose() { Window.Close(); Shell.Dispose(); }
    }

    static Bench Start(double width, double height, StopRules? rules = null, bool fromKeys = false)
    {
        var shell = TestHome.Shell();
        var store = new SideStore(TestHome.NewFolder("r25-ui"));
        shell.Workup.Store = () => store;
        shell.Workup.RunWork = work => Task.FromResult(work());
        shell.Rifles.Store = () => store;
        Assert.True(shell.OpenPath(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")));
        var window = new MainWindow { DataContext = shell, Width = width, Height = height };
        window.Show();
        Settle();
        shell.OpenWorkup();
        shell.Workup.NewWorkup();
        string id = shell.Workup.SelectedId;
        Assert.True(shell.Workup.Book().Change(f =>
        {
            var w = WorkupStore.Find(f, id)!;
            w.Rules = rules ?? new StopRules();
            for (int i = 0; i < 5; i++) w.Strings.Add(new WorkupString { Id = "s" + i, MassKg = 0.0025 + 0.0001 * i });
        }, out _));
        shell.Workup.Close();
        shell.OpenWorkup();
        Settle(6);
        var button = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "RangeModeButton");
        if (fromKeys)
        {
            button.Focus(NavigationMethod.Tab);
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        }
        else shell.Workup.OpenRangeMode();
        Settle(8);
        Assert.True(shell.RangeMode.IsOpen);
        var view = window.GetVisualDescendants().OfType<RangeModeView>().Single(v => v.IsEffectivelyVisible);
        return new Bench(window, shell, view, id);
    }

    static Rect InWindow(Control c, Visual window) =>
        c.TranslatePoint(default, window) is { } p ? new Rect(p, c.Bounds.Size) : throw new Xunit.Sdk.XunitException("not in the window");

    static void StopUp(Bench b)
    {
        foreach (char ch in "812") b.Vm.Key(ch.ToString());
        b.Vm.Enter();
        b.Vm.TapEjector();
        Assert.True(b.Vm.Stopped);
        Settle(6);
    }

    static string Rows(Bench b) => string.Join(", ", new[] { "Frame", "TabsRow", "Banners", "Middle", "Keypad", "KeysScroll", "Footer" }
        .Select(n => $"{n} {b.View.FindControl<Control>(n)?.Bounds.Height:0}")) + $", window {b.Window.ClientSize}; keypad rows "
        + string.Join(" ", b.Named<Grid>("Keypad").Children.Select(c => $"{c.GetType().Name}:{c.Bounds.Width:0}x{c.Bounds.Height:0}"));

    // ── U2, A1, U3: every window ─────────────────────────────────────────────────────────────────────────────────

    public static IEnumerable<object[]> Windows() =>
        from size in new[] { (1440, 900), (1366, 768), (1280, 800), (1280, 672), (960, 540) }
        from lang in new[] { "en", "de", "ja" }   // ja's stop banner is taller
        select new object[] { size.Item1, size.Item2, lang };

    [Theory]
    [MemberData(nameof(Windows))]
    public void U2_every_key_Add_shot_and_Undo_show_without_scrolling_with_the_stop_banner_up(int width, int height, string lang)
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use(lang);
            try
            {
                using var b = Start(width, height, new StopRules { Ejector = true });
                StopUp(b);
                var size = b.Window.ClientSize;
                Assert.Equal(RangeModeView.SizeOf(new Size(width, height)) == "tiny", b.Named<Border>("Root").Classes.Contains("tiny"));
                var footer = InWindow(b.Named<Border>("Footer"), b.Window);
                var scroll = b.Named<ScrollViewer>("KeysScroll");
                Assert.True(scroll.Extent.Height <= scroll.Viewport.Height + 0.5, $"{width}×{height} {lang}: the keys scroll ({scroll.Extent.Height:0} in {scroll.Viewport.Height:0}); {Rows(b)}");
                var keys = b.Named<Grid>("Keys").Children.OfType<Button>().ToList();
                Assert.Equal(12, keys.Count);
                foreach (var c in keys.Cast<Control>().Append(b.Named<Button>("EnterButton")).Append(b.Named<Button>("UndoButton")))
                {
                    var r = InWindow(c, b.Window);
                    string what = $"{width}×{height} {lang}: {c.Name ?? (c as Button)?.Content?.ToString() ?? "key"} at {r}";
                    Assert.True(c.IsEffectivelyVisible, what);
                    Assert.True(r.X >= -0.5 && r.Y >= -0.5 && r.Right <= size.Width + 0.5 && r.Bottom <= size.Height + 0.5, what + " is past the window");
                    Assert.True(r.Bottom <= footer.Top + 0.5, what + " is under the footer");
                    Assert.True(r.Height >= 40, what + " is too small a target");
                }
                // the stop banner is up and lies above the keypad
                var banners = InWindow(b.Named<StackPanel>("Banners"), b.Window);
                Assert.True(banners.Height > 20 && banners.Bottom <= InWindow(b.Named<Button>("EnterButton"), b.Window).Top, $"{width}×{height} {lang}: banner {banners}");
                // U3: the bolt's Hard shows without scrolling the signs on a laptop screen and up (1366 × 768 too, the
                // size the audit reported it at)
                if (width >= 1280 && height >= 768)
                {
                    var signs = b.Named<ScrollViewer>("SignsScroll");
                    var hard = b.Named<SegButton>("BoltHardButton");
                    var at = hard.TranslatePoint(new Point(0, hard.Bounds.Height), signs)!.Value;
                    Assert.True(at.Y <= signs.Viewport.Height + 0.5, $"{width}×{height} {lang}: Hard ends at {at.Y:0} of {signs.Viewport.Height:0}");
                    Assert.True(InWindow(hard, b.Window).Bottom <= footer.Top + 0.5);
                }
            }
            finally { Loc.Use("en"); }
        });
    }

    [Fact]
    public void U2_the_size_classes_follow_the_window()
    {
        Assert.Equal("", RangeModeView.SizeOf(new Size(1440, 900)));
        Assert.Equal("compact", RangeModeView.SizeOf(new Size(1366, 768)));
        Assert.Equal("compact", RangeModeView.SizeOf(new Size(1280, 800)));
        Assert.Equal("compact", RangeModeView.SizeOf(new Size(1280, 672)));
        Assert.Equal("tiny", RangeModeView.SizeOf(new Size(960, 540)));
        Assert.Equal("tiny", RangeModeView.SizeOf(new Size(1920, 600)));
    }

    // ── U1: Enter adds the shot whatever button has the keys ─────────────────────────────────────────────────────

    [Fact]
    public void U1_Enter_with_a_velocity_typed_adds_the_shot_and_leaves_the_sign_on_the_shot_before()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var b = Start(1440, 900);
            b.Press(PhysicalKey.Digit8); b.Press(PhysicalKey.Digit0); b.Press(PhysicalKey.Digit0);
            b.Press(PhysicalKey.Enter);
            Assert.Equal(1, b.Vm.PendingCount);
            // the ejector mark goes on that shot from the keyboard: the button has the keys
            var ejector = b.Named<StateButton>("EjectorButton");
            ejector.Focus(NavigationMethod.Tab);
            Settle();
            b.Press(PhysicalKey.Space);
            Assert.True(b.Vm.Ejector);
            Assert.Same(ejector, b.Focused);
            // the next velocity, and Enter: a new shot, and the mark stays on the first
            b.Press(PhysicalKey.Digit8); b.Press(PhysicalKey.Digit0); b.Press(PhysicalKey.Digit5);
            Assert.Equal("805", b.Vm.Entry);
            b.Press(PhysicalKey.Enter);
            var shots = b.Vm.State.Strings.Single().Shots;
            Assert.Equal(2, shots.Count);
            Assert.True(shots[0].Ejector);
            Assert.False(shots[1].Ejector);
            Assert.Equal("", b.Vm.Entry);
            // nothing typed: Enter presses the focused button, as before
            b.Press(PhysicalKey.Enter);
            Assert.True(b.Vm.State.Strings.Single().Shots[1].Ejector);
        });
    }

    // ── A2, A8, A5, A3, A9: the keyboard and a screen reader ─────────────────────────────────────────────────────

    [Fact]
    public void A8_A2_the_keys_go_to_Add_shot_and_Tab_stays_inside_range_mode()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var b = Start(1366, 768, fromKeys: true);
            var enter = b.Named<Button>("EnterButton");
            Assert.Same(enter, b.Focused);
            Assert.Contains(":focus-visible", enter.Classes);   // opened from the keyboard: with the ring
            var root = b.Named<Border>("Root");
            Assert.Equal(KeyboardNavigationMode.Cycle, KeyboardNavigation.GetTabNavigation(root));
            Assert.Equal(AutomationControlType.Window, AutomationProperties.GetControlTypeOverride(root));
            Assert.Equal(Loc.T("RangeMode.Title"), AutomationProperties.GetName(root));
            var seen = new HashSet<IInputElement>();
            for (int i = 0; i < 80; i++)
            {
                b.Press(PhysicalKey.Tab);
                var f = b.Focused as Visual;
                Assert.True(f != null && (ReferenceEquals(f, root) || root.IsVisualAncestorOf(f)), $"Tab {i + 1} left range mode for {f}");
                seen.Add((IInputElement)f!);
            }
            Assert.Contains(enter, seen);   // round and back to Add shot
            for (int i = 0; i < 30; i++)
            {
                b.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
                var f = b.Focused as Visual;
                Assert.True(f != null && root.IsVisualAncestorOf(f), $"Shift+Tab {i + 1} left range mode for {f}");
            }
        });
    }

    [Fact]
    public void A5_the_toggles_say_they_are_check_boxes_and_the_choices_radio_buttons_with_the_tabs_counts()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var b = Start(1440, 900, new StopRules { Ejector = true });
            StopUp(b);
            AutomationControlType Type(Control c) => ControlAutomationPeer.CreatePeerForElement(c).GetAutomationControlType();
            Assert.Equal(AutomationControlType.CheckBox, Type(b.Named<StateButton>("SunlightButton")));
            Assert.Equal(AutomationControlType.CheckBox, Type(b.Named<StateButton>("EjectorButton")));
            var choices = b.View.GetVisualDescendants().OfType<SegButton>().ToList();
            Assert.True(choices.Count >= 5 + 4 + 3);
            Assert.All(choices, c => Assert.Equal(AutomationControlType.RadioButton, Type(c)));
            var tabs = choices.Where(c => c.Classes.Contains("tab")).ToList();
            Assert.Equal(5, tabs.Count);
            Assert.Single(tabs, t => t.IsOn);
            var peers = tabs.Select(t => ControlAutomationPeer.CreatePeerForElement(t).GetName()).ToList();
            Assert.Equal(b.Vm.Strings[0].Charge + ", shots: 1, stop and check", peers[0]);
            Assert.Equal(b.Vm.Strings[2].Charge + ", shots: 0, stop and check", peers[2]);
            // the ejector toggle is read as on
            var toggle = (Avalonia.Automation.Provider.IToggleProvider)ControlAutomationPeer.CreatePeerForElement(b.Named<StateButton>("EjectorButton"));
            Assert.Equal(Avalonia.Automation.Provider.ToggleState.On, toggle.ToggleState);
        });
    }

    [Fact]
    public void A3_the_focus_ring_shows_in_sunlight()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var b = Start(1440, 900);
            foreach (char ch in "800") b.Vm.Key(ch.ToString());
            b.Vm.Enter();   // a shot, so the signs take the keys
            if (!b.Vm.Sunlight) b.Vm.ToggleSunlight();
            Settle(6);
            Assert.Contains("sun", b.Named<Border>("Root").Classes);
            foreach (var c in new Button[] { b.Named<Grid>("Keys").Children.OfType<Button>().First(), b.Named<Button>("EnterButton"), b.Named<StateButton>("EjectorButton"), b.Named<SegButton>("BoltHardButton") })
            {
                c.Focus(NavigationMethod.Tab);
                Settle();
                Assert.Contains(":focus-visible", c.Classes);
                var body = c.GetVisualDescendants().OfType<Border>().First(x => x.Name == "Body");
                Assert.True(body.BoxShadow.Count >= 2, $"{c.Name}: no ring");
                Assert.Contains(Enumerable.Range(0, body.BoxShadow.Count).Select(i => body.BoxShadow[i]), s => s.Color == Colors.Black && s.Spread >= 4);
                Assert.Contains(Enumerable.Range(0, body.BoxShadow.Count).Select(i => body.BoxShadow[i]), s => s.Color == Colors.White);
            }
        });
    }

    [Fact]
    public void A9_closing_range_mode_gives_the_keys_back_to_the_guides_Range_mode_button()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var b = Start(1366, 768, fromKeys: true);
            b.Press(PhysicalKey.Escape);
            Settle(8);
            Assert.False(b.Vm.IsOpen);
            Assert.True(b.Shell.Workup.IsOpen);
            var f = b.Focused as Button;
            Assert.Equal("RangeModeButton", f?.Name);
            Assert.Contains(":focus-visible", f!.Classes);
            Assert.False(b.Shell.Workup.BackFromRangeMode);
            // opened again by the mouse and closed by Done: the keys still come back to it, without a ring
            b.Shell.Workup.OpenRangeMode();
            Settle(8);
            Assert.True(b.Vm.IsOpen);
            b.Vm.Close();
            Settle(8);
            Assert.Equal("RangeModeButton", (b.Focused as Button)?.Name);
        });
    }
    /// <summary>Found: opened from the guide with the keys on Search (the window's first stop), the guide's
    /// close gave them back to Search behind range mode, so the window's command keys ran there and Esc reached no one.
    /// Both ways in (the guide's button and the search box) keep the keys in range mode, Tab stays there, the window's
    /// command keys (Ctrl+K, the units, the theme and the others) do nothing behind it, and Esc goes back to the guide.</summary>
    [Theory]
    [InlineData("guide")]
    [InlineData("search")]
    public void A2_opened_from_the_guide_or_the_search_box_with_the_keys_on_Search_range_mode_keeps_them(string way)
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var (window, shell, anchor) = FocusTests.Start();
            using var _shell = shell;
            var store = new SideStore(TestHome.NewFolder("r25-ui-a2-" + way));
            shell.Workup.Store = shell.Rifles.Store = () => store;
            shell.Workup.RunWork = work => Task.FromResult(work());
            shell.OpenWorkup();
            shell.Workup.NewWorkup();
            string id = shell.Workup.SelectedId;
            Assert.True(shell.Workup.Book().Change(f => WorkupStore.Find(f, id)!.Strings.Add(new WorkupString { Id = "a", MassKg = 0.0025 }), out _));
            shell.Workup.Close();
            FocusTests.Settle();
            anchor.Focus(NavigationMethod.Tab);
            FocusTests.Settle();
            if (way == "guide") { shell.OpenWorkup(); FocusTests.Settle(); shell.Workup.OpenRangeMode(); }
            else
            {
                shell.ShowPalette();
                FocusTests.Settle();
                shell.Palette.Query = Loc.T("RangeMode.Title");
                FocusTests.Settle();
                var item = shell.Palette.Items.First(r => r.Title == Loc.T("RangeMode.Title"));
                shell.Palette.Run(item);
            }
            Settle(8);
            Assert.True(shell.RangeMode.IsOpen, way);
            var view = FocusTests.Find<RangeModeView>(window)!;
            Assert.True(FocusTests.Inside(window, view), $"{way}: the keys are not in range mode: {window.FocusManager!.GetFocusedElement()}");
            for (int i = 0; i < 25; i++)
            {
                FocusTests.Press(window, Key.Tab, i % 2 == 0 ? RawInputModifiers.None : RawInputModifiers.Shift);
                Assert.True(FocusTests.Inside(window, view), $"{way}: Tab {i + 1} left range mode for {window.FocusManager!.GetFocusedElement()}");
            }
            // the window's command keys do nothing behind range mode
            var command = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
            bool imperial = shell.Imperial, dark = shell.Dark;
            foreach (var key in new[] { PhysicalKey.K, PhysicalKey.Digit4, PhysicalKey.Z, PhysicalKey.Slash, PhysicalKey.U })
            {
                window.KeyPressQwerty(key, command);
                window.KeyReleaseQwerty(key, command);
                Settle();
                Assert.False(shell.Palette.IsOpen, $"{way}: {key} opened the search box behind range mode");
                Assert.False(shell.ShortcutsOpen, $"{way}: {key} opened the keys sheet behind range mode");
                Assert.True(shell.RangeMode.IsOpen, $"{way}: {key} closed range mode");
                Assert.Equal(imperial, shell.Imperial);   // the units range mode shows do not change unseen under it
            }
            window.KeyPressQwerty(PhysicalKey.L, command | RawInputModifiers.Shift);
            window.KeyReleaseQwerty(PhysicalKey.L, command | RawInputModifiers.Shift);
            Settle();
            Assert.Equal(dark, shell.Dark);
            Assert.True(FocusTests.Inside(window, view), way);
            // an open keyboard tip takes the first Esc (2.0 access A5); then Esc leaves range mode
            if (window.FocusManager!.GetFocusedElement() is Control tipped && ToolTip.GetIsOpen(tipped))
            {
                window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                Settle();
                Assert.False(ToolTip.GetIsOpen(tipped), way);
                Assert.True(shell.RangeMode.IsOpen, way);
            }
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Settle(8);
            Assert.False(shell.RangeMode.IsOpen, $"{way}: Esc did not close range mode");
            Assert.True(shell.Workup.IsOpen, way);
            Assert.True(FocusTests.Inside(window, FocusTests.Find<WorkupView>(window)), $"{way}: the keys did not go to the guide: {window.FocusManager!.GetFocusedElement()}");
            window.Close();
        });
    }
}
