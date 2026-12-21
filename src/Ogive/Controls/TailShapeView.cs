using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Ogive.Core;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>The rear of the bullet for the tail assistant: the outline, a hollow base's cavity and the A, B and L
/// dimension lines, redrawn as the boxes change. Colours come from the palette (both themes); the shape is true to the
/// sizes (<see cref="TailShape"/>), the nose is only hinted.</summary>
public sealed class TailShapeView : Control
{
    public static readonly StyledProperty<TailPicture?> PictureProperty = AvaloniaProperty.Register<TailShapeView, TailPicture?>(nameof(Picture));
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<TailShapeView>();

    static TailShapeView() => AffectsRender<TailShapeView>(PictureProperty);

    public TailShapeView() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public TailPicture? Picture { get => GetValue(PictureProperty); set => SetValue(PictureProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    protected override AutomationPeer OnCreateAutomationPeer() => new DrawnPeer(this, AutomationControlType.Image);

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Picture is not { } pic) return;
        var dr = pic.Drawing;
        const double padX = 26, padTop = 8, padBottom = 22;   // room for the letters
        double aw = Bounds.Width - 2 * padX, ah = Bounds.Height - padTop - padBottom;
        if (aw <= 4 || ah <= 4 || !(dr.Width > 0) || !(dr.Height > 0)) return;
        double s = Math.Min(aw / dr.Width, ah / dr.Height);
        double ox = padX + (aw - dr.Width * s) / 2 - dr.MinX * s, oy = padTop + (ah - dr.Height * s) / 2 + dr.MaxY * s;
        Point At(TailPoint t) => new(ox + t.X * s, oy - t.Y * s);

        var line = new Pen(Palette.Brush(p.Accent), 1.8, lineJoin: PenLineJoin.Round);
        var body = Poly(dr.Body, At);
        ctx.DrawGeometry(Palette.Brush(p.Raised), line, body);
        if (dr.Cavity is { } cav) ctx.DrawGeometry(Palette.Brush(p.Bg), line, Poly(cav, At));

        var mark = new Pen(Palette.Brush(p.TextFaint), 1);
        var text = Palette.Brush(p.TextMuted);
        foreach (var m in dr.Marks)
        {
            Point a = At(m.From), b = At(m.To);
            ctx.DrawLine(mark, a, b);
            bool horizontal = Math.Abs(a.Y - b.Y) < 0.5;
            if (horizontal)
            {
                ctx.DrawLine(mark, new(a.X, a.Y - 4), new(a.X, a.Y + 4));
                ctx.DrawLine(mark, new(b.X, b.Y - 4), new(b.X, b.Y + 4));
            }
            else
            {
                ctx.DrawLine(mark, new(a.X - 4, a.Y), new(a.X + 4, a.Y));
                ctx.DrawLine(mark, new(b.X - 4, b.Y), new(b.X + 4, b.Y));
            }
            var t = Draw.Text(m.Letter, FontFamily, 12, text, FontWeight.SemiBold);
            Point mid = new((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            ctx.DrawText(t, horizontal
                ? new(mid.X - t.Width / 2, m.From.Y < 0 ? mid.Y + 5 : mid.Y - 6 - t.Height)
                : new(mid.X + 7, mid.Y - t.Height / 2));
        }
    }

    static StreamGeometry Poly(IReadOnlyList<TailPoint> pts, Func<TailPoint, Point> at)
    {
        var g = new StreamGeometry();
        using var s = g.Open();
        s.BeginFigure(at(pts[0]), true);
        for (int i = 1; i < pts.Count; i++) s.LineTo(at(pts[i]));
        s.EndFigure(true);
        return g;
    }
}
