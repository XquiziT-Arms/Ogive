using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>A case length on the chart, shown units: the firings by then (x), the length (y), and whether it is a length
/// trimmed to (drawn hollow) or one measured (filled).</summary>
public sealed record BrassLengthDot(int Firing, double Length, bool Trim);

/// <summary>What a <see cref="BrassLengthChart"/> shows: the lengths, the user's own trim length (a dashed line; null for
/// none), the unit and the axis names.</summary>
public sealed record BrassLengthModel(IReadOnlyList<BrassLengthDot> Dots, double? TrimAt, string Unit)
{
    public string FiringName { get; init; } = "";
    public string LengthName { get; init; } = "";
    public string TrimAtName { get; init; } = "";
    public static readonly BrassLengthModel Empty = new([], null, "");
}

/// <summary>A brass lot's case length by firing, from the user's own log: each measurement and each
/// length trimmed to, joined in the log's order, so growth climbs and a trim drops. The user's own trim length, when a rule
/// gives one, is a dashed line. Drawn, read by a screen reader by its name.</summary>
public sealed partial class BrassLengthChart : DrawnChart
{
    public static readonly StyledProperty<BrassLengthModel> ModelProperty =
        AvaloniaProperty.Register<BrassLengthChart, BrassLengthModel>(nameof(Model), BrassLengthModel.Empty);
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<BrassLengthChart>();

    static BrassLengthChart() => AffectsRender<BrassLengthChart>(ModelProperty);

    public BrassLengthChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
    }

    public BrassLengthModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    const int Rows = 4;

    internal static Rect? PlotIn(Size size)
    {
        if (!Draw.AtLeast(size.Width, 140) || !Draw.AtLeast(size.Height, 90)) return null;
        return new Rect(64, 18, size.Width - 64 - 16, size.Height - 18 - 46);
    }

    /// <summary>The length axis: round steps around every length and the trim line, never a zero-width range.</summary>
    internal static (double v0, double step) Scale(BrassLengthModel m)
    {
        var vals = m.Dots.Select(d => d.Length).Where(double.IsFinite).ToList();
        if (m.TrimAt is { } t && double.IsFinite(t)) vals.Add(t);
        if (vals.Count == 0) return (0, 1);
        double lo = vals.Min(), hi = vals.Max();
        if (!double.IsFinite(hi - lo)) return (0, 1);
        double pad = Math.Max(hi - lo, Math.Abs(hi) * 0.002) * 0.15;
        if (!(pad > 0)) pad = 0.01;
        lo -= pad; hi += pad;
        double step = Draw.NiceStep(hi - lo, Rows);
        for (int i = 0; i < 8; i++)
        {
            double min = Math.Floor(lo / step + 1e-9) * step;
            if (min + Rows * step >= hi) return (min, step);
            step = Draw.NiceStep(step * Rows * 1.2, Rows);
        }
        return (lo, (hi - lo) / Rows);
    }

    /// <summary>The firings axis: from 0 to the most firings (at least 1), in whole round steps.</summary>
    internal static (int Max, int Step) Firings(BrassLengthModel m)
    {
        int most = Math.Max(1, m.Dots.Count == 0 ? 1 : m.Dots.Max(d => d.Firing));
        int step = Math.Max(1, (int)Math.Ceiling(Draw.NiceStep(most, 6)));
        int max = (int)Math.Ceiling(most / (double)step) * step;
        return (Math.Max(max, step), step);
    }

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        var m = Model;
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (PlotIn(Bounds.Size) is not { } plot) return;
        var gridPen = new Pen(Palette.Brush(p.Grid), 1);
        var faint = Palette.Brush(p.TextFaint);
        var (v0, step) = Scale(m);
        var (fMax, fStep) = Firings(m);
        double span = Rows * step;
        double Px(double f) => plot.Left + f / fMax * plot.Width;
        double Py(double v) => plot.Bottom - (v - v0) / span * plot.Height;

        for (int i = 0; i <= Rows; i++)
        {
            double gy = Math.Round(plot.Bottom - plot.Height * i / Rows) + 0.5;
            ctx.DrawLine(gridPen, new(plot.Left, gy), new(plot.Right, gy));
            var tv = Draw.Text(Draw.Tick(v0 + step * i, step), FontFamily, 10.5, faint);
            ctx.DrawText(tv, new(plot.Left - 8 - tv.Width, gy - tv.Height / 2));
        }
        foreach (var f in Draw.Ticks(0, fMax, fStep))
        {
            double gx = Math.Round(Px(f)) + 0.5;
            var th = Draw.Text(((int)Math.Round(f)).ToString(Ogive.Core.Loc.Culture), FontFamily, 10.5, faint);
            ctx.DrawText(th, new(Draw.Within(gx - th.Width / 2, plot.Left - 10, plot.Right - th.Width + 10), plot.Bottom + 6));
        }
        var xa = Draw.Text(m.FiringName, FontFamily, 11, Palette.Brush(p.TextMuted));
        ctx.DrawText(xa, new(plot.Left + plot.Width / 2 - xa.Width / 2, plot.Bottom + 24));
        var ya = Draw.Text(m.Unit.Length > 0 ? $"{m.LengthName} · {m.Unit}" : m.LengthName, FontFamily, 11, Palette.Brush(p.TextMuted));
        ctx.DrawText(ya, new(plot.Left + 6, plot.Top - 16));

        if (m.TrimAt is { } at && double.IsFinite(at))
        {
            double ty = Math.Round(Py(at)) + 0.5;
            ctx.DrawLine(new Pen(Palette.Brush(p.Warn), 1.4, new DashStyle([4, 3], 0)), new(plot.Left, ty), new(plot.Right, ty));
            if (m.TrimAtName.Length > 0)
            {
                var tl = Draw.Text(m.TrimAtName, FontFamily, 10.5, Palette.Brush(p.TextMuted));
                ctx.DrawText(tl, new(plot.Left + 6, ty - tl.Height - 2));   // at the left: new brass is usually below it there
            }
        }
        if (m.Dots.Count == 0) return;

        var ink = p.Accent;
        var linePen = new Pen(Palette.Brush(ink), 1.6);
        for (int i = 1; i < m.Dots.Count; i++)
        {
            var (a, b) = (m.Dots[i - 1], m.Dots[i]);
            if (!double.IsFinite(a.Length) || !double.IsFinite(b.Length)) continue;
            ctx.DrawLine(linePen, new(Px(a.Firing), Py(a.Length)), new(Px(b.Firing), Py(b.Length)));
        }
        foreach (var d in m.Dots)
        {
            if (!double.IsFinite(d.Length)) continue;
            var c = new Point(Px(d.Firing), Py(d.Length));
            if (d.Trim) ctx.DrawEllipse(Palette.Brush(p.Surface), new Pen(Palette.Brush(ink), 1.8), c, 4, 4);
            else ctx.DrawEllipse(Palette.Brush(ink), new Pen(Palette.Brush(p.Surface), 1), c, 4.5, 4.5);
        }
    }
}
