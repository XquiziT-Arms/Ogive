using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>One of Ogive's line icons (<see cref="Icons"/>), drawn in the text colour around it.</summary>
public sealed class Icon : Control
{
    public static readonly StyledProperty<string> KindProperty = AvaloniaProperty.Register<Icon, string>(nameof(Kind), "info");
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<Icon>();
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<Icon, double>(nameof(Size), 16);
    public static readonly StyledProperty<double> StrokeProperty = AvaloniaProperty.Register<Icon, double>(nameof(Stroke), 1.6);

    static Icon()
    {
        AffectsRender<Icon>(KindProperty, ForegroundProperty, StrokeProperty);
        AffectsMeasure<Icon>(SizeProperty);
    }

    public string Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public double Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    public override void Render(DrawingContext ctx)
    {
        double s = Math.Min(Bounds.Width, Bounds.Height) / 24;
        if (s <= 0 || Foreground == null) return;
        var pen = new Pen(Foreground, Stroke, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        using (ctx.PushTransform(Matrix.CreateScale(s, s)))
            ctx.DrawGeometry(null, pen, Icons.Get(Kind));
    }
}

/// <summary>The Ogive mark: the arch in the accent, the curve in the text colour.</summary>
public sealed class LogoMark : Control
{
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<LogoMark, double>(nameof(Size), 22);
    static readonly Geometry Arch = Geometry.Parse(Icons.MarkArch), Curve = Geometry.Parse(Icons.MarkCurve);

    static LogoMark() => AffectsMeasure<LogoMark>(SizeProperty);

    public LogoMark()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        _draw = new Tween(t => { _drawn = t; InvalidateVisual(); });
    }

    readonly Tween _draw;
    double _drawn = 1;

    /// <summary>Draws the mark once, stroke by stroke (the About page); with motion off it is simply there.</summary>
    public void DrawOnce() => _draw.Start(TimeSpan.FromMilliseconds(900));

    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        double s = Math.Min(Bounds.Width, Bounds.Height) / 24;
        using (ctx.PushTransform(Matrix.CreateScale(s, s)))
        {
            // while it draws itself: the arch first, then the curve; a dash as long as the part of the path that is there
            double arch = Math.Clamp(_drawn / 0.7, 0, 1), curve = Math.Clamp((_drawn - 0.5) / 0.5, 0, 1);
            DashStyle? Part(double t, double length, double width) => t >= 1 ? null : new DashStyle([length * t / width, length * 2 / width], 0);
            if (curve > 0)
                ctx.DrawGeometry(null, new Pen(Palette.Brush(Palette.Mix(p.Accent, 0.6)), 1.5, Part(curve, 14, 1.5), PenLineCap.Round), Curve);   // one brass mark, as on the app icon
            if (arch > 0)
                ctx.DrawGeometry(null, new Pen(Palette.Brush(p.Accent), 2.2, Part(arch, 42, 2.2), PenLineCap.Round, PenLineJoin.Round), Arch);
        }
    }
}
