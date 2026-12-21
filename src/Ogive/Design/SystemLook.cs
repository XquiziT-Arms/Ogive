using Avalonia.Media;

namespace Ogive.Design;

/// <summary>The system's colours as Windows reports them (<c>GetSysColor</c>), the ones a high
/// contrast theme sets.</summary>
public sealed record SystemColors(Color Window, Color WindowText, Color Highlight, Color HighlightText, Color HotLight,
    Color GrayText, Color ButtonFace, Color ButtonText)
{
    /// <summary>Windows' "High Contrast Black" (Windows 10) and its successor "Night sky" share these roles: used when
    /// the system asks for high contrast but gives no colours (a Mac with "Increase contrast" on).</summary>
    public static readonly SystemColors Black = new(Color.Parse("#000000"), Color.Parse("#FFFFFF"), Color.Parse("#1AEBFF"),
        Color.Parse("#000000"), Color.Parse("#FFFF00"), Color.Parse("#3FF23F"), Color.Parse("#000000"), Color.Parse("#FFFFFF"));

    /// <summary>Windows' "High Contrast White" ("Desert" in Windows 11 is close).</summary>
    public static readonly SystemColors White = new(Color.Parse("#FFFFFF"), Color.Parse("#000000"), Color.Parse("#37006E"),
        Color.Parse("#FFFFFF"), Color.Parse("#00009F"), Color.Parse("#600000"), Color.Parse("#FFFFFF"), Color.Parse("#000000"));
}

/// <summary>What the system says about the look: its light or dark, its accent colour, and whether it asks for high
/// contrast (with its colours, when it gives them).</summary>
public sealed record SystemLookInput(bool Dark, Color? Accent, bool HighContrast, SystemColors? Colors);

/// <summary>The look Ogive shows: dark or light, and the two colour sets for <see cref="Palette.Use"/>.</summary>
public sealed record Look(bool Dark, Palette DarkSet, Palette LightSet, bool HighContrast);

/// <summary>Ogive's look from its theme setting and what the system says, worked out without a
/// window, so it is tested on any system.
/// <list type="bullet">
/// <item>"system" follows the system's light or dark, and its accent colour for focus, the chosen tab and selection
/// (<see cref="WithAccent"/>); "dark" and "light" keep Ogive's own.</item>
/// <item>High contrast always wins, whatever the setting: every colour then comes from the system's high contrast
/// colours (<see cref="HighContrast"/>), each checked against the window colour and replaced by the window text colour
/// where it would not hold.</item>
/// </list></summary>
public static class SystemLook
{
    public const string Follow = "system";

    public static Look Resolve(string theme, SystemLookInput? system)
    {
        if (system is { HighContrast: true })
        {
            var hc = HighContrast(system.Colors ?? (system.Dark ? SystemColors.Black : SystemColors.White));
            return new(Luminance(hc.Bg) < 0.5, hc, hc, true);
        }
        bool follow = theme == Follow;
        bool dark = follow && system != null ? system.Dark : theme != "light";
        if (follow && system?.Accent is { } accent)
            return new(dark, WithAccent(Palette.Dark, accent), WithAccent(Palette.Light, accent), false);
        return new(dark, Palette.Dark, Palette.Light, false);
    }

    /// <summary>The set with the system's accent as its mark, stepped toward the text colour until it holds 3:1 (WCAG's
    /// least for a focus indicator) on the window and on a card. A fully transparent accent is no accent.</summary>
    public static Palette WithAccent(Palette p, Color accent)
    {
        if (accent.A == 0) return p;
        var c = new Color(255, accent.R, accent.G, accent.B);
        for (int step = 0; step <= 10; step++)
        {
            var tried = Palette.Blend(c, p.Text, step / 10.0);
            if (Palette.Contrast(tried, p.Bg) >= 3 && Palette.Contrast(tried, p.Surface) >= 3) return p with { SystemAccent = tried };
        }
        return p with { SystemAccent = p.Text };
    }

    /// <summary>A whole set from the system's high contrast colours. Text is the window text colour throughout; the
    /// curves and marks take the link, highlight and grey-text colours where they hold on the window (3:1 for a line,
    /// 4.5:1 for text), else the window text colour. States are words and icons as well as colour, so they all take
    /// the window text colour here.</summary>
    public static Palette HighContrast(SystemColors s)
    {
        var bg = s.Window;
        var text = s.WindowText;
        if (Palette.Contrast(text, bg) < 4.5) text = Luminance(bg) < 0.5 ? Colors.White : Colors.Black;
        Color Line(Color c) => Palette.Contrast(c, bg) >= 3 ? c : text;
        Color Ink(Color c) => Palette.Contrast(c, bg) >= 4.5 ? c : text;
        var accent = Line(s.HotLight);
        var velocity = Line(s.Highlight);
        if (velocity == accent) velocity = text;
        var onAccent = Palette.Contrast(bg, accent) >= Palette.Contrast(text, accent) ? bg : text;
        var ink = Ink(accent);
        var chip = Palette.Contrast(ink, Palette.Over(Palette.Mix(accent, 0.14), bg)) >= 4.5 ? ink : text;
        return new Palette
        {
            Bg = bg, Surface = bg, Raised = bg,
            Hover = Palette.Blend(bg, text, 0.12),
            Border = Palette.Blend(bg, text, 0.6), BorderStrong = text,
            PopupFrame = text,   // The system's own window text colour, as its strong borders
            Text = text, TextMuted = text, TextFaint = text,
            TextGhost = Line(s.GrayText),
            Accent = accent, AccentText = onAccent, AccentInk = ink, AccentChip = chip,
            Burn = Line(s.GrayText), Velocity = velocity,
            Ok = text, Warn = text, Danger = text, Entered = text,
            Star = accent,
            PinA = velocity, PinB = Line(s.GrayText), PinC = text,
            Scrim = Palette.Mix(bg, 0.85), Shadow = Palette.Mix(bg, 0),
            SystemAccent = Line(s.Highlight),
        };
    }

    /// <summary>Relative luminance (WCAG), 0 black to 1 white.</summary>
    public static double Luminance(Color c) => (Palette.Contrast(c, Colors.Black) - 1) / 20;
}
