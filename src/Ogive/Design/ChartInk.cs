using Avalonia.Media;
using Avalonia.Media.Immutable;
using Ogive.Controls;
using Ogive.Core;

namespace Ogive.Design;

/// <summary>The one set of series styles every chart with more than one line draws from, so
/// nothing is told apart by colour alone. A series has a colour (velocity, pressure, the three pin colours, burn: each
/// theme's set holds apart for normal vision and for protanopia, deuteranopia and tritanopia, see
/// <see cref="ColourVision"/>), a line style and a point marker, and no two of the six share any of the three.</summary>
public static class ChartInk
{
    public const int Count = 6;

    /// <summary>The smallest CIEDE2000 difference any two series colours keep, in every theme and for every vision type
    /// (the test holds the palettes to it).</summary>
    public const double MinApart = 8;

    static int Wrap(int i) => ((i % Count) + Count) % Count;

    public static Color Color(Palette p, int i) => Wrap(i) switch
    {
        0 => p.Velocity, 1 => p.Pressure, 2 => p.PinA, 3 => p.PinB, 4 => p.PinC, _ => p.Burn,
    };

    /// <summary>The line style: solid, dashed, dotted, dash-dot, long dash, dash-dot-dot (lengths in line widths).</summary>
    public static double[]? Dashes(int i) => Wrap(i) switch
    {
        0 => null,
        1 => [4, 2.5],
        2 => [1, 2],
        3 => [5, 2, 1, 2],
        4 => [8, 3],
        _ => [5, 2, 1, 2, 1, 2],
    };

    public static TradeMarker Marker(int i) => (TradeMarker)Wrap(i);

    public static IDashStyle? Dash(int i) => Dashes(i) is { } d ? new ImmutableDashStyle(d, 0) : null;

    public static Pen Pen(Palette p, int i, double width) =>
        new(Palette.Brush(Color(p, i)), width, Dashes(i) is { } d ? new DashStyle(d, 0) : null,
            PenLineCap.Flat, PenLineJoin.Round);

    /// <summary>Draws a series' marker (the trade-off chart's shapes).</summary>
    public static void DrawMarker(DrawingContext ctx, Avalonia.Point at, double r, int i, IBrush? fill, IPen? edge) =>
        TradeoffChart.Marker(ctx, at, r, Marker(i), fill, edge);
}
