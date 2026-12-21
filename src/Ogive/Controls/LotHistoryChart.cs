using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>One lot's kept readings on a <see cref="LotHistoryChart"/>: (day, offset in the shown unit), oldest first.
/// <see cref="Mine"/>: the lot the sheet has open (drawn strongest).</summary>
public sealed record LotSeries(string Label, IReadOnlyList<(DateTime Day, double Value)> Points, bool Mine);

/// <summary>What a <see cref="LotHistoryChart"/> shows: every lot of one product, their offsets against the model by date.</summary>
public sealed record LotHistoryModel(IReadOnlyList<LotSeries> Series)
{
    /// <summary>The words by the zero line ("Model estimate").</summary>
    public string ZeroLabel { get; init; } = "";
    /// <summary>The value axis ("Measured − model, m/s").</summary>
    public string AxisName { get; init; } = "";
    public static readonly LotHistoryModel Empty = new([]);
    public bool IsEmpty => Series.All(s => s.Points.Count == 0);
}

/// <summary>The sums of a <see cref="LotHistoryChart"/>, apart from drawing (so tests can hold them): the day range and the
/// value range, which always takes in zero (the model) so a lot's offset reads against it.</summary>
public static class LotHistoryGeometry
{
    public static (DateTime D0, DateTime D1) Days(LotHistoryModel m)
    {
        var days = m.Series.SelectMany(s => s.Points).Select(p => p.Day).ToList();
        if (days.Count == 0) return (DateTime.Today.AddDays(-1), DateTime.Today);
        DateTime d0 = days.Min(), d1 = days.Max();
        if (d1 <= d0) { d0 = d0.AddDays(-1); d1 = d1.AddDays(1); }
        double pad = Math.Max(0.5, (d1 - d0).TotalDays * 0.05);
        return (d0.AddDays(-pad), d1.AddDays(pad));
    }

    public static (double Y0, double Y1, double Step) Values(LotHistoryModel m)
    {
        var vals = m.Series.SelectMany(s => s.Points).Select(p => p.Value).Where(double.IsFinite).Append(0).ToList();
        double lo = vals.Min(), hi = vals.Max();
        if (hi - lo < 1) { lo -= 1; hi += 1; }
        double step = Draw.NiceStep(hi - lo, 4);
        return (Math.Floor(lo / step - 1e-9) * step, Math.Ceiling(hi / step + 1e-9) * step, step);
    }
}

/// <summary>A lot history chart. Each lot of the product is a line of dots (its kept checks, by
/// date), labelled with its lot number; the zero line is the model. Drawn, read by a screen reader by its name.</summary>
public sealed partial class LotHistoryChart : DrawnChart
{
    public static readonly StyledProperty<LotHistoryModel> ModelProperty =
        AvaloniaProperty.Register<LotHistoryChart, LotHistoryModel>(nameof(Model), LotHistoryModel.Empty);
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<LotHistoryChart>();

    static LotHistoryChart() => AffectsRender<LotHistoryChart>(ModelProperty);

