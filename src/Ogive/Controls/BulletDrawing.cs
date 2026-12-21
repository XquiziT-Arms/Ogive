using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Ogive.Core;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>The bullet drawn to scale (<see cref="BulletShape"/>), side on with the tip to the right:
/// the outline, the bearing surface shaded, the comparator datum where the base to ogive ends, and the length marks below.
/// Colours from the palette (both themes).</summary>
public sealed class BulletDrawing : Control
{
    public static readonly StyledProperty<BulletOutline?> OutlineProperty = AvaloniaProperty.Register<BulletDrawing, BulletOutline?>(nameof(Outline));
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<BulletDrawing>();

    static BulletDrawing() => AffectsRender<BulletDrawing>(OutlineProperty);

    public BulletDrawing() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public BulletOutline? Outline { get => GetValue(OutlineProperty); set => SetValue(OutlineProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    protected override AutomationPeer OnCreateAutomationPeer() => new DrawnPeer(this, AutomationControlType.Image);

    const double RowHeight = 24;

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Outline is not { } o) return;
        var text = Palette.Brush(p.TextMuted);
        var dia = o.DiameterLabel.Length > 0 ? Draw.Text(o.DiameterLabel, FontFamily, 12, text) : null;
        double padLeft = 12 + (dia?.Width ?? 0) + 10, padRight = 16, padTop = 10, padBottom = 10 + o.Rows * RowHeight;
        double aw = Bounds.Width - padLeft - padRight, ah = Bounds.Height - padTop - padBottom;
        if (aw <= 4 || ah <= 4 || !(o.Length > 0) || !(o.Diameter > 0)) return;
        double s = Math.Min(aw / o.Length, ah / o.Diameter);
        double ox = padLeft + (aw - o.Length * s) / 2, oy = padTop + ah / 2;
        Point At(double x, double y) => new(ox + x * s, oy - y * s);

        // the bearing surface, shaded under the outline
        double r = o.Diameter / 2;
        ctx.FillRectangle(Palette.Brush(p.AccentSoft), new Rect(At(o.BearingFrom, r), At(o.BearingTo, -r)));
        var g = new StreamGeometry();
        using (var sg = g.Open())
        {
            sg.BeginFigure(At(o.Body[0].X, o.Body[0].Y), true);
            for (int i = 1; i < o.Body.Count; i++) sg.LineTo(At(o.Body[i].X, o.Body[i].Y));
            sg.EndFigure(true);
        }
        var line = new Pen(Palette.Brush(p.Accent), 1.8, lineJoin: PenLineJoin.Round);
        ctx.DrawGeometry(null, line, g);
        var faint = new Pen(Palette.Brush(p.TextFaint), 1);
        ctx.DrawLine(new Pen(Palette.Brush(p.TextFaint), 1, new DashStyle([4, 4], 0)), At(-o.Length * 0.02, 0), At(o.Length * 1.02, 0));
        if (o.DatumX is { } d)
        {
            var datum = new Pen(Palette.Brush(p.Velocity), 1.6);
            ctx.DrawLine(datum, At(d, o.DatumY + r * 0.25), At(d, -o.DatumY - r * 0.25));
        }
        if (dia != null)
        {
            var a = At(0, r);
            var b = At(0, -r);
            double x = a.X - 8;
            ctx.DrawLine(faint, new(x, a.Y), new(x, b.Y));
            ctx.DrawLine(faint, new(x - 3, a.Y), new(x + 3, a.Y));
            ctx.DrawLine(faint, new(x - 3, b.Y), new(x + 3, b.Y));
            ctx.DrawText(dia, new(x - 4 - dia.Width, (a.Y + b.Y) / 2 - dia.Height / 2));
        }
        double below = At(0, -r).Y + 8;
        foreach (var m in o.Dims)
        {
            double y = below + m.Row * RowHeight + 4;
            Point a = new(At(m.From, 0).X, y), b = new(At(m.To, 0).X, y);
            ctx.DrawLine(faint, a, b);
            ctx.DrawLine(faint, new(a.X, y - 4), new(a.X, y + 4));
            ctx.DrawLine(faint, new(b.X, y - 4), new(b.X, y + 4));
            var t = Draw.Text(m.Label, FontFamily, 12, text);
            double tx = Math.Clamp((a.X + b.X) / 2 - t.Width / 2, 0, Math.Max(0, Bounds.Width - t.Width));
            ctx.DrawText(t, new(tx, y + 3));
        }
    }
}
