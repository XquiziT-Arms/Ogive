using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Ogive.Design;

namespace Ogive.Controls;

public sealed record LadderChartPoint(double Charge, double Velocity, double Pressure, bool Valid);

/// <summary>A measured charge on the chart: its average velocity and the SD of its shots (null under 2), display units.</summary>
public sealed record MeasuredPoint(double Charge, double Velocity, double? Sd);

/// <summary>A barrel-time node the ladder passes (display units of the axis), with GMP's name and level for it.</summary>
public sealed record LadderChartNode(double Charge, string Name, Grt.Core.ObtTool.NodeLevel Level);

/// <summary>What a <see cref="LadderChart"/> shows, in display units.</summary>
public sealed record LadderChartModel(IReadOnlyList<LadderChartPoint> Points, string ChargeUnit, string VelocityUnit, string PressureUnit)
{
    public double? PressureLimit { get; init; }
    /// <summary>Gordon's zone from 25 % to 15 % under the limit, shaded in the pressure panel; null without a limit.</summary>
    public PressureZone? Zone => PressureZone.Of(PressureLimit);
    /// <summary>The load's shot-start pressure (pressure unit): where the pressure colours begin.</summary>
    public double? ShotStart { get; init; }
    /// <summary>The pressure colours in the pressure panel; null without a limit.</summary>
    public PressureBands? Bands => PressureBands.Of(PressureLimit, ShotStart);
    /// <summary>The charge at which the pressure crosses the limit.</summary>
    public double? LimitCharge { get; init; }
    public double? LoadCharge { get; init; }
    public int ChargeDecimals { get; init; } = 1;
    /// <summary>What the steps are of, for the axis title.</summary>
    public string AxisName { get; init; } = Loc.T("Ladder.Charge");
    /// <summary>Measured charges drawn over the velocity line (hollow squares, ± SD whiskers).</summary>
    public IReadOnlyList<MeasuredPoint> Measured { get; init; } = [];
    /// <summary>False: velocity only (Chrono vs Sim), no pressure line or axis.</summary>
    public bool ShowPressure { get; init; } = true;
    /// <summary>The words before a measured average in the readout ("Measured").</summary>
    public string MeasuredName { get; init; } = "";
    /// <summary>Barrel-time nodes along the ladder: faint dotted lines with the node's name at the foot of the plot,
    /// yellow past node 7 and red past node 10 as GMP's node list marks them.</summary>
    public IReadOnlyList<LadderChartNode> Nodes { get; init; } = [];
    public static readonly LadderChartModel Empty = new([], "", "", "");
}

/// <summary>Velocity and peak pressure against charge. Under the limit the plot is calm; past it, hatched. Point at
/// a step to read it, click to choose it.</summary>
public sealed partial class LadderChart : DrawnChart
{
    public static readonly StyledProperty<LadderChartModel> ModelProperty =
        AvaloniaProperty.Register<LadderChart, LadderChartModel>(nameof(Model), LadderChartModel.Empty);
    public static readonly StyledProperty<int> SelectedProperty = AvaloniaProperty.Register<LadderChart, int>(nameof(Selected), -1);
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<LadderChart>();

    readonly Tween _tween;
    double _grow = 1;
    int _hover = -1;

    static LadderChart() => AffectsRender<LadderChart>(SelectedProperty);

    /// <summary>A label's left edge kept inside the plot. On a chart narrower than the label the bounds cross, and
    /// <c>Math.Clamp</c> throws there: this keeps the low bound instead.</summary>
    internal static double Within(double value, double lo, double hi) => Draw.Within(value, lo, hi);

    public LadderChart()
    {
        _tween = new(t => { _grow = t; InvalidateVisual(); });
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        Cursor = new Cursor(StandardCursorType.Hand);
        ClipToBounds = true;
    }

