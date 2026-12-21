using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;
using Ogive.Core;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>One chart data colour as the charts draw it, a short line in its style with its
/// marker in the middle, shown as it is or as a colour vision sees it (<see cref="ColourVision"/>).</summary>
public sealed class InkSwatch : Control
{
    public static readonly StyledProperty<int> IndexProperty = AvaloniaProperty.Register<InkSwatch, int>(nameof(Index));
    public static readonly StyledProperty<Vision> VisionProperty = AvaloniaProperty.Register<InkSwatch, Vision>(nameof(Vision));

    static InkSwatch() => AffectsRender<InkSwatch>(IndexProperty, VisionProperty);
    public InkSwatch() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public int Index { get => GetValue(IndexProperty); set => SetValue(IndexProperty, value); }
    public Vision Vision { get => GetValue(VisionProperty); set => SetValue(VisionProperty, value); }

    protected override AutomationPeer OnCreateAutomationPeer() => new DrawnPeer(this, AutomationControlType.Image);

    protected override Size MeasureOverride(Size availableSize) => new(72, 20);

    /// <summary>The colour drawn: the chart's colour, seen as <paramref name="v"/> sees it.</summary>
    public static Color Seen(Palette p, int index, Vision v)
    {
        var c = ChartInk.Color(p, index);
        var (r, g, b) = ColourVision.Simulate(c.R, c.G, c.B, v);
        return Color.FromRgb(r, g, b);
    }

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        double w = Bounds.Width, h = Bounds.Height;
        if (w < 8 || h < 8) return;
        var brush = new SolidColorBrush(Seen(p, Index, Vision));
        var pen = new Pen(brush, 2.4, ChartInk.Dash(Index), PenLineCap.Flat, PenLineJoin.Round);
        double y = h / 2;
        ctx.DrawLine(pen, new Point(2, y), new Point(w - 2, y));
        ChartInk.DrawMarker(ctx, new Point(w / 2, y), 4.2, Index, Palette.Brush(p.Surface), new Pen(brush, 1.8));
    }
}
