using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>The tour's scrim: the whole window dimmed except one rounded hole around what the step is about.</summary>
public sealed class Spotlight : Control
{
    public static readonly StyledProperty<Rect> HoleProperty = AvaloniaProperty.Register<Spotlight, Rect>(nameof(Hole));

    static Spotlight() => AffectsRender<Spotlight>(HoleProperty);

    public Spotlight() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    /// <summary>What stays lit, in this control's own coordinates; empty dims everything.</summary>
    public Rect Hole { get => GetValue(HoleProperty); set => SetValue(HoleProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        var all = new Rect(Bounds.Size);
        var scrim = Palette.Brush(p.Scrim);
        if (Hole.Width < 2 || Hole.Height < 2) { ctx.FillRectangle(scrim, all); return; }
        var hole = new RectangleGeometry(Hole) { RadiusX = 10, RadiusY = 10 };
        ctx.DrawGeometry(scrim, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), hole));
        ctx.DrawGeometry(null, new Pen(Palette.Brush(p.Accent), 1.5), hole);
    }
}
