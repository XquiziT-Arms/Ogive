using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;

namespace Ogive.Design;

/// <summary>Ogive's colour tokens, one set per theme. This is the single source: <see cref="Install"/> publishes every
/// token as a brush resource ("Ogive.Text", "Ogive.Accent" …) for XAML, and drawn controls read the same set with
/// <see cref="Of"/>. Chart colours are a colour-blind-safe pair (orange / sky blue, after Okabe and Ito); state is
/// never carried by colour alone.</summary>
public sealed record Palette
{
    public required Color Bg { get; init; }            // the window
    public required Color Surface { get; init; }       // cards, panels
    public required Color Raised { get; init; }        // inputs, chips on a surface
    public required Color Hover { get; init; }
    public required Color Border { get; init; }
    public required Color BorderStrong { get; init; }
    /// <summary>The 2 px frame round every pop-up (tips, menus and submenus, drop-down lists, flyouts, sheets
    /// and cards over the window), so a pop-up stands out from the window below: light on dark, dark on light, as GMP's.
    /// Holds 3:1 on the window, a card, an input and Fluent's pop-up backgrounds (WCAG 1.4.11).</summary>
    public required Color PopupFrame { get; init; }
    public required Color Text { get; init; }
    public required Color TextMuted { get; init; }
    public required Color TextFaint { get; init; }     // the quietest text that is still meant to be read (AA)
    public required Color TextGhost { get; init; }     // decoration only: placeholders, disabled text
    public required Color Accent { get; init; }        // the one accent: brass. Also the pressure curve
    public required Color AccentText { get; init; }    // text on an accent fill
    public required Color AccentInk { get; init; }     // accent-coloured text on a surface (AA)
    public required Color AccentChip { get; init; }    // accent-coloured text on AccentSoft (AA)
    public required Color Burn { get; init; }          // the burnt-fraction curve: data, not a state
    public required Color Velocity { get; init; }      // the second chart colour
    public required Color Ok { get; init; }
    public required Color Warn { get; init; }
    public required Color Danger { get; init; }
    public required Color Star { get; init; }          // GMP's ★ assistants: an orange of its own, apart from the brass
    /// <summary>GMP's orange for an input the user typed in ("User entered"), between the unverified red
    /// (<see cref="Danger"/>) and the verified green (<see cref="Ok"/>). Never the only cue: each state has its own icon.</summary>
    public required Color Entered { get; init; }
    public required Color PinA { get; init; }          // pinned variants (dashed overlays)
    public required Color PinB { get; init; }
    public required Color PinC { get; init; }
    public required Color Scrim { get; init; }         // behind overlays
    public required Color Shadow { get; init; }
    /// <summary>The system's accent colour, made to hold 3:1 on the window, when Ogive follows the
    /// system's theme (<see cref="SystemLook"/>); null keeps Ogive's own. Brass stays the data colour and the primary
    /// action: the system's accent marks only focus, the chosen tab and segment, and selection.</summary>
    public Color? SystemAccent { get; init; }

    /// <summary>The pressure line's own colour where the accent would sit too close to the velocity
    /// blue (the sunlight theme's accent is a blue too); the accent everywhere else.</summary>
    public Color? PressureInk { get; init; }
    public Color Pressure => PressureInk ?? Accent;
    /// <summary>The focus ring, the chosen segment's bar and Fluent's accent: the system's accent when followed.</summary>
    public Color Mark => SystemAccent ?? AccentInk;
    public Color AccentSoft => Mix(Accent, 0.14);
    public Color AccentLine => Mix(Accent, 0.45);
    public Color DangerSoft => Mix(Danger, 0.14);
    public Color EnteredSoft => Mix(Entered, 0.14);
    public Color WarnSoft => Mix(Warn, 0.16);
    public Color OkSoft => Mix(Ok, 0.14);
    /// <summary>Behind the words the help search found, in the hit list and on the page alike (the marked words
    /// are semibold and underlined too, so the mark is never colour alone). Warn's yellow, as a highlighter's.</summary>
    public Color SearchMark => Mix(Warn, 0.30);
    public Color VelocitySoft => Mix(Velocity, 0.14);
    public Color Grid => Mix(Text, 0.07);
    /// <summary>The sensitivity bars: a neutral pair, not the pressure and velocity colours, as a
    /// step up or down of an input is neither. Up is a solid bar, down an outlined one, so they differ by more than
    /// colour too.</summary>
    public Color SenseUp => TextMuted;
    public Color SenseDown => TextFaint;
    public Color SenseDownFill => Mix(TextFaint, 0.18);
    /// <summary>The primary button under the pointer: the accent a step toward the text colour (lighter in dark,
    /// darker in light), never a fade toward the background.</summary>
    public Color AccentHover => Blend(Accent, Text, 0.10);
    public Color AccentPressed => Blend(Accent, Text, 0.18);
    /// <summary>The ★ under the pointer: a step toward the text colour, as the accent's hover.</summary>
    public Color StarHover => Blend(Star, Text, 0.12);

