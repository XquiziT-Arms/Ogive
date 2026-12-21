using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>A measured charge on the flat-spot chart, display units: its charge, its mean velocity ± the half width of its
/// interval, and its shots.</summary>
public sealed record FlatPoint(double Charge, double Mean, double Half, int Shots);

/// <summary>What a <see cref="FlatSpotChart"/> shows: the measured charges, the model's velocity curve (GMP's engine), the
/// stretches told apart (from, to) and the labels, all in display units.</summary>
public sealed record FlatChartModel(IReadOnlyList<FlatPoint> Points, IReadOnlyList<(double Charge, double Velocity)> Curve,
    string ChargeUnit, string VelocityUnit)
{
    public IReadOnlyList<(double From, double To)> Stretches { get; init; } = [];
    public string AxisName { get; init; } = "";
    public string MeasuredName { get; init; } = "";
    public string ModelName { get; init; } = "";
    public string StretchName { get; init; } = "";
    public string Spoken { get; init; } = "";
    public Func<int, string> ShotsLabel { get; init; } = n => "n " + n;
    public static readonly FlatChartModel Empty = new([], [], "", "");
}

/// <summary>Velocity against charge for a measured ladder. Each charge's mean with its interval as a
/// whisker and its n under it, the model's velocity curve from GMP's engine as a dashed line, and the stretches where the
/// shots show the velocity rising less than across the ladder shaded in the neutral accent (a record, never a pick).
/// Drawn, read by a screen reader by its name.</summary>
public sealed partial class FlatSpotChart : DrawnChart
{
    public static readonly StyledProperty<FlatChartModel> ModelProperty =
        AvaloniaProperty.Register<FlatSpotChart, FlatChartModel>(nameof(Model), FlatChartModel.Empty);
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<FlatSpotChart>();

    static FlatSpotChart() => AffectsRender<FlatSpotChart>(ModelProperty);

