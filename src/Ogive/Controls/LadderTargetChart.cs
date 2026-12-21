using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>A ladder step on the target chart, display units: its label (the charge), its charge (NaN when none) and its
/// point of impact right and up of the reference, each ± its interval half width (null: none).</summary>
public sealed record ImpactPoint(string Label, double Charge, double Right, double Up, double? RightHalf, double? UpHalf);

/// <summary>What a <see cref="LadderTargetChart"/> shows: the steps in charge order and the labels.</summary>
public sealed record ImpactChartModel(IReadOnlyList<ImpactPoint> Points, string LengthUnit, string ChargeUnit)
{
    public string TargetName { get; init; } = "";
    public string UpName { get; init; } = "";
    public string RightName { get; init; } = "";
    public string ChargeName { get; init; } = "";
    public string Spoken { get; init; } = "";
    /// <summary>The measured ladder's flat stretches (charge from, to; display units), shaded faintly
    /// behind the charge plot as a record of the chronograph read, and their legend name. Empty: none.</summary>
    public IReadOnlyList<(double From, double To)> Bands { get; init; } = [];
    public string BandName { get; init; } = "";
    public static readonly ImpactChartModel Empty = new([], "", "");
}

/// <summary>The ladder target view, in the look of an OCW target. On the left a target with each
/// step's point of impact (labelled with its charge, ± its interval across and up, joined in charge order); on the right
/// the same points as "up" and "right" against the charge. Points and whiskers only, and nothing names a charge; the one
/// shading is the chronograph's flat stretches, when given, as a faint neutral record. Drawn, read by a screen reader by its name.</summary>
public sealed partial class LadderTargetChart : DrawnChart
{
    public static readonly StyledProperty<ImpactChartModel> ModelProperty =
        AvaloniaProperty.Register<LadderTargetChart, ImpactChartModel>(nameof(Model), ImpactChartModel.Empty);
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<LadderTargetChart>();

    static LadderTargetChart() => AffectsRender<LadderTargetChart>(ModelProperty);