    /// <summary>A colour a share of the way toward another (opaque).</summary>
    public static Color Blend(Color a, Color b, double t) =>
        new(255, (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

    /// <summary>WCAG contrast ratio of a text colour on an opaque background.</summary>
    public static double Contrast(Color text, Color on)
    {
        static double Lum(Color c)
        {
            static double Ch(byte v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
            return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
        }
        double l1 = Lum(text), l2 = Lum(on);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    /// <summary>A translucent colour as it looks over an opaque one.</summary>
    public static Color Over(Color top, Color under) => Blend(under, new Color(255, top.R, top.G, top.B), top.A / 255.0);

    public Color Pin(int i) => i < 0 ? TextMuted : (i % 3) switch { 0 => PinA, 1 => PinB, _ => PinC };

    public static Color Mix(Color c, double alpha) => new((byte)Math.Round(255 * Math.Clamp(alpha, 0, 1)), c.R, c.G, c.B);

    public static readonly Palette Dark = new()
    {
        Bg = Color.Parse("#0A0C0F"), Surface = Color.Parse("#111418"), Raised = Color.Parse("#171B21"),
        Hover = Color.Parse("#1D222A"), Border = Color.Parse("#20252D"), BorderStrong = Color.Parse("#2F3641"),
        PopupFrame = Color.Parse("#C8CDD4"),
        Text = Color.Parse("#ECEEF2"), TextMuted = Color.Parse("#98A0AE"), TextFaint = Color.Parse("#828A96"),
        TextGhost = Color.Parse("#616976"), AccentInk = Color.Parse("#F5A742"), AccentChip = Color.Parse("#F5A742"), Burn = Color.Parse("#C9B48A"),
        Accent = Color.Parse("#F5A742"), AccentText = Color.Parse("#1B1203"), Velocity = Color.Parse("#58BDF5"),
        Ok = Color.Parse("#35C99A"), Warn = Color.Parse("#EBD34B"), Danger = Color.Parse("#FF6352"), Star = Color.Parse("#FF7A1A"), Entered = Color.Parse("#F2A93B"),
        PinA = Color.Parse("#E07BB8"), PinB = Color.Parse("#36A18B"), PinC = Color.Parse("#7088FF"),
        Scrim = Color.Parse("#99050608"), Shadow = Color.Parse("#99000000"),
    };

    public static readonly Palette Light = new()
    {
        Bg = Color.Parse("#F4F3EF"), Surface = Color.Parse("#FFFFFF"), Raised = Color.Parse("#F7F6F3"),
        Hover = Color.Parse("#EEECE7"), Border = Color.Parse("#E6E3DC"), BorderStrong = Color.Parse("#CFCAC0"),
        PopupFrame = Color.Parse("#4A4F57"),
        Text = Color.Parse("#15171B"), TextMuted = Color.Parse("#525965"), TextFaint = Color.Parse("#646B76"),
        TextGhost = Color.Parse("#9A9FA8"), AccentInk = Color.Parse("#9B5A00"), AccentChip = Color.Parse("#8A5200"), Burn = Color.Parse("#8A6E3A"),
        Accent = Color.Parse("#D07A00"), AccentText = Color.Parse("#1B1203"), Velocity = Color.Parse("#0A6DB9"),
        Ok = Color.Parse("#077356"), Warn = Color.Parse("#7A5C00"), Danger = Color.Parse("#B02A1F"), Star = Color.Parse("#D35400"), Entered = Color.Parse("#A65200"),
        PinA = Color.Parse("#A32983"), PinB = Color.Parse("#14524E"), PinC = Color.Parse("#4B00E0"),
        Scrim = Color.Parse("#5215171B"), Shadow = Color.Parse("#33221C10"),
    };

    /// <summary>The sunlight theme, for a screen at the bench in full sun. Black on white with
    /// strong borders; every text colour, the accent ink and the state colours hold at least 7:1 on the window and on
    /// a surface (WCAG AAA), and the accent fill holds 7:1 under its text. It inherits the light theme for everything
    /// Ogive does not set.</summary>
    public static readonly Palette Sunlight = new()
    {
        Bg = Color.Parse("#FFFFFF"), Surface = Color.Parse("#FFFFFF"), Raised = Color.Parse("#F0F0F0"),
        Hover = Color.Parse("#E0E0E0"), Border = Color.Parse("#000000"), BorderStrong = Color.Parse("#000000"),
        PopupFrame = Color.Parse("#000000"),
        Text = Color.Parse("#000000"), TextMuted = Color.Parse("#1A1A1A"), TextFaint = Color.Parse("#333333"),
        TextGhost = Color.Parse("#4D4D4D"), AccentInk = Color.Parse("#00307A"), AccentChip = Color.Parse("#00266B"), Burn = Color.Parse("#4D3A00"),
        Accent = Color.Parse("#00307A"), AccentText = Color.Parse("#FFFFFF"), Velocity = Color.Parse("#003F80"),
        Ok = Color.Parse("#004D26"), Warn = Color.Parse("#4D3A00"), Danger = Color.Parse("#8F0000"), Star = Color.Parse("#7A2E00"), Entered = Color.Parse("#6B3300"),
        PinA = Color.Parse("#5A1FCC"), PinB = Color.Parse("#00574A"), PinC = Color.Parse("#000066"),
        PressureInk = Color.Parse("#993355"),
        Scrim = Color.Parse("#99000000"), Shadow = Color.Parse("#4D000000"),
    };

    /// <summary>The sunlight theme variant (range mode): the light theme underneath, Ogive's sunlight colours on top.</summary>
    public static readonly ThemeVariant SunlightVariant = new("Sunlight", ThemeVariant.Light);

    /// <summary>The sets in use, <see cref="Dark"/> and <see cref="Light"/> until the system's accent or high
    /// contrast replaces them (<see cref="Use"/>).</summary>
    public static Palette CurrentDark { get; private set; } = Dark;
    public static Palette CurrentLight { get; private set; } = Light;

    /// <summary>Puts other sets in use; <see cref="Install"/> publishes them.</summary>
    public static void Use(Palette dark, Palette light) => (CurrentDark, CurrentLight) = (dark, light);

    /// <summary>The set for a theme: sunlight is fixed (range mode keeps its 7:1 contrast whatever the system's accent),
    /// dark and light are the sets in use.</summary>
    public static Palette For(ThemeVariant? v) => v == SunlightVariant ? Sunlight : v == ThemeVariant.Light ? CurrentLight : CurrentDark;

    /// <summary>The palette of the theme a control is shown in.</summary>
    public static Palette Of(StyledElement c) => For(c.ActualThemeVariant);

    public static IBrush Brush(Color c) => new ImmutableSolidColorBrush(c);

    /// <summary>How wide the pop-up frame is, in Fluent's pop-ups and Ogive's own (<c>Border.overlay</c>).</summary>
    public const double PopupFrameWidth = 2;

    /// <summary>Fluent's resource keys for the frame of its pop-ups: tips, menus (a context menu, a menu
    /// flyout, a text box's menu and every submenu share the menu's keys), drop-down lists and button flyouts.</summary>
    public static readonly string[] FluentFrameBrushKeys =
        ["ToolTipBorderBrush", "MenuFlyoutPresenterBorderBrush", "ComboBoxDropDownBorderBrush", "FlyoutBorderThemeBrush"];
    public static readonly string[] FluentFrameThicknessKeys =
        ["ToolTipBorderThemeThickness", "MenuFlyoutPresenterBorderThemeThickness", "ComboBoxDropdownBorderThickness", "FlyoutBorderThemeThickness"];

    /// <summary>Publishes both palettes as theme resources, so XAML says {DynamicResource Ogive.Text}.</summary>
    public static void Install(Application app)
    {
        foreach (var (variant, p) in new[] { (ThemeVariant.Dark, CurrentDark), (ThemeVariant.Light, CurrentLight), (SunlightVariant, Sunlight) })
        {
            var d = new ResourceDictionary();
            foreach (var prop in typeof(Palette).GetProperties())
                if (prop.PropertyType == typeof(Color) && prop.GetIndexParameters().Length == 0 && prop.GetValue(p) is Color c)
                {
                    d["Ogive." + prop.Name] = Brush(c);
                    d["Ogive." + prop.Name + ".Color"] = c;
                }
            d["Ogive.OverlayShadow"] = BoxShadows.Parse($"0 24 64 0 {p.Shadow}, 0 2 8 0 {Mix(p.Shadow, 0.25)}");
            // keyboard focus: a 2 px accent ring, 2 px clear of the control; AccentInk so it holds 3:1 on the light
            // window background too (0.11, A4: Accent is 2.9:1 on light Bg; the two are the same in dark)
            // (Mark, the system's accent when Ogive follows it, else AccentInk)
            d["Ogive.FocusRing"] = BoxShadows.Parse($"0 0 0 2 {p.Bg}, 0 0 0 4 {p.Mark}");
            // the chosen segment and the active tab: a 2 px bar along the bottom, so "chosen" is never colour alone
            // (0.11, A3); with the focus ring when it has the keys
            d["Ogive.SegMark"] = BoxShadows.Parse($"inset 0 -2 0 0 {p.Mark}");
            d["Ogive.SegMarkRing"] = BoxShadows.Parse($"inset 0 -2 0 0 {p.Mark}, 0 0 0 2 {p.Bg}, 0 0 0 4 {p.Mark}");
            d["Ogive.NoRing"] = BoxShadows.Parse("0 0 0 0 #00000000");
            d["Ogive.CardShadow"] = BoxShadows.Parse(variant != ThemeVariant.Dark ? "0 1 2 0 #0F221C10" : "0 0 0 0 #00000000");
            // Fluent's own accent follows ours (text selection, focus)
            // Fluent's own pop-ups (tips, menus, context menus and their submenus, a text box's menu, the
            // drop-down lists, button flyouts) take the pop-up frame, 2 px, through Fluent's own keys, so every
            // template that draws one follows the look live
            var frame = Brush(p.PopupFrame);
            var two = new Thickness(PopupFrameWidth);
            foreach (var key in FluentFrameBrushKeys) d[key] = frame;
            foreach (var key in FluentFrameThicknessKeys) d[key] = two;
            d["SystemAccentColor"] = p.SystemAccent ?? p.Accent;
            d["SystemAccentColorDark1"] = p.SystemAccent ?? p.Accent;
            d["SystemAccentColorLight1"] = p.SystemAccent ?? p.Accent;
            app.Resources.ThemeDictionaries[variant] = d;
        }
    }
}

/// <summary>Type, space, radius and motion tokens (theme independent). Mirrored as resources in Tokens.axaml.</summary>
public static class Tokens
{
    public const double Space1 = 4, Space2 = 8, Space3 = 12, Space4 = 16, Space5 = 24, Space6 = 32;
    public const double RadiusControl = 7, RadiusRow = 8, RadiusSegment = 9, RadiusCard = 12, RadiusOverlay = 16;
    public const double TextMicro = 10.5, TextSmall = 12, TextBody = 13, TextHeading = 15, TextTitle = 20, TextDisplay = 44;
    public static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(120), Base = TimeSpan.FromMilliseconds(200),
        Slow = TimeSpan.FromMilliseconds(320);

    /// <summary>Motion can be switched off (screenshots, tests): everything then snaps to its end state.</summary>
    public static bool Motion { get; set; } = true;
    /// <summary>False where nothing may ever move (the screenshot tool): the user's setting cannot switch it on.</summary>
    public static bool MotionAllowed { get; set; } = true;

    /// <summary>The curve everything moves on: fast out, soft landing.</summary>
    public static double Ease(double t) { t = Math.Clamp(t, 0, 1); return 1 - Math.Pow(1 - t, 3); }
}
