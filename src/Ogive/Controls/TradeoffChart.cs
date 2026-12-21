using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>One point of a trade-off line, in the shown units: the charge, the value on the first axis and on the second
/// (NaN: none, the run gave no number or there is no second axis), whether its peak pressure is over the ceiling, and the
/// words its readout shows (already saying "model estimate").</summary>
public sealed record TradePoint(double X, double Y, double Y2, bool Past, string Readout)
{
    public bool HasY => double.IsFinite(Y);
    public bool HasY2 => double.IsFinite(Y2);
}

/// <summary>One line of a trade-off chart: its colour and marker (<see cref="TradeGeometry.Ink"/>, by its place), its name,
/// what a screen reader says for it, and its points in charge order.</summary>
public sealed record TradeSeries(int Ink, string Name, string Spoken, IReadOnlyList<TradePoint> Points)
{
    /// <summary>2.0 access (U10): the colour of the line on the second axis, by the same places as <see cref="Ink"/>; none
    /// keeps the line's own colour (Explorer's lines, told apart by their dash). Learn's input cards draw pressure in the
    /// pressure colour.</summary>
    public int? Ink2 { get; init; }
}

/// <summary>What a <see cref="TradeoffChart"/> shows, every text already in the user's language and units.</summary>
public sealed record TradeChartModel(IReadOnlyList<TradeSeries> Lines)
{
    public string XName { get; init; } = "";
    public string XUnit { get; init; } = "";
    public string YName { get; init; } = "";
    public string YUnit { get; init; } = "";
    /// <summary>The second axis's name; empty for none.</summary>
    public string Y2Name { get; init; } = "";
    public string Y2Unit { get; init; } = "";
    /// <summary>The ceiling on the pressure axis, in its shown unit (NaN: none drawn).</summary>
    public double Ceiling { get; init; } = double.NaN;
    /// <summary>Which axis is the pressure axis the ceiling is drawn on: 1 the first, 2 the second, 0 none.</summary>
    public int CeilingAxis { get; init; }
    /// <summary>The words by the ceiling line ("Ceiling 4,300 bar").</summary>
    public string CeilingLabel { get; init; } = "";
    public bool HasY2 => Y2Name.Length > 0;
    public bool HasCeiling => CeilingAxis is 1 or 2 && double.IsFinite(Ceiling) && Ceiling > 0;
    public bool IsEmpty => !Lines.Any(l => l.Points.Any(p => p.HasY || p.HasY2));
    public static readonly TradeChartModel Empty = new([]);
}

/// <summary>The marker a line's points are drawn with, so lines differ by more than colour.</summary>
public enum TradeMarker { Circle, Square, Diamond, TriangleUp, TriangleDown, Hexagon }

/// <summary>The sums both the screen and the printed page draw a trade-off chart with, so they agree: the charge range, each
/// axis in round steps (the pressure axis taking in the ceiling, as the ladder chart's does), and each line's ink.</summary>
public static class TradeGeometry
{
    public const int Rows = 5;

    /// <summary>A line's colour and marker by its place: the app's chart colours (velocity, pressure, the three pin colours,
    /// burn), never the danger red the ceiling has.</summary>
    public static (Color Color, TradeMarker Marker) Ink(Palette p, int i)
    {
        return (ChartInk.Color(p, i), ChartInk.Marker(i));
    }

    /// <summary>The shade past the ceiling: the danger colour at 6 %, or fainter where that would take a line's colour under
    /// 3:1 (2.0 access, A2: past points are drawn in full colour on this shade; in light the pressure orange is 3.25:1 on the
    /// card, 2.95:1 on a 6 % shade and 3.04:1 on 4.5 %, so light gets 4.5 %).</summary>
    public static Color Wash(Palette p)
    {
        foreach (var a in new[] { 0.06, 0.045, 0.03 })
        {
            var under = Palette.Over(Palette.Mix(p.Danger, a), p.Surface);
            if (Enumerable.Range(0, 6).All(i => Palette.Contrast(Ink(p, i).Color, under) >= 3)) return Palette.Mix(p.Danger, a);
        }
        return Palette.Mix(p.Danger, 0.02);
    }

