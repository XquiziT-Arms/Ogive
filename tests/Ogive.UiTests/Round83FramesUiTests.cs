using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ogive.Design;
using Xunit;

namespace Ogive.Tests;

/// <summary>Every pop-up has a 2 px frame that stands out from the window below, as GMP's (menus and submenus,
/// drop-down lists and popup panels, tips): a tip, a context menu and its submenu, a menu flyout (a text box's menu is
/// one), a choice box's drop-down list, a button's flyout, and Ogive's own sheets and cards (<c>Border.overlay</c>).
/// Each is opened in the dark, light and sunlight looks and in high contrast, and the border that draws it is read: the
/// look's <see cref="Palette.PopupFrame"/>, 2 px, 3:1 or more on the pop-up's own surface and on the window. A look
/// switched while a pop-up is open reframes it at once.</summary>
public sealed class Round83FramesUiTests
{
    static void Settle(int rounds = 4) { for (int i = 0; i < rounds; i++) Dispatcher.UIThread.RunJobs(); }

    /// <summary>The border that draws a pop-up's frame: the nearest one round <paramref name="inside"/> with a frame.</summary>
    static Border FrameOf(Visual inside) =>
        inside.GetVisualAncestors().OfType<Border>().FirstOrDefault(b => b.BorderThickness != default)
        ?? throw new Xunit.Sdk.XunitException($"no framed border round {inside}");

    static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    static void Framed(string what, Border frame, Palette p, double least)
    {
        Assert.True(frame.IsEffectivelyVisible, $"{what}: not shown");
        Assert.Equal(p.PopupFrame, ColorOf(frame.BorderBrush));
        Assert.Equal(new Thickness(Palette.PopupFrameWidth), frame.BorderThickness);
        var surface = frame.Background is ISolidColorBrush s ? Palette.Over(s.Color, p.Bg) : p.Bg;
        double onSurface = Palette.Contrast(p.PopupFrame, surface), onWindow = Palette.Contrast(p.PopupFrame, p.Bg);
        Assert.True(onSurface >= least, $"{what}: the frame on its own surface {surface} is {onSurface:0.00}:1");
        Assert.True(onWindow >= least, $"{what}: the frame on the window {p.Bg} is {onWindow:0.00}:1");
        // nothing drawn inside is cut by the thicker frame: the content keeps the room inside it
        var child = frame.Child as Control;
        if (child != null && frame.Bounds.Width > 0)
            Assert.True(child.Bounds.Width <= frame.Bounds.Width - 2 * Palette.PopupFrameWidth + 0.5, $"{what}: content {child.Bounds} wider than inside {frame.Bounds}");
    }

    sealed record Rig(Window Window, Button Tipped, Button Flown, Border Charted, ComboBox Combo, TextBox Box, Border Overlay,
        TextBlock TipText, TextBlock FlyoutText, MenuItem Parent, MenuItem Child, MenuItem FlyoutItem, Flyout Flyout, MenuFlyout MenuFlyout);

    static Rig Make(ThemeVariant variant)
    {
        var tipText = new TextBlock { Text = "A tip that says what this does" };
        var tipped = new Button { Content = "Tip" };
        ToolTip.SetTip(tipped, tipText);
        var flyoutText = new TextBlock { Text = "A popup panel" };
        var flyout = new Flyout { Content = flyoutText };
        var flown = new Button { Content = "Flyout", Flyout = flyout };
        var child = new MenuItem { Header = "A submenu's item" };
        var parent = new MenuItem { Header = "Copy as", Items = { child, new MenuItem { Header = "Another" } } };
        var charted = new Border { Width = 120, Height = 40, Background = Brushes.Transparent, ContextMenu = new ContextMenu { Items = { parent, new MenuItem { Header = "Show as a table" } } } };
        var flyoutItem = new MenuItem { Header = "Export CSV" };
        var menuFlyout = new MenuFlyout { Items = { flyoutItem } };
        var combo = new ComboBox { Width = 160, ItemsSource = new[] { "Hodgdon H4350", "Vihtavuori N560", "Reload Swiss RS62" }, SelectedIndex = 0 };
        var box = new TextBox { Width = 160, Text = "41.3" };
        var overlay = new Border { Classes = { "overlay" }, Width = 200, Height = 80, Padding = new Thickness(16), Child = new TextBlock { Text = "A sheet" } };
        var window = new Window
        {
            Width = 900, Height = 600, RequestedThemeVariant = variant,
            Content = new StackPanel { Spacing = 8, Margin = new Thickness(20), Children = { tipped, flown, charted, combo, box, overlay } },
        };
        window.Show();
        Settle();
        return new Rig(window, tipped, flown, charted, combo, box, overlay, tipText, flyoutText, parent, child, flyoutItem, flyout, menuFlyout);
    }

