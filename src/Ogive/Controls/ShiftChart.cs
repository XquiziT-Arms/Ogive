using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>A measured change on the shift chart, display units: its label, the change, ± one standard error, the interval,
/// and whether it rests on too few shots (drawn hollow). A row with no change is drawn as its label only.</summary>
public sealed record ShiftRow(string Label, double? Value, double? Se, double? Low, double? High, bool Few);

/// <summary>What a <see cref="ShiftChart"/> shows: the rows, the unit and the zero line's name.</summary>
public sealed record ShiftChartModel(IReadOnlyList<ShiftRow> Rows, string Unit)
{
    public string ZeroName { get; init; } = "";
    public static readonly ShiftChartModel Empty = new([], "");
}

/// <summary>Measured changes (can on minus can off, or a first round against the rest) as a
/// forest plot: one row each, the interval as a thin line, ± one standard error as a thick one, the change as a dot (hollow
/// on too few shots), and the zero line, so a change whose interval crosses it reads as one the shots cannot tell from
/// scatter. Drawn, read by a screen reader by its name; the table beside says every number.</summary>
public sealed partial class ShiftChart : DrawnChart
{
    public static readonly StyledProperty<ShiftChartModel> ModelProperty =
        AvaloniaProperty.Register<ShiftChart, ShiftChartModel>(nameof(Model), ShiftChartModel.Empty);
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<ShiftChart>();

    static ShiftChart()
    {
        AffectsRender<ShiftChart>(ModelProperty);
        AffectsMeasure<ShiftChart>(ModelProperty);
    }

    public ShiftChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
    }

    public ShiftChartModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    const double RowHeight = 26, Top = 8, Bottom = 34, LabelWidth = 150;

    protected override Size MeasureChart(Size availableSize) =>
        new(double.IsFinite(availableSize.Width) ? availableSize.Width : 400, Top + Bottom + RowHeight * Math.Max(1, Model.Rows.Count));

    /// <summary>The value axis: zero and every interval end (or whisker, without one), padded; never a zero-width range.</summary>
    internal static (double Lo, double Hi) Scale(ShiftChartModel m)
    {
        double lo = 0, hi = 0;
        foreach (var r in m.Rows)
        {
            if (r.Value is not { } v || !double.IsFinite(v)) continue;
            double se = r.Se is { } e && double.IsFinite(e) ? e : 0;
            double a = r.Low is { } l && double.IsFinite(l) ? l : v - se, b = r.High is { } h && double.IsFinite(h) ? h : v + se;
            lo = Math.Min(lo, Math.Min(a, v - se));
            hi = Math.Max(hi, Math.Max(b, v + se));
        }
        double pad = Math.Max(hi - lo, 1e-6) * 0.1;
        if (!double.IsFinite(lo) || !double.IsFinite(hi)) return (-1, 1);
        if (hi - lo < 1e-9) return (lo - 1, hi + 1);
        return (lo - pad, hi + pad);
    }

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        var m = Model;
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (!Draw.AtLeast(Bounds.Width, LabelWidth + 80) || m.Rows.Count == 0) return;
        var plot = new Rect(LabelWidth, Top, Bounds.Width - LabelWidth - 16, RowHeight * m.Rows.Count);
        var (lo, hi) = Scale(m);
        double Px(double v) => plot.Left + (v - lo) / (hi - lo) * plot.Width;
        var gridPen = new Pen(Palette.Brush(p.Grid), 1);
        var faint = Palette.Brush(p.TextFaint);

        double step = Draw.NiceStep(hi - lo, Math.Max(3, (int)(plot.Width / 80)));
        foreach (double t in Draw.Ticks(lo, hi, step, 1e-9, 64))
        {
            double x = Math.Round(Px(t)) + 0.5;
            ctx.DrawLine(gridPen, new(x, plot.Top), new(x, plot.Bottom));
            var tt = Draw.Text(Draw.Tick(t, step), FontFamily, 10.5, faint);
            ctx.DrawText(tt, new(Draw.Within(x - tt.Width / 2, plot.Left, plot.Right - tt.Width), plot.Bottom + 4));
        }
        double zx = Math.Round(Px(0)) + 0.5;
        ctx.DrawLine(new Pen(Palette.Brush(p.BorderStrong), 1.4), new(zx, plot.Top - 4), new(zx, plot.Bottom));
        var unit = Draw.Text(m.ZeroName.Length > 0 ? $"{m.Unit} · {m.ZeroName}" : m.Unit, FontFamily, 11, Palette.Brush(p.TextMuted));
        ctx.DrawText(unit, new(plot.Left + plot.Width / 2 - unit.Width / 2, plot.Bottom + 18));

        for (int i = 0; i < m.Rows.Count; i++)
        {
            var r = m.Rows[i];
            double y = plot.Top + RowHeight * (i + 0.5);
            var label = Draw.Text(r.Label, FontFamily, 11.5, Palette.Brush(p.Text));
            using (ctx.PushClip(new Rect(0, y - RowHeight / 2, LabelWidth - 10, RowHeight)))
                ctx.DrawText(label, new(0, y - label.Height / 2));
            if (r.Value is not { } v || !double.IsFinite(v)) continue;
            var tone = r.Few ? p.TextMuted : p.Velocity;
            if (r.Low is { } l && r.High is { } h && double.IsFinite(l) && double.IsFinite(h))
            {
                var thin = new Pen(Palette.Brush(tone), 1.2);
                ctx.DrawLine(thin, new(Px(l), y), new(Px(h), y));
                ctx.DrawLine(thin, new(Px(l), y - 4), new(Px(l), y + 4));
                ctx.DrawLine(thin, new(Px(h), y - 4), new(Px(h), y + 4));
            }
            if (r.Se is { } se && se > 0 && double.IsFinite(se))
                ctx.DrawLine(new Pen(Palette.Brush(tone), 4, lineCap: PenLineCap.Round), new(Px(v - se), y), new(Px(v + se), y));
            ctx.DrawEllipse(r.Few ? Palette.Brush(p.Surface) : Palette.Brush(tone), new Pen(Palette.Brush(tone), 1.8), new(Px(v), y), 4.5, 4.5);
        }
    }
}