    public static (double X0, double X1) XRange(TradeChartModel m)
    {
        var xs = m.Lines.SelectMany(l => l.Points).Select(p => p.X).Where(double.IsFinite).ToList();
        if (xs.Count == 0) return (0, 1);
        double lo = xs.Min(), hi = xs.Max();
        if (!double.IsFinite(hi - lo)) return (0, 1);
        double pad = hi > lo ? (hi - lo) * 0.03 : Math.Max(Math.Abs(lo) * 0.01, 0.5);
        return (lo - pad, hi + pad);
    }

    /// <summary>An axis (1 or 2) as its lowest value and step, <see cref="Rows"/> steps tall.</summary>
    public static (double Min, double Step) YAxis(TradeChartModel m, int axis)
    {
        var ys = m.Lines.SelectMany(l => l.Points).Select(p => axis == 2 ? p.Y2 : p.Y).Where(double.IsFinite).ToList();
        if (m.HasCeiling && m.CeilingAxis == axis) ys.Add(m.Ceiling);
        if (ys.Count == 0) return (0, 1);
        return Fit(ys.Min(), ys.Max());
    }

    /// <summary>Round steps from at or below <paramref name="lo"/> to at or over <paramref name="hi"/> (the ladder chart's fit).</summary>
    public static (double Min, double Step) Fit(double lo, double hi)
    {
        if (!double.IsFinite(lo) || !double.IsFinite(hi)) return (0, 1);
        double pad = Math.Max(hi - lo, Math.Abs(hi) * 0.01) * 0.08;
        if (!(pad > 0)) pad = 0.5;
        lo = Math.Max(0, lo - pad);
        hi += pad;
        double step = Draw.NiceStep(Math.Max(hi - lo, 1e-9), Rows);
        for (int i = 0; i < 8; i++)
        {
            double min = Math.Floor(lo / step + 1e-9) * step;
            if (min + Rows * step >= hi) return (min, step);
            step = Draw.NiceStep(step * Rows * 1.2, Rows);
        }
        return (0, hi / Rows);
    }

    /// <summary>Where a value falls between 0 (bottom or left) and 1, held to the range.</summary>
    public static double At(double v, double lo, double hi) => hi > lo ? Math.Clamp((v - lo) / (hi - lo), 0, 1) : 0.5;

    /// <summary>A marker's outline as points around (0, 0), radius 1 (the circle is drawn as a circle).</summary>
    public static IReadOnlyList<(double X, double Y)> Shape(TradeMarker m) => m switch
    {
        TradeMarker.Square => [(-0.85, -0.85), (0.85, -0.85), (0.85, 0.85), (-0.85, 0.85)],
        TradeMarker.Diamond => [(0, -1.2), (1.1, 0), (0, 1.2), (-1.1, 0)],
        TradeMarker.TriangleUp => [(0, -1.2), (1.1, 0.8), (-1.1, 0.8)],
        TradeMarker.TriangleDown => [(0, 1.2), (1.1, -0.8), (-1.1, -0.8)],
        TradeMarker.Hexagon => Enumerable.Range(0, 6).Select(k => (Math.Cos(k * Math.PI / 3), Math.Sin(k * Math.PI / 3))).ToList(),
        _ => [],
    };
}

/// <summary>Up to six lines of one quantity (and a second, optional) against the charge, with the
/// pressure ceiling drawn on the pressure axis. A point past the ceiling is drawn hollow and crossed, its line dotted, in the
/// line's full colour (2.0 access, A2: dimming fell under 3:1 in light), never hidden. Hovering
/// or moving to a point with the arrow keys shows its numbers, said to be a model estimate. A screen reader sees the chart
/// as a list of its lines, each named with what it shows, and the chart's name ends with the point the keys are on.</summary>
public sealed partial class TradeoffChart : DrawnChart
{
    public static readonly StyledProperty<TradeChartModel> ModelProperty =
        AvaloniaProperty.Register<TradeoffChart, TradeChartModel>(nameof(Model), TradeChartModel.Empty);
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<TradeoffChart>();

    int _line = -1, _index = -1;          // the keyboard's point
    int _hoverLine = -1, _hoverIndex = -1;
    TradeChartPeer? _peer;

    static TradeoffChart()
    {
        AffectsRender<TradeoffChart>(ModelProperty);
        FocusableProperty.OverrideDefaultValue<TradeoffChart>(true);
    }

