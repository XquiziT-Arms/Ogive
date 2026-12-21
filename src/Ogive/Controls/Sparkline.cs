using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>A small curve without axes: a load's pressure trace on its library card.</summary>
public sealed class Sparkline : Control
{
    protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new DrawnPeer(this, Avalonia.Automation.Peers.AutomationControlType.Image);

    public static readonly StyledProperty<double[]?> ValuesProperty = AvaloniaProperty.Register<Sparkline, double[]?>(nameof(Values));

    static Sparkline() => AffectsRender<Sparkline>(ValuesProperty);
    public Sparkline() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public double[]? Values { get => GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        var v = Values;
        var p = Palette.Of(this);
        double w = Bounds.Width, h = Bounds.Height;
        if (!Draw.AtLeast(w, 3) || !Draw.AtLeast(h, 6)) return;   // a NaN or tiny size
        double top = v is { Length: > 0 } ? v.Where(double.IsFinite).DefaultIfEmpty(0).Max() : 0;   // NaN and infinity are left out
        if (v == null || v.Length < 2 || top <= 0)
        {
            ctx.DrawLine(new Pen(Palette.Brush(p.Border), 1.5, new DashStyle([3, 3], 0)), new(0, h - 2), new(w, h - 2));
            return;
        }
        double max = top;
        Point At(int i) => new(1 + (w - 2) * i / (v.Length - 1), h - 2 - (h - 5) * (double.IsFinite(v[i]) ? Math.Max(0, v[i]) : 0) / max);
        var line = new StreamGeometry();
        var area = new StreamGeometry();
        using (var c = line.Open())
        using (var a = area.Open())
        {
            c.BeginFigure(At(0), false);
            a.BeginFigure(new(1, h), true);
            a.LineTo(At(0));
            for (int i = 1; i < v.Length; i++) { c.LineTo(At(i)); a.LineTo(At(i)); }
            a.LineTo(new(w - 1, h));
            c.EndFigure(false);
            a.EndFigure(true);
        }
        ctx.DrawGeometry(new LinearGradientBrush
        {
            StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(0, 1, RelativeUnit.Relative),
            GradientStops = { new(Palette.Mix(p.Pressure, 0.28), 0), new(Palette.Mix(p.Pressure, 0), 1) },
        }, null, area);
        ctx.DrawGeometry(null, new Pen(Palette.Brush(p.Pressure), 1.6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);
    }
}
