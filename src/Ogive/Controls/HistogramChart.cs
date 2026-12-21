using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Ogive.Core;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>The lines a <see cref="HistogramChart"/> draws over its bars: the load's own (zero-spread) result, the mean,
/// the 5th and 95th percentiles, and the pressure ceiling.</summary>
public enum HistMarkKind { Own, Mean, P5, P95, Ceiling }

public sealed record HistMark(HistMarkKind Kind, double Value);

/// <summary>What a <see cref="HistogramChart"/> shows, in the shown unit: the bins, the lines, and the words.</summary>
public sealed record HistogramModel(McHistogram Bins, bool Pressure)
{
    public IReadOnlyList<HistMark> Marks { get; init; } = [];
    public string AxisName { get; init; } = "";
    public string Unit { get; init; } = "";
    /// <summary>The words by the ceiling line ("Ceiling 4,300 bar"); empty for none.</summary>
    public string CeilingLabel { get; init; } = "";
    public static readonly HistogramModel Empty = new(McHistogram.Empty, false);
}

/// <summary>The sums both the screen and the printed page draw a histogram with, so they agree: the value range (the
/// bins, widened to take in a line close to them), the count axis in whole round steps, and where each line falls.</summary>
public static class HistogramGeometry
{
    /// <summary>How far past the bins a line may sit and still widen the range to it (a share of the bins' span); a line
    /// farther off is drawn at the edge with an arrow, so a far ceiling never squashes the bars.</summary>
    public const double Reach = 0.35;

    public static (double X0, double X1) Range(HistogramModel m)
    {
        var b = m.Bins;
        double x0, x1;
        if (b.IsEmpty)
        {
            var vals = m.Marks.Select(k => k.Value).Where(double.IsFinite).ToList();
            if (vals.Count == 0) return (0, 1);
            x0 = vals.Min(); x1 = vals.Max();
        }
        else
        {
            x0 = b.Start; x1 = b.End;
            double span = x1 - x0, lo = x0 - span * Reach, hi = x1 + span * Reach;
            foreach (var k in m.Marks)
                if (double.IsFinite(k.Value) && k.Value >= lo && k.Value <= hi) { x0 = Math.Min(x0, k.Value); x1 = Math.Max(x1, k.Value); }
        }
        if (!double.IsFinite(x1 - x0)) return (0, 1);
        double pad = x1 > x0 ? (x1 - x0) * 0.04 : Math.Max(Math.Abs(x0) * 0.01, 0.5);
        return (x0 - pad, x1 + pad);
    }

    /// <summary>The count axis: whole steps (never a fraction of a sample), the top a step at or over the tallest bar.</summary>
    public static (double Step, int Rows) Counts(HistogramModel m)
    {
        int tallest = Math.Max(1, m.Bins.Tallest);
        double step = Math.Max(1, Math.Ceiling(Draw.NiceStep(tallest, 4)));
        int rows = Math.Max(1, (int)Math.Ceiling(tallest / step - 1e-9));
        return (step, rows);
    }

    /// <summary>Where a value falls between 0 (left) and 1 (right); a value off the range is held to the edge and
    /// <paramref name="off"/> says which (-1 left, +1 right).</summary>
    public static double At(double value, double x0, double x1, out int off)
    {
        off = 0;
        if (!double.IsFinite(value)) { off = 1; return 1; }
        double t = (value - x0) / (x1 - x0);
        if (t < 0) { off = -1; return 0; }
        if (t > 1) { off = 1; return 1; }
        return t;
    }
}

/// <summary>A histogram of Monte Carlo samples with the load's own value, the mean, the 5th/95th percentiles and the
/// pressure ceiling as lines. Drawn, read by a screen reader by its name.</summary>
public sealed partial class HistogramChart : DrawnChart
{
    public static readonly StyledProperty<HistogramModel> ModelProperty =
        AvaloniaProperty.Register<HistogramChart, HistogramModel>(nameof(Model), HistogramModel.Empty);
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<HistogramChart>();