    public TradeoffChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
    }

    public TradeChartModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    /// <summary>The point the keyboard is on (line, index; -1 for none).</summary>
    public (int Line, int Index) Chosen => (_line, _index);

    /// <summary>The readout of the point the keyboard is on, or "".</summary>
    public string ChosenReadout => PointAt(_line, _index)?.Readout ?? "";

    protected override AutomationPeer OnCreateAutomationPeer() => _peer = new TradeChartPeer(this);
    protected override void PeerChanged() => _peer?.LinesChanged();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ModelProperty)
        {
            _line = _index = _hoverLine = _hoverIndex = -1;
            _peer?.LinesChanged();
        }
    }

    TradePoint? PointAt(int line, int index)
    {
        var m = Model;
        return line >= 0 && line < m.Lines.Count && index >= 0 && index < m.Lines[line].Points.Count ? m.Lines[line].Points[index] : null;
    }

    static bool Drawn(TradePoint p) => p.HasY || p.HasY2;

    /// <summary>The plot inside the axes, or null when the control is too small (or NaN) to draw one.</summary>
    internal static Rect? PlotIn(Size size, bool second)
    {
        if (!Draw.AtLeast(size.Width, 160) || !Draw.AtLeast(size.Height, 110)) return null;
        double left = 56, right = second ? 56 : 16, top = 30, bottom = 44;
        return new Rect(left, top, size.Width - left - right, size.Height - top - bottom);
    }

    sealed record Frame(Rect Plot, double X0, double X1, double Y0, double YS, double Z0, double ZS)
    {
        public double Px(double v) => Plot.Left + TradeGeometry.At(v, X0, X1) * Plot.Width;
        public double Py(double v, int axis) => axis == 2
            ? Plot.Bottom - TradeGeometry.At(v, Z0, Z0 + ZS * TradeGeometry.Rows) * Plot.Height
            : Plot.Bottom - TradeGeometry.At(v, Y0, Y0 + YS * TradeGeometry.Rows) * Plot.Height;
    }

    Frame? FrameOf(Size size)
    {
        var m = Model;
        if (PlotIn(size, m.HasY2) is not { } plot) return null;
        var (x0, x1) = TradeGeometry.XRange(m);
        var (y0, ys) = TradeGeometry.YAxis(m, 1);
        var (z0, zs) = m.HasY2 ? TradeGeometry.YAxis(m, 2) : (0, 1);
        return new Frame(plot, x0, x1, y0, ys, z0, zs);
    }

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        var m = Model;
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (FrameOf(Bounds.Size) is not { } f || m.Lines.Count == 0)
        {
            // an empty chart still takes focus: show it
            if (IsFocused) ctx.DrawRectangle(null, new Pen(Palette.Brush(p.Text), 2), Bounds.Deflate(1).WithX(1).WithY(1), 4, 4);
            return;
        }
        var plot = f.Plot;
        var gridPen = new Pen(Palette.Brush(p.Grid), 1);
        var faint = Palette.Brush(p.TextFaint);
        var muted = Palette.Brush(p.TextMuted);

        for (int i = 0; i <= TradeGeometry.Rows; i++)
        {
            double gy = Math.Round(plot.Bottom - i * plot.Height / TradeGeometry.Rows) + 0.5;
            ctx.DrawLine(gridPen, new(plot.Left, gy), new(plot.Right, gy));
            var t = Draw.Text(Draw.Tick(f.Y0 + i * f.YS, f.YS), FontFamily, 10.5, faint);
            ctx.DrawText(t, new(plot.Left - 8 - t.Width, gy - t.Height / 2));
            if (m.HasY2)
            {
                var t2 = Draw.Text(Draw.Tick(f.Z0 + i * f.ZS, f.ZS), FontFamily, 10.5, faint);
                ctx.DrawText(t2, new(plot.Right + 8, gy - t2.Height / 2));
            }
        }
        var (x0, x1) = (f.X0, f.X1);
        double xStep = Draw.NiceStep(x1 - x0, Math.Max(3, (int)(plot.Width / 80)));
        foreach (double v in Draw.Ticks(x0, x1, xStep, 1e-9, 64))
        {
            var t = Draw.Text(Draw.Tick(v, xStep), FontFamily, 10.5, faint);
            ctx.DrawText(t, new(Draw.Within(f.Px(v) - t.Width / 2, plot.Left - 8, plot.Right - t.Width + 8), plot.Bottom + 6));
        }
        var xAxis = Draw.Text(Join(m.XName, m.XUnit), FontFamily, 11, muted);
        ctx.DrawText(xAxis, new(plot.Left + plot.Width / 2 - xAxis.Width / 2, plot.Bottom + 22));
        var yAxis = Draw.Text(Join(m.YName, m.YUnit) + (m.HasY2 ? "  —" : ""), FontFamily, 11, muted);
        ctx.DrawText(yAxis, new(Draw.Within(plot.Left - 48, 0, Math.Max(0, Bounds.Width - yAxis.Width)), 6));
        if (m.HasY2)
        {
            var zAxis = Draw.Text("- - " + Join(m.Y2Name, m.Y2Unit), FontFamily, 11, muted);
            ctx.DrawText(zAxis, new(Math.Max(plot.Left + yAxis.Width, plot.Right + 48 - zAxis.Width), 6));
        }

        // past the ceiling, shaded under everything; the line itself on top of the lines
        double ceilingY = double.NaN;
        if (m.HasCeiling)
        {
            ceilingY = Math.Round(f.Py(m.Ceiling, m.CeilingAxis)) + 0.5;
            if (ceilingY > plot.Top) ctx.FillRectangle(Palette.Brush(TradeGeometry.Wash(p)), new Rect(plot.Left, plot.Top, plot.Width, ceilingY - plot.Top));
        }

        for (int li = 0; li < m.Lines.Count; li++)
        {
            var s = m.Lines[li];
            var (color, marker) = TradeGeometry.Ink(p, s.Ink);
            DrawSeries(ctx, f, s, 1, color, marker, p, dashed: false);
            if (m.HasY2) DrawSeries(ctx, f, s, 2, s.Ink2 is { } i2 ? TradeGeometry.Ink(p, i2).Color : color, marker, p, dashed: true);
        }

        if (m.HasCeiling)
        {
            ctx.DrawLine(new ImmutablePen(new ImmutableSolidColorBrush(p.Danger), 1.4, new ImmutableDashStyle([5, 4], 0)),
                new(plot.Left, ceilingY), new(plot.Right, ceilingY));
            if (m.CeilingLabel.Length > 0)
            {
                var t = Draw.Text(m.CeilingLabel, FontFamily, 10.5, Palette.Brush(p.Danger), FontWeight.Medium);
                double ty = ceilingY - t.Height - 3 < plot.Top ? ceilingY + 3 : ceilingY - t.Height - 3;
                ctx.DrawText(t, new(Draw.Within(plot.Right - t.Width - 6, plot.Left, plot.Right - t.Width), ty));
            }
        }

        // the keyboard's point and the hovered one, then the readout
        foreach (var (line, index, keys) in new[] { (_line, _index, true), (_hoverLine, _hoverIndex, false) })
        {
            if (PointAt(line, index) is not { } pt || !Drawn(pt)) continue;
            if (!keys && line == _line && index == _index && IsFocused) continue;
            if (keys && !IsFocused) continue;
            var (color, _) = TradeGeometry.Ink(p, m.Lines[line].Ink);
            double x = f.Px(pt.X);
            ctx.DrawLine(new Pen(Palette.Brush(Palette.Mix(p.Text, keys ? 0.5 : 0.22)), 1), new(Math.Round(x) + 0.5, plot.Top), new(Math.Round(x) + 0.5, plot.Bottom));
            foreach (var (v, axis) in new[] { (pt.Y, 1), (pt.Y2, 2) })
            {
                if (!double.IsFinite(v) || axis == 2 && !m.HasY2) continue;
                var at = new Point(x, f.Py(v, axis));
                if (keys) ctx.DrawEllipse(null, new Pen(Palette.Brush(p.Text), 2), at, 9, 9);
                else ctx.DrawEllipse(Palette.Brush(Palette.Mix(color, 0.25)), null, at, 9, 9);
            }
        }
        var (rl, ri) = _hoverLine >= 0 ? (_hoverLine, _hoverIndex) : IsFocused ? (_line, _index) : (-1, -1);
        if (PointAt(rl, ri) is { } shown && Drawn(shown)) Readout(ctx, f, m.Lines[rl], shown, p);
    }

    static string Join(string name, string unit) => name.Length > 0 && unit.Length > 0 ? $"{name} · {unit}" : name + unit;

    static void DrawSeries(DrawingContext ctx, Frame f, TradeSeries s, int axis, Color color, TradeMarker marker, Palette p, bool dashed)
    {
        var pts = s.Points;
        double Y(TradePoint pt) => axis == 2 ? pt.Y2 : pt.Y;
        var dash = dashed ? new ImmutableDashStyle([4, 3], 0) : null;
        var full = new ImmutablePen(new ImmutableSolidColorBrush(color), 2, dash, PenLineCap.Round, PenLineJoin.Round);
        // past the ceiling: the line dotted in its full colour (dimmed, it fell under 3:1 in light)
        var past = new ImmutablePen(new ImmutableSolidColorBrush(color), 2, new ImmutableDashStyle([0.01, 2.6], 0), PenLineCap.Round, PenLineJoin.Round);
        for (int i = 1; i < pts.Count; i++)
        {
            var a = pts[i - 1];
            var b = pts[i];
            if (!double.IsFinite(Y(a)) || !double.IsFinite(Y(b))) continue;
            ctx.DrawLine(a.Past || b.Past ? past : full, new(f.Px(a.X), f.Py(Y(a), axis)), new(f.Px(b.X), f.Py(Y(b), axis)));
        }
        double r = pts.Count > 30 ? 2.6 : 3.6;
        foreach (var pt in pts)
        {
            if (!double.IsFinite(Y(pt))) continue;
            var at = new Point(f.Px(pt.X), f.Py(Y(pt), axis));
            // past the ceiling: hollow and crossed, edge in the full colour; on the second axis always hollow, so the two read apart
            bool hollow = pt.Past || dashed;
            IBrush? fill = hollow ? Palette.Brush(p.Surface) : Palette.Brush(color);
            var edge = new Pen(Palette.Brush(color), 1.5);
            Marker(ctx, at, r, marker, fill, edge);
            if (pt.Past)
            {
                double k = r * 0.8;
                ctx.DrawLine(edge, new(at.X - k, at.Y - k), new(at.X + k, at.Y + k));
                ctx.DrawLine(edge, new(at.X - k, at.Y + k), new(at.X + k, at.Y - k));
            }
        }
    }

    internal static void Marker(DrawingContext ctx, Point at, double r, TradeMarker marker, IBrush? fill, IPen? edge)
    {
        if (marker == TradeMarker.Circle) { ctx.DrawEllipse(fill, edge, at, r, r); return; }
        var shape = TradeGeometry.Shape(marker);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new(at.X + shape[0].X * r, at.Y + shape[0].Y * r), true);
            for (int i = 1; i < shape.Count; i++) c.LineTo(new(at.X + shape[i].X * r, at.Y + shape[i].Y * r));
            c.EndFigure(true);
        }
        ctx.DrawGeometry(fill, edge, g);
    }

    void Readout(DrawingContext ctx, Frame f, TradeSeries s, TradePoint pt, Palette p)
    {
        var plot = f.Plot;
        var lines = pt.Readout.Split('\n');
        var (color, _) = TradeGeometry.Ink(p, s.Ink);
        var texts = lines.Select((l, i) => i == 0
            ? Draw.Text(l, FontFamily, 12, Palette.Brush(p.Text), FontWeight.SemiBold)
            : Draw.Text(l, FontFamily, 11, Palette.Brush(i == lines.Length - 1 ? p.TextFaint : p.TextMuted))).ToList();
        double w = texts.Max(t => t.Width) + 30, h = texts.Sum(t => t.Height + 2) + 14;
        double x = f.Px(pt.X), bx = x + 14 + w > plot.Right ? x - 14 - w : x + 14, by = plot.Top + 6;
        bx = Draw.Within(bx, 0, Math.Max(0, Bounds.Width - w));
        ctx.DrawRectangle(Palette.Brush(p.Raised), new Pen(Palette.Brush(p.BorderStrong), 1), new RoundedRect(new Rect(bx, by, w, h), 8),
            BoxShadows.Parse($"0 6 18 0 {p.Shadow}"));
        Marker(ctx, new(bx + 13, by + 7 + texts[0].Height / 2), 3.6, TradeGeometry.Ink(p, s.Ink).Marker, Palette.Brush(color), new Pen(Palette.Brush(color), 1.5));
        double y = by + 7;
        foreach (var t in texts) { ctx.DrawText(t, new(bx + 22, y)); y += t.Height + 2; }
    }

    // ── pointer and keys ─────────────────────────────────────────────────────────────────────────────────────────

    (int Line, int Index) Nearest(Point at)
    {
        if (FrameOf(Bounds.Size) is not { } f) return (-1, -1);
        var m = Model;
        if (at.X < f.Plot.Left - 12 || at.X > f.Plot.Right + 12) return (-1, -1);
        (int, int) best = (-1, -1);
        double bestD = 24 * 24;
        for (int li = 0; li < m.Lines.Count; li++)
            for (int i = 0; i < m.Lines[li].Points.Count; i++)
            {
                var pt = m.Lines[li].Points[i];
                foreach (var (v, axis) in new[] { (pt.Y, 1), (pt.Y2, 2) })
                {
                    if (!double.IsFinite(v) || axis == 2 && !m.HasY2) continue;
                    double dx = f.Px(pt.X) - at.X, dy = f.Py(v, axis) - at.Y, d = dx * dx + dy * dy;
                    if (d < bestD) { bestD = d; best = (li, i); }
                }
            }
        return best;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var (l, i) = Nearest(e.GetPosition(this));
        if (l == _hoverLine && i == _hoverIndex) return;
        (_hoverLine, _hoverIndex) = (l, i);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hoverLine = _hoverIndex = -1;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var (l, i) = Nearest(e.GetPosition(this));
        if (l >= 0) Choose(l, i);
        Focus();
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        if (_line < 0) ChooseFirst(0);
        InvalidateVisual();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e) { base.OnLostFocus(e); InvalidateVisual(); }

    /// <summary>Moves to the first drawn point of a line at or after <paramref name="line"/>; false when there is none.</summary>
    bool ChooseFirst(int line)
    {
        var m = Model;
        for (int l = Math.Max(0, line); l < m.Lines.Count; l++)
        {
            int i = Next(l, -1, 1);
            if (i >= 0) { Choose(l, i); return true; }
        }
        return false;
    }

    int Next(int line, int from, int step)
    {
        var pts = Model.Lines[line].Points;
        for (int i = from + step; i >= 0 && i < pts.Count; i += step)
            if (Drawn(pts[i])) return i;
        return -1;
    }

    /// <summary>The drawn point of a line closest in charge to <paramref name="x"/>.</summary>
    int Closest(int line, double x)
    {
        var pts = Model.Lines[line].Points;
        int best = -1;
        for (int i = 0; i < pts.Count; i++)
            if (Drawn(pts[i]) && (best < 0 || Math.Abs(pts[i].X - x) < Math.Abs(pts[best].X - x))) best = i;
        return best;
    }

    /// <summary>Puts the keyboard on a point (also the screen reader's way in).</summary>
    internal bool Choose(int line, int index)
    {
        if (PointAt(line, index) is not { } pt || !Drawn(pt)) return false;
        (_line, _index) = (line, index);
        InvalidateVisual();
        _peer?.ChosenChanged();
        return true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var m = Model;
        if (e.Handled || m.Lines.Count == 0) return;
        if (PointAt(_line, _index) is not { } now) { if (ChooseFirst(0)) e.Handled = true; return; }
        int to = -1, toLine = _line;
        switch (e.Key)
        {
            case Key.Left: to = Next(_line, _index, -1); break;
            case Key.Right: to = Next(_line, _index, 1); break;
            case Key.Home: to = Next(_line, -1, 1); break;
            case Key.End: to = Next(_line, m.Lines[_line].Points.Count, -1); break;
            case Key.Up or Key.Down:
                int d = e.Key == Key.Up ? -1 : 1;
                for (int l = _line + d; l >= 0 && l < m.Lines.Count; l += d)
                {
                    int i = Closest(l, now.X);
                    if (i >= 0) { toLine = l; to = i; break; }
                }
                break;
            case Key.Escape:
                if (_hoverLine >= 0) { _hoverLine = _hoverIndex = -1; InvalidateVisual(); e.Handled = true; }
                return;
            default: return;
        }
        if (to >= 0) Choose(toLine, to);
        e.Handled = true;   // at an end the keys stay on the chart, as the heat grid's
    }

    /// <summary>Shows the readout of a point as if hovered (screenshots).</summary>
    internal void Probe(int line, int index) { (_hoverLine, _hoverIndex) = (line, index); InvalidateVisual(); }
}

