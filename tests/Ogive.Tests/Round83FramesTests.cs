using Avalonia.Media;
using Ogive.Design;
using Xunit;

namespace Ogive.Tests;

/// <summary>The frame round every pop-up: light on the dark look, dark on the light
/// one, black in sunlight and the system's own text colour in high contrast. It must stand out from what a pop-up
/// opens over (the window, a card, an input, a row under the pointer) and from its own surface: 3:1 at least (WCAG
/// 1.4.11, non-text contrast), 7:1 in sunlight as its other borders.</summary>
public sealed class Round83FramesTests
{
    static IEnumerable<Color> Under(Palette p) => [p.Bg, p.Surface, p.Raised, p.Hover];

    static void Holds(string name, Palette p, double least)
    {
        foreach (var on in Under(p))
        {
            double ratio = Palette.Contrast(p.PopupFrame, on);
            Assert.True(ratio >= least, $"{name}: the pop-up frame {p.PopupFrame} on {on} is {ratio:0.00}:1, under {least}:1");
        }
    }

    [Fact]
    public void The_frame_is_GMPs_light_on_dark_and_dark_on_light_and_black_in_sunlight()
    {
        Assert.Equal(Color.Parse("#C8CDD4"), Palette.Dark.PopupFrame);
        Assert.Equal(Color.Parse("#4A4F57"), Palette.Light.PopupFrame);
        Assert.Equal(Colors.Black, Palette.Sunlight.PopupFrame);
        // light on dark, dark on light: brighter than the window in the dark look, darker in the light one
        Assert.True(SystemLook.Luminance(Palette.Dark.PopupFrame) > 0.5 && SystemLook.Luminance(Palette.Dark.Bg) < 0.05);
        Assert.True(SystemLook.Luminance(Palette.Light.PopupFrame) < 0.1 && SystemLook.Luminance(Palette.Light.Bg) > 0.8);
        Assert.Equal(2, Palette.PopupFrameWidth);
    }

    [Fact]
    public void The_frame_holds_3_to_1_on_everything_under_a_popup_and_7_to_1_in_sunlight()
    {
        Holds("dark", Palette.Dark, 3);
        Holds("light", Palette.Light, 3);
        Holds("sunlight", Palette.Sunlight, 7);
    }

    /// <summary>A sheet opens over its scrim, so the window it stands out from is the dimmed one. The frame
    /// holds 3:1 there (WCAG 1.4.11) in every look; in light and sunlight the scrim darkens the window to about 3.6:1,
    /// so sunlight's 7:1 is on the window, a card and the pop-up itself, not on the scrim.</summary>
    [Fact]
    public void The_frame_holds_3_to_1_on_the_scrim_under_a_sheet()
    {
        foreach (var (name, p) in new[] { ("dark", Palette.Dark), ("light", Palette.Light), ("sunlight", Palette.Sunlight),
                     ("high contrast black", SystemLook.HighContrast(SystemColors.Black)), ("high contrast white", SystemLook.HighContrast(SystemColors.White)) })
        {
            var dimmed = Palette.Over(p.Scrim, p.Bg);
            double ratio = Palette.Contrast(p.PopupFrame, dimmed);
            Assert.True(ratio >= 3, $"{name}: the pop-up frame {p.PopupFrame} on the scrim-dimmed window {dimmed} is {ratio:0.00}:1");
        }
        Assert.InRange(Palette.Contrast(Palette.Light.PopupFrame, Palette.Over(Palette.Light.Scrim, Palette.Light.Bg)), 3.5, 3.8);   // 3.63
        Assert.InRange(Palette.Contrast(Palette.Sunlight.PopupFrame, Palette.Over(Palette.Sunlight.Scrim, Palette.Sunlight.Bg)), 3.5, 3.8);   // 3.66
    }

    [Theory]
    [InlineData("#0078D4")]
    [InlineData("#FFB900")]
    [InlineData("#FFFFFF")]
    [InlineData("#000000")]
    public void The_systems_accent_leaves_the_frame_as_it_is(string accent)
    {
        foreach (var p in new[] { Palette.Dark, Palette.Light })
        {
            var followed = SystemLook.WithAccent(p, Color.Parse(accent));
            Assert.Equal(p.PopupFrame, followed.PopupFrame);
        }
        var look = SystemLook.Resolve(SystemLook.Follow, new SystemLookInput(true, Color.Parse(accent), false, null));
        Holds("followed dark", look.DarkSet, 3);
        Holds("followed light", look.LightSet, 3);
    }

    [Fact]
    public void High_contrast_frames_pop_ups_in_the_systems_own_text_colour()
    {
        var custom = new SystemColors(Color.Parse("#2D3236"), Color.Parse("#B6F6F0"), Color.Parse("#D6B4FD"), Color.Parse("#2D3236"),
            Color.Parse("#FFE8A1"), Color.Parse("#B7B7B7"), Color.Parse("#2D3236"), Color.Parse("#B6F6F0"));   // Windows 11's "Dusk"
        foreach (var colors in new[] { SystemColors.Black, SystemColors.White, custom })
        {
            var p = SystemLook.HighContrast(colors);
            Assert.Equal(colors.WindowText, p.PopupFrame);
            Assert.Equal(p.BorderStrong, p.PopupFrame);
            Holds("high contrast " + colors.Window, p, 4.5);
        }
        // a scheme whose own text would not hold frames in the black or white that replaces it
        var bad = SystemColors.Black with { WindowText = Color.Parse("#111111") };
        Assert.Equal(Colors.White, SystemLook.HighContrast(bad).PopupFrame);
        // with no colours given (a Mac with "Increase contrast" on), Windows' high contrast black or white
        foreach (bool dark in new[] { true, false })
        {
            var look = SystemLook.Resolve("dark", new SystemLookInput(dark, null, true, null));
            Assert.Equal(dark ? Colors.White : Colors.Black, look.DarkSet.PopupFrame);
        }
    }
}
