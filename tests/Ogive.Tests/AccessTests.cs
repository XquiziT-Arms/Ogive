using Avalonia.Media;
using Ogive.Design;
using Ogive.Features.Entries;
using Xunit;

namespace Ogive.Tests;

/// <summary>The colours the audit asked for, and the picture list's names.</summary>
public sealed class AccessTests
{
    public static TheoryData<string> Themes => new("dark", "light");

    static Palette Of(string theme) => theme == "dark" ? Palette.Dark : Palette.Light;

    [Theory]
    [MemberData(nameof(Themes))]
    public void The_focus_ring_and_the_chosen_bar_are_the_accent_ink_and_hold_3_to_1_everywhere(string theme)
    {
        // A4: the light theme's ring was the accent, under 3:1 on the light surfaces
        var p = Of(theme);
        foreach (var on in new[] { p.Bg, p.Surface, p.Raised, p.Hover })
            Assert.True(Palette.Contrast(p.AccentInk, on) >= 3, $"{theme}: AccentInk on {on} is {Palette.Contrast(p.AccentInk, on):0.00}:1");
        Assert.Equal(Color.Parse("#9B5A00"), Palette.Light.AccentInk);
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Every_pin_colour_reads_on_every_surface(string theme)
    {
        // A9: the light second pin was #0F8F7A, 3.6:1 on the window
        var p = Of(theme);
        foreach (var pin in new[] { p.PinA, p.PinB, p.PinC })
            foreach (var on in new[] { p.Bg, p.Surface, p.Raised })
                Assert.True(Palette.Contrast(pin, on) >= 4.5, $"{theme}: pin {pin} on {on} is {Palette.Contrast(pin, on):0.00}:1");
        Assert.Equal(Color.Parse("#14524E"), Palette.Light.PinB);   // Apart from the velocity blue for every colour vision
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void The_sensitivity_bars_are_a_neutral_pair_not_pressure_and_velocity(string theme)
    {
        // U26: one input 1 % up or down is neither pressure nor velocity, so not the brass and the blue
        var p = Of(theme);
        foreach (var c in new[] { p.SenseUp, p.SenseDown })
        {
            Assert.NotEqual(p.Accent, c);
            Assert.NotEqual(p.Velocity, c);
            Assert.True(Palette.Contrast(c, p.Surface) >= 3, $"{theme}: {c} on the card is under 3:1");
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void The_trade_off_lines_hold_3_to_1_on_the_card_and_on_the_shade_past_the_ceiling(string theme)
    {
        // 2.0 access (A2): past points and lines are drawn in the full line colour, over the shade past the ceiling
        var p = Of(theme);
        var shade = Palette.Over(Ogive.Controls.TradeGeometry.Wash(p), p.Surface);
        for (int i = 0; i < 6; i++)
        {
            var ink = Ogive.Controls.TradeGeometry.Ink(p, i).Color;
            Assert.True(Palette.Contrast(ink, p.Surface) >= 3, $"{theme}: ink {i} on the card is {Palette.Contrast(ink, p.Surface):0.00}:1");
            Assert.True(Palette.Contrast(ink, shade) >= 3, $"{theme}: ink {i} on the shade is {Palette.Contrast(ink, shade):0.00}:1");
        }
        Assert.NotEqual(p.Surface, shade);   // the shade is still there
    }

    [Fact]
    public void A_library_picture_is_listed_and_read_by_its_name_without_the_extension()
    {
        // U17
        var c = new PictureChoice("u", "Varget can.jpg");
        Assert.Equal("Varget can", c.Shown);
        Assert.Equal("Varget can", c.ToString());
        Assert.Equal("README", new PictureChoice("u", "README").Shown);
        Assert.Equal(".jpg", new PictureChoice("u", ".jpg").Shown);
    }
}