/// <summary>A legend's sample of a trade-off line: the same colour and marker the chart draws it with.</summary>
public sealed class TradeSwatch : Control
{
    public static readonly StyledProperty<int> InkProperty = AvaloniaProperty.Register<TradeSwatch, int>(nameof(Ink));

    static TradeSwatch()
    {
        AffectsRender<TradeSwatch>(InkProperty);
        // a picture beside its label: the label is what a screen reader says
        AutomationProperties.AccessibilityViewProperty.OverrideDefaultValue<TradeSwatch>(AccessibilityView.Raw);
    }

    public TradeSwatch()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        Width = 26;
        Height = 12;
    }

    public int Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        var size = Bounds.Size;
        if (!Draw.AtLeast(size.Width, 4) || !Draw.AtLeast(size.Height, 4)) return;
        var (color, marker) = TradeGeometry.Ink(Palette.Of(this), Ink);
        double y = Math.Round(size.Height / 2) + 0.5;
        ctx.DrawLine(new Pen(Palette.Brush(color), 2), new(0, y), new(size.Width, y));
        TradeoffChart.Marker(ctx, new(size.Width / 2, y), 3.6, marker, Palette.Brush(color), new Pen(Palette.Brush(color), 1.5));
    }
}

/// <summary>What a screen reader sees of a <see cref="TradeoffChart"/>: a list whose items are its lines, each named by its
/// <see cref="TradeSeries.Spoken"/> text. The chart's own name ends with the point the arrow keys are on, so moving is heard.</summary>
internal sealed class TradeChartPeer(TradeoffChart owner) : ControlAutomationPeer(owner)
{
    readonly TradeoffChart _chart = owner;
    List<TradeLinePeer> _lines = [];
    TradeChartModel? _for;
    string? _name;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;
    protected override bool IsContentElementCore() => true;
    protected override bool IsControlElementCore() => true;
    // The chart's words, built from its model, after any help text set on it.
    protected override string? GetHelpTextCore() => DrawnChart.Help(base.GetHelpTextCore(), _chart.Table);

    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore() =>
        _chart.TablePanel != null ? base.GetChildrenCore() : Lines();