    public FlatSpotChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
    }

    public FlatChartModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ModelProperty) AutomationProperties.SetName(this, Model.Spoken);
    }

    const int Rows = 5;

    /// <summary>The plot inside the axes, or null when the control is too small (or NaN) to draw one.</summary>
    internal static Rect? PlotIn(Size size)
    {
        if (!Draw.AtLeast(size.Width, 160) || !Draw.AtLeast(size.Height, 120)) return null;
        return new Rect(62, 40, size.Width - 62 - 24, size.Height - 40 - 58);
    }

    static bool Ok(double v) => double.IsFinite(v);

    /// <summary>The axes: charge over the points (padded), velocity in round steps around every whisker and the part of the
    /// curve inside the charge range. Never a zero-width range.</summary>
    internal static (double c0, double c1, double v0, double vStep) Scales(FlatChartModel m)
    {
        var pts = m.Points.Where(q => Ok(q.Charge) && Ok(q.Mean)).ToList();
        if (pts.Count == 0) return (0, 1, 0, 1);
        double c0 = pts.Min(q => q.Charge), c1 = pts.Max(q => q.Charge);
        double padC = c1 > c0 ? (c1 - c0) * 0.06 : Math.Max(Math.Abs(c0) * 0.01, 0.1);
        c0 -= padC; c1 += padC;
        static double H(FlatPoint q) => Ok(q.Half) && q.Half > 0 ? q.Half : 0;
        double lo = pts.Min(q => q.Mean - H(q)), hi = pts.Max(q => q.Mean + H(q));
        foreach (var (c, v) in m.Curve)
            if (Ok(c) && Ok(v) && c >= c0 && c <= c1) { lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
        if (!Ok(hi - lo) || !Ok(c1 - c0)) return (0, 1, 0, 1);
        double pad = Math.Max(hi - lo, Math.Max(Math.Abs(hi) * 0.002, 1)) * 0.10;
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
        var muted = Palette.Brush(p.TextMuted);
        var (c0, c1, v0, vStep) = Scales(m);
        double Px(double c) => plot.Left + (c - c0) / (c1 - c0) * plot.Width;
        double Pv(double v) => plot.Bottom - (v - v0) / (Rows * vStep) * plot.Height;

        // the stretches first, under everything: the neutral accent, not the green of "good"
        foreach (var (from, to) in m.Stretches)
        {
            if (!Ok(from) || !Ok(to)) continue;
            double xa = Draw.Within(Px(from), plot.Left, plot.Right), xb = Draw.Within(Px(to), plot.Left, plot.Right);
            ctx.FillRectangle(Palette.Brush(Palette.Mix(p.Accent, 0.12)), new Rect(Math.Min(xa, xb), plot.Top, Math.Abs(xb - xa), plot.Height));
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
        var cu = Draw.Text(m.AxisName.Length > 0 ? $"{m.AxisName} · {m.ChargeUnit}" : m.ChargeUnit, FontFamily, 11, muted);
        ctx.DrawText(cu, new(plot.Left + plot.Width / 2 - cu.Width / 2, plot.Bottom + 38));

        // the model's curve, inside the charge range
        var model = Palette.Brush(p.Accent);
        using (ctx.PushClip(plot))
        {
            var dashed = new Pen(model, 1.8, dashStyle: DashStyle.Dash);
            Point? last = null;
            foreach (var (c, v) in m.Curve.OrderBy(q => q.Charge))
            {
                if (!Ok(c) || !Ok(v)) { last = null; continue; }
                var pt = new Point(Px(c), Pv(v));
                if (last is { } l) ctx.DrawLine(dashed, l, pt);
                last = pt;
            }
        }

        // each charge: its interval as a whisker, the mean as a dot, n under it
        var ink = new Pen(Palette.Brush(p.Velocity), 1.6);
        double lastN = double.NegativeInfinity;
        foreach (var q in m.Points.OrderBy(q => q.Charge))
        {
            if (!Ok(q.Charge) || !Ok(q.Mean)) continue;
            double x = Px(q.Charge), y = Pv(q.Mean);
            if (Ok(q.Half) && q.Half > 0)
            {
                double ya = Pv(q.Mean + q.Half), yb = Pv(q.Mean - q.Half);
                ctx.DrawLine(ink, new(x, ya), new(x, yb));
                ctx.DrawLine(ink, new(x - 5, ya), new(x + 5, ya));
                ctx.DrawLine(ink, new(x - 5, yb), new(x + 5, yb));
            }
            ctx.DrawEllipse(Palette.Brush(p.Velocity), new Pen(Palette.Brush(p.Surface), 1), new(x, y), 4.5, 4.5);
            var n = Draw.Text(m.ShotsLabel(q.Shots), FontFamily, 10, muted);
            double nx = Draw.Within(x - n.Width / 2, plot.Left, plot.Right - n.Width);
            if (nx < lastN + 4) continue;   // too close to the one before: the table says it
            ctx.DrawText(n, new(nx, plot.Bottom + 5));
            lastN = nx + n.Width;
        }

        // legend above the plot: measured, model, stretch
        double lx = plot.Left, ly = 6;
        var meas = Draw.Text(m.MeasuredName, FontFamily, 10.5, muted);
        ctx.DrawEllipse(Palette.Brush(p.Velocity), null, new Point(lx + 4, ly + meas.Height / 2), 4, 4);
        ctx.DrawText(meas, new(lx + 12, ly));
        lx += 12 + meas.Width + 18;
        if (m.Curve.Count > 0 && m.ModelName.Length > 0)
        {
            var mod = Draw.Text(m.ModelName, FontFamily, 10.5, muted);
            ctx.DrawLine(new Pen(model, 1.8, dashStyle: DashStyle.Dash), new(lx, ly + mod.Height / 2), new(lx + 18, ly + mod.Height / 2));
            ctx.DrawText(mod, new(lx + 24, ly));
            lx += 24 + mod.Width + 18;
        }
        if (m.Stretches.Count > 0 && m.StretchName.Length > 0)
        {
            var st = Draw.Text(m.StretchName, FontFamily, 10.5, muted);
            ctx.FillRectangle(Palette.Brush(Palette.Mix(p.Accent, 0.22)), new Rect(lx, ly + st.Height / 2 - 5, 14, 10));
            ctx.DrawText(st, new(lx + 20, ly));
        }
    }
}