    /// <summary>Opens each pop-up in turn and checks its frame in <paramref name="p"/>'s colours.</summary>
    static void EveryPopup(Rig r, Palette p, double least)
    {
        string look = p.Bg.ToString();
        // a tip
        ToolTip.SetIsOpen(r.Tipped, true);
        Settle();
        Framed($"{look} tip", FrameOf(r.TipText), p, least);
        ToolTip.SetIsOpen(r.Tipped, false);
        Settle();

        // a context menu (a chart's) and its submenu
        r.Charted.ContextMenu!.Open(r.Charted);
        Settle();
        Framed($"{look} context menu", FrameOf(r.Parent), p, least);
        r.Parent.IsSubMenuOpen = true;
        Settle();
        Framed($"{look} submenu", FrameOf(r.Child), p, least);
        r.Parent.IsSubMenuOpen = false;
        r.Charted.ContextMenu.Close();
        Settle();

        // a menu flyout (Synthesis's export; a text box's own menu is one too)
        r.MenuFlyout.ShowAt(r.Flown);
        Settle();
        Assert.NotNull(r.FlyoutItem.FindAncestorOfType<MenuFlyoutPresenter>());
        Framed($"{look} menu flyout", FrameOf(r.FlyoutItem), p, least);
        r.MenuFlyout.Hide();
        Settle();

        // a button's flyout (the canvas notices, Synthesis's sort)
        r.Flyout.ShowAt(r.Flown);
        Settle();
        Assert.NotNull(r.FlyoutText.FindAncestorOfType<FlyoutPresenter>());
        Framed($"{look} flyout", FrameOf(r.FlyoutText), p, least);
        r.Flyout.Hide();
        Settle();

        // a choice box's drop-down list
        r.Combo.IsDropDownOpen = true;
        Settle();
        var item = r.Combo.GetVisualDescendants().OfType<ComboBoxItem>().FirstOrDefault()
            ?? r.Combo.GetLogicalDescendants().OfType<ComboBoxItem>().First();
        var list = FrameOf(item);
        Assert.Equal("PopupBorder", list.Name);
        Framed($"{look} drop-down list", list, p, least);
        r.Combo.IsDropDownOpen = false;
        Settle();

        // a text box's own menu
        // (Fluent's cut/copy/paste menu: asserted, not skipped when it is missing, so a theme without it fails here)
        var own = Assert.IsType<MenuFlyout>(r.Box.ContextFlyout);
        own.ShowAt(r.Box);
        Settle();
        var first = own.Items.OfType<MenuItem>().First(i => i.IsVisible);
        Assert.NotNull(first.FindAncestorOfType<MenuFlyoutPresenter>());
        Framed($"{look} text box menu", FrameOf(first), p, least);
        own.Hide();
        Settle();

        // Ogive's own sheets and cards
        Framed($"{look} sheet", r.Overlay, p, least);
        // a sheet opens over its scrim, not the bare window: the frame holds 3:1 on the dimmed window too (WCAG 1.4.11;
        // 3.6:1 in light and sunlight, where the scrim darkens a light window, so not sunlight's 7:1)
        var dimmed = Palette.Over(p.Scrim, p.Bg);
        double onScrim = Palette.Contrast(p.PopupFrame, dimmed);
        Assert.True(onScrim >= 3, $"{look} sheet: the frame on the scrim-dimmed window {dimmed} is {onScrim:0.00}:1");
    }

