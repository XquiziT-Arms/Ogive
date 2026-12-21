using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Ogive.Design;
using Xunit;
using static Ogive.Tests.FocusTests;

namespace Ogive.Tests;

/// <summary>2.0 access: the focused list box's ring, where Import puts the keys, and Esc on a keyboard tip.</summary>
public sealed class Access20UiTests
{
    static void Esc(Window w)
    {
        w.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        w.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Settle();
    }

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void A_focused_list_box_shows_the_accent_ink_ring_not_the_pale_fill(string theme)
    {
        // A1: Fluent's focus fill (#99C9EF in light) was 1.76:1 on the window; the ring is the accent ink on the window colour
        HeadlessUi.Run(() =>
        {
            var was = Application.Current!.RequestedThemeVariant;
            Application.Current.RequestedThemeVariant = theme == "light" ? ThemeVariant.Light : ThemeVariant.Dark;
            try
            {
                var (window, shell, _) = Start();
                using var _shell = shell;
                shell.OpenImport();
                Settle();
                var view = Find<Ogive.Features.Import.ImportView>(window)!;
                var combo = view.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible);
                // the sheet put the keys on it already; leave and come back by Tab, as a keyboard user would
                view.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Focusable).Focus(NavigationMethod.Tab);
                Settle();
                combo.Focus(NavigationMethod.Tab);
                Settle();
                Assert.Contains(":focus-visible", combo.Classes);
                var parts = combo.GetVisualDescendants().OfType<Border>().ToList();
                var highlight = parts.FirstOrDefault(b => b.Name == "HighlightBackground");
                Assert.True(highlight is null || !highlight.IsVisible, "the pale focus fill still shows");
                var bg = parts.First(b => b.Name == "Background");
                Assert.True(window.TryFindResource("Ogive.FocusRing", window.ActualThemeVariant, out var ring));
                Assert.Equal((BoxShadows)ring!, bg.BoxShadow);
                // the box and its error frame clip to their bounds: they must not while the ring (drawn outside) shows
                Assert.All(bg.GetVisualAncestors().OfType<Visual>().TakeWhile(v => v != combo.Parent), v => Assert.False(v.ClipToBounds, v.GetType().Name + " cuts the ring off"));
                var p = theme == "light" ? Palette.Light : Palette.Dark;
                Assert.True(Palette.Contrast(p.AccentInk, p.Bg) >= 3, $"{theme}: the ring is {Palette.Contrast(p.AccentInk, p.Bg):0.00}:1");
                shell.Imports.Close();
                window.Close();
            }
            finally { Application.Current.RequestedThemeVariant = was; }
        });
    }

    [Fact]
    public void Import_opens_with_the_keys_on_its_first_useful_control()
    {
        // A3: the device list, not the sheet's first focusable thing (its close button or a scroll area)
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            shell.OpenImport();
            Settle();
            var f = window.FocusManager!.GetFocusedElement() as Control;
            Assert.IsType<ComboBox>(f);
            Assert.Equal("First", f!.Name);
            Assert.NotNull(f.FindAncestorOfType<Ogive.Features.Import.ImportView>());
            shell.Imports.Close();
            window.Close();
        });
    }

    [Fact]
    public void Esc_takes_a_keyboard_tip_away_first_and_the_sheet_stays_open()
    {
        // A5: one Esc closes the tip, the next closes the sheet
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            shell.OpenBore();
            Settle();
            var view = Find<Ogive.Features.Bore.BoreView>(window)!;
            var target = view.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Focusable && c.IsEffectivelyVisible && c.IsEffectivelyEnabled && ToolTip.GetTip(c) != null);
            if (target is null)
            {
                target = view.GetVisualDescendants().OfType<Button>().First(c => c.IsEffectivelyVisible && c.IsEffectivelyEnabled);
                ToolTip.SetTip(target, "A tip");
            }
            target.Focus(NavigationMethod.Tab);
            Settle();
            Assert.True(ToolTip.GetIsOpen(target), "the keyboard tip did not open");
            Esc(window);
            Assert.False(ToolTip.GetIsOpen(target), "Esc did not take the tip away");
            Assert.True(shell.Bore.IsOpen, "Esc closed the sheet with the tip");
            Assert.Same(target, window.FocusManager!.GetFocusedElement());
            Esc(window);
            Assert.False(shell.Bore.IsOpen, "the second Esc did not close the sheet");
            window.Close();
        });
    }
}
