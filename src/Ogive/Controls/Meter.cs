using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>A thin bar for a share of a whole (case fill, powder burnt). Glides to a new value.</summary>
public sealed class Meter : Control
{
    protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new ProgressPeer(this, () => Value, 1);

    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<Meter, double>(nameof(Value));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<Meter, IBrush?>(nameof(Fill));

    double _from, _shown;
    readonly Tween _tween;

    static Meter() => AffectsRender<Meter>(FillProperty);

    public Meter()
    {
        Height = 4;
        _tween = new(t => { _shown = Draw.Lerp(_from, double.IsFinite(Value) ? Value : 0, t); InvalidateVisual(); });
    }

    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ValueProperty) return;
        if (!double.IsFinite(_shown)) _shown = 0;   // a value that is not a number counts as 0
        _from = _shown;
        _tween.Start(Tokens.Base);
        if (Avalonia.Automation.Peers.ControlAutomationPeer.FromElement(this) is ProgressPeer peer)
            peer.Changed(change.GetOldValue<double>(), change.GetNewValue<double>());
    }

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        double w = Bounds.Width, h = Bounds.Height, r = h / 2;
        ctx.DrawRectangle(Palette.Brush(p.Hover), null, new Rect(0, 0, w, h), r, r);
        double v = double.IsFinite(_shown) ? Math.Clamp(_shown, 0, 1) : 0;
        if (v > 0) ctx.DrawRectangle(Fill ?? Palette.Brush(p.TextMuted), null, new Rect(0, 0, Math.Max(h, w * v), h), r, r);
    }
}
