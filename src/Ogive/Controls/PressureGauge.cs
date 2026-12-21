using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Ogive.Core;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>Peak pressure against the cartridge's limit, as a ring: the arc fills toward a mark at 100 %, with room
/// beyond it for a load that is over. The state is also told in words beside it; the colour only underlines it.</summary>
public sealed class PressureGauge : Control
{
    protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new ProgressPeer(this, () => Ratio, Span);

    /// <summary>The ring's full sweep stands for this many times the limit.</summary>
    public const double Span = 1.25;
    const double StartDeg = 135, SweepDeg = 270;

    public static readonly StyledProperty<double> RatioProperty = AvaloniaProperty.Register<PressureGauge, double>(nameof(Ratio));
    public static readonly StyledProperty<PressureLevel> LevelProperty = AvaloniaProperty.Register<PressureGauge, PressureLevel>(nameof(Level));
    public static readonly StyledProperty<double> ThicknessProperty = AvaloniaProperty.Register<PressureGauge, double>(nameof(Thickness), 10);

    readonly Tween _tween;
    double _from, _shown;

    static PressureGauge() => AffectsRender<PressureGauge>(LevelProperty, ThicknessProperty);

    public PressureGauge()
    {
        _tween = new(t => { _shown = Draw.Lerp(_from, double.IsFinite(Ratio) ? Ratio : 0, t); InvalidateVisual(); });
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public double Ratio { get => GetValue(RatioProperty); set => SetValue(RatioProperty, value); }
    public PressureLevel Level { get => GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public double Thickness { get => GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != RatioProperty) return;
        // a value that is not a number counts as 0, and so does a shown one that went NaN: the arc must not stay blank
        if (!double.IsFinite(_shown)) _shown = 0;
        _from = _shown;
        _tween.Start(Tokens.Base);
        if (Avalonia.Automation.Peers.ControlAutomationPeer.FromElement(this) is ProgressPeer peer)
            peer.Changed(change.GetOldValue<double>(), change.GetNewValue<double>());
    }

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        double size = Math.Min(Bounds.Width, Bounds.Height), th = Thickness, r = size / 2 - th / 2 - 2;
        if (r <= 0) return;
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        double Angle(double ratio) => StartDeg + SweepDeg * (double.IsFinite(ratio) ? Math.Clamp(ratio / Span, 0, 1) : 0);

        ctx.DrawGeometry(null, new Pen(Palette.Brush(p.Border), th, lineCap: PenLineCap.Round), Arc(c, r, Angle(0), Angle(Span)));
        if (Level != PressureLevel.Unknown)
        {
            // beyond the limit the track itself is marked
            ctx.DrawGeometry(null, new Pen(Palette.Brush(Palette.Mix(p.Danger, 0.35)), th, lineCap: PenLineCap.Round), Arc(c, r, Angle(1.03), Angle(Span)));
            var tone = Level switch { PressureLevel.Over => p.Danger, PressureLevel.Near => p.Warn, _ => p.Ok };
            if (double.IsFinite(_shown) && _shown > 0.004)
            {
                ctx.DrawGeometry(null, new Pen(Palette.Brush(Palette.Mix(tone, 0.22)), th + 8, lineCap: PenLineCap.Round), Arc(c, r, Angle(0), Angle(_shown)));
                ctx.DrawGeometry(null, new Pen(Palette.Brush(tone), th, lineCap: PenLineCap.Round), Arc(c, r, Angle(0), Angle(_shown)));
            }
            // the marks: 90 % (small) and the limit
            // the limit: a tick inside the stroke, never past it
            Mark(ctx, c, r, Angle(1), th * 0.5, new Pen(Palette.Brush(p.Text), 2));
        }
    }

    static void Mark(DrawingContext ctx, Point c, double r, double deg, double half, IPen pen)
    {
        double a = deg * Math.PI / 180;
        var dir = new Vector(Math.Cos(a), Math.Sin(a));
        ctx.DrawLine(pen, c + dir * (r - half), c + dir * (r + half));
    }

    static Geometry Arc(Point c, double r, double fromDeg, double toDeg)
    {
        Point At(double deg) => new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));
        var g = new StreamGeometry();
        using var s = g.Open();
        s.BeginFigure(At(fromDeg), false);
        // in two halves, so a sweep past 180° stays unambiguous
        double mid = (fromDeg + toDeg) / 2;
        s.ArcTo(At(mid), new Size(r, r), 0, false, SweepDirection.Clockwise);
        s.ArcTo(At(toDeg), new Size(r, r), 0, false, SweepDirection.Clockwise);
        s.EndFigure(false);
        return g;
    }
}
