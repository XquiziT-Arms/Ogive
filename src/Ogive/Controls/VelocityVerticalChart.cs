using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Ogive.Core;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>What a <see cref="VelocityVerticalChart"/> shows, in display units: each shot's velocity (x) and vertical
/// impact (y), and the least-squares line through them (null: none drawn). <see cref="Clear"/>: the line shows a clear
/// link (drawn solid; dashed and faint when it does not).</summary>
public sealed record VelocityVerticalModel(IReadOnlyList<(double X, double Y)> Points, string XName, string XUnit, string YName, string YUnit)
{
    /// <summary>Each point's name for the table (the shot), in the points' order.</summary>
    public IReadOnlyList<string> Labels { get; init; } = [];
    /// <summary>The line in words for the table (slope, r², n), ready.</summary>
    public string LineWords { get; init; } = "";
    public (double Slope, double Intercept)? Line { get; init; }
    public bool Clear { get; init; }
    public string LineName { get; init; } = "";
    public static readonly VelocityVerticalModel Empty = new([], "", "", "", "");
}

/// <summary>A ShotMarker string's velocity against vertical impact, a dot per shot and the least-squares line.
/// Drawn, read by a screen reader as a table (<see cref="ChartTables"/>).</summary>
public sealed partial class VelocityVerticalChart : DrawnChart
{
    public static readonly StyledProperty<VelocityVerticalModel> ModelProperty =
        AvaloniaProperty.Register<VelocityVerticalChart, VelocityVerticalModel>(nameof(Model), VelocityVerticalModel.Empty);
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<VelocityVerticalChart>();

    static VelocityVerticalChart() => AffectsRender<VelocityVerticalChart>(ModelProperty);

    public VelocityVerticalChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
    }

    public VelocityVerticalModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    const int Rows = 5;

    internal static Rect? PlotIn(Size size)
    {
        if (!Draw.AtLeast(size.Width, 120) || !Draw.AtLeast(size.Height, 90)) return null;
        return new Rect(58, 22, size.Width - 58 - 24, size.Height - 22 - 58);
    }

    /// <summary>The axes: velocity from the slowest to the fastest shot (padded), vertical in round steps around every
    /// shot. Never a zero-width range.</summary>
    internal static (double x0, double x1, double y0, double yStep) Scales(VelocityVerticalModel m)
    {
        var pts = m.Points.Where(q => double.IsFinite(q.X) && double.IsFinite(q.Y)).ToList();
        if (pts.Count == 0) return (0, 1, 0, 1);
        double x0 = pts.Min(q => q.X), x1 = pts.Max(q => q.X);
        double padX = x1 > x0 ? (x1 - x0) * 0.08 : Math.Max(Math.Abs(x0) * 0.01, 1);
        x0 -= padX; x1 += padX;
        double lo = pts.Min(q => q.Y), hi = pts.Max(q => q.Y);
        if (!double.IsFinite(hi - lo) || !double.IsFinite(x1 - x0)) return (0, 1, 0, 1);
        double pad = Math.Max(hi - lo, Math.Max(Math.Abs(hi) * 0.01, 0.5)) * 0.12;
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

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        var m = Model;
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (PlotIn(Bounds.Size) is not { } plot) return;
        var gridPen = new Pen(Palette.Brush(p.Grid), 1);
        var faint = Palette.Brush(p.TextFaint);
        var (x0, x1, y0, yStep) = Scales(m);
        double Px(double x) => plot.Left + (x - x0) / (x1 - x0) * plot.Width;
        double Py(double y) => plot.Bottom - (y - y0) / (Rows * yStep) * plot.Height;

        for (int i = 0; i <= Rows; i++)
        {
            double gy = Math.Round(plot.Bottom - plot.Height * i / Rows) + 0.5;
            ctx.DrawLine(gridPen, new(plot.Left, gy), new(plot.Right, gy));
            var tv = Draw.Text(Draw.Tick(y0 + yStep * i, yStep), FontFamily, 10.5, faint);
            ctx.DrawText(tv, new(plot.Left - 10 - tv.Width, gy - tv.Height / 2));
        }
        var yu = Draw.Text(m.YName.Length > 0 ? $"{m.YName} · {m.YUnit}" : m.YUnit, FontFamily, 11, Palette.Brush(p.TextMuted));
        ctx.DrawText(yu, new(plot.Left, plot.Top - 19));
        if (m.Points.Count == 0) return;

        double xStep = Draw.NiceStep(x1 - x0, Math.Max(3, (int)(plot.Width / 90)));
        foreach (double x in Draw.Ticks(x0, x1, xStep, 1e-9, 64))
        {
            var t = Draw.Text(Draw.Tick(x, xStep), FontFamily, 10.5, Palette.Brush(Palette.Mix(p.Velocity, 0.9)));
            ctx.DrawText(t, new(Draw.Within(Px(x) - t.Width / 2, plot.Left - 10, plot.Right - t.Width + 10), plot.Bottom + 8));
        }
        var xu = Draw.Text(m.XName.Length > 0 ? $"{m.XName} · {m.XUnit}" : m.XUnit, FontFamily, 11, Palette.Brush(p.TextMuted));
        ctx.DrawText(xu, new(plot.Left + plot.Width / 2 - xu.Width / 2, plot.Bottom + 30));

        // the line first, under the shots: solid in the accent when it shows a clear link, dashed and faint when not
        if (m.Line is { } line && double.IsFinite(line.Slope) && double.IsFinite(line.Intercept))
        {
            var pen = m.Clear ? new Pen(Palette.Brush(p.Accent), 1.8)
                : new Pen(Palette.Brush(p.TextFaint), 1.4) { DashStyle = new DashStyle([4, 3], 0) };
            using (ctx.PushClip(plot))
                ctx.DrawLine(pen, new(Px(x0), Py(line.Intercept + line.Slope * x0)), new(Px(x1), Py(line.Intercept + line.Slope * x1)));
        }
        var ink = new Pen(Palette.Brush(p.Velocity), 1.4);
        var fill = Palette.Brush(Palette.Mix(p.Velocity, 0.55));
        foreach (var (x, y) in m.Points)
        {
            if (!double.IsFinite(x) || !double.IsFinite(y)) continue;
            ctx.DrawEllipse(fill, ink, new(Px(x), Py(y)), 4, 4);
        }
    }
}
