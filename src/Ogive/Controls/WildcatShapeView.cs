using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;
using Ogive.Design;
using Ogive.Features.Wildcat;

namespace Ogive.Controls;

/// <summary>The parent case and the wildcat lying on one axis, head on the left, to one scale (the same
/// mm across and along). The parent is a dashed outline, the wildcat filled in the accent. The outlines are GMP's
/// cartridge drawing's (<see cref="Core.Wildcat.Outline"/>).</summary>
public sealed class WildcatShapeView : Control
{
    public static readonly StyledProperty<WildcatPicture?> PictureProperty =
        AvaloniaProperty.Register<WildcatShapeView, WildcatPicture?>(nameof(Picture));

    static WildcatShapeView() => AffectsRender<WildcatShapeView>(PictureProperty);

    public WildcatPicture? Picture { get => GetValue(PictureProperty); set => SetValue(PictureProperty, value); }

    protected override AutomationPeer OnCreateAutomationPeer() => new DrawnPeer(this, AutomationControlType.Image);

    const double Pad = 10;

    public override void Render(DrawingContext ctx)
    {
        var pal = Palette.Of(this);
        ctx.DrawRectangle(new SolidColorBrush(pal.Raised), new Pen(new SolidColorBrush(pal.Border), 1), new Rect(Bounds.Size), 8, 8);
        if (Picture is not { } p) return;
        var all = p.Parent.Concat(p.Wildcat).SelectMany(x => x).ToList();
        if (all.Count == 0) return;
        double length = all.Max(q => q.Z), radius = all.Max(q => Math.Abs(q.R));
        if (!(length > 0 && radius > 0)) return;
        double k = Math.Min((Bounds.Width - 2 * Pad) / length, (Bounds.Height - 2 * Pad) / (2 * radius));
        if (!(k > 0)) return;
        double x0 = (Bounds.Width - k * length) / 2, yc = Bounds.Height / 2;
        Point At((double Z, double R) q) => new(x0 + k * q.Z, yc - k * q.R);

        ctx.DrawLine(new Pen(new SolidColorBrush(pal.Grid), 1, new DashStyle([6, 3, 1, 3], 0)), new Point(Pad, yc), new Point(Bounds.Width - Pad, yc));
        var fill = new SolidColorBrush(pal.AccentSoft);
        var line = new Pen(new SolidColorBrush(pal.Accent), 1.6, lineJoin: PenLineJoin.Round);
        foreach (var part in p.Wildcat) ctx.DrawGeometry(fill, line, Polygon(part.Select(At)));
        var dashed = new Pen(new SolidColorBrush(pal.TextMuted), 1.2, new DashStyle([4, 3], 0), lineJoin: PenLineJoin.Round);
        foreach (var part in p.Parent) ctx.DrawGeometry(null, dashed, Polygon(part.Select(At)));
    }

    static StreamGeometry Polygon(IEnumerable<Point> points)
    {
        var g = new StreamGeometry();
        using var s = g.Open();
        bool first = true;
        foreach (var pt in points)
        {
            if (first) { s.BeginFigure(pt, true); first = false; }
            else s.LineTo(pt);
        }
        if (!first) s.EndFigure(true);
        return g;
    }
}
