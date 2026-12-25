using Avalonia;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Grt.Core;
using Ogive.Core;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>A shot on the shot chart in display units; null where nothing was measured (0 is not plotted).</summary>
public sealed record ShotDot(double? Velocity, double? Pressure, bool Excluded);

/// <summary>One charge (session) on the shot chart: its position in the sheet, name, mass in display units (0 when none)
/// with that mass as text, and its shots in order.</summary>
public sealed record ShotSeries(int Index, string Name, double Mass, string MassText, IReadOnlyList<ShotDot> Shots)
{
    /// <summary>The average of the shots not left out that have the value; null when none has.</summary>
    public double? Average(Func<ShotDot, double?> value)
    {
        var v = Shots.Where(s => !s.Excluded).Select(value).OfType<double>().ToList();
        return v.Count == 0 ? null : v.Average();
    }

    /// <summary>The shots its line joins, in shot order: a left-out or unmeasured shot is stepped over. Empty under two.</summary>
    public IReadOnlyList<(int Shot, double Value)> Line(Func<ShotDot, double?> value)
    {
        var points = Shots.Select((s, k) => (s, k)).Where(t => !t.s.Excluded && value(t.s) != null)
            .Select(t => (t.k, value(t.s)!.Value)).ToList();
        return points.Count > 1 ? points : [];
    }
}

/// <summary>An axis of the shot chart over display values, with the steps of GMP's Measurement chart: round numbers
/// with room beyond the data.</summary>
public sealed record ShotAxis(double Min, double Max, double Step)
{
    public static ShotAxis? Velocity(IEnumerable<double> values, UnitDef unit) => Around(values, unit.Symbol == "ft/s" ? 50 : 5, 12);
    public static ShotAxis? Pressure(IEnumerable<double> values, UnitDef unit) => Around(values, unit.Symbol == "psi" ? 5000 : 250, 10);

    static ShotAxis? Around(IEnumerable<double> values, double stepBase, int cells)
    {
        if (Range(values) is not var (lo, hi)) return null;
        double step = Multiple(stepBase, hi - lo, cells);
        return new(Math.Max(0, step * Math.Floor(lo / step) - step), step * Math.Floor(hi / step) + 2 * step, step);
    }

    /// <summary>Charge mass: at least half a step beyond the values, and one step more each side with several charges.</summary>
    public static ShotAxis? Masses(IEnumerable<double> values, UnitDef unit, int charges)
    {
        if (Range(values) is not var (lo, hi)) return null;
        double span = hi - lo;
        double stepBase = unit.Symbol == "grain"
            ? span < 0.5 - 1e-9 ? 0.05 : span < 2.5 - 1e-9 ? 0.1 : 0.25
            : span < 0.05 - 1e-9 ? 0.001 : span < 0.15 - 1e-9 ? 0.005 : 0.015;
        double step = Multiple(stepBase, span, 10);
        double min = step * Math.Floor((lo - step / 2) / step + 1e-9), max = step * Math.Ceiling((hi + step / 2) / step - 1e-9);
        if (charges > 1) { min -= step; max += step; }
        return new(Math.Max(0, min), max, step);
    }

    /// <summary>Shot numbers 1 … n, with a whole shot of room before the first and after the last.</summary>
    public static ShotAxis Shots(int n)
    {
        double raw = n / 8.0, mag = Math.Pow(10, Math.Floor(Math.Log10(raw))), m = raw / mag;
        return new(0, n + 1, Math.Max(1, (m <= 1 ? 1 : m <= 2 ? 2 : m <= 5 ? 5 : 10) * mag));
    }

    static double Multiple(double stepBase, double span, int cells) => stepBase * Math.Max(1, Math.Ceiling(span / (stepBase * cells) - 1e-9));

    static (double Lo, double Hi)? Range(IEnumerable<double> values)
    {
        var v = values.Where(double.IsFinite).ToList();
        return v.Count == 0 ? null : (v.Min(), v.Max());
    }

    public IEnumerable<double> Ticks() => Draw.Ticks(Min, Max, Step, Step * 1e-9, 100);

