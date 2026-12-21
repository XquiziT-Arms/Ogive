namespace Ogive.ShellEx;

/// <summary>A colour as 0xAARRGGBB, without Avalonia (Explorer's process has none).</summary>
public readonly record struct Argb(uint Value)
{
    public byte A => (byte)(Value >> 24);
    public byte R => (byte)(Value >> 16);
    public byte G => (byte)(Value >> 8);
    public byte B => (byte)Value;

    public static Argb Of(byte r, byte g, byte b, byte a = 255) => new(((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b);

    /// <summary>"#RRGGBB" or "#AARRGGBB".</summary>
    public static Argb Parse(string hex)
    {
        var h = hex.TrimStart('#');
        uint v = Convert.ToUInt32(h, 16);
        return new(h.Length == 6 ? 0xFF000000u | v : v);
    }

    /// <summary>From a Windows COLORREF (0x00BBGGRR).</summary>
    public static Argb FromColorRef(uint c) => Of((byte)c, (byte)(c >> 8), (byte)(c >> 16));

    public override string ToString() => "#" + Value.ToString("X8");
}

/// <summary>The colours of a load's thumbnail and preview, Ogive's own (<c>Palette.Dark</c> and
/// <c>Palette.Light</c>; a parity test holds them to it): the card, its frame, the curve in Ogive's brass, the limit line,
/// and the words.</summary>
public sealed record ThumbLook(Argb Card, Argb Frame, Argb Grid, Argb Curve, Argb Fill, Argb Limit, Argb Text, Argb TextMuted)
{
    public static readonly ThumbLook Dark = new(Argb.Parse("#111418"), Argb.Parse("#2F3641"), Argb.Parse("#12ECEEF2"),
        Argb.Parse("#F5A742"), Argb.Parse("#24F5A742"), Argb.Parse("#FF6352"), Argb.Parse("#ECEEF2"), Argb.Parse("#98A0AE"));

    public static readonly ThumbLook Light = new(Argb.Parse("#FFFFFF"), Argb.Parse("#CFCAC0"), Argb.Parse("#1215171B"),
        Argb.Parse("#D07A00"), Argb.Parse("#24D07A00"), Argb.Parse("#B02A1F"), Argb.Parse("#15171B"), Argb.Parse("#525965"));

    /// <summary>The look for a background Explorer gives (its preview pane's colour): dark on a dark one.</summary>
    public static ThumbLook For(Argb background) =>
        0.2126 * background.R + 0.7152 * background.G + 0.0722 * background.B < 128 ? Dark : Light;
}
