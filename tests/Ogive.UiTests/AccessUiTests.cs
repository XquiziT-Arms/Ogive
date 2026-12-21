using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Shell;
using Xunit;
using Page = Ogive.Features.Shell.Page;

namespace Ogive.Tests;

/// <summary>The chosen segment and the active tab are told by more than colour and are said to a
/// screen reader (A3), focus is drawn with the ring everywhere (A4), the tab's × says its key (A7) and a tab moves
/// without the mouse (A8).</summary>
public sealed class AccessUiTests
{
    static void Settle() { for (int i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs(); }

    static readonly RawInputModifiers Command = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    static (MainWindow Window, ShellViewModel Shell) Start(params string[] loads)
    {
        var shell = TestHome.Shell();
        foreach (var load in loads) Assert.True(shell.OpenPath(GmpLoads.Path_(load)));
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        Settle();
        return (window, shell);
    }

    static BoxShadows Resource(Window w, string key) =>
        w.TryFindResource(key, w.ActualThemeVariant, out var v) && v is BoxShadows b ? b : throw new Xunit.Sdk.XunitException($"no {key}");

    static List<SegButton> Segs(Window w, string name) => w.GetVisualDescendants().OfType<SegButton>()
        .Where(b => b.IsEffectivelyVisible && ControlAutomationPeer.CreatePeerForElement(b).GetName() == name).ToList();

    [Fact]
    public void A_segment_is_a_radio_button_that_says_whether_it_is_chosen_and_carries_a_bar_when_it_is()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell) = Start("000 6.5 CM 144 H4350.grtload");
            using var _ = shell;
            shell.UseImperialCommand.Execute(null);
            Settle();
            var imperial = Assert.Single(Segs(window, Loc.T("Shell.Imperial")));
            var metric = Assert.Single(Segs(window, Loc.T("Shell.Metric")));
            var peer = ControlAutomationPeer.CreatePeerForElement(imperial);
            Assert.Equal(AutomationControlType.RadioButton, peer.GetAutomationControlType());
            Assert.True(((ISelectionItemProvider)peer).IsSelected);
            Assert.False(((ISelectionItemProvider)ControlAutomationPeer.CreatePeerForElement(metric)).IsSelected);
            Assert.Contains("on", imperial.Classes);

            // the bar: the chosen segment's body has the bar's shadow, the other none (compared with the resource itself)
            BoxShadows Shadow(Button b) => b.GetVisualDescendants().OfType<Border>().First(x => x.Name == "Body").BoxShadow;
            var bar = Resource(window, "Ogive.SegMark");
            Assert.NotEqual(default, bar);
            Assert.Equal(bar, Shadow(imperial));
            Assert.Equal(default, Shadow(metric));

            // a screen reader's Select does what a click does
            ((ISelectionItemProvider)ControlAutomationPeer.CreatePeerForElement(metric)).Select();
            Settle();
            Assert.True(shell.Metric);
            Assert.Contains("on", metric.Classes);
            Assert.DoesNotContain("on", imperial.Classes);
            Assert.Equal(bar, Shadow(metric));
            Assert.Equal(default, Shadow(imperial));

