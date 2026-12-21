using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>One row of the sensitivity chart: two bars from a centre line, what a step up of the input does (solid)
/// and what a step down does (outlined). A neutral pair, never the pressure or velocity colour or a state colour: it
/// shows a size, not a verdict.</summary>
public sealed class SenseBar : Control
{
    protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new DrawnPeer(this, Avalonia.Automation.Peers.AutomationControlType.Image);

    public static readonly StyledProperty<double> UpProperty = AvaloniaProperty.Register<SenseBar, double>(nameof(Up));
    public static readonly StyledProperty<double> DownProperty = AvaloniaProperty.Register<SenseBar, double>(nameof(Down));
    /// <summary>The value that fills half the width.</summary>
    public static readonly StyledProperty<double> ScaleProperty = AvaloniaProperty.Register<SenseBar, double>(nameof(Scale), 1);

    static SenseBar() => AffectsRender<SenseBar>(UpProperty, DownProperty, ScaleProperty);

    public SenseBar()
    {
        Height = 14;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public double Up { get => GetValue(UpProperty); set => SetValue(UpProperty, value); }
    public double Down { get => GetValue(DownProperty); set => SetValue(DownProperty, value); }
    public double Scale { get => GetValue(ScaleProperty); set => SetValue(ScaleProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        double w = Bounds.Width, h = Bounds.Height, mid = Math.Round(w / 2) + 0.5, half = w / 2 - 1;
        if (w <= 4 || !(Scale > 0)) return;
        void Bar(double value, Color fill, Color? edge, double top, double height)
        {
            double length = Math.Clamp(Math.Abs(value) / Scale, 0, 1) * half;
            if (length < 0.5) return;
            var box = new Rect(value > 0 ? mid : mid - length, top, length, height);
            if (edge is { } e) box = box.Deflate(0.5);
            ctx.DrawRectangle(Palette.Brush(fill), edge is { } c ? new Pen(Palette.Brush(c), 1) : null, box, 2, 2);
        }
        Bar(Down, p.SenseDownFill, p.SenseDown, 1, h / 2 - 1.5);
        Bar(Up, p.SenseUp, null, h / 2 + 0.5, h / 2 - 1.5);
        ctx.DrawLine(new Pen(Palette.Brush(p.BorderStrong), 1), new Point(mid, 0), new Point(mid, h));
    }
}
