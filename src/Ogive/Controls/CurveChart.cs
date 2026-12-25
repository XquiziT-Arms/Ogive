using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>The colour of a chart's own curve. <see cref="Accent"/> is the brass of the pressure curve on a chart of any
/// quantity: Compare draws its first load so on both charts, so the legend has one colour for it.</summary>
public enum ChartTone { Pressure, Velocity, Burn, Accent }

/// <summary>How a curve is stroked. Compare gives each place its own (<see cref="CurveChart.LineFor"/>), and the legend
/// names it with the same word (YourData.Compare.Solid, .Dashed, .Dotted, .DashDot).</summary>
public enum LineStyle { Solid, Dashed, Dotted, DashDot }

/// <summary>A moment worth pointing at on a curve (peak pressure, all burnt): a dotted line at x with a short label.</summary>
public sealed record ChartMark(double X, string Label);

public sealed record ChartOverlay(string Name, double[] X, double[] Y, int ColorIndex)
{
    /// <summary>The colour index of the other model's curve: a neutral dotted line, not one of the pin colours.</summary>
    public const int Other = -1;
    /// <summary>The place whose line style the overlay is stroked with (<see cref="CurveChart.DashFor"/>): Compare's
    /// place of the load; 1, a dashed line, for a pinned variant.</summary>
    public int Slot { get; init; } = 1;
}

/// <summary>What a <see cref="CurveChart"/> shows, already in display units.</summary>
public sealed record ChartModel(double[] X, double[] Y, ChartTone Tone, string XUnit, string YUnit)
{
    public double? Limit { get; init; }
    public string LimitLabel { get; init; } = Loc.T("Canvas.Limit");
    /// <summary>Gordon's zone from 25 % to 15 % under the limit, shaded under the curve; null without a limit.</summary>
    public PressureZone? Zone => PressureZone.Of(Limit);
    /// <summary>The load's shot-start (initial) pressure, in the chart's unit: where the pressure colours begin (ten
    /// times it, at most Pmax −30 %).</summary>
    public double? ShotStart { get; init; }
    /// <summary>The pressure colours and dashed lines behind the curve; null without a limit.</summary>
    public PressureBands? Bands => PressureBands.Of(Limit, ShotStart);
    public IReadOnlyList<ChartOverlay> Overlays { get; init; } = [];
    public int XDecimals { get; init; } = 2;
    public int YDecimals { get; init; }
    public bool MarkPeak { get; init; }
    public IReadOnlyList<ChartMark> Marks { get; init; } = [];
    /// <summary>A fixed top of the y axis (100 for a percentage); otherwise it follows the data.</summary>
    public double? YMax { get; init; }
    public static readonly ChartModel Empty = new([], [], ChartTone.Pressure, "", "");
}

/// <summary>One smooth curve over a quiet grid: area fill, optional limit line, dashed overlays for pinned variants,
/// a crosshair with a readout under the pointer. A new model is eased in from the one on screen, so scrubbing an input
/// makes the curve move rather than jump.</summary>
public sealed partial class CurveChart : DrawnChart
{
    const int N = 180;
    public static readonly StyledProperty<ChartModel> ModelProperty =
        AvaloniaProperty.Register<CurveChart, ChartModel>(nameof(Model), ChartModel.Empty);
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<CurveChart>();

    /// <summary>True while an input is being dragged: the curve the drag started from stays behind as a faint
    /// ghost, and fades once the drag ends. Nothing is kept with motion off.</summary>
    public static readonly StyledProperty<bool> ScrubbingProperty = AvaloniaProperty.Register<CurveChart, bool>(nameof(Scrubbing));

    readonly Tween _tween, _ghostFade;
    Shape _from = Shape.None, _to = Shape.None, _now = Shape.None;
    Shape? _ghost;
    double _ghostAlpha;
    Point? _pointer;

    sealed record Shape(double[] X, double[] Y, double XMax, double YMax)
    {
        public static readonly Shape None = new([], [], 1, 1);
        public bool IsEmpty => X.Length == 0;
    }

    public CurveChart()
    {
        _tween = new(t =>
        {
            _now = Blend(_from, _to, t);
            InvalidateVisual();
        });
        _ghostFade = new(t =>
        {
            _ghostAlpha = 1 - t;
            if (t >= 1 && _ghost != null)
            {
                // the axis stops holding room for the ghost
                _ghost = null;
                _from = _now;
                _to = Target(Model);
                _tween.Start(Tokens.Fast);
            }
            InvalidateVisual();
        });
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
    }