    protected override string? GetNameCore()
    {
        string? own = base.GetNameCore();
        string point = _chart.ChosenReadout.Replace('\n', ' ');
        if (point.Length == 0) return own;
        return string.IsNullOrEmpty(own) ? point : $"{own}. {point}";
    }

    IReadOnlyList<AutomationPeer> Lines()
    {
        if (!ReferenceEquals(_for, _chart.Model))
        {
            var model = _for = _chart.Model;
            _lines = Enumerable.Range(0, model.Lines.Count).Select(i => new TradeLinePeer(_chart, this, i, model)).ToList();
        }
        return _lines;
    }

    internal void LinesChanged()
    {
        InvalidateChildren();
        NameChanged();
    }

    internal void ChosenChanged() => NameChanged();

    void NameChanged()
    {
        string? now = GetName();
        if (now == _name) return;
        RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, _name, now);
        _name = now;
    }
}

/// <summary>One line of a <see cref="TradeoffChart"/> as a screen reader sees it, for the model it was made for: once the
/// chart shows another run, a peer the reader still holds names nothing and cannot be focused.</summary>
internal sealed class TradeLinePeer(TradeoffChart chart, TradeChartPeer parent, int index, TradeChartModel model) : UnrealizedElementAutomationPeer
{
    bool Live => ReferenceEquals(chart.Model, model) && index < model.Lines.Count;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;
    protected override string GetNameCore() => Live ? model.Lines[index].Spoken : "";
    protected override string? GetHelpTextCore() => null;
    protected override string? GetAcceleratorKeyCore() => null;
    protected override string? GetAccessKeyCore() => null;
    protected override string? GetAutomationIdCore() => null;
    protected override AutomationPeer? GetLabeledByCore() => null;
    protected override AutomationPeer GetParentCore() => parent;
    protected override bool IsContentElementCore() => true;
    protected override bool IsControlElementCore() => true;
    protected override bool IsEnabledCore() => Live && chart.IsEffectivelyEnabled;
    protected override bool IsKeyboardFocusableCore() => Live && chart.IsEffectivelyEnabled;
    protected override bool HasKeyboardFocusCore() => chart.IsFocused && chart.Chosen.Line == index;
    protected override string GetClassNameCore() => "TradeLine";
    protected override bool IsOffscreenCore() => !chart.IsEffectivelyVisible;
    protected override Rect GetBoundingRectangleCore() => Live ? parent.GetBoundingRectangle() : default;

    protected override void SetFocusCore()
    {
        if (!Live) return;
        var pts = model.Lines[index].Points;
        for (int i = 0; i < pts.Count; i++)
            if ((pts[i].HasY || pts[i].HasY2) && chart.Choose(index, i)) { chart.Focus(); return; }
    }
}
