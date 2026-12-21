using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Ogive.Core;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>A measured charge on the spread chart, display units: its mean, the standard error of the mean (null under
/// 2 shots), its shots, and whether the trend used it (two shots or more and a mass).</summary>
public sealed record SpreadPoint(double Charge, double Mean, double? Se, int Shots, bool InTrend);

/// <summary>What a <see cref="SpreadChart"/> shows: the charges, the flat stretches (from, to; display units) and the
/// labels. The words for n come ready (<see cref="ShotsLabel"/> takes the count).</summary>
public sealed record SpreadChartModel(IReadOnlyList<SpreadPoint> Points, string ChargeUnit, string VelocityUnit)
{
    public IReadOnlyList<(double From, double To)> Flats { get; init; } = [];
    public string AxisName { get; init; } = "";
    public string FlatName { get; init; } = "";
    public Func<int, string> ShotsLabel { get; init; } = n => "n " + n;
    public static readonly SpreadChartModel Empty = new([], "", "");
}

/// <summary>Velocity against charge for measured charges: each charge's mean with ± one standard error, its n under
/// it, and a flat stretch shaded only where the trend's rule found one. Drawn, read by a screen reader by its name.</summary>
public sealed partial class SpreadChart : DrawnChart
{
    public static readonly StyledProperty<SpreadChartModel> ModelProperty =
        AvaloniaProperty.Register<SpreadChart, SpreadChartModel>(nameof(Model), SpreadChartModel.Empty);
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<SpreadChart>();

    static SpreadChart() => AffectsRender<SpreadChart>(ModelProperty);

    public SpreadChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
    }

    public SpreadChartModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    const int Rows = 5;

    /// <summary>The plot inside the axes, or null when the control is too small (or NaN) to draw one.</summary>
    internal static Rect? PlotIn(Size size)
    {
        if (!Draw.AtLeast(size.Width, 120) || !Draw.AtLeast(size.Height, 90)) return null;
        return new Rect(58, 22, size.Width - 58 - 24, size.Height - 22 - 58);
    }

    /// <summary>The axes: charge from the first to the last point (padded), velocity in round steps around every
    /// whisker. Never a zero-width range.</summary>
    internal static (double c0, double c1, double v0, double vStep) Scales(SpreadChartModel m)
    {
        var pts = m.Points.Where(q => double.IsFinite(q.Charge) && double.IsFinite(q.Mean)).ToList();
        if (pts.Count == 0) return (0, 1, 0, 1);
        double c0 = pts.Min(q => q.Charge), c1 = pts.Max(q => q.Charge);
        double padC = c1 > c0 ? (c1 - c0) * 0.08 : Math.Max(Math.Abs(c0) * 0.01, 0.1);
        c0 -= padC; c1 += padC;
        static double Se(SpreadPoint q) => q.Se is { } e && double.IsFinite(e) && e > 0 ? e : 0;
        double lo = pts.Min(q => q.Mean - Se(q)), hi = pts.Max(q => q.Mean + Se(q));
        if (!double.IsFinite(hi - lo) || !double.IsFinite(c1 - c0)) return (0, 1, 0, 1);
        double pad = Math.Max(hi - lo, Math.Max(Math.Abs(hi) * 0.002, 1)) * 0.12;
        lo -= pad; hi += pad;
        double step = Draw.NiceStep(Math.Max(hi - lo, 1e-9), Rows);
        for (int i = 0; i < 8; i++)
        {
            double min = Math.Floor(lo / step + 1e-9) * step;
            if (min + Rows * step >= hi) return (c0, c1, min, step);
            step = Draw.NiceStep(step * Rows * 1.2, Rows);
        }
        return (c0, c1, lo, (hi - lo) / Rows);
    }

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        var m = Model;
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (PlotIn(Bounds.Size) is not { } plot) return;
        var gridPen = new Pen(Palette.Brush(p.Grid), 1);
        var faint = Palette.Brush(p.TextFaint);
        var (c0, c1, v0, vStep) = Scales(m);
        double Px(double c) => plot.Left + (c - c0) / (c1 - c0) * plot.Width;
        double Pv(double v) => plot.Bottom - (v - v0) / (Rows * vStep) * plot.Height;

        // flat stretches first, under everything: in the neutral accent, not the green of "good" (a record, never advice)
        foreach (var (from, to) in m.Flats)
        {
            if (!double.IsFinite(from) || !double.IsFinite(to)) continue;
            double xa = Px(from), xb = Px(to);
            var band = new Rect(Math.Min(xa, xb), plot.Top, Math.Abs(xb - xa), plot.Height);
            ctx.FillRectangle(Palette.Brush(Palette.Mix(p.Accent, 0.10)), band);
            if (m.FlatName.Length > 0)
            {
                var t = Draw.Text(m.FlatName, FontFamily, 10.5, Palette.Brush(p.AccentInk), FontWeight.Medium);
                ctx.DrawText(t, new(Draw.Within(band.Center.X - t.Width / 2, plot.Left, plot.Right - t.Width), plot.Top - 17));
            }
        }

        for (int i = 0; i <= Rows; i++)
        {
            double gy = Math.Round(plot.Bottom - plot.Height * i / Rows) + 0.5;
            ctx.DrawLine(gridPen, new(plot.Left, gy), new(plot.Right, gy));
            var tv = Draw.Text(Draw.Tick(v0 + vStep * i, vStep), FontFamily, 10.5, Palette.Brush(Palette.Mix(p.Velocity, 0.9)));
            ctx.DrawText(tv, new(plot.Left - 10 - tv.Width, gy - tv.Height / 2));
        }
        if (m.Points.Count == 0) return;

        double cStep = Draw.NiceStep(c1 - c0, Math.Max(3, (int)(plot.Width / 90)));
        foreach (double c in Draw.Ticks(c0, c1, cStep, 1e-9, 64))
        {
            var t = Draw.Text(Draw.Tick(c, cStep), FontFamily, 10.5, faint);
            ctx.DrawText(t, new(Draw.Within(Px(c) - t.Width / 2, plot.Left - 10, plot.Right - t.Width + 10), plot.Bottom + 22));
        }
        var cu = Draw.Text(m.AxisName.Length > 0 ? $"{m.AxisName} · {m.ChargeUnit}" : m.ChargeUnit, FontFamily, 11, Palette.Brush(p.TextMuted));
        ctx.DrawText(cu, new(plot.Left + plot.Width / 2 - cu.Width / 2, plot.Bottom + 38));

        // each charge: ± SE whisker, the mean as a filled dot (hollow when the trend left it out), n under it
        double lastN = double.NegativeInfinity;
        foreach (var q in m.Points.OrderBy(q => q.Charge))
        {
            if (!double.IsFinite(q.Charge) || !double.IsFinite(q.Mean)) continue;
            double x = Px(q.Charge), y = Pv(q.Mean);
            var tone = q.InTrend ? p.Velocity : p.TextMuted;
            var ink = new Pen(Palette.Brush(tone), 1.6);
            if (q.Se is { } se && se > 0 && double.IsFinite(se))
            {
                double ya = Pv(q.Mean + se), yb = Pv(q.Mean - se);
                ctx.DrawLine(ink, new(x, ya), new(x, yb));
                ctx.DrawLine(ink, new(x - 5, ya), new(x + 5, ya));
                ctx.DrawLine(ink, new(x - 5, yb), new(x + 5, yb));
            }
            ctx.DrawEllipse(q.InTrend ? Palette.Brush(tone) : Palette.Brush(p.Surface), ink, new(x, y), 4, 4);
            var n = Draw.Text(m.ShotsLabel(q.Shots), FontFamily, 10, Palette.Brush(p.TextMuted));
            double nx = Draw.Within(x - n.Width / 2, plot.Left, plot.Right - n.Width);
            if (nx < lastN + 4) continue;   // too close to the one before: the table beside says it
            ctx.DrawText(n, new(nx, plot.Bottom + 5));
            lastN = nx + n.Width;
        }
    }
}