    public LadderTargetChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
    }

    public ImpactChartModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ModelProperty) AutomationProperties.SetName(this, Model.Spoken);
    }

    /// <summary>The target square and the charge plot, or null when the control is too small (or NaN) to draw them.</summary>
    internal static (Rect Target, Rect Plot)? Areas(Size size)
    {
        if (!Draw.AtLeast(size.Width, 360) || !Draw.AtLeast(size.Height, 160)) return null;
        double side = Math.Min(size.Height - 40, size.Width * 0.42);
        var target = new Rect(44, 22, side, side);
        double left = target.Right + 76;
        var plot = new Rect(left, 22, Math.Max(40, size.Width - left - 16), side);
        return (target, plot);
    }

    static bool Ok(double v) => double.IsFinite(v);
    static double Half(double? h) => h is { } v && Ok(v) && v > 0 ? v : 0;

    /// <summary>The target's half width: every point and whisker inside, in round steps; never zero.</summary>
    internal static (double Half, double Step) TargetScale(ImpactChartModel m)
    {
        double reach = 0;
        foreach (var q in m.Points)
        {
            if (!Ok(q.Right) || !Ok(q.Up)) continue;
            reach = Math.Max(reach, Math.Max(Math.Abs(q.Right) + Half(q.RightHalf), Math.Abs(q.Up) + Half(q.UpHalf)));
        }
        if (!(reach > 0) || !Ok(reach)) reach = 1;
        double step = Draw.NiceStep(reach * 1.15, 3);
        double half = Math.Ceiling(reach * 1.1 / step - 1e-9) * step;
        return (Math.Max(half, step), step);
    }

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        var m = Model;
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Areas(Bounds.Size) is not { } areas || m.Points.Count == 0) return;
        var (t, plot) = areas;
        var grid = new Pen(Palette.Brush(p.Grid), 1);
        var muted = Palette.Brush(p.TextMuted);
        var faint = Palette.Brush(p.TextFaint);
        var accent = Palette.Brush(p.Accent);
        var second = Palette.Brush(p.Velocity);

        // ── the target: rings at round steps, a cross through the reference ──
        var (half, step) = TargetScale(m);
        double cx = t.Center.X, cy = t.Center.Y, k = t.Width / 2 / half;
        ctx.FillRectangle(Palette.Brush(p.Raised), t);
        for (double r = step; r <= half + 1e-9; r += step)
            ctx.DrawEllipse(null, grid, new Point(cx, cy), r * k, r * k);
        var cross = new Pen(Palette.Brush(p.BorderStrong), 1);
        ctx.DrawLine(cross, new(t.Left, cy), new(t.Right, cy));
        ctx.DrawLine(cross, new(cx, t.Top), new(cx, t.Bottom));
        foreach (double v in Draw.Ticks(-half, half, step, 1e-9, 32))
        {
            var tx = Draw.Text(Draw.Tick(v, step), FontFamily, 10, faint);
            ctx.DrawText(tx, new(cx + v * k - tx.Width / 2, t.Bottom + 4));
            if (Math.Abs(v) > 1e-12)
            {
                var ty = Draw.Text(Draw.Tick(v, step), FontFamily, 10, faint);
                ctx.DrawText(ty, new(t.Left - 6 - ty.Width, cy - v * k - ty.Height / 2));
            }
        }
        var tt = Draw.Text(m.TargetName.Length > 0 ? $"{m.TargetName} · {m.LengthUnit}" : m.LengthUnit, FontFamily, 11, muted);
        ctx.DrawText(tt, new(t.Left, t.Top - 18));

        var ordered = m.Points.Where(q => Ok(q.Right) && Ok(q.Up)).ToList();
        var join = new Pen(Palette.Brush(Palette.Mix(p.Accent, 0.55)), 1.2, dashStyle: DashStyle.Dash);
        for (int i = 1; i < ordered.Count; i++)
            ctx.DrawLine(join, new(cx + ordered[i - 1].Right * k, cy - ordered[i - 1].Up * k), new(cx + ordered[i].Right * k, cy - ordered[i].Up * k));
        var ink = new Pen(accent, 1.5);
        foreach (var q in ordered)
        {
            double x = cx + q.Right * k, y = cy - q.Up * k;
            double hx = Half(q.RightHalf) * k, hy = Half(q.UpHalf) * k;
            if (hx > 0) ctx.DrawLine(ink, new(x - hx, y), new(x + hx, y));
            if (hy > 0) ctx.DrawLine(ink, new(x, y - hy), new(x, y + hy));
            ctx.DrawEllipse(accent, new Pen(Palette.Brush(p.Surface), 1), new Point(x, y), 4.5, 4.5);
        }
        // the charges beside their points: the first and the last step first, then the others where one fits without
        // covering another (every step's charge is also on the right and in the table below)
        var placed = new List<Rect>();
        var byPriority = ordered.Select((q, i) => (q, i)).OrderBy(e => e.i == 0 || e.i == ordered.Count - 1 ? 0 : 1).ThenBy(e => e.i);
        foreach (var (q, _) in byPriority)
        {
            double x = cx + q.Right * k, y = cy - q.Up * k;
            var label = Draw.Text(q.Label, FontFamily, 10.5, Palette.Brush(p.Text), FontWeight.Medium);
            foreach (var (dx, dy) in new[] { (7.0, -label.Height - 3), (7.0, 3.0), (-7 - label.Width, -label.Height - 3), (-7 - label.Width, 3.0) })
            {
                var r = new Rect(Draw.Within(x + dx, t.Left, t.Right - label.Width), Draw.Within(y + dy, t.Top, t.Bottom - label.Height), label.Width, label.Height);
                if (placed.Any(o => o.Inflate(1).Intersects(r))) continue;
                placed.Add(r);
                ctx.DrawText(label, r.TopLeft);
                break;
            }
        }

        // ── up and right against the charge ──
        var charged = ordered.Where(q => Ok(q.Charge)).OrderBy(q => q.Charge).ToList();
        if (charged.Count == 0) return;
        double c0 = charged[0].Charge, c1 = charged[^1].Charge;
        double padC = c1 > c0 ? (c1 - c0) * 0.08 : Math.Max(Math.Abs(c0) * 0.01, 0.1);
        c0 -= padC; c1 += padC;
        double lo = charged.Min(q => Math.Min(q.Up - Half(q.UpHalf), q.Right - Half(q.RightHalf)));
        double hi = charged.Max(q => Math.Max(q.Up + Half(q.UpHalf), q.Right + Half(q.RightHalf)));
        if (!Ok(lo) || !Ok(hi) || !Ok(c1 - c0)) return;
        double span = Math.Max(hi - lo, 1e-6);
        lo -= span * 0.1; hi += span * 0.1;
        double vStep = Draw.NiceStep(hi - lo, 4);
        double v0 = Math.Floor(lo / vStep + 1e-9) * vStep, v1 = Math.Ceiling(hi / vStep - 1e-9) * vStep;
        if (!(v1 > v0)) v1 = v0 + vStep;
        double Px(double c) => plot.Left + (c - c0) / (c1 - c0) * plot.Width;
        double Pv(double v) => plot.Bottom - (v - v0) / (v1 - v0) * plot.Height;
        var bandFill = Palette.Brush(Palette.Mix(p.Text, 0.07));
        foreach (var (from, to) in m.Bands)
        {
            if (!Ok(from) || !Ok(to)) continue;
            double xa = Draw.Within(Px(from), plot.Left, plot.Right), xb = Draw.Within(Px(to), plot.Left, plot.Right);
            if (Math.Abs(xb - xa) > 0.5) ctx.FillRectangle(bandFill, new Rect(Math.Min(xa, xb), plot.Top, Math.Abs(xb - xa), plot.Height));
        }
        foreach (double v in Draw.Ticks(v0, v1, vStep, 1e-9, 32))
        {
            double gy = Math.Round(Pv(v)) + 0.5;
            ctx.DrawLine(Math.Abs(v) < vStep * 1e-6 ? cross : grid, new(plot.Left, gy), new(plot.Right, gy));
            var tv = Draw.Text(Draw.Tick(v, vStep), FontFamily, 10, faint);
            ctx.DrawText(tv, new(plot.Left - 8 - tv.Width, gy - tv.Height / 2));
        }
        double cStep = Draw.NiceStep(c1 - c0, Math.Max(3, (int)(plot.Width / 80)));
        foreach (double c in Draw.Ticks(c0, c1, cStep, 1e-9, 64))
        {
            var tc = Draw.Text(Draw.Tick(c, cStep), FontFamily, 10, faint);
            ctx.DrawText(tc, new(Draw.Within(Px(c) - tc.Width / 2, plot.Left - 8, plot.Right - tc.Width + 8), plot.Bottom + 4));
        }
        var ct = Draw.Text(m.ChargeName.Length > 0 ? $"{m.ChargeName} · {m.ChargeUnit}" : m.ChargeUnit, FontFamily, 11, muted);
        ctx.DrawText(ct, new(plot.Left + plot.Width / 2 - ct.Width / 2, plot.Bottom + 20));

        void Series(Func<ImpactPoint, double> v, Func<ImpactPoint, double?> h, IBrush brush, bool square, double nudge)
        {
            var pen = new Pen(brush, 1.5);
            Point? last = null;
            foreach (var q in charged)
            {
                double x = Px(q.Charge) + nudge, y = Pv(v(q));
                if (last is { } l) ctx.DrawLine(new Pen(brush, 1, dashStyle: DashStyle.Dash), l, new(x, y));
                last = new(x, y);
            }
            foreach (var q in charged)
            {
                double x = Px(q.Charge) + nudge, y = Pv(v(q)), e = Half(h(q));
                if (e > 0)
                {
                    double ya = Pv(v(q) + e), yb = Pv(v(q) - e);
                    ctx.DrawLine(pen, new(x, ya), new(x, yb));
                    ctx.DrawLine(pen, new(x - 4, ya), new(x + 4, ya));
                    ctx.DrawLine(pen, new(x - 4, yb), new(x + 4, yb));
                }
                if (square) ctx.DrawRectangle(Palette.Brush(p.Surface), pen, new Rect(x - 3.5, y - 3.5, 7, 7));
                else ctx.DrawEllipse(brush, new Pen(Palette.Brush(p.Surface), 1), new Point(x, y), 4.5, 4.5);
            }
        }
        Series(q => q.Right, q => q.RightHalf, second, true, 3);
        Series(q => q.Up, q => q.UpHalf, accent, false, -3);

        // legend, top right of the plot
        var upT = Draw.Text($"{m.UpName} · {m.LengthUnit}", FontFamily, 10.5, muted);
        var rightT = Draw.Text($"{m.RightName} · {m.LengthUnit}", FontFamily, 10.5, muted);
        double lx = plot.Left + 4, ly = plot.Top - 18;
        ctx.DrawEllipse(accent, null, new Point(lx + 4, ly + upT.Height / 2), 4, 4);
        ctx.DrawText(upT, new(lx + 12, ly));
        double rx = lx + 12 + upT.Width + 16;
        ctx.DrawRectangle(Palette.Brush(p.Surface), new Pen(second, 1.5), new Rect(rx + 0.5, ly + rightT.Height / 2 - 3.5, 7, 7));
        ctx.DrawText(rightT, new(rx + 12, ly));
        if (m.Bands.Count > 0 && m.BandName.Length > 0)
        {
            var bandT = Draw.Text(m.BandName, FontFamily, 10.5, muted);
            double bx = rx + 12 + rightT.Width + 16;
            ctx.FillRectangle(Palette.Brush(Palette.Mix(p.Text, 0.14)), new Rect(bx, ly + bandT.Height / 2 - 5, 12, 10));
            ctx.DrawText(bandT, new(bx + 17, ly));
        }
    }
}