    public bool Scrubbing { get => GetValue(ScrubbingProperty); set => SetValue(ScrubbingProperty, value); }
    /// <summary>For tests and screenshots: whether the ghost of the drag's first curve is on screen.</summary>
    public bool HasGhost => _ghost != null;

    public ChartModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ScrubbingProperty)
        {
            if (Scrubbing)
            {
                if (!Tokens.Motion || _to.IsEmpty) return;
                _ghost = _to;
                _ghostAlpha = 1;
                InvalidateVisual();
            }
            else if (_ghost != null) _ghostFade.Start(Tokens.Slow);
            return;
        }
        if (change.Property != ModelProperty) return;
        var target = Target(Model);
        // while the ghost shows, the axes keep room for it: the old curve stays where it was drawn
        if (_ghost is { } ghost && !target.IsEmpty)
            target = target with { XMax = Math.Max(target.XMax, ghost.XMax), YMax = Math.Max(target.YMax, ghost.YMax) };
        else if (target.IsEmpty) _ghost = null;
        bool first = _now.IsEmpty || target.IsEmpty;
        _from = first ? Rise(target) : _now;
        _to = target;
        _tween.Start(first ? Tokens.Slow : Tokens.Fast);
    }

    // ── shapes ───────────────────────────────────────────────────────────────────────────────────────────────

    static Shape Target(ChartModel m)
    {
        // fewer values than times, or an end that is not a number, has no curve to draw (Y.Max threw
        // on an empty Y, and a non-finite axis end hung the tick loops)
        if (m.X.Length < 2 || m.Y.Length < m.X.Length || !double.IsFinite(m.X[0]) || !double.IsFinite(m.X[^1])) return Shape.None;
        var (x, y) = Resample(m.X, m.Y, N);
        double xMax = m.X[^1], yMax = m.Y.Max();
        foreach (var o in m.Overlays)
        {
            if (!Drawable(o)) continue;
            if (double.IsFinite(o.X[^1])) xMax = Math.Max(xMax, o.X[^1]);
            if (o.Y.Max() is var oy && double.IsFinite(oy)) yMax = Math.Max(yMax, oy);
        }
        if (m.Limit is { } limit && double.IsFinite(limit)) yMax = Math.Max(yMax, limit);
        double top = m.YMax ?? Top(yMax);
        // a flat or broken curve still gets an axis to stand on, never one of 0 (Py divided by it)
        return new(x, y, xMax > 0 && double.IsFinite(xMax) ? xMax : 1, top > 0 && double.IsFinite(top) ? top : 1);
    }

    /// <summary>The line style of a place: the first solid, then dashed, dotted and dash-dot (a fifth place would begin
    /// again at dashed). One source for the drawing and the legend's words.</summary>
    public static LineStyle LineFor(int slot) => slot <= 0 ? LineStyle.Solid : (LineStyle)(1 + (slot - 1) % 3);

    /// <summary>The dash pattern of a place's line, in pen widths as Avalonia's <see cref="DashStyle"/> takes it; null for
    /// the solid line.</summary>
    public static double[]? DashFor(int slot) => LineFor(slot) switch
    {
        LineStyle.Dashed => [4, 3],
        LineStyle.Dotted => [1, 1.8],
        LineStyle.DashDot => [5, 2, 1, 2],
        _ => null,
    };

    /// <summary>The colour a chart draws its own curve in.</summary>
    public static Color ToneColor(Palette p, ChartTone tone) => tone switch
    {
        ChartTone.Pressure or ChartTone.Accent => p.Accent, ChartTone.Velocity => p.Velocity, _ => p.Burn,
    };

    /// <summary>The tone name (Ui.Tone, the "tone-…" style) of text in a chart curve's colour: "accent" for the brass;
    /// the velocity and burn colours have no text tone.</summary>
    public static string? ToneName(ChartTone tone) => tone is ChartTone.Pressure or ChartTone.Accent ? "accent" : null;

    /// <summary>An overlay with at least two points and a value for each.</summary>
    static bool Drawable(ChartOverlay o) => o.X.Length >= 2 && o.Y.Length >= o.X.Length;

    /// <summary>The top of the value axis for a highest value: 6 % of air above it, on a half step of the labelled
    /// ticks, so the curve fills the plot (2,736 gives 3,000, not 4,000) and the labels stay round.</summary>
    public static double Top(double highest)
    {
        double want = highest * 1.06, half = Draw.NiceStep(want, 4) / 2;
        return Math.Ceiling(want / half - 1e-9) * half;
    }

    /// <summary>The first frame of a curve that grows up from the axis.</summary>
    static Shape Rise(Shape to) => to.IsEmpty ? to : new(to.X, new double[to.Y.Length], to.XMax, to.YMax);

    static Shape Blend(Shape a, Shape b, double t)
    {
        if (b.IsEmpty || t >= 1) return b;
        if (a.IsEmpty) return b;
        var x = new double[N];
        var y = new double[N];
        for (int i = 0; i < N; i++)
        {
            x[i] = Draw.Lerp(a.X[i], b.X[i], t);
            y[i] = Draw.Lerp(a.Y[i], b.Y[i], t);
        }
        return new(x, y, Draw.Lerp(a.XMax, b.XMax, t), Draw.Lerp(a.YMax, b.YMax, t));
    }

    /// <summary>The curve at n points evenly spaced along x (linear between the engine's own points).</summary>
    internal static (double[] X, double[] Y) Resample(double[] xs, double[] ys, int n)
    {
        var x = new double[n];
        var y = new double[n];
        double x0 = xs[0], x1 = xs[^1];
        int j = 0;
        for (int i = 0; i < n; i++)
        {
            double v = x0 + (x1 - x0) * i / (n - 1);
            while (j < xs.Length - 2 && xs[j + 1] < v) j++;
            double span = xs[j + 1] - xs[j], f = span > 0 ? Math.Clamp((v - xs[j]) / span, 0, 1) : 0;
            x[i] = v;
            y[i] = ys[j] + (ys[j + 1] - ys[j]) * f;
        }
        return (x, y);
    }

    // ── drawing ──────────────────────────────────────────────────────────────────────────────────────────────

    Rect Plot => new(LeftPad, 10, Math.Max(10, Bounds.Width - LeftPad - RightPad), Math.Max(10, Bounds.Height - 10 - 26));

    /// <summary>The Y axis's ticks and their labels for a shape (none for an empty one).</summary>
    List<(double V, string S, FormattedText T)> YLabels(Shape s, IBrush brush)
    {
        var labels = new List<(double, string, FormattedText)>();
        if (s.IsEmpty || !Draw.AtLeast(s.YMax, double.Epsilon)) return labels;
        double step = Draw.NiceStep(s.YMax, 4);
        foreach (double v in Draw.Ticks(0, s.YMax, step, step * 0.01, 32))
        {
            string text = Draw.Tick(v, step);
            labels.Add((v, text, Draw.Text(text, FontFamily, 10.5, brush)));
        }
        return labels;
    }

    /// <summary>Room on the left for the widest Y label, 8 px from the plot: the usual 46, more once a label is wider
    /// (a pressure axis up to "100,000" psi lost its first digit at a fixed 46).</summary>
    double LeftPad
    {
        get
        {
            var labels = YLabels(_now, Brushes.Transparent);
            return labels.Count == 0 ? 46 : Math.Max(46, Math.Ceiling(labels.Max(l => l.T.Width)) + 8 + 2);
        }
    }

    internal double PlotLeft => Plot.Left;

    /// <summary>Where each Y label starts, left to right in the control (tests: none may start left of 0).</summary>
    internal IReadOnlyList<(string Text, double Left)> YLabelLefts()
    {
        double left = Plot.Left;
        return YLabels(_now, Brushes.Transparent).Select(l => (l.S, left - 8 - l.T.Width)).ToList();
    }

    /// <summary>The words beside the dashed lines, lowest first; empty without a limit.</summary>
    List<string> LineLabels() => Model.Bands is null ? [] :
        [PressureBands.LineLabel(PressureBands.Low), PressureBands.LineLabel(PressureBands.High), Model.LimitLabel];

    /// <summary>Room on the right for the lines' words, outside the plot; the usual 14 without a limit or when the chart
    /// is too narrow to give it (then the words are left out).</summary>
    double RightPad
    {
        get
        {
            var labels = LineLabels();
            if (labels.Count == 0 || !Draw.AtLeast(Bounds.Width, 260)) return 14;
            double w = labels.Max(l => Draw.Text(l, FontFamily, 10.5, Brushes.Transparent, FontWeight.Medium).Width);
            return Math.Min(Bounds.Width * 0.3, w + 14);
        }
    }

    /// <summary>Where the lines' words go: each centred on its line, pushed apart so none overlaps the one below it,
    /// and kept between <paramref name="top"/> and <paramref name="bottom"/>. Lowest first in and out.</summary>
    internal static double[] LabelTops(IReadOnlyList<double> lineYs, double height, double top, double bottom)
    {
        var at = lineYs.Select(y => y - height / 2).ToArray();
        for (int i = 0; i < at.Length; i++)
        {
            if (i > 0) at[i] = Math.Min(at[i], at[i - 1] - height - 1);   // higher up the screen than the one below
            at[i] = Math.Min(at[i], bottom - height);
        }
        for (int i = at.Length - 1; i >= 0; i--)
        {
            at[i] = Math.Max(at[i], top);
            if (i < at.Length - 1) at[i] = Math.Max(at[i], at[i + 1] + height + 1);
        }
        return at;
    }

    /// <summary>Where each mark's label goes (marks left to right; x is the line, width the label's). A label sits to the
    /// right of its line, to the left at the plot's edge, or when the next line is so close that it would run behind
    /// this label; one that still meets an earlier label steps down a row (three rows at most).</summary>
    public static (double Left, int Row)[] PlaceMarkLabels(IReadOnlyList<(double X, double Width)> marks, double plotLeft, double plotRight)
    {
        var placed = new List<(int Row, double L, double R)>();
        var result = new (double Left, int Row)[marks.Count];
        for (int n = 0; n < marks.Count; n++)
        {
            var (mx, w) = marks[n];
            bool left = mx + 5 + w > plotRight;
            if (!left && n + 1 < marks.Count && marks[n + 1].X < mx + 5 + w + 3 && mx - 5 - w >= plotLeft) left = true;
            double lx = left ? mx - 5 - w : mx + 5;
            int row = 0;
            while (row < 2 && placed.Any(q => q.Row == row && lx - 3 < q.R + 6 && lx + w + 3 > q.L - 6)) row++;
            placed.Add((row, lx - 3, lx + w + 3));
            result[n] = (lx, row);
        }
        return result;
    }

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        var m = Model;
        var plot = Plot;
        var s = _now;
        // mid-layout: nothing sensible fits (written so a NaN or infinite size fails too)
        if (!Draw.AtLeast(Bounds.Width, 120) || !Draw.AtLeast(Bounds.Height, 80)) return;
        var faint = Palette.Brush(p.TextFaint);
        var gridPen = new Pen(Palette.Brush(p.Grid), 1);
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));   // the whole control takes the pointer
        if (s.IsEmpty)
        {
            for (int i = 0; i <= 4; i++)
            {
                double gy = Math.Round(plot.Bottom - plot.Height * i / 4) + 0.5;
                ctx.DrawLine(gridPen, new(plot.Left, gy), new(plot.Right, gy));
            }
            return;
        }
        double Px(double x) => plot.Left + x / s.XMax * plot.Width;
        double Py(double y) => plot.Bottom - y / s.YMax * plot.Height;

        // grid and axis labels
        foreach (var (v, _, t) in YLabels(s, faint))
        {
            double gy = Math.Round(Py(v)) + 0.5;
            ctx.DrawLine(gridPen, new(plot.Left, gy), new(plot.Right, gy));
            ctx.DrawText(t, new(plot.Left - 8 - t.Width, gy - t.Height / 2));
        }
        double xStep = Draw.NiceStep(s.XMax, Math.Max(3, (int)(plot.Width / 90)));
        foreach (double v in Draw.Ticks(0, s.XMax, xStep, xStep * 0.01, 64))
        {
            // the unit rides on the last tick ("1.0 ms"), not loose in a corner of the plot
            bool last = v + xStep > s.XMax + xStep * 0.01 && m.XUnit.Length > 0;
            var t = Draw.Text(last ? Draw.Tick(v, xStep) + " " + m.XUnit : Draw.Tick(v, xStep), FontFamily, 10.5, faint);
            double tx = Draw.Within(Px(v) - t.Width / 2, plot.Left, plot.Right - t.Width);
            ctx.DrawText(t, new(tx, plot.Bottom + 7));
        }

        // the burnt fraction is data, not a state: it does not borrow the "within the limit" green
        var tone = ToneColor(p, m.Tone);

        // the limit: the pressure colours behind the curves, dashed lines at Pmax −25 %, −15 % and the limit, their
        // words outside the plot on the right (no values)
        if (m.Bands is { } bands && bands.Limit <= s.YMax)
        {
            bands.Paint(ctx, plot, Py);
            var lines = bands.Lines;
            var pens = new[] { PressureBands.ZonePen(p), PressureBands.ZonePen(p), new Pen(Palette.Brush(Palette.Mix(p.Danger, 0.9)), 1.2, new DashStyle([5, 4], 0)) };
            for (int i = 0; i < lines.Count; i++)
            {
                double ly = Math.Round(Py(lines[i])) + 0.5;
                if (ly >= plot.Top && ly <= plot.Bottom) ctx.DrawLine(pens[i], new(plot.Left, ly), new(plot.Right, ly));
            }
            if (RightPad > 14)
            {
                var labels = LineLabels();
                var texts = labels.Select((l, i) => Draw.Text(l, FontFamily, 10.5, Palette.Brush(i == 2 ? p.Danger : p.TextMuted), FontWeight.Medium)).ToList();
                var tops = LabelTops(lines.Select(v => Py(v)).ToList(), texts[0].Height, plot.Top - 6, plot.Bottom);
                for (int i = 0; i < texts.Count; i++) ctx.DrawText(texts[i], new(plot.Right + 6, tops[i]));
            }
        }

        using (ctx.PushClip(new Rect(plot.Left - 1, plot.Top - 2, plot.Width + 2, plot.Height + 3)))
        {
            // pinned variants dashed; Compare's loads each in their place's line style
            foreach (var o in m.Overlays)
            {
                if (!Drawable(o)) continue;
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new(Px(o.X[0]), Py(o.Y[0])), false);
                    for (int i = 1; i < o.X.Length; i++) c.LineTo(new(Px(o.X[i]), Py(o.Y[i])));
                    c.EndFigure(false);
                }
                var dash = o.ColorIndex == ChartOverlay.Other ? new DashStyle([1, 2.4], 0) : DashFor(o.Slot) is { } d ? new DashStyle(d, 0) : null;
                ctx.DrawGeometry(null, new Pen(Palette.Brush(p.Pin(o.ColorIndex)), o.ColorIndex == ChartOverlay.Other ? 1.9 : 1.6, dash,
                    o.ColorIndex == ChartOverlay.Other ? PenLineCap.Round : PenLineCap.Flat, PenLineJoin.Round), g);
            }

            // where the drag started: one thin quiet line under the live curve
            if (_ghost is { IsEmpty: false } gh && _ghostAlpha > 0.01)
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new(Px(gh.X[0]), Py(gh.Y[0])), false);
                    for (int i = 1; i < gh.X.Length; i++) c.LineTo(new(Px(gh.X[i]), Py(gh.Y[i])));
                    c.EndFigure(false);
                }
                ctx.DrawGeometry(null, new Pen(Palette.Brush(Palette.Mix(p.Text, 0.3 * _ghostAlpha)), 1, lineJoin: PenLineJoin.Round), g);
            }

            // the curve: soft fill, a faint glow, the line
            var line = new StreamGeometry();
            var area = new StreamGeometry();
            using (var c = line.Open())
            using (var a = area.Open())
            {
                c.BeginFigure(new(Px(s.X[0]), Py(s.Y[0])), false);
                a.BeginFigure(new(Px(s.X[0]), plot.Bottom), true);
                a.LineTo(new(Px(s.X[0]), Py(s.Y[0])));
                for (int i = 1; i < s.X.Length; i++)
                {
                    var pt = new Point(Px(s.X[i]), Py(s.Y[i]));
                    c.LineTo(pt);
                    a.LineTo(pt);
                }
                a.LineTo(new(Px(s.X[^1]), plot.Bottom));
                c.EndFigure(false);
                a.EndFigure(true);
            }
            var fill = new LinearGradientBrush
            {
                StartPoint = new(0, plot.Top, RelativeUnit.Absolute), EndPoint = new(0, plot.Bottom, RelativeUnit.Absolute),
                GradientStops = { new(Palette.Mix(tone, 0.30), 0), new(Palette.Mix(tone, 0.02), 1) },
            };
            ctx.DrawGeometry(fill, null, area);
            ctx.DrawGeometry(null, new Pen(Palette.Brush(Palette.Mix(tone, 0.18)), 6, lineJoin: PenLineJoin.Round), line);
            ctx.DrawGeometry(null, new Pen(Palette.Brush(tone), 2.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);
        }

        // the marks: a dotted line, a dot on the curve, a label that steps down when the one before is in its way
        if (m.Marks.Count > 0 && !_tween.Running)
        {
            var markPen = new Pen(Palette.Brush(Palette.Mix(p.Text, 0.30)), 1, new DashStyle([2, 3], 0));
            var shown = m.Marks.Where(k => k.X >= s.X[0] && k.X <= s.X[^1]).OrderBy(k => k.X).ToList();
            // every line first, so none of them runs through another mark's label
            foreach (var mark in shown)
            {
                double mx = Math.Round(Px(mark.X)) + 0.5;
                ctx.DrawLine(markPen, new(mx, plot.Top), new(mx, plot.Bottom));
            }
            var labels = shown.Select(k => Draw.Text(k.Label, FontFamily, 10.5, Palette.Brush(p.TextMuted), FontWeight.Medium)).ToList();
            var put = PlaceMarkLabels(shown.Select((k, n) => (Math.Round(Px(k.X)) + 0.5, labels[n].Width)).ToList(), plot.Left, plot.Right);
            for (int n = 0; n < shown.Count; n++)
            {
                var mark = shown[n];
                int i = Math.Clamp((int)Math.Round((mark.X - s.X[0]) / (s.X[^1] - s.X[0]) * (N - 1)), 0, N - 1);
                var label = labels[n];
                double lx = put[n].Left, ly = plot.Top + 3 + put[n].Row * (label.Height + 2);
                ctx.DrawRectangle(Palette.Brush(p.Surface), null, new Rect(lx - 3, ly - 1, label.Width + 6, label.Height + 2), 3, 3);
                ctx.DrawText(label, new(lx, ly));
                ctx.DrawEllipse(Palette.Brush(p.Surface), new Pen(Palette.Brush(tone), 1.6), new Point(Px(s.X[i]), Py(s.Y[i])), 3, 3);
            }
        }

        // the peak
        if (m.MarkPeak)
        {
            int k = 0;
            for (int i = 1; i < s.Y.Length; i++) if (s.Y[i] > s.Y[k]) k = i;
            var pk = new Point(Px(s.X[k]), Py(s.Y[k]));
            ctx.DrawEllipse(Palette.Brush(Palette.Mix(tone, 0.25)), null, pk, 7, 7);
            ctx.DrawEllipse(Palette.Brush(p.Surface), new Pen(Palette.Brush(tone), 2), pk, 3.5, 3.5);
        }

        // the pointer: crosshair and readout
        if (_pointer is { } ptr && ptr.X >= plot.Left && ptr.X <= plot.Right && !_tween.Running)
        {
            double xv = (ptr.X - plot.Left) / plot.Width * s.XMax;
            if (xv <= s.X[^1])
            {
                int i = Math.Clamp((int)Math.Round((xv - s.X[0]) / (s.X[^1] - s.X[0]) * (N - 1)), 0, N - 1);
                var at = new Point(Px(s.X[i]), Py(s.Y[i]));
                ctx.DrawLine(new Pen(Palette.Brush(Palette.Mix(p.Text, 0.25)), 1), new(Math.Round(at.X) + 0.5, plot.Top), new(Math.Round(at.X) + 0.5, plot.Bottom));
                ctx.DrawEllipse(Palette.Brush(p.Surface), new Pen(Palette.Brush(tone), 2), at, 4, 4);
                var value = Draw.Text($"{Format(s.Y[i], m.YDecimals)} {m.YUnit}", FontFamily, 12, Palette.Brush(p.Text), FontWeight.SemiBold);
                var where = Draw.Text($"{Format(s.X[i], m.XDecimals)} {m.XUnit}", FontFamily, 11, Palette.Brush(p.TextMuted));
                double w = Math.Max(value.Width, where.Width) + 20, h = value.Height + where.Height + 14;
                double bx = at.X + 12 + w > plot.Right ? at.X - 12 - w : at.X + 12, by = Draw.Within(at.Y - h - 8, plot.Top, plot.Bottom - h);
                var box = new Rect(bx, by, w, h);
                ctx.DrawRectangle(Palette.Brush(p.Raised), new Pen(Palette.Brush(p.BorderStrong), 1), new RoundedRect(box, 8),
                    BoxShadows.Parse($"0 6 18 0 {p.Shadow}"));
                ctx.DrawText(value, new(bx + 10, by + 6));
                ctx.DrawText(where, new(bx + 10, by + 8 + value.Height));
            }
        }
    }

    static string Format(double v, int decimals) => v.ToString("N" + decimals, Ogive.Core.Loc.Culture);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _pointer = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointer = null;
        InvalidateVisual();
    }

    /// <summary>Shows the readout at a fraction of the width (screenshots).</summary>
    internal void Probe(double fraction)
    {
        var plot = Plot;
        _pointer = new(plot.Left + plot.Width * fraction, plot.Top + plot.Height / 2);
        InvalidateVisual();
    }
}
