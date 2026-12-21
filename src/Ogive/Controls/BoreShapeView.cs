using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;
using Grt.Core;
using Ogive.Design;
using Ogive.Features.Bore;

namespace Ogive.Controls;

/// <summary>The bore seen from the muzzle, for the cross-section calculator. Angles are true; grooves and lands are
/// drawn a fixed share of the radius deep, since the real depth (about 1 %) would not show.</summary>
public sealed class BoreShapeView : Control
{
    public static readonly StyledProperty<BorePicture?> PictureProperty =
        AvaloniaProperty.Register<BoreShapeView, BorePicture?>(nameof(Picture));

    static BoreShapeView() => AffectsRender<BoreShapeView>(PictureProperty);

    public BorePicture? Picture { get => GetValue(PictureProperty); set => SetValue(PictureProperty, value); }

    protected override AutomationPeer OnCreateAutomationPeer() => new DrawnPeer(this, AutomationControlType.Image);

    /// <summary>The drawn depth of grooves and lands, as a share of the bore radius.</summary>
    public const double Depth = 0.14;

    /// <summary>The bore's radius at <paramref name="theta"/> (radians) for a groove radius of 1. Groove 0 is
    /// centred at 0 and the lands lie between the grooves; without grooves it is the plain circle.</summary>
    public static double Radius(BorePicture p, double theta)
    {
        if (p.N < 1) return 1;
        double pitch = 2 * Math.PI / p.N;
        double t = theta - pitch * Math.Floor(theta / pitch);
        double fromGroove = Math.Min(t, pitch - t);
        switch (p.Shape)
        {
            case BoreShape.Standard:
                return fromGroove <= p.B / p.F ? 1 : 1 - Depth;          // half the groove's angle is b / F radians
            case BoreShape.PolygonalRound:
                double landHalf = (Math.PI * p.F - p.N * p.B) / p.N / p.F;
                double d = Math.Abs(fromGroove - pitch / 2) / landHalf;   // 0 at the land's middle, 1 at its edge
                return d >= 1 ? 1 : 1 - Depth * Math.Sqrt(1 - d * d);
            default:
                return p.N < 3 ? 1 : Math.Cos(Math.PI / p.N) / Math.Cos(t - Math.PI / p.N);
        }
    }

    public override void Render(DrawingContext ctx)
    {
        var pal = Palette.Of(this);
        double outer = Math.Min(Bounds.Width, Bounds.Height) / 2 - 1, r = outer * 0.74;
        if (outer <= 4) return;
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        // the barrel's steel, then the bore cut out of it
        ctx.DrawEllipse(new SolidColorBrush(pal.Raised), new Pen(new SolidColorBrush(pal.BorderStrong), 1), c, outer, outer);
        if (Picture is not { } p) return;
        var g = new StreamGeometry();
        using (var s = g.Open())
        {
            const int steps = 720;
            for (int i = 0; i < steps; i++)
            {
                double th = 2 * Math.PI * i / steps, rr = r * Radius(p, th);
                var pt = new Point(c.X + rr * Math.Sin(th), c.Y - rr * Math.Cos(th));   // groove 0 at the top
                if (i == 0) s.BeginFigure(pt, true); else s.LineTo(pt);
            }
            s.EndFigure(true);
        }
        ctx.DrawGeometry(new SolidColorBrush(pal.Bg), new Pen(new SolidColorBrush(pal.Accent), 1.8, lineJoin: PenLineJoin.Round), g);
        if (p.N >= 1)   // the land circle, faint, to read the depth against
            ctx.DrawEllipse(null, new Pen(new SolidColorBrush(pal.Grid), 1, new DashStyle([3, 3], 0)), c, r * (1 - Depth), r * (1 - Depth));
    }
}
