using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Ogive.Controls;

/// <summary>A short dashed or dotted line for a legend: along its longer side, through its middle. A
/// <c>Line</c> with <c>StrokeDashArray</c> made a new pen at every theme change, and each pen's dashes listened to the
/// line's dash list for good (one more listener and pen kept per change). This draws with an immutable pen made at
/// render time, which listens to nothing.</summary>
public sealed class DashedLine : Control
{
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<DashedLine, IBrush?>(nameof(Stroke));
    public static readonly StyledProperty<double> StrokeThicknessProperty = AvaloniaProperty.Register<DashedLine, double>(nameof(StrokeThickness), 1);
    /// <summary>Dash and gap lengths in units of the thickness, as in <c>StrokeDashArray</c>: "1,2".</summary>
    public static readonly StyledProperty<string> DashesProperty = AvaloniaProperty.Register<DashedLine, string>(nameof(Dashes), "1,2");
    public static readonly StyledProperty<PenLineCap> StrokeLineCapProperty = AvaloniaProperty.Register<DashedLine, PenLineCap>(nameof(StrokeLineCap));

    static DashedLine() => AffectsRender<DashedLine>(StrokeProperty, StrokeThicknessProperty, DashesProperty, StrokeLineCapProperty);

    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double StrokeThickness { get => GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }
    public string Dashes { get => GetValue(DashesProperty); set => SetValue(DashesProperty, value); }
    public PenLineCap StrokeLineCap { get => GetValue(StrokeLineCapProperty); set => SetValue(StrokeLineCapProperty, value); }

    /// <summary>The dash lengths, read with the invariant culture.</summary>
    public static double[] Parse(string dashes) => dashes.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries)
        .Select(d => double.Parse(d, System.Globalization.CultureInfo.InvariantCulture)).ToArray();

    public override void Render(DrawingContext ctx)
    {
        if (Stroke is not { } stroke || StrokeThickness <= 0) return;
        var size = Bounds.Size;
        var pen = new ImmutablePen(stroke.ToImmutable(), StrokeThickness, new ImmutableDashStyle(Parse(Dashes), 0), StrokeLineCap);
        if (size.Width >= size.Height) ctx.DrawLine(pen, new Point(0, size.Height / 2), new Point(size.Width, size.Height / 2));
        else ctx.DrawLine(pen, new Point(size.Width / 2, 0), new Point(size.Width / 2, size.Height));
    }
}