    public LadderChartModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public int Selected { get => GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    /// <summary>A step was clicked.</summary>
    public event Action<int>? Picked;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ModelProperty) return;
        bool first = change.OldValue is not LadderChartModel { Points.Count: > 0 };
        if (first) _tween.Start(Tokens.Slow);
        else { _grow = 1; InvalidateVisual(); }
    }

    Rect Plot => new(58, 16, Math.Max(10, Bounds.Width - 58 - 20), Math.Max(10, Bounds.Height - 16 - 44));

    /// <summary>Grid rows of the velocity and pressure panels, and of velocity alone.</summary>
    internal const int VelocityRows = 4, PressureRows = 3, Rows = 5;
    const double Gap = 16;

    /// <summary>With pressure shown, velocity and pressure each get their own panel and scale, velocity on top: on one
    /// plot with a scale each side the velocity line sat beside the psi numbers and read as 90,000 psi, and the limit
    /// line cut through it. Without pressure, velocity has the whole plot.</summary>
    internal static (Rect velocity, Rect pressure) Panels(Rect plot, bool pressure)
    {
        if (!pressure) return (plot, default);
        double h = Math.Max(4, plot.Height - Gap), vh = Math.Round(h * 0.56);
        return (new Rect(plot.X, plot.Y, plot.Width, vh), new Rect(plot.X, plot.Y + vh + Gap, plot.Width, Math.Max(2, h - vh)));
    }

    /// <summary>Both scales are fitted to what the ladder covers (a ladder's lines are nearly flat on an axis from zero)
    /// and step in round numbers; the pressure scale takes in the limit.</summary>
    internal static (double c0, double c1, double v0, double vStep, double p0, double pStep) Scales(LadderChartModel m)
    {
        var valid = m.Points.Where(x => x.Valid).ToList();
        double c0 = m.Points[0].Charge, c1 = m.Points[^1].Charge;
        if (!(Math.Abs(c1 - c0) > 1e-12)) c1 = c0 + 1;   // one charge (or none to read): Px divides by c1 - c0
        if (valid.Count == 0) return (c0, c1, 0, 1, 0, 1);
        double vLo = valid.Min(x => x.Velocity), vHi = valid.Max(x => x.Velocity);
        foreach (var q in m.Measured.Where(q => q.Charge >= Math.Min(c0, c1) && q.Charge <= Math.Max(c0, c1)))
        {
            vLo = Math.Min(vLo, q.Velocity - (q.Sd ?? 0));
            vHi = Math.Max(vHi, q.Velocity + (q.Sd ?? 0));
        }
        double pLo = valid.Min(x => x.Pressure), pHi = valid.Max(x => x.Pressure);
        if (m.PressureLimit is { } l) { pHi = Math.Max(pHi, l); pLo = Math.Min(pLo, l); }
        var (v0, vs) = Fit(vLo, vHi, m.ShowPressure ? VelocityRows : Rows);
        var (p0, ps) = Fit(pLo, pHi, PressureRows);
        return (c0, c1, v0, vs, p0, ps);
    }

    static (double min, double step) Fit(double lo, double hi, int rows)
    {
        double pad = Math.Max(hi - lo, Math.Abs(hi) * 0.01) * 0.08;
        lo = Math.Max(0, lo - pad);
        hi += pad;
        double step = Draw.NiceStep(Math.Max(hi - lo, 1e-9), rows);
        for (int i = 0; i < 8; i++)
        {
            double min = Math.Floor(lo / step + 1e-9) * step;
            if (min + rows * step >= hi) return (min, step);
            step = Draw.NiceStep(step * rows * 1.2, rows);
        }
        return (0, hi / rows);
    }

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        var m = Model;
        var plot = Plot;
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var gridPen = new Pen(Palette.Brush(p.Grid), 1);
        if (m.Points.Count < 2)
        {
            for (int i = 0; i <= 5; i++)
            {
                double gy = Math.Round(plot.Bottom - plot.Height * i / 5) + 0.5;
                ctx.DrawLine(gridPen, new(plot.Left, gy), new(plot.Right, gy));
            }
            return;
        }
        var (c0, c1, v0, vStep, p0, pStep) = Scales(m);
        var (vel, pres) = Panels(plot, m.ShowPressure);
        int vRows = m.ShowPressure ? VelocityRows : Rows;
        Rect[] panels = m.ShowPressure ? [vel, pres] : [vel];
        double Px(double c) => plot.Left + (c - c0) / (c1 - c0) * plot.Width;
        double Pv(double v) => vel.Bottom - (v - v0) / (vRows * vStep) * vel.Height * _grow;
        double Pp(double v) => pres.Bottom - (v - p0) / (PressureRows * pStep) * pres.Height * _grow;
        var faint = Palette.Brush(p.TextFaint);

        // the room past the limit
        foreach (var panel in panels)
        {
            if (m.LimitCharge is { } lc && lc < c1)
            {
                double lx = Px(Math.Max(lc, c0));
                var over = new Rect(lx, panel.Top, plot.Right - lx, panel.Height);
                ctx.FillRectangle(Palette.Brush(Palette.Mix(p.Danger, 0.07)), over);
                using (ctx.PushClip(over))
                {
                    var hatch = new Pen(Palette.Brush(Palette.Mix(p.Danger, 0.16)), 1);
                    for (double hx = over.Left - over.Height; hx < over.Right; hx += 9)
                        ctx.DrawLine(hatch, new(hx, over.Bottom), new(hx + over.Height, over.Top));
                }
                if (lc > c0)
                {
                    ctx.FillRectangle(Palette.Brush(Palette.Mix(p.Ok, 0.05)), new Rect(plot.Left, panel.Top, lx - plot.Left, panel.Height));
                    ctx.DrawLine(new Pen(Palette.Brush(p.Danger), 1.2), new(Math.Round(lx) + 0.5, panel.Top), new(Math.Round(lx) + 0.5, panel.Bottom));
                }
            }
            else if (m.PressureLimit != null)
                ctx.FillRectangle(Palette.Brush(Palette.Mix(p.Ok, 0.05)), panel);
        }

        // grid and scale of each panel, the scale on the left of the panel it belongs to
        void Grid(Rect panel, int rows, double min, double step, Color tone)
        {
            for (int i = 0; i <= rows; i++)
            {
                double gy = Math.Round(panel.Bottom - panel.Height * i / rows) + 0.5;
                ctx.DrawLine(gridPen, new(panel.Left, gy), new(panel.Right, gy));
                var t = Draw.Text(Draw.Tick(min + step * i, step), FontFamily, 10.5, Palette.Brush(Palette.Mix(tone, 0.92)));
                ctx.DrawText(t, new(panel.Left - 10 - t.Width, gy - t.Height / 2));
            }
        }
        Grid(vel, vRows, v0, vStep, p.Velocity);
        if (m.ShowPressure) Grid(pres, PressureRows, p0, pStep, p.Pressure);
        double cStep = Draw.NiceStep(c1 - c0, Math.Max(4, (int)(plot.Width / 90)));
        foreach (double c in Draw.Ticks(c0, c1, cStep, 1e-9, 64))   // counted: a huge charge made c += cStep stand still
        {
            var t = Draw.Text(Draw.Tick(c, cStep), FontFamily, 10.5, faint);
            ctx.DrawText(t, new(Within(Px(c) - t.Width / 2, plot.Left - 10, plot.Right - t.Width + 10), plot.Bottom + 8));
        }
        var cu = Draw.Text($"{m.AxisName} · {m.ChargeUnit}", FontFamily, 11, Palette.Brush(p.TextMuted));
        ctx.DrawText(cu, new(plot.Left + plot.Width / 2 - cu.Width / 2, plot.Bottom + 25));

        // the pressure limit, in the pressure panel only, and Gordon's zone under it (below the pressure line)
        if (m.ShowPressure && m.PressureLimit is { } limit && limit > 0)
        {
            double ly = Math.Round(Pp(limit)) + 0.5;
            var lt = Draw.Text(Loc.F("Ladder.LimitValue", limit.ToString("N0", Loc.Culture), m.PressureUnit), FontFamily, 10.5, Palette.Brush(p.Danger), FontWeight.Medium);
            // on the right above the line when that is free; else wherever the pressure line does not run through it
            Point[] spots = [new(plot.Right - 8 - lt.Width, ly - lt.Height - 3), new(plot.Right - 8 - lt.Width, ly + 3),
                             new(plot.Left + 8, ly + 3), new(plot.Left + 8, ly - lt.Height - 3)];
            bool Crossed(Point at)
            {
                var box = new Rect(at.X - 6, at.Y - 5, lt.Width + 12, lt.Height + 10);
                if (box.Top < pres.Top - 2 || box.Bottom > pres.Bottom + 2) return true;
                var valid = m.Points.Where(x => x.Valid).ToList();
                for (int i = 1; i < valid.Count; i++)
                {
                    double xa = Px(valid[i - 1].Charge), xb = Px(valid[i].Charge), ya = Pp(valid[i - 1].Pressure), yb = Pp(valid[i].Pressure);
                    for (int k = 0; k <= 8; k++)
                        if (box.Contains(new Point(xa + (xb - xa) * k / 8, ya + (yb - ya) * k / 8))) return true;
                }
                return false;
            }
            var spot = spots.FirstOrDefault(x => !Crossed(x), spots[0]);
            // the pressure colours, as on the pressure charts, with dashed lines at Pmax −25 % and −15 %
            if (m.Bands is { } bands)
            {
                bands.Paint(ctx, pres, Pp);
                foreach (double v in new[] { bands.Limit * PressureBands.Low, bands.Limit * PressureBands.High })
                {
                    double zy = Math.Round(Pp(v)) + 0.5;
                    if (zy >= pres.Top && zy <= pres.Bottom) ctx.DrawLine(PressureBands.ZonePen(p), new(plot.Left, zy), new(plot.Right, zy));
                }
            }
            ctx.DrawLine(new Pen(Palette.Brush(p.Danger), 1.2, new DashStyle([5, 4], 0)), new(plot.Left, ly), new(plot.Right, ly));
            ctx.DrawText(lt, spot);
        }

        // the load as it is
        if (m.LoadCharge is { } load && load >= c0 && load <= c1)
        {
            double x = Math.Round(Px(load)) + 0.5;
            ctx.DrawLine(new Pen(Palette.Brush(Palette.Mix(p.Text, 0.45)), 1, new DashStyle([2, 3], 0)), new(x, plot.Top), new(x, plot.Bottom));
            var t = Draw.Text(Loc.T("Chart.YourLoad"), FontFamily, 10.5, Palette.Brush(p.TextMuted), FontWeight.Medium);
            ctx.DrawText(t, new(Within(x - t.Width / 2, plot.Left, plot.Right - t.Width), plot.Top - 15));
        }

        // barrel-time nodes: where the ladder's barrel time meets one of the barrel's nodes
        double lastLabel = double.NegativeInfinity;
        foreach (var node in m.Nodes)
        {
            if (node.Charge < Math.Min(c0, c1) - 1e-9 || node.Charge > Math.Max(c0, c1) + 1e-9) continue;
            var tone = node.Level switch
            {
                Grt.Core.ObtTool.NodeLevel.Unreliable => p.Danger,
                Grt.Core.ObtTool.NodeLevel.Doubtful => p.Warn,
                _ => p.TextMuted,
            };
            double x = Math.Round(Px(node.Charge)) + 0.5;
            var t = Draw.Text(node.Name, FontFamily, 10, Palette.Brush(tone), FontWeight.Medium);
            ctx.DrawLine(new Pen(Palette.Brush(Palette.Mix(tone, 0.55)), 1, new DashStyle([1, 3], 0)), new(x, plot.Top + 4), new(x, plot.Bottom - t.Height - 6));
            double tx = Within(x - t.Width / 2, plot.Left + 2, plot.Right - t.Width - 2);
            if (tx < lastLabel + 4) continue;   // too close to the one before: the line alone says it
            ctx.DrawText(t, new(tx, plot.Bottom - t.Height - 3));
            lastLabel = tx + t.Width;
        }

        Series(ctx, m, x => x.Velocity, Px, Pv, p.Velocity, p, 0);
        if (m.ShowPressure) Series(ctx, m, x => x.Pressure, Px, Pp, p.Pressure, p, 1);

        // measured charges: a hollow square (not a dot, so it does not rest on colour alone) with its SD
        var ink = new Pen(Palette.Brush(p.Text), 1.6);
        foreach (var q in m.Measured)
        {
            if (q.Charge < Math.Min(c0, c1) - 1e-9 || q.Charge > Math.Max(c0, c1) + 1e-9) continue;
            double x = Px(q.Charge), y = Pv(q.Velocity);
            if (q.Sd is { } sd && sd > 0)
            {
                double ya = Pv(q.Velocity + sd), yb = Pv(q.Velocity - sd);
                ctx.DrawLine(ink, new(x, ya), new(x, yb));
                ctx.DrawLine(ink, new(x - 4, ya), new(x + 4, ya));
                ctx.DrawLine(ink, new(x - 4, yb), new(x + 4, yb));
            }
            ctx.DrawRectangle(Palette.Brush(p.Surface), ink, new Rect(x - 4.5, y - 4.5, 9, 9));
        }

        // each panel names what it shows, so a scale is never read for the other line; on a backing, so a limit line
        // near the top of its panel passes behind the name instead of through it
        if (m.ShowPressure)
            foreach (var (panel, text, tone) in new[] { (vel, Loc.F("Ladder.MuzzleVelocityChart", m.VelocityUnit), p.Velocity),
                                                        (pres, Loc.F("Ladder.PeakPressureChart", m.PressureUnit), p.Pressure) })
            {
                var t = Draw.Text(text, FontFamily, 10.5, Palette.Brush(Palette.Mix(tone, 0.85)), FontWeight.Medium);
                if (panel.Height < t.Height + 8) continue;
                ctx.DrawRectangle(Palette.Brush(Palette.Mix(p.Surface, 0.9)), null, new RoundedRect(new Rect(panel.Left + 4, panel.Top + 3, t.Width + 8, t.Height + 2), 4));
                ctx.DrawText(t, new(panel.Left + 8, panel.Top + 4));
            }

        // selected and hovered steps
        foreach (int i in new[] { Selected, _hover }.Distinct())
        {
            if (i < 0 || i >= m.Points.Count || !m.Points[i].Valid) continue;
            var pt = m.Points[i];
            bool sel = i == Selected;
            double x = Px(pt.Charge);
            ctx.DrawLine(new Pen(Palette.Brush(Palette.Mix(p.Text, sel ? 0.5 : 0.22)), 1), new(Math.Round(x) + 0.5, plot.Top), new(Math.Round(x) + 0.5, plot.Bottom));
            foreach (var (y, tone) in new[] { (Pv(pt.Velocity), p.Velocity), (Pp(pt.Pressure), p.Pressure) })
            {
                if (tone == p.Pressure && !m.ShowPressure) continue;
                ctx.DrawEllipse(Palette.Brush(Palette.Mix(tone, 0.25)), null, new(x, y), 9, 9);
                ctx.DrawEllipse(Palette.Brush(p.Surface), new Pen(Palette.Brush(tone), 2.2), new(x, y), 4.5, 4.5);
            }
        }
        if (_hover >= 0 && _hover < m.Points.Count && m.Points[_hover].Valid && _grow >= 1)
        {
            var pt = m.Points[_hover];
            var l1 = Draw.Text($"{pt.Charge.ToString("F" + m.ChargeDecimals, Ogive.Core.Loc.Culture)} {m.ChargeUnit}", FontFamily, 11, Palette.Brush(p.TextMuted));
            var l2 = Draw.Text($"{pt.Velocity.ToString("N0", Ogive.Core.Loc.Culture)} {m.VelocityUnit}", FontFamily, 12, Palette.Brush(p.Velocity), FontWeight.SemiBold);
            var measured = m.Measured.FirstOrDefault(q => Math.Abs(q.Charge - pt.Charge) < 1e-6);
            var l3 = m.ShowPressure
                ? Draw.Text($"{pt.Pressure.ToString("N0", Ogive.Core.Loc.Culture)} {m.PressureUnit}", FontFamily, 12, Palette.Brush(p.Pressure), FontWeight.SemiBold)
                : Draw.Text(measured is null ? "" : $"{m.MeasuredName} {measured.Velocity.ToString("N1", Ogive.Core.Loc.Culture)} {m.VelocityUnit}", FontFamily, 12, Palette.Brush(p.Text), FontWeight.SemiBold);
            double w = Math.Max(l1.Width, Math.Max(l2.Width, l3.Width)) + 22, h = l1.Height + l2.Height + l3.Height + 20;
            double x = Px(pt.Charge), bx = x + 14 + w > plot.Right ? x - 14 - w : x + 14, by = plot.Top + 10;
            ctx.DrawRectangle(Palette.Brush(p.Raised), new Pen(Palette.Brush(p.BorderStrong), 1), new RoundedRect(new Rect(bx, by, w, h), 8),
                BoxShadows.Parse($"0 6 18 0 {p.Shadow}"));
            ctx.DrawText(l1, new(bx + 11, by + 7));
            ctx.DrawText(l2, new(bx + 11, by + 10 + l1.Height));
            ctx.DrawText(l3, new(bx + 11, by + 12 + l1.Height + l2.Height));
        }
    }

    static void Series(DrawingContext ctx, LadderChartModel m, Func<LadderChartPoint, double> y, Func<double, double> px,
        Func<double, double> py, Color tone, Palette p, int ink)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            bool open = false;
            foreach (var pt in m.Points)
            {
                if (!pt.Valid) { if (open) c.EndFigure(false); open = false; continue; }
                var at = new Point(px(pt.Charge), py(y(pt)));
                if (!open) { c.BeginFigure(at, false); open = true; }
                else c.LineTo(at);
            }
            if (open) c.EndFigure(false);
        }
        ctx.DrawGeometry(null, new Pen(Palette.Brush(Palette.Mix(tone, 0.16)), 6, lineJoin: PenLineJoin.Round), g);
        // Velocity solid with round points, pressure dashed with square ones, so the two never rest on colour
        ctx.DrawGeometry(null, new Pen(Palette.Brush(tone), 2.2, ChartInk.Dashes(ink) is { } d ? new DashStyle(d, 0) : null,
            ChartInk.Dashes(ink) is null ? PenLineCap.Round : PenLineCap.Flat, PenLineJoin.Round), g);
        if (m.Points.Count <= 40)
            foreach (var pt in m.Points)
                if (pt.Valid) ChartInk.DrawMarker(ctx, new(px(pt.Charge), py(y(pt))), 2.8, ink, Palette.Brush(p.Surface), new Pen(Palette.Brush(tone), 1.6));
    }

    int Nearest(Point at)
    {
        var m = Model;
        if (m.Points.Count < 2) return -1;
        var plot = Plot;
        if (at.X < plot.Left - 12 || at.X > plot.Right + 12) return -1;
        double c = m.Points[0].Charge + (at.X - plot.Left) / plot.Width * (m.Points[^1].Charge - m.Points[0].Charge);
        int best = -1;
        for (int i = 0; i < m.Points.Count; i++)
            if (m.Points[i].Valid && (best < 0 || Math.Abs(m.Points[i].Charge - c) < Math.Abs(m.Points[best].Charge - c))) best = i;
        return best;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        int h = Nearest(e.GetPosition(this));
        if (h == _hover) return;
        _hover = h;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = -1;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        int i = Nearest(e.GetPosition(this));
        if (i >= 0) Picked?.Invoke(i);
    }

    /// <summary>Shows the readout of a step (screenshots).</summary>
    internal void Probe(int index) { _hover = index; InvalidateVisual(); }
}
