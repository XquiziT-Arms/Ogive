using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Ogive.Core;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>A published load on the manual chart, display units: the published figure (x), the model estimate (y), and
/// whether it is in the group picked (the others are drawn faint).</summary>
public sealed record ManualPoint(double Published, double Model, bool Picked);

/// <summary>What a <see cref="ManualChart"/> shows: the points, the unit and the axis names.</summary>
public sealed record ManualChartModel(IReadOnlyList<ManualPoint> Points, string Unit)
{
    public string PublishedName { get; init; } = "";
    public string ModelName { get; init; } = "";
    public bool Pressure { get; init; }
    public static readonly ManualChartModel Empty = new([], "");
}

/// <summary>Model estimate against the published figure, one dot per published load, with the line where the two are the
/// same: a dot over it is a model estimate above the published figure. Drawn, read by a screen reader by its name (the
/// table and the group list beside it say every number).</summary>
public sealed partial class ManualChart : DrawnChart
{
    public static readonly StyledProperty<ManualChartModel> ModelProperty =
        AvaloniaProperty.Register<ManualChart, ManualChartModel>(nameof(Model), ManualChartModel.Empty);
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<ManualChart>();

    static ManualChart() => AffectsRender<ManualChart>(ModelProperty);

    public ManualChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
    }

    public ManualChartModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    const int Rows = 5;

    internal static Rect? PlotIn(Size size)
    {
        if (!Draw.AtLeast(size.Width, 120) || !Draw.AtLeast(size.Height, 90)) return null;
        return new Rect(62, 14, size.Width - 62 - 18, size.Height - 14 - 50);
    }

    /// <summary>One scale for both axes (so the line where model = published is the diagonal): round steps around every
    /// point, never a zero-width range.</summary>
    internal static (double v0, double step) Scale(ManualChartModel m)
    {
        var pts = m.Points.Where(q => double.IsFinite(q.Published) && double.IsFinite(q.Model)).ToList();
        if (pts.Count == 0) return (0, 1);
        double lo = Math.Min(pts.Min(q => q.Published), pts.Min(q => q.Model)), hi = Math.Max(pts.Max(q => q.Published), pts.Max(q => q.Model));
        if (!double.IsFinite(hi - lo)) return (0, 1);
        double pad = Math.Max(hi - lo, Math.Max(Math.Abs(hi) * 0.01, 1)) * 0.10;
        lo -= pad; hi += pad;
        double step = Draw.NiceStep(Math.Max(hi - lo, 1e-9), Rows);
        for (int i = 0; i < 8; i++)
        {
            double min = Math.Floor(lo / step + 1e-9) * step;
            if (min + Rows * step >= hi) return (min, step);
            step = Draw.NiceStep(step * Rows * 1.2, Rows);
        }
        return (lo, (hi - lo) / Rows);
    }

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        var m = Model;
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (PlotIn(Bounds.Size) is not { } plot) return;
        var gridPen = new Pen(Palette.Brush(p.Grid), 1);
        var faint = Palette.Brush(p.TextFaint);
        var tone = m.Pressure ? p.Pressure : p.Velocity;
        var (v0, step) = Scale(m);
        double span = Rows * step;
        double Px(double v) => plot.Left + (v - v0) / span * plot.Width;
        double Py(double v) => plot.Bottom - (v - v0) / span * plot.Height;

        for (int i = 0; i <= Rows; i++)
        {
            double gy = Math.Round(plot.Bottom - plot.Height * i / Rows) + 0.5;
            ctx.DrawLine(gridPen, new(plot.Left, gy), new(plot.Right, gy));
            var tv = Draw.Text(Draw.Tick(v0 + step * i, step), FontFamily, 10.5, Palette.Brush(Palette.Mix(tone, 0.9)));
            ctx.DrawText(tv, new(plot.Left - 8 - tv.Width, gy - tv.Height / 2));
            double gx = Math.Round(plot.Left + plot.Width * i / Rows) + 0.5;
            var th = Draw.Text(Draw.Tick(v0 + step * i, step), FontFamily, 10.5, faint);
            ctx.DrawText(th, new(Draw.Within(gx - th.Width / 2, plot.Left - 10, plot.Right - th.Width + 10), plot.Bottom + 6));
        }
        var xa = Draw.Text($"{m.PublishedName} · {m.Unit}", FontFamily, 11, Palette.Brush(p.TextMuted));
        ctx.DrawText(xa, new(plot.Left + plot.Width / 2 - xa.Width / 2, plot.Bottom + 24));
        var ya = Draw.Text(m.ModelName, FontFamily, 11, Palette.Brush(p.TextMuted));
        ctx.DrawText(ya, new(plot.Left + 6, plot.Top));
        if (m.Points.Count == 0) return;

        // the line where the model estimate is the published figure
        var same = new Pen(Palette.Brush(p.TextFaint), 1.2, new DashStyle([4, 3], 0));
        ctx.DrawLine(same, new(plot.Left, plot.Bottom), new(plot.Right, plot.Top));

        bool anyPicked = m.Points.Any(q => q.Picked);
        // the others first, the picked group over them
        foreach (var q in m.Points.OrderBy(q => q.Picked))
        {
            if (!double.IsFinite(q.Published) || !double.IsFinite(q.Model)) continue;
            var c = new Point(Px(q.Published), Py(q.Model));
            if (anyPicked && !q.Picked)
                ctx.DrawEllipse(Palette.Brush(p.Surface), new Pen(Palette.Brush(p.TextFaint), 1.2), c, 3.5, 3.5);
            else
                ctx.DrawEllipse(Palette.Brush(tone), new Pen(Palette.Brush(p.Surface), 1), c, 4.5, 4.5);
        }
    }
}