    static HistogramChart() => AffectsRender<HistogramChart>(ModelProperty);

    public HistogramChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
    }

    public HistogramModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    /// <summary>The plot inside the axes, or null when the control is too small (or NaN) to draw one.</summary>
    internal static Rect? PlotIn(Size size)
    {
        if (!Draw.AtLeast(size.Width, 120) || !Draw.AtLeast(size.Height, 90)) return null;
        return new Rect(44, 24, size.Width - 44 - 14, size.Height - 24 - 42);
    }

    /// <summary>A line's colour, thickness and dashes (null: solid), for the chart and its legend alike.</summary>
    public static (Color Color, double Thickness, double[]? Dashes) Ink(Palette p, HistMarkKind kind, bool pressure) => kind switch
    {
        HistMarkKind.Own => (p.Text, 1.6, null),
        HistMarkKind.Mean => (pressure ? p.Pressure : p.Velocity, 2, null),
        HistMarkKind.Ceiling => (p.Danger, 2, [3, 2]),
        _ => (p.TextMuted, 1.2, [2, 2]),
    };

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        var m = Model;
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (PlotIn(Bounds.Size) is not { } plot) return;
        var gridPen = new Pen(Palette.Brush(p.Grid), 1);
        var faint = Palette.Brush(p.TextFaint);
        var (x0, x1) = HistogramGeometry.Range(m);
        var (step, rows) = HistogramGeometry.Counts(m);
        double Px(double v, out int off) => plot.Left + HistogramGeometry.At(v, x0, x1, out off) * plot.Width;
        double Py(double n) => plot.Bottom - n / (rows * step) * plot.Height;

        for (int i = 0; i <= rows; i++)
        {
            double gy = Math.Round(Py(step * i)) + 0.5;
            ctx.DrawLine(gridPen, new(plot.Left, gy), new(plot.Right, gy));
            var t = Draw.Text(Draw.Tick(step * i, step), FontFamily, 10.5, faint);
            ctx.DrawText(t, new(plot.Left - 8 - t.Width, gy - t.Height / 2));
        }

        // past the ceiling, shaded under everything
        var ceiling = m.Marks.FirstOrDefault(k => k.Kind == HistMarkKind.Ceiling && double.IsFinite(k.Value));
        if (ceiling != null)
        {
            double cx = Px(ceiling.Value, out int off);
            if (off <= 0) ctx.FillRectangle(Palette.Brush(Palette.Mix(p.Danger, 0.08)), new Rect(cx, plot.Top, plot.Right - cx, plot.Height));
        }

        var b = m.Bins;
        var series = m.Pressure ? p.Pressure : p.Velocity;
        if (!b.IsEmpty)
        {
            var fill = Palette.Brush(Palette.Mix(series, 0.42));
            var edge = new Pen(Palette.Brush(series), 1);
            for (int i = 0; i < b.Counts.Length; i++)
            {
                if (b.Counts[i] == 0) continue;
                double xa = Px(b.Start + i * b.Width, out _), xb = Px(b.Start + (i + 1) * b.Width, out _);
                double y = Py(b.Counts[i]);
                var r = new Rect(xa + 0.5, y, Math.Max(0.5, xb - xa - 1), plot.Bottom - y);
                ctx.FillRectangle(fill, r);
                ctx.DrawLine(edge, new(r.Left, y + 0.5), new(r.Right, y + 0.5));
            }
        }

        double vStep = Draw.NiceStep(x1 - x0, Math.Max(3, (int)(plot.Width / 80)));
        foreach (double v in Draw.Ticks(x0, x1, vStep, 1e-9, 64))
        {
            var t = Draw.Text(Draw.Tick(v, vStep), FontFamily, 10.5, faint);
            ctx.DrawText(t, new(Draw.Within(Px(v, out _) - t.Width / 2, plot.Left - 8, plot.Right - t.Width + 8), plot.Bottom + 6));
        }
        var axis = Draw.Text(m.AxisName.Length > 0 ? $"{m.AxisName} · {m.Unit}" : m.Unit, FontFamily, 11, Palette.Brush(p.TextMuted));
        ctx.DrawText(axis, new(plot.Left + plot.Width / 2 - axis.Width / 2, plot.Bottom + 22));

        // the lines: the percentiles under the mean under the load's own, the ceiling on top
        foreach (var k in m.Marks.OrderBy(k => k.Kind switch { HistMarkKind.P5 or HistMarkKind.P95 => 0, HistMarkKind.Mean => 1, HistMarkKind.Own => 2, _ => 3 }))
        {
            if (!double.IsFinite(k.Value)) continue;
            double x = Math.Round(Px(k.Value, out int off)) + 0.5;
            if (off != 0 && k.Kind != HistMarkKind.Ceiling) continue;   // only the ceiling is shown when off the range
            var (color, thick, dashes) = Ink(p, k.Kind, m.Pressure);
            var pen = new ImmutablePen(new ImmutableSolidColorBrush(color), thick, dashes == null ? null : new ImmutableDashStyle(dashes, 0));
            if (off == 0) ctx.DrawLine(pen, new(x, plot.Top), new(x, plot.Bottom));
            else
            {
                // off the range: an arrow at the edge pointing to it
                double ex = off < 0 ? plot.Left + 2 : plot.Right - 2, d = off < 0 ? -1 : 1, ay = plot.Top + 8;
                var solid = new Pen(Palette.Brush(color), 2);
                ctx.DrawLine(solid, new(ex - d * 9, ay), new(ex, ay));
                ctx.DrawLine(solid, new(ex - d * 4, ay - 4), new(ex, ay));
                ctx.DrawLine(solid, new(ex - d * 4, ay + 4), new(ex, ay));
            }
            if (k.Kind == HistMarkKind.Ceiling && m.CeilingLabel.Length > 0)
            {
                var t = Draw.Text(m.CeilingLabel, FontFamily, 10.5, Palette.Brush(p.Danger), FontWeight.Medium);
                double tx = off > 0 ? plot.Right - 14 - t.Width : off < 0 ? plot.Left + 14 : x - t.Width - 5;
                if (off == 0 && tx < plot.Left) tx = x + 5;
                ctx.DrawText(t, new(Draw.Within(tx, plot.Left, plot.Right - t.Width), plot.Top - 18));
            }
        }
    }
}