    [Fact]
    public void Every_popup_has_the_looks_frame_in_dark_light_and_sunlight()
    {
        HeadlessUi.Run(() =>
        {
            foreach (var (variant, p, least) in new[] { (ThemeVariant.Dark, Palette.Dark, 3.0), (ThemeVariant.Light, Palette.Light, 3.0), (Palette.SunlightVariant, Palette.Sunlight, 7.0) })
            {
                var r = Make(variant);
                try { EveryPopup(r, p, least); }
                finally { r.Window.Close(); }
            }
        });
    }

    [Fact]
    public void An_open_popup_follows_a_switch_of_look_at_once()
    {
        HeadlessUi.Run(() =>
        {
            var r = Make(ThemeVariant.Dark);
            try
            {
                r.Combo.IsDropDownOpen = true;
                ToolTip.SetIsOpen(r.Tipped, true);
                Settle();
                var list = FrameOf(r.Combo.GetVisualDescendants().OfType<ComboBoxItem>().FirstOrDefault() ?? r.Combo.GetLogicalDescendants().OfType<ComboBoxItem>().First());
                var tip = FrameOf(r.TipText);
                Assert.Equal(Palette.Dark.PopupFrame, ColorOf(list.BorderBrush));
                Assert.Equal(Palette.Dark.PopupFrame, ColorOf(tip.BorderBrush));
                foreach (var (variant, p) in new[] { (ThemeVariant.Light, Palette.Light), (Palette.SunlightVariant, Palette.Sunlight), (ThemeVariant.Dark, Palette.Dark) })
                {
                    r.Window.RequestedThemeVariant = variant;
                    Settle();
                    Assert.Equal(p.PopupFrame, ColorOf(list.BorderBrush));
                    Assert.Equal(p.PopupFrame, ColorOf(tip.BorderBrush));
                    Assert.Equal(p.PopupFrame, ColorOf(r.Overlay.BorderBrush));
                }
                r.Combo.IsDropDownOpen = false;
                ToolTip.SetIsOpen(r.Tipped, false);
                Settle();

                // A button's flyout, a context menu and its submenu follow too
                r.Flyout.ShowAt(r.Flown);
                Settle();
                var flyout = FrameOf(r.FlyoutText);
                r.Window.RequestedThemeVariant = ThemeVariant.Light;
                Settle();
                Assert.Equal(Palette.Light.PopupFrame, ColorOf(flyout.BorderBrush));
                r.Flyout.Hide();
                Settle();
                r.Charted.ContextMenu!.Open(r.Charted);
                Settle();
                r.Parent.IsSubMenuOpen = true;
                Settle();
                var (menu, sub) = (FrameOf(r.Parent), FrameOf(r.Child));
                r.Window.RequestedThemeVariant = Palette.SunlightVariant;
                Settle();
                Assert.Equal(Palette.Sunlight.PopupFrame, ColorOf(menu.BorderBrush));
                Assert.Equal(Palette.Sunlight.PopupFrame, ColorOf(sub.BorderBrush));
                r.Window.RequestedThemeVariant = ThemeVariant.Dark;
                Settle();

                // high contrast switched on while the menu is open: OsLook puts the system's set in use and installs
                // it again (Palette.Use, Palette.Install), which replaces the theme dictionaries; the open menu follows
                var app = Application.Current!;
                var hc = SystemLook.Resolve("dark", new SystemLookInput(true, null, true, SystemColors.Black));
                try
                {
                    Palette.Use(hc.DarkSet, hc.LightSet);
                    Palette.Install(app);
                    Settle();
                    Assert.Equal(Colors.White, ColorOf(menu.BorderBrush));
                    Assert.Equal(Colors.White, ColorOf(sub.BorderBrush));
                    Assert.Equal(Colors.White, ColorOf(r.Overlay.BorderBrush));
                }
                finally
                {
                    Palette.Use(Palette.Dark, Palette.Light);
                    Palette.Install(app);
                    Settle();
                }
                Assert.Equal(Palette.Dark.PopupFrame, ColorOf(menu.BorderBrush));
                r.Parent.IsSubMenuOpen = false;
                r.Charted.ContextMenu.Close();
                Settle();
            }
            finally { r.Window.Close(); }
        });
    }