    /// <summary>A value's place between <paramref name="from"/> (at Min) and <paramref name="to"/> (at Max).</summary>
    public double Map(double v, double from, double to) => from + (v - Min) / (Max - Min) * (to - from);

    /// <summary>A tick's number with as many decimals as the step needs.</summary>
    public string Label(double v)
    {
        int d = 0;
        while (d < 6 && Math.Abs(Step * Math.Pow(10, d) - Math.Round(Step * Math.Pow(10, d))) > 1e-6) d++;
        return v.ToString("F" + d, Loc.Culture);
    }
}

/// <summary>What a <see cref="ShotChart"/> shows. <see cref="Focus"/> is the position of the one charge shown by itself
/// (x = shot number, flat average lines), or -1 for all charges side by side at their mass. The velocity and pressure
/// axes span all the charges either way, so they stay put from charge to charge.</summary>
public sealed record ShotChartModel(IReadOnlyList<ShotSeries> Series, int Focus, string MassUnit, string VelocityUnit, string PressureUnit)
{
    public ShotAxis? X { get; init; }
    public ShotAxis? Velocity { get; init; }
    public ShotAxis? Pressure { get; init; }
    public static readonly ShotChartModel Empty = new([], -1, "", "", "");

    /// <summary>The charge shown by itself, or null.</summary>
    public ShotSeries? Focused => Focus < 0 ? null : Series.FirstOrDefault(s => s.Index == Focus);

    /// <summary>The text of an average line's box: "2,867.8 ft/s".</summary>
    public string AverageText(double value, bool pressure) =>
        value.ToString("N1", Loc.Culture) + " " + (pressure ? PressureUnit : VelocityUnit);

    public static ShotChartModel Of(IReadOnlyList<Charge> charges, int focus, UnitDef mass, UnitDef velocity, UnitDef pressure)
    {
        var all = charges.Select((c, i) => new ShotSeries(i, Measurements.ChargeName(c, i), c.MassKg > 0 ? mass.FromBase(c.MassKg) : 0,
            c.MassKg > 0 ? mass.FromBase(c.MassKg).ToString(mass.Symbol == "grain" ? "0.00" : "0.000", Loc.Culture) : "",
            c.ShotsInUse.Select(s => new ShotDot(s.VelocityMs > 0 ? velocity.FromBase(s.VelocityMs) : null,
                s.PressureBar > 0 ? pressure.FromBase(s.PressureBar) : null, s.Excluded)).ToList())).ToList();
        var one = focus >= 0 && focus < all.Count ? all[focus] : null;
        // side by side only a charge with a mass and a shot has a place
        var shown = one != null ? all : all.Where(s => s.Mass > 0 && s.Shots.Count > 0).ToList();
        var model = new ShotChartModel(shown, one != null ? focus : -1, Format.Label(mass), Format.Label(velocity), Format.Label(pressure))
        {
            Velocity = ShotAxis.Velocity(shown.SelectMany(s => s.Shots).Select(s => s.Velocity).OfType<double>(), velocity),
            Pressure = ShotAxis.Pressure(shown.SelectMany(s => s.Shots).Select(s => s.Pressure).OfType<double>(), pressure),
        };
        if (one != null)
            return model with
            {
                X = one.Shots.Count > 0 ? ShotAxis.Shots(one.Shots.Count) : null,
                // a charge without values of a quantity has no axis for it
                Velocity = one.Shots.Any(s => s.Velocity != null) ? model.Velocity : null,
                Pressure = one.Shots.Any(s => s.Pressure != null) ? model.Pressure : null,
            };
        return model with { X = ShotAxis.Masses(shown.Select(s => s.Mass), mass, shown.Count) };
    }
}

/// <summary>The measured shots themselves, like a chronograph session: each charge's shots joined by a line, the average
/// line, and in a charge's own view a box with the average's value at the line's end (velocity left, pressure right).
/// Velocity is drawn with dots, pressure with diamonds; a left-out shot is hollow.</summary>
public sealed partial class ShotChart : DrawnChart
{
    public static readonly StyledProperty<ShotChartModel> ModelProperty =
        AvaloniaProperty.Register<ShotChart, ShotChartModel>(nameof(Model), ShotChartModel.Empty);
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<ShotChart>();