    public LotHistoryChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
    }

    public LotHistoryModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    internal static Rect? PlotIn(Size size)
    {
        if (!Draw.AtLeast(size.Width, 160) || !Draw.AtLeast(size.Height, 100)) return null;
        return new Rect(48, 26, size.Width - 48 - 96, size.Height - 26 - 30);
    }

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        var m = Model;
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (PlotIn(Bounds.Size) is not { } plot) return;
        var gridPen = new Pen(Palette.Brush(p.Grid), 1);
        var faint = Palette.Brush(p.TextFaint);
        var muted = Palette.Brush(p.TextMuted);
        var (d0, d1) = LotHistoryGeometry.Days(m);
        var (y0, y1, step) = LotHistoryGeometry.Values(m);
        double span = Math.Max(1e-9, (d1 - d0).TotalDays);
        double Px(DateTime d) => plot.Left + (d - d0).TotalDays / span * plot.Width;
        double Py(double v) => plot.Bottom - (Draw.Within(v, y0, y1) - y0) / (y1 - y0) * plot.Height;

        foreach (var v in Draw.Ticks(y0, y1, step))
        {
            double gy = Math.Round(Py(v)) + 0.5;
            ctx.DrawLine(gridPen, new(plot.Left, gy), new(plot.Right, gy));
            var t = Draw.Text(Draw.Tick(v, step), FontFamily, 10.5, faint);
            ctx.DrawText(t, new(plot.Left - 8 - t.Width, gy - t.Height / 2));
        }
        if (m.AxisName.Length > 0)
            ctx.DrawText(Draw.Text(m.AxisName, FontFamily, 10.5, muted), new(plot.Left - 40, 4));

        // the model: zero
        double zy = Math.Round(Py(0)) + 0.5;
        ctx.DrawLine(new Pen(Palette.Brush(p.TextMuted), 1.2, new DashStyle([4, 3], 0)), new(plot.Left, zy), new(plot.Right, zy));
        if (m.ZeroLabel.Length > 0)
        {
            var zt = Draw.Text(m.ZeroLabel, FontFamily, 10.5, muted);
            ctx.DrawText(zt, new(plot.Right + 6, zy - zt.Height / 2));
        }

        // the first and last day under the axis
        if (!m.IsEmpty)
        {
            var days = m.Series.SelectMany(s => s.Points).Select(x => x.Day).ToList();
            var a = Draw.Text(days.Min().ToString("d", Ogive.Core.Loc.Culture), FontFamily, 10.5, faint);
            var b = Draw.Text(days.Max().ToString("d", Ogive.Core.Loc.Culture), FontFamily, 10.5, faint);
            double ax = Draw.Within(Px(days.Min()) - a.Width / 2, plot.Left, plot.Right - a.Width);
            ctx.DrawText(a, new(ax, plot.Bottom + 8));
            double bx = Draw.Within(Px(days.Max()) - b.Width / 2, plot.Left, plot.Right - b.Width);
            if (bx > ax + a.Width + 8) ctx.DrawText(b, new(bx, plot.Bottom + 8));
        }

        int i = 0;
        foreach (var s in m.Series)
        {
            if (s.Points.Count == 0) { i++; continue; }
            // Every other lot its own colour, line style and marker from the shared set
            int ink = InkOf(m, i);
            var color = ChartInk.Color(p, ink);
            var brush = Palette.Brush(color);
            var pen = new Pen(brush, s.Mine ? 2 : 1.4, ChartInk.Dashes(ink) is { } d ? new DashStyle(d, 0) : null);
            var pts = s.Points.Where(x => double.IsFinite(x.Value)).Select(x => new Point(Px(x.Day), Py(x.Value))).ToList();
            for (int k = 1; k < pts.Count; k++) ctx.DrawLine(pen, pts[k - 1], pts[k]);
            foreach (var pt in pts)
            {
                if (s.Mine) ChartInk.DrawMarker(ctx, pt, 3.6, ink, brush, null);
                else ChartInk.DrawMarker(ctx, pt, 3.2, ink, Palette.Brush(Palette.Mix(color, 0.25)), new Pen(brush, 1.4));
            }
            if (pts.Count > 0 && s.Label.Length > 0)
            {
                var lt = Draw.Text(s.Label, FontFamily, 10.5, brush, s.Mine ? FontWeight.SemiBold : FontWeight.Normal);
                var last = pts[^1];
                double lx = Math.Min(last.X + 7, Bounds.Width - lt.Width - 2);
                double ly = Draw.Within(last.Y - lt.Height / 2, 2, Bounds.Height - lt.Height - 2);
                ctx.DrawText(lt, new(lx, ly));
            }
            i++;
        }
    }

    /// <summary>A lot's place in <see cref="ChartInk"/>: the user's own lot the velocity line (solid, round points), the
    /// others the pin colours, burn and pressure in turn.</summary>
    internal static int InkOf(LotHistoryModel m, int index)
    {
        if (index < 0 || index >= m.Series.Count || m.Series[index].Mine) return 0;
        int others = m.Series.Take(index).Count(s => !s.Mine);
        return Others[others % Others.Length];
    }
    static readonly int[] Others = [2, 3, 4, 5, 1];
}
