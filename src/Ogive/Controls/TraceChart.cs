using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Ogive.Core;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>What a <see cref="TraceChart"/> shows: the measured trace and the model's curve, both aligned at shot start and
/// each as a share of its own peak, and the words for the axes, the legend and the shot-start line.</summary>
public sealed record TraceChartModel(TraceLine? Measured, TraceLine? Model)
{
    public string TimeAxis { get; init; } = "";
    public string ShareAxis { get; init; } = "";
    public string MeasuredName { get; init; } = "";
    public string ModelName { get; init; } = "";
    public string StartName { get; init; } = "";
    public static readonly TraceChartModel Empty = new(null, null);
}

/// <summary>A strain-gauge trace over GMP's pressure–time curve. Time runs from shot start (0); the height is a
/// share of each curve's own peak, never a pressure. The model's curve is the pressure colour (brass), the trace the second
/// chart colour. Drawn, read by a screen reader by its name.</summary>
public sealed partial class TraceChart : DrawnChart
{
    public static readonly StyledProperty<TraceChartModel> ModelProperty =
        AvaloniaProperty.Register<TraceChart, TraceChartModel>(nameof(Model), TraceChartModel.Empty);
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<TraceChart>();

    static TraceChart() => AffectsRender<TraceChart>(ModelProperty);

    public TraceChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
    }

    public TraceChartModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    const double Lo = -10, Hi = 110;

    internal static Rect? PlotIn(Size size)
    {
        if (!Draw.AtLeast(size.Width, 160) || !Draw.AtLeast(size.Height, 120)) return null;
        return new Rect(52, 34, size.Width - 52 - 20, size.Height - 34 - 50);
    }

    /// <summary>The time axis: from a little before shot start to a little past the model's last point (the bullet leaving
    /// the barrel), or past the trace's peak when there is no model curve. Never a zero-width range.</summary>
    internal static (double t0, double t1) Span(TraceChartModel m)
    {
        double end = 0;
        if (m.Model is { TimeMs.Length: > 1 } s) end = s.TimeMs[^1];
        else if (m.Measured is { } t && t.PeakIndex >= 0 && t.PeakIndex < t.TimeMs.Length) end = 2 * t.TimeMs[t.PeakIndex];
        if (!double.IsFinite(end) || end <= 0) end = 1;
        return (-0.12 * end, end * 1.18);
    }

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        var m = Model;
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (PlotIn(Bounds.Size) is not { } plot) return;
        var gridPen = new Pen(Palette.Brush(p.Grid), 1);
        var faint = Palette.Brush(p.TextFaint);
        var (t0, t1) = Span(m);
        double Px(double t) => plot.Left + (t - t0) / (t1 - t0) * plot.Width;
        double Py(double v) => plot.Bottom - (v - Lo) / (Hi - Lo) * plot.Height;

        foreach (double v in new double[] { 0, 25, 50, 75, 100 })
        {
            double gy = Math.Round(Py(v)) + 0.5;
            ctx.DrawLine(gridPen, new(plot.Left, gy), new(plot.Right, gy));
            var tv = Draw.Text(v.ToString("0", Loc.Culture), FontFamily, 10.5, faint);
            ctx.DrawText(tv, new(plot.Left - 8 - tv.Width, gy - tv.Height / 2));
        }
        double step = Draw.NiceStep(t1 - t0, Math.Max(3, (int)(plot.Width / 90)));
        foreach (double t in Draw.Ticks(Math.Ceiling(t0 / step) * step, t1, step, 1e-9, 64))
        {
            var tt = Draw.Text(Draw.Tick(t, step), FontFamily, 10.5, faint);
            ctx.DrawText(tt, new(Draw.Within(Px(t) - tt.Width / 2, plot.Left - 10, plot.Right - tt.Width + 10), plot.Bottom + 6));
        }
        var axis = Draw.Text(m.TimeAxis, FontFamily, 11, Palette.Brush(p.TextMuted));
        ctx.DrawText(axis, new(plot.Left + plot.Width / 2 - axis.Width / 2, plot.Bottom + 24));
        var share = Draw.Text(m.ShareAxis, FontFamily, 11, Palette.Brush(p.TextMuted));
        ctx.DrawText(share, new(plot.Left - 44, plot.Top - 30));

        // shot start: where both curves are placed
        double x0 = Math.Round(Px(0)) + 0.5;
        ctx.DrawLine(new Pen(Palette.Brush(p.TextMuted), 1, new DashStyle([3, 3], 0)), new(x0, plot.Top), new(x0, plot.Bottom));
        if (m.StartName.Length > 0)
        {
            var st = Draw.Text(m.StartName, FontFamily, 10.5, Palette.Brush(p.TextMuted));
            ctx.DrawText(st, new(Draw.Within(x0 + 4, plot.Left, plot.Right - st.Width), plot.Top + 2));
        }

        using (ctx.PushClip(plot))
        {
            if (m.Measured is { } meas) Line(ctx, meas, new Pen(Palette.Brush(p.Velocity), 1.6), Px, Py);
            if (m.Model is { } model) Line(ctx, model, ChartInk.Pen(p, 1, 2.2), Px, Py);
        }

        // legend, top right: the model (brass), the trace (blue)
        double lx = plot.Right;
        foreach (var (name, ink, has) in new[] { (m.MeasuredName, 0, m.Measured != null), (m.ModelName, 1, m.Model != null) })
        {
            if (!has || name.Length == 0) continue;
            var lt = Draw.Text(name, FontFamily, 11, Palette.Brush(p.TextMuted));
            lx -= lt.Width;
            ctx.DrawText(lt, new(lx, plot.Top - 30));
            lx -= 22;
            ctx.DrawLine(ChartInk.Pen(p, ink, 2.2), new(lx, plot.Top - 30 + lt.Height / 2), new(lx + 16, plot.Top - 30 + lt.Height / 2));
            lx -= 14;
        }
    }

    static void Line(DrawingContext ctx, TraceLine l, Pen pen, Func<double, double> px, Func<double, double> py)
    {
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            bool open = false;
            for (int i = 0; i < l.TimeMs.Length; i++)
            {
                double x = px(l.TimeMs[i]), y = py(Math.Clamp(l.Percent[i], Lo - 50, Hi + 50));
                if (!double.IsFinite(x) || !double.IsFinite(y)) continue;
                if (!open) { g.BeginFigure(new(x, y), false); open = true; }
                else g.LineTo(new(x, y));
            }
            if (open) g.EndFigure(false);
        }
        ctx.DrawGeometry(null, pen, geo);
    }
}
