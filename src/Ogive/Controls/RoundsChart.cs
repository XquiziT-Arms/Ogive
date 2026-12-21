using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>A point on a <see cref="RoundsChart"/>: the round count, the value (display units) and an optional ± whisker
/// (one standard deviation of a string's shots).</summary>
public sealed record RoundsPoint(double Rounds, double Value, double? Whisker = null);

/// <summary>One line on a <see cref="RoundsChart"/> (a charge, or the lands checks).</summary>
public sealed record RoundsSeries(string Name, IReadOnlyList<RoundsPoint> Points);

/// <summary>What a <see cref="RoundsChart"/> shows: its lines and the axis names (with their units). The value's name is
/// the caption the sheet shows above the chart; the chart draws the rounds' name under its axis.</summary>
public sealed record RoundsChartModel(IReadOnlyList<RoundsSeries> Series, string XName, string YName)
{
    public static readonly RoundsChartModel Empty = new([], "", "");
    public bool HasPoints => Series.Any(s => s.Points.Count > 0);
}

/// <summary>A value against the barrel's round count (muzzle velocity, or the distance to the lands). Each
/// line in its own chart colour, its points joined in round order, a ± whisker where a point has one, and the names of
/// the lines above the plot when there are several. Drawn, read by a screen reader by its name.</summary>
public sealed partial class RoundsChart : DrawnChart
{
    public static readonly StyledProperty<RoundsChartModel> ModelProperty =
        AvaloniaProperty.Register<RoundsChart, RoundsChartModel>(nameof(Model), RoundsChartModel.Empty);
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<RoundsChart>();

    static RoundsChart() => AffectsRender<RoundsChart>(ModelProperty);