/// <summary>A legend's sample of a histogram line: the same colour, thickness and dashes the chart draws it with.</summary>
public sealed class HistSwatch : Control
{
    public static readonly StyledProperty<HistMarkKind> KindProperty = AvaloniaProperty.Register<HistSwatch, HistMarkKind>(nameof(Kind));
    public static readonly StyledProperty<bool> PressureProperty = AvaloniaProperty.Register<HistSwatch, bool>(nameof(Pressure));

    static HistSwatch()
    {
        AffectsRender<HistSwatch>(KindProperty, PressureProperty);
        // a picture beside its label: the label is what a screen reader says, so the swatch stays out of the tree
        Avalonia.Automation.AutomationProperties.AccessibilityViewProperty.OverrideDefaultValue<HistSwatch>(Avalonia.Automation.AccessibilityView.Raw);
    }

    public HistSwatch()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        Width = 18;
        Height = 12;
    }

    public HistMarkKind Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public bool Pressure { get => GetValue(PressureProperty); set => SetValue(PressureProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        var size = Bounds.Size;
        if (!Draw.AtLeast(size.Width, 2) || !Draw.AtLeast(size.Height, 2)) return;
        var (color, thick, dashes) = HistogramChart.Ink(Palette.Of(this), Kind, Pressure);
        var pen = new ImmutablePen(new ImmutableSolidColorBrush(color), thick, dashes == null ? null : new ImmutableDashStyle(dashes, 0));
        // upright, as on the chart
        double x = Math.Round(size.Width / 2) + 0.5;
        ctx.DrawLine(pen, new(x, 0), new(x, size.Height));
    }
}
