using Avalonia;
using Avalonia.Media;
using Ogive.Core;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>One point of the pressure colours: at <see cref="Value"/> (a pressure, in the chart's unit) the colour is
/// <see cref="Color"/> at <see cref="Alpha"/> on a chart. Two stops at one value make a step.</summary>
public readonly record struct BandStop(double Value, Color Color, double Alpha);

/// <summary>The pressure colours behind a pressure curve and on the charge slider, from the user's spec:
/// clear up to ten times the shot-start pressure, then silver fading in to Pmax −25 %, a brighter silver from −25 % to
/// −15 %, silver turning orange to −10 %, orange to −5 %, orange turning red to the limit and red above it. If ten times
/// the shot-start pressure is above Pmax −30 % (or there is none), the colours start at Pmax −30 %. Dashed lines at
/// −25 %, −15 % and the limit; none at the start.</summary>
public sealed record PressureBands(double Limit, double Start)
{
    public static readonly Color Silver = Color.FromRgb(0xC3, 0xCE, 0xD9), Orange = Color.FromRgb(0xFF, 0x7A, 0x14), Red = Color.FromRgb(0xDC, 0x26, 0x26);
    public const double Low = 0.75, High = 0.85, OrangeFrom = 0.90, OrangeTo = 0.95, StartCap = 0.70;
    /// <summary>The slider's colours after the thumb, as a share of their full strength.</summary>
    public const double SliderDim = 0.45;

    /// <summary>The colours under a limit; null when no max pressure is set. <paramref name="shotStart"/> is the load's
    /// shot-start (initial) pressure in the same unit; null, 0 or not a number starts the colours at Pmax −30 %.</summary>
    public static PressureBands? Of(double? limit, double? shotStart)
    {
        if (limit is not { } l || !double.IsFinite(l) || l <= 0) return null;
        double cap = l * StartCap;
        double start = shotStart is { } ip && double.IsFinite(ip) && ip > 0 ? Math.Min(10 * ip, cap) : cap;
        return new(l, start);
    }

    /// <summary>The stops from the start to the limit, lowest first; above the limit it stays red at 32 %.</summary>
    public IReadOnlyList<BandStop> Stops =>
    [
        new(Start, Silver, 0), new(Limit * Low, Silver, 0.28),
        new(Limit * Low, Silver, 0.32), new(Limit * High, Silver, 0.32),
        new(Limit * High, Silver, 0.28), new(Limit * OrangeFrom, Orange, 0.42),
        new(Limit * OrangeTo, Orange, 0.42), new(Limit, Red, 0.32),
    ];

    /// <summary>The colour and chart alpha at a pressure: clear under the start, red at 32 % above the limit, at a step
    /// the upper side.</summary>
    public (Color Color, double Alpha) At(double value)
    {
        var s = Stops;
        if (!(value >= Start)) return (Silver, 0);
        if (value >= Limit) return (Red, 0.32);
        for (int i = s.Count - 1; i > 0; i--)
        {
            BandStop a = s[i - 1], b = s[i];
            if (value < a.Value || b.Value <= a.Value) continue;
            double t = Math.Clamp((value - a.Value) / (b.Value - a.Value), 0, 1);
            return (Lerp(a.Color, b.Color, t), a.Alpha + (b.Alpha - a.Alpha) * t);
        }
        return (Silver, 0);
    }

    public static Color Lerp(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

    public static Color WithAlpha(Color c, double alpha) => Color.FromArgb((byte)Math.Round(255 * Math.Clamp(alpha, 0, 1)), c.R, c.G, c.B);

    /// <summary>The three dashed lines, lowest first: −25 %, −15 % and the limit.</summary>
    public IReadOnlyList<double> Lines => [Limit * Low, Limit * High, Limit];

    /// <summary>The words beside the −25 % and −15 % lines: "Pmax −25 %", the percent as the language writes it.</summary>
    public static string LineLabel(double share) =>
        Loc.F("Chart.PmaxLine", Loc.F("Common.Percent", share == Low ? "−25" : "−15"));

    /// <summary>Paints the colours across <paramref name="area"/> (clipped to it), a vertical gradient per stretch and
    /// red above the limit up to the top. <paramref name="py"/> turns a value into a screen y. Call before the curves.</summary>
    internal void Paint(DrawingContext ctx, Rect area, Func<double, double> py)
    {
        using var clip = ctx.PushClip(area);
        var s = Stops;
        for (int i = 1; i < s.Count; i++)
        {
            BandStop a = s[i - 1], b = s[i];
            if (b.Value <= a.Value) continue;
            double ya = py(a.Value), yb = py(b.Value);
            if (!double.IsFinite(ya) || !double.IsFinite(yb)) return;
            double top = Math.Min(ya, yb), bottom = Math.Max(ya, yb);
            if (bottom < area.Top || top > area.Bottom || bottom - top < 0.01) continue;
            IBrush brush = a.Color == b.Color && a.Alpha == b.Alpha
                ? Palette.Brush(WithAlpha(a.Color, a.Alpha))
                : new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 1, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(WithAlpha(a.Color, a.Alpha), 0), new GradientStop(WithAlpha(b.Color, b.Alpha), 1) },
                };
            ctx.FillRectangle(brush, new Rect(area.Left, top, area.Width, bottom - top));
        }
        double yl = py(Limit);
        if (double.IsFinite(yl) && yl > area.Top)
            ctx.FillRectangle(Palette.Brush(WithAlpha(Red, 0.32)), new Rect(area.Left, area.Top, area.Width, Math.Min(yl, area.Bottom) - area.Top));
    }

    /// <summary>The dashed line at −25 % and −15 %: the silver at full strength, quieter than the limit's red.</summary>
    public static Pen ZonePen(Palette p) => new(Palette.Brush(Palette.Mix(p.Text, 0.45)), 1, new DashStyle([4, 4], 0));
}