    /// <summary>Every Fluent key that <see cref="Palette.Install"/> sets is one that Fluent's own templates
    /// read (Avalonia.Themes.Fluent 12.1.4): taken out alone, it changes some pop-up's frame. A key Fluent renamed or
    /// dropped in an update would be set for nothing, and this fails.</summary>
    [Fact]
    public void Each_Fluent_frame_key_reaches_a_popup()
    {
        HeadlessUi.Run(() =>
        {
            var app = Application.Current!;
            string Frames()
            {
                var r = Make(ThemeVariant.Dark);
                try
                {
                    var seen = new List<string>();
                    void Note(string what, Visual inside)
                    {
                        var b = inside.GetVisualAncestors().OfType<Border>().FirstOrDefault(x => x.BorderThickness != default);
                        seen.Add($"{what}: {(b?.BorderBrush as ISolidColorBrush)?.Color} {b?.BorderThickness}");
                    }
                    ToolTip.SetIsOpen(r.Tipped, true); Settle(); Note("tip", r.TipText); ToolTip.SetIsOpen(r.Tipped, false); Settle();
                    r.Charted.ContextMenu!.Open(r.Charted); Settle(); Note("menu", r.Parent); r.Charted.ContextMenu.Close(); Settle();
                    r.Flyout.ShowAt(r.Flown); Settle(); Note("flyout", r.FlyoutText); r.Flyout.Hide(); Settle();
                    r.Combo.IsDropDownOpen = true; Settle();
                    Note("list", r.Combo.GetVisualDescendants().OfType<ComboBoxItem>().FirstOrDefault() ?? r.Combo.GetLogicalDescendants().OfType<ComboBoxItem>().First());
                    r.Combo.IsDropDownOpen = false; Settle();
                    return string.Join("; ", seen);
                }
                finally { r.Window.Close(); Settle(); }
            }
            try
            {
                string all = Frames();
                foreach (var key in Palette.FluentFrameBrushKeys.Concat(Palette.FluentFrameThicknessKeys))
                {
                    Palette.Install(app);
                    foreach (var v in new[] { ThemeVariant.Dark, ThemeVariant.Light, Palette.SunlightVariant })
                        Assert.True(((ResourceDictionary)app.Resources.ThemeDictionaries[v]).Remove(key), key);
                    Assert.NotEqual(all, Frames());
                }
            }
            finally { Palette.Install(app); }
        });
    }

    [Fact]
    public void High_contrast_frames_every_popup_in_the_systems_text_colour()
    {
        HeadlessUi.Run(() =>
        {
            var app = Application.Current!;
            try
            {
                foreach (var colors in new[] { SystemColors.Black, SystemColors.White })
                {
                    var look = SystemLook.Resolve("dark", new SystemLookInput(false, null, true, colors));
                    Palette.Use(look.DarkSet, look.LightSet);
                    Palette.Install(app);
                    var r = Make(look.Dark ? ThemeVariant.Dark : ThemeVariant.Light);
                    try
                    {
                        Assert.Equal(colors.WindowText, look.DarkSet.PopupFrame);
                        EveryPopup(r, look.DarkSet, 4.5);
                    }
                    finally { r.Window.Close(); }
                }
            }
            finally
            {
                Palette.Use(Palette.Dark, Palette.Light);
                Palette.Install(app);
            }
        });
    }
}
