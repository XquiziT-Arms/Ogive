using Avalonia;
using Avalonia.Media;
using Ogive.Core;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>Gordon's pressure zone: from 25 % to 15 % under the max pressure, where Gordon's Reloading Tool marks its
/// −15 % and −25 % lines. A peak in it usually sits near an accuracy node and still leaves room under the limit. The
/// charts shade it quietly, in neutral ink (it is a place on the scale, not a state), under the curves; none without a
/// max pressure.</summary>
public sealed record PressureZone(double Low, double High)
{
    public const double LowShare = 0.75, HighShare = 0.85;

    /// <summary>The zone under a limit; null when no max pressure is set (no limit, 0, negative or not a number).</summary>
    public static PressureZone? Of(double? limit) =>
        limit is { } l && double.IsFinite(l) && l > 0 ? new(l * LowShare, l * HighShare) : null;

    /// <summary>The words on the chart: "Pmax −15 % to −25 %", the percent written as the language writes it.</summary>
    public static string Label => Loc.F("Chart.PmaxZone", Loc.F("Common.Percent", "−15"), Loc.F("Common.Percent", "−25"));

    /// <summary>The zone in a chart's words for a screen reader: "Pmax −15 % to −25 %: from 3,000 bar to 3,400 bar".</summary>
    public string Words(int decimals, string unit) =>
        ChartWords.Pair(Label, Loc.F("Access.Words.Span", ChartWords.Value(Low, decimals, unit), ChartWords.Value(High, decimals, unit)));

    /// <summary>The shade: the text colour at a low alpha, so it reads the same in both themes and under high contrast.</summary>
    public static Color Wash(Palette p) => Palette.Mix(p.Text, 0.07);
    /// <summary>The two edges, thin and dotted: quieter than the limit's dashed line and the curve.</summary>
    public static Color Edge(Palette p) => Palette.Mix(p.Text, 0.28);
    /// <summary>The label: the muted text colour, which reads on the shade at 4.5:1.</summary>
    public static Color Ink(Palette p) => p.TextMuted;

    /// <summary>Where the label goes: inside the zone at the right, then the left, then just above or below it, the
    /// first place a curve neither crosses nor runs above (so the label is not under the curve's fill), then the first
    /// one it does not cross; none that keeps inside <paramref name="plot"/> and off <paramref name="taken"/> gives the
    /// first place. <paramref name="top"/> and <paramref name="bottom"/> are the zone's edges on screen.</summary>
    public static Point Place(Rect plot, double top, double bottom, Size label, IReadOnlyList<IReadOnlyList<Point>> curves,
        IReadOnlyList<Rect>? taken = null)
    {
        double h = label.Height, w = label.Width, right = plot.Right - 6 - w, left = plot.Left + 6;
        bool fits = bottom - top >= h + 2;
        double inside = top + Math.Max(1, (bottom - top - h) / 2);
        var spots = new List<Point>();
        if (fits) { spots.Add(new(right, inside)); spots.Add(new(left, inside)); }
        spots.AddRange([new(right, top - h - 2), new(left, top - h - 2), new(right, bottom + 2), new(left, bottom + 2)]);
        var kept = spots.Where(s => s.Y >= plot.Top && s.Y + h <= plot.Bottom && s.X >= plot.Left &&
                                    !(taken ?? []).Any(t => t.Intersects(Box(s, label, 2)))).ToList();
        if (kept.Count == 0) return spots[0];
        return kept.FirstOrDefault(s => Free(Box(s, label, 3), curves, under: true),
               kept.FirstOrDefault(s => Free(Box(s, label, 3), curves, under: false), kept[0]));
    }

    static Rect Box(Point at, Size label, double pad) => new(at.X - pad, at.Y - pad, label.Width + 2 * pad, label.Height + 2 * pad);

    /// <summary>No curve runs through the box; with <paramref name="under"/>, none runs above it either (screen y less
    /// than its bottom) within its width.</summary>
    internal static bool Free(Rect box, IReadOnlyList<IReadOnlyList<Point>> curves, bool under)
    {
        foreach (var c in curves)
            for (int i = 1; i < c.Count; i++)
            {
                Point a = c[i - 1], b = c[i];
                if (Math.Max(a.X, b.X) < box.Left || Math.Min(a.X, b.X) > box.Right) continue;
                for (int k = 0; k <= 8; k++)
                {
                    var q = new Point(a.X + (b.X - a.X) * k / 8, a.Y + (b.Y - a.Y) * k / 8);
                    if (q.X < box.Left || q.X > box.Right) continue;
                    if (box.Contains(q) || (under && q.Y < box.Bottom)) return false;
                }
            }
        return true;
    }

    /// <summary>Draws the zone in <paramref name="area"/> (clipped to it): the shade, the two dotted edges and the label.
    /// Call it before the curves, so they pass over it. <paramref name="py"/> turns a value into a screen y.</summary>
    internal void Paint(DrawingContext ctx, Palette p, Rect area, Func<double, double> py, FontFamily font,
        IReadOnlyList<IReadOnlyList<Point>> curves, IReadOnlyList<Rect>? taken = null)
    {
        double yHigh = py(High), yLow = py(Low);
        if (!double.IsFinite(yHigh) || !double.IsFinite(yLow)) return;
        double top = Math.Max(area.Top, Math.Min(yHigh, yLow)), bottom = Math.Min(area.Bottom, Math.Max(yHigh, yLow));
        if (bottom - top < 1) return;   // off this scale
        ctx.FillRectangle(Palette.Brush(Wash(p)), new Rect(area.Left, top, area.Width, bottom - top));
        var edge = new Pen(Palette.Brush(Edge(p)), 1, new DashStyle([1, 2.5], 0));
        foreach (double y in new[] { yHigh, yLow })
            if (y >= area.Top && y <= area.Bottom)
            {
                double ey = Math.Round(y) + 0.5;
                ctx.DrawLine(edge, new(area.Left, ey), new(area.Right, ey));
            }
        var t = Draw.Text(Label, font, 10.5, Palette.Brush(Ink(p)), FontWeight.Medium);
        if (t.Width + 12 > area.Width || area.Height < t.Height + 4) return;
        ctx.DrawText(t, Place(area, top, bottom, new Size(t.Width, t.Height), curves, taken));
    }
}