    static ShotChart() => AffectsRender<ShotChart>(ModelProperty);

    public ShotChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
    }

    public ShotChartModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    /// <summary>The plot inside the axes, or null when the control is too small to draw one.</summary>
    internal static Rect? PlotIn(Size size, bool pressure)
    {
        if (!Draw.AtLeast(size.Width, 180) || !Draw.AtLeast(size.Height, 90)) return null;
        double right = pressure ? 66 : 18;
        return new Rect(58, 18, size.Width - 58 - right, size.Height - 18 - 40);
    }

    /// <summary>A charge's average box, centred on the line's end and kept inside the plot.</summary>
    internal static Rect BoxAt(Point end, Size text, Rect plot)
    {
        double w = text.Width + 12, h = text.Height + 6;
        return new(Draw.Within(end.X - w / 2, plot.Left, plot.Right - w), Draw.Within(end.Y - h / 2, plot.Top, plot.Bottom - h), w, h);
    }

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        var m = Model;
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (PlotIn(Bounds.Size, m.Pressure != null) is not { } plot) return;
        var gridPen = new Pen(Palette.Brush(p.Grid), 1);
        var faint = Palette.Brush(p.TextFaint);
        if (m.X is not { } x || (m.Velocity == null && m.Pressure == null)) return;

        // the velocity axis rules the grid; with pressure alone, its axis does
        var ruled = m.Velocity ?? m.Pressure!;
        foreach (double v in ruled.Ticks())
        {
            double gy = Math.Round(ruled.Map(v, plot.Bottom, plot.Top)) + 0.5;
            ctx.DrawLine(gridPen, new(plot.Left, gy), new(plot.Right, gy));
        }
        if (m.Velocity is { } va) Labels(va, p.Velocity, left: true);
        if (m.Pressure is { } pa) Labels(pa, p.Accent, left: false);

        void Labels(ShotAxis axis, Color tone, bool left)
        {
            double last = double.PositiveInfinity;
            foreach (double v in axis.Ticks())
            {
                double y = axis.Map(v, plot.Bottom, plot.Top);
                var t = Draw.Text(axis.Label(v), FontFamily, 10.5, Palette.Brush(Palette.Mix(tone, 0.9)));
                if (last - y < t.Height) continue;
                ctx.DrawText(t, new(left ? plot.Left - 8 - t.Width : plot.Right + 8, y - t.Height / 2));
                last = y;
            }
        }

        var one = m.Focused;
        double lastX = double.NegativeInfinity;
        foreach (double v in x.Ticks())
        {
            if (one != null && (v < 1 || v > one.Shots.Count)) continue;   // only real shot numbers
            var t = Draw.Text(x.Label(v), FontFamily, 10.5, faint);
            double tx = Draw.Within(x.Map(v, plot.Left, plot.Right) - t.Width / 2, plot.Left - 10, plot.Right - t.Width + 10);
            if (tx < lastX + 6) continue;
            ctx.DrawText(t, new(tx, plot.Bottom + 4));
            lastX = tx + t.Width;
        }
        var title = Draw.Text(one != null ? $"{one.Name} · {Loc.T("Measure.Chart.Shot")}" : $"{Loc.T("Ladder.Charge")} · {m.MassUnit}",
            FontFamily, 11, Palette.Brush(p.TextMuted));
        ctx.DrawText(title, new(Draw.Within(plot.Center.X - title.Width / 2, 0, Bounds.Width - title.Width), plot.Bottom + 20));

        if (one != null)
        {
            var labels = new List<(Point End, string Text, Color Tone)>();
            double Xs(int k) => x.Map(k + 1, plot.Left, plot.Right);
            double inset = plot.Width / (2 * (one.Shots.Count + 1));
            Charge(one, Xs);
            Flat(m.Velocity, s => s.Velocity, p.Velocity, false);
            Flat(m.Pressure, s => s.Pressure, p.Accent, true);
            void Flat(ShotAxis? axis, Func<ShotDot, double?> value, Color tone, bool pressure)
            {
                if (axis == null || one.Average(value) is not { } avg) return;
                double y = axis.Map(avg, plot.Bottom, plot.Top);
                Point from = new(plot.Left + inset, y), to = new(plot.Right - inset, y);
                ctx.DrawLine(Average(tone), from, to);
                labels.Add((pressure ? to : from, m.AverageText(avg, pressure), tone));
            }
            foreach (var (end, text, tone) in labels)
            {
                var t = Draw.Text(text, FontFamily, 11, Palette.Brush(p.Text), FontWeight.SemiBold);
                var box = BoxAt(end, new(t.Width, t.Height), plot);
                ctx.DrawRectangle(Palette.Brush(p.Surface), new Pen(Palette.Brush(tone), 1.5), box, 4, 4);
                ctx.DrawText(t, new(box.X + 6, box.Y + 3));
            }
            return;
        }

        // side by side: a charge's shots share a band of the width, narrower where neighbouring charges are closer
        double Xc(ShotSeries s) => x.Map(s.Mass, plot.Left, plot.Right);
        double band = 0.9 * plot.Width / (m.Series.Count + 1);
        var centres = m.Series.Select(Xc).Order().ToList();
        foreach (var gap in centres.Zip(centres.Skip(1), (a, b) => b - a).Where(g => g > 0.5)) band = Math.Min(band, 0.9 * gap);
        foreach (var s in m.Series)
        {
            double slot = band / s.Shots.Count;
            Charge(s, k => Xc(s) + (k - (s.Shots.Count - 1) / 2.0) * slot);
        }
        Through(m.Velocity, s => s.Velocity, p.Velocity);
        Through(m.Pressure, s => s.Pressure, p.Accent);
        void Through(ShotAxis? axis, Func<ShotDot, double?> value, Color tone)
        {
            if (axis == null) return;
            var points = m.Series.Select(s => (X: Xc(s), Y: s.Average(value))).Where(t => t.Y != null)
                .OrderBy(t => t.X).Select(t => new Point(t.X, axis.Map(t.Y!.Value, plot.Bottom, plot.Top))).ToList();
            var pen = Average(tone);
            for (int i = 1; i < points.Count; i++) ctx.DrawLine(pen, points[i - 1], points[i]);
        }

        static Pen Average(Color tone) => new(Palette.Brush(Palette.Mix(tone, 0.75)), 1.4, new DashStyle([6, 3, 1.5, 3], 0));

        void Charge(ShotSeries s, Func<int, double> at)
        {
            Trace(m.Velocity, d => d.Velocity, p.Velocity, false);
            Trace(m.Pressure, d => d.Pressure, p.Accent, true);
            void Trace(ShotAxis? axis, Func<ShotDot, double?> value, Color tone, bool diamond)
            {
                if (axis == null) return;
                var ink = new Pen(Palette.Brush(tone), 2);
                var line = s.Line(value);
                for (int i = 1; i < line.Count; i++)
                    ctx.DrawLine(ink, new(at(line[i - 1].Shot), axis.Map(line[i - 1].Value, plot.Bottom, plot.Top)),
                        new(at(line[i].Shot), axis.Map(line[i].Value, plot.Bottom, plot.Top)));
                for (int k = 0; k < s.Shots.Count; k++)
                {
                    if (value(s.Shots[k]) is not { } v) continue;
                    var c = new Point(at(k), axis.Map(v, plot.Bottom, plot.Top));
                    var fill = Palette.Brush(s.Shots[k].Excluded ? p.Surface : tone);
                    var edge = new Pen(Palette.Brush(tone), 1.5);
                    if (!diamond) { ctx.DrawEllipse(fill, edge, c, 3.5, 3.5); continue; }
                    var shape = new StreamGeometry();
                    using (var g = shape.Open())
                    {
                        g.BeginFigure(new(c.X, c.Y - 4.5), true);
                        g.LineTo(new(c.X + 4.5, c.Y)); g.LineTo(new(c.X, c.Y + 4.5)); g.LineTo(new(c.X - 4.5, c.Y));
                        g.EndFigure(true);
                    }
                    ctx.DrawGeometry(fill, edge, shape);
                }
            }
        }
    }
}