    public RoundsChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
    }

    public RoundsChartModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    const int Rows = 4;

    /// <summary>Each line has its own marker shape as well as its own colour, and the legend draws the
    /// same shape, so lines are told apart without colour. The chart draws through <see cref="ChartInk"/>
    /// (colour, line style and marker per line, see <see cref="InkOf"/>); this four-shape cycle is kept for its test.</summary>
    internal static TradeMarker MarkerOf(int index) => (((index % 4) + 4) % 4) switch
    {
        0 => TradeMarker.Circle,
        1 => TradeMarker.Square,
        2 => TradeMarker.TriangleUp,
        _ => TradeMarker.Diamond,
    };

    internal static Rect? PlotIn(Size size, bool legend)
    {
        if (!Draw.AtLeast(size.Width, 140) || !Draw.AtLeast(size.Height, 90)) return null;
        double top = legend ? 26 : 12;
        return new Rect(62, top, size.Width - 62 - 20, size.Height - top - 44);
    }

    static IEnumerable<RoundsPoint> Finite(RoundsChartModel m) =>
        m.Series.SelectMany(s => s.Points).Where(q => double.IsFinite(q.Rounds) && double.IsFinite(q.Value));

    static double W(RoundsPoint q) => q.Whisker is { } w && double.IsFinite(w) && w > 0 ? w : 0;

    /// <summary>The axes: rounds from the first to the last point (from 0 when they start near it), the value in round
    /// steps around every whisker. Never a zero-width range.</summary>
    internal static (double x0, double x1, double y0, double yStep) Scales(RoundsChartModel m)
    {
        var pts = Finite(m).ToList();
        if (pts.Count == 0) return (0, 1, 0, 1);
        double x0 = pts.Min(q => q.Rounds), x1 = pts.Max(q => q.Rounds);
        double padX = x1 > x0 ? (x1 - x0) * 0.06 : Math.Max(Math.Abs(x0) * 0.05, 10);
        x0 = Math.Max(0, x0 - padX); x1 += padX;
        double lo = pts.Min(q => q.Value - W(q)), hi = pts.Max(q => q.Value + W(q));
        if (!double.IsFinite(hi - lo) || !double.IsFinite(x1 - x0)) return (0, 1, 0, 1);
        double pad = Math.Max(hi - lo, Math.Max(Math.Abs(hi) * 0.002, 1e-6)) * 0.15;
        lo -= pad; hi += pad;
        double step = Draw.NiceStep(Math.Max(hi - lo, 1e-9), Rows);
        for (int i = 0; i < 8; i++)
        {
            double min = Math.Floor(lo / step + 1e-9) * step;
            if (min + Rows * step >= hi) return (x0, x1, min, step);
            step = Draw.NiceStep(step * Rows * 1.2, Rows);
        }
        return (x0, x1, lo, (hi - lo) / Rows);
    }

    /// <summary>The n-th line's place in <see cref="ChartInk"/>: velocity first, then the pin colours, burn and
    /// pressure, each with its own line style and marker.</summary>
    internal static int InkOf(int i) => Order[((i % Order.Length) + Order.Length) % Order.Length];
    static readonly int[] Order = [0, 2, 3, 4, 5, 1];
    internal static Color ToneOf(Palette p, int i) => ChartInk.Color(p, InkOf(i));

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        var m = Model;
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        bool legend = m.Series.Count(s => s.Points.Count > 0) > 1;
        if (PlotIn(Bounds.Size, legend) is not { } plot) return;
        var gridPen = new Pen(Palette.Brush(p.Grid), 1);
        var faint = Palette.Brush(p.TextFaint);
        var (x0, x1, y0, yStep) = Scales(m);
        double Px(double x) => plot.Left + (x - x0) / (x1 - x0) * plot.Width;
        double Py(double y) => plot.Bottom - (y - y0) / (Rows * yStep) * plot.Height;

        for (int i = 0; i <= Rows; i++)
        {
            double gy = Math.Round(plot.Bottom - plot.Height * i / Rows) + 0.5;
            ctx.DrawLine(gridPen, new(plot.Left, gy), new(plot.Right, gy));
            var t = Draw.Text(Draw.Tick(y0 + yStep * i, yStep), FontFamily, 10.5, faint);
            ctx.DrawText(t, new(plot.Left - 8 - t.Width, gy - t.Height / 2));
        }
        if (!Finite(m).Any()) return;

        double xStep = Draw.NiceStep(x1 - x0, Math.Max(4, (int)(plot.Width / 55)));
        if (xStep < 1) xStep = 1;
        foreach (double x in Draw.Ticks(x0, x1, xStep, 1e-9, 64))
        {
            var t = Draw.Text(Draw.Tick(x, xStep), FontFamily, 10.5, faint);
            ctx.DrawText(t, new(Draw.Within(Px(x) - t.Width / 2, plot.Left - 10, plot.Right - t.Width + 10), plot.Bottom + 6));
        }
        var xn = Draw.Text(m.XName, FontFamily, 11, Palette.Brush(p.TextMuted));
        ctx.DrawText(xn, new(plot.Left + plot.Width / 2 - xn.Width / 2, plot.Bottom + 24));

        double lx = plot.Left;
        int index = 0;
        foreach (var s in m.Series)
        {
            var pts = s.Points.Where(q => double.IsFinite(q.Rounds) && double.IsFinite(q.Value)).OrderBy(q => q.Rounds).ToList();
            if (pts.Count == 0) continue;
            int inkAt = InkOf(index);
            var tone = ToneOf(p, index++);
            var ink = new Pen(Palette.Brush(tone), 1.6);
            var line = new Pen(Palette.Brush(tone), 1.6, ChartInk.Dashes(inkAt) is { } d ? new DashStyle(d, 0) : null);
            for (int k = 1; k < pts.Count; k++)
                ctx.DrawLine(line, new(Px(pts[k - 1].Rounds), Py(pts[k - 1].Value)), new(Px(pts[k].Rounds), Py(pts[k].Value)));
            foreach (var q in pts)
            {
                double x = Px(q.Rounds), y = Py(q.Value);
                if (W(q) > 0)
                {
                    double ya = Py(q.Value + W(q)), yb = Py(q.Value - W(q));
                    ctx.DrawLine(ink, new(x, ya), new(x, yb));
                    ctx.DrawLine(ink, new(x - 4, ya), new(x + 4, ya));
                    ctx.DrawLine(ink, new(x - 4, yb), new(x + 4, yb));
                }
                ChartInk.DrawMarker(ctx, new(x, y), 3.5, inkAt, Palette.Brush(tone), ink);
            }
            if (legend)
            {
                var t = Draw.Text(s.Name, FontFamily, 10.5, Palette.Brush(p.TextMuted));
                if (lx + 14 + t.Width > plot.Right) continue;   // no room: the list beside the chart names them
                ChartInk.DrawMarker(ctx, new(lx + 4, 8 + t.Height / 2), 4, inkAt, Palette.Brush(tone), null);
                ctx.DrawText(t, new(lx + 12, 8));
                lx += 12 + t.Width + 16;
            }
        }
    }
}