            // the four places are segments too: the page shown is the chosen one
            var canvas = Assert.Single(Segs(window, Loc.T("Shell.Canvas")));
            Assert.True(((ISelectionItemProvider)ControlAutomationPeer.CreatePeerForElement(canvas)).IsSelected);
            shell.UseImperialCommand.Execute(null);
            window.Close();
        });
    }

    /// <summary>The segments are a radio group, not only radio buttons by name: their box is a
    /// named group whose selection is the segment that is on, only that segment takes Tab, and the arrows, Home and End
    /// move to a segment and choose it.</summary>
    [Fact]
    public void Segments_are_a_named_radio_group_with_one_tab_stop_and_the_arrows()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell) = Start("000 6.5 CM 144 H4350.grtload");
            using var _ = shell;
            Settle();
            var canvas = Assert.Single(Segs(window, Loc.T("Shell.Canvas")));
            var group = Assert.IsType<SegGroup>(canvas.Group);
            var places = group.Segments();
            Assert.Equal(4, places.Count);
            var peer = ControlAutomationPeer.CreatePeerForElement(group);
            Assert.Equal(AutomationControlType.Group, peer.GetAutomationControlType());
            Assert.Equal(Loc.T("Keys.Places"), peer.GetName());
            Assert.Same(peer, ((ISelectionItemProvider)ControlAutomationPeer.CreatePeerForElement(canvas)).SelectionContainer);
            Assert.Equal([ControlAutomationPeer.CreatePeerForElement(canvas)], ((ISelectionProvider)peer).GetSelection());
            Assert.Equal([canvas], places.Where(p => p.IsTabStop));          // one Tab stop: the one that is on

            canvas.Focus(NavigationMethod.Tab);
            Settle();
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            Settle();
            Assert.Equal(Page.Ladder, shell.Page);                            // the next one, chosen
            Assert.Same(places[1], window.FocusManager!.GetFocusedElement());
            Assert.Equal([places[1]], places.Where(p => p.IsTabStop));
            window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.None);
            Settle();
            Assert.Equal(Page.Library, shell.Page);
            window.KeyPressQwerty(PhysicalKey.Home, RawInputModifiers.None);
            Settle();
            Assert.Equal(Page.Canvas, shell.Page);
            window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);   // the first: nowhere to go
            Settle();
            Assert.Equal(Page.Canvas, shell.Page);
            Assert.Same(canvas, window.FocusManager!.GetFocusedElement());

            // every group on the canvas is named
            var groups = window.GetVisualDescendants().OfType<SegGroup>().Where(g => g.IsEffectivelyVisible).ToList();
            Assert.NotEmpty(groups);   // a loop over none passed
            foreach (var g in groups)
                Assert.False(string.IsNullOrWhiteSpace(ControlAutomationPeer.CreatePeerForElement(g).GetName()), "a segment group with no name");
            window.Close();
        });
    }

    [Fact]
    public void Tabs_take_the_keys_say_which_one_is_shown_and_close_with_Delete()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell) = Start("000 6.5 CM 144 H4350.grtload", "000 30-06_168_hhpbt_imr4166_3.330_oal_2x2_1.grtload");
            using var _ = shell;
            var chips = window.GetVisualDescendants().OfType<TabChip>().ToList();
            Assert.Equal(2, chips.Count);
            var active = Assert.Single(chips, c => c.IsSelected);
            Assert.Same(shell.ActiveTab, active.DataContext);
            Assert.True(active.Focusable && active.IsTabStop);
            Assert.False(chips.Single(c => !c.IsSelected).IsTabStop);   // one Tab stop for the strip
            var peer = ControlAutomationPeer.CreatePeerForElement(active);
            Assert.Equal(AutomationControlType.TabItem, peer.GetAutomationControlType());
            Assert.True(((ISelectionItemProvider)peer).IsSelected);
            Assert.Equal(((TabViewModel)active.DataContext!).SpokenName, peer.GetName());

            // the arrows move to the next tab and show it; focus goes with it
            active.Focus(NavigationMethod.Tab);
            Settle();
            int at = chips.IndexOf(active), other = 1 - at;
            window.KeyPressQwerty(other > at ? PhysicalKey.ArrowRight : PhysicalKey.ArrowLeft, RawInputModifiers.None);
            Settle();
            Assert.Same(shell.Tabs[other], shell.ActiveTab);
            Assert.Same(chips[other], window.FocusManager!.GetFocusedElement());
            Assert.Contains("on", chips[other].Classes);

            // the ring when it has the keys, over the active bar: the ring's shadow, not the bar alone (an "on" chip has
            // the bar's shadow anyway, so "some shadow" held without the ring)
            var ring = Resource(window, "Ogive.SegMarkRing");
            Assert.NotEqual(Resource(window, "Ogive.SegMark"), ring);
            Assert.Equal(ring, chips[other].BoxShadow);

            // Delete closes the tab that has the keys (a saved load closes without asking)
            window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
            Settle();
            Assert.Single(shell.Tabs);
            window.Close();
        });
    }

    [Fact]
    public void The_command_key_with_Shift_and_PageDown_moves_the_tab_and_the_sheet_lists_it()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell) = Start("000 6.5 CM 144 H4350.grtload", "000 30-06_168_hhpbt_imr4166_3.330_oal_2x2_1.grtload");
            using var _ = shell;
            shell.Activate(shell.Tabs[0]);
            Settle();
            var first = shell.Tabs[0];
            window.KeyPressQwerty(PhysicalKey.PageDown, Command | RawInputModifiers.Shift);
            Settle();
            Assert.Same(first, shell.Tabs[1]);
            Assert.Same(first, shell.ActiveTab);   // moved, not switched
            window.KeyPressQwerty(PhysicalKey.PageUp, Command | RawInputModifiers.Shift);
            Settle();
            Assert.Same(first, shell.Tabs[0]);
            Assert.Contains(Shortcuts.Groups(OperatingSystem.IsMacOS()).SelectMany(g => g.Lines),
                l => l.Text == Loc.T("Keys.MoveTab") && l.Keys.Contains("PgDn"));
            window.Close();
        });
    }

    [Fact]
    public void The_tab_close_button_is_24_px_shown_on_the_active_tab_and_says_its_key()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell) = Start("000 6.5 CM 144 H4350.grtload");
            using var _ = shell;
            var close = window.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("tabclose"));
            Assert.True(close.Bounds.Width >= 24 && close.Bounds.Height >= 24, $"{close.Bounds.Size}");
            Assert.Equal(1, close.Opacity);
            Assert.Contains(OperatingSystem.IsMacOS() ? "⌘W" : "Ctrl+W", ToolTip.GetTip(close) as string);
            window.Close();
        });
    }

    [Fact]
    public void A_scrub_field_from_the_keyboard_gets_the_same_ring_as_a_button()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell) = Start("000 6.5 CM 144 H4350.grtload");
            using var _ = shell;
            var field = window.GetVisualDescendants().OfType<ScrubField>().First(f => f.IsEffectivelyVisible && f.Focusable);
            Assert.Equal(default, field.BoxShadow);
            field.Focus(NavigationMethod.Tab);
            Settle();
            Assert.True(field.IsFocused);
            Assert.True(window.TryFindResource("Ogive.FocusRing", window.ActualThemeVariant, out var ring));
            Assert.Equal(ring, field.BoxShadow);
            window.Close();
        });
    }
}
