using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>The charge as a track you drag. The track shows where the load comes near the pressure limit and where
/// it goes over (hatched, with a mark), so the safe room is seen before the thumb gets there.</summary>
public sealed class ChargeSlider : Control
{
    protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new ChargeSliderPeer(this);

    public static readonly StyledProperty<double> MinimumProperty = AvaloniaProperty.Register<ChargeSlider, double>(nameof(Minimum));
    public static readonly StyledProperty<double> MaximumProperty = AvaloniaProperty.Register<ChargeSlider, double>(nameof(Maximum), 1);
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<ChargeSlider, double>(nameof(Value));
    public static readonly StyledProperty<double> NearAtProperty = AvaloniaProperty.Register<ChargeSlider, double>(nameof(NearAt), double.NaN);
    public static readonly StyledProperty<double> LimitAtProperty = AvaloniaProperty.Register<ChargeSlider, double>(nameof(LimitAt), double.NaN);
    /// <summary>The zones are from before the last change of the load and are being worked out again: drawn faint.</summary>
    public static readonly StyledProperty<bool> StaleProperty = AvaloniaProperty.Register<ChargeSlider, bool>(nameof(Stale));
    public static readonly StyledProperty<double> TickStepProperty = AvaloniaProperty.Register<ChargeSlider, double>(nameof(TickStep), 1);
    public static readonly StyledProperty<string> LimitLabelProperty = AvaloniaProperty.Register<ChargeSlider, string>(nameof(LimitLabel), "MAX");
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<ChargeSlider>();

    public static readonly StyledProperty<System.Windows.Input.ICommand?> RequestedCommandProperty =
        AvaloniaProperty.Register<ChargeSlider, System.Windows.Input.ICommand?>(nameof(RequestedCommand));
    /// <summary>The unit written after the value a screen reader hears.</summary>
    public static readonly StyledProperty<string> UnitLabelProperty = AvaloniaProperty.Register<ChargeSlider, string>(nameof(UnitLabel), "");

    bool _dragging;

    static ChargeSlider() => AffectsRender<ChargeSlider>(IsEnabledProperty, MinimumProperty, MaximumProperty, ValueProperty, NearAtProperty,
        LimitAtProperty, TickStepProperty, LimitLabelProperty, StaleProperty);

    public ChargeSlider()
    {
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    /// <summary>All in the display unit of the charge.</summary>
    public double Minimum { get => GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double NearAt { get => GetValue(NearAtProperty); set => SetValue(NearAtProperty, value); }
    public double LimitAt { get => GetValue(LimitAtProperty); set => SetValue(LimitAtProperty, value); }
    public bool Stale { get => GetValue(StaleProperty); set => SetValue(StaleProperty, value); }
    public double TickStep { get => GetValue(TickStepProperty); set => SetValue(TickStepProperty, value); }
    public string LimitLabel { get => GetValue(LimitLabelProperty); set => SetValue(LimitLabelProperty, value); }
    /// <summary>Like <see cref="Requested"/>, for a template that binds a command (the value is the parameter).</summary>
    public System.Windows.Input.ICommand? RequestedCommand { get => GetValue(RequestedCommandProperty); set => SetValue(RequestedCommandProperty, value); }
    public string UnitLabel { get => GetValue(UnitLabelProperty); set => SetValue(UnitLabelProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    /// <summary>The user asks for this value (drag, click, keys).</summary>
    public event Action<double>? Requested;
    public event Action? DragStarted, DragEnded;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty && Avalonia.Automation.Peers.ControlAutomationPeer.FromElement(this) is ChargeSliderPeer peer)
            peer.Changed(change.GetOldValue<double>(), change.GetNewValue<double>());
    }

    /// <summary>The one way a request leaves the control: the event and the command, from the pointer, the keys or a
    /// screen reader.</summary>
    internal void Raise(double v)
    {
        Requested?.Invoke(v);
        if (RequestedCommand is { } c && c.CanExecute(v)) c.Execute(v);
    }

    const double Pad = 12, TrackY = 22, TrackH = 6;
    // at least 1 and finite: Math.Max(1, NaN) is NaN, and a NaN width would make every request NaN
    double TrackW => Draw.AtLeast(Bounds.Width - 2 * Pad, 1) ? Bounds.Width - 2 * Pad : 1;
    double X(double v) => Pad + TrackW * Math.Clamp((v - Minimum) / Math.Max(1e-12, Maximum - Minimum), 0, 1);

    const double StaleOpacity = 0.35;

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 300 : availableSize.Width, 52);

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        // no range, or a range or size that is not a number: nothing sensible to draw
        if (!(Maximum > Minimum) || !double.IsFinite(Maximum - Minimum) || !Draw.AtLeast(Bounds.Width, 1) || !double.IsFinite(Bounds.Height)) return;
        bool hasValue = double.IsFinite(Value);
        double left = Pad, right = Pad + TrackW;
        double nearX = double.IsNaN(NearAt) ? right : X(NearAt), limitX = double.IsNaN(LimitAt) ? right : X(LimitAt);
        nearX = Math.Min(nearX, limitX);

        // the track, in its three zones
        using (ctx.PushClip(new RoundedRect(new Rect(left, TrackY, TrackW, TrackH), TrackH / 2)))
        {
            ctx.FillRectangle(Palette.Brush(p.Border), new Rect(left, TrackY, TrackW, TrackH));
            using (ctx.PushOpacity(Stale ? StaleOpacity : 1))
            {
                if (limitX > nearX) ctx.FillRectangle(Palette.Brush(Palette.Mix(p.Warn, 0.45)), new Rect(nearX, TrackY, limitX - nearX, TrackH));
                if (right > limitX)
                {
                    ctx.FillRectangle(Palette.Brush(Palette.Mix(p.Danger, 0.35)), new Rect(limitX, TrackY, right - limitX, TrackH));
                    var hatch = new Pen(Palette.Brush(Palette.Mix(p.Danger, 0.9)), 1.2);
                    for (double hx = limitX - TrackH; hx < right; hx += 5) ctx.DrawLine(hatch, new(hx, TrackY + TrackH), new(hx + TrackH, TrackY));
                }
            }
            double vx = X(Value);
            var fill = Value >= LimitAt ? p.Danger : p.Accent;
            if (IsEffectivelyEnabled && hasValue) ctx.FillRectangle(Palette.Brush(fill), new Rect(left, TrackY, vx - left, TrackH));
        }

        // ticks and their numbers
        double step = TickStep > 0 ? TickStep : 1;
        while ((Maximum - Minimum) / step > 14) step *= 2;
        var faint = Palette.Brush(IsEffectivelyEnabled ? p.TextFaint : p.TextGhost);
        foreach (double v in Draw.Ticks(Minimum, Maximum, step, 1e-9, 32))
        {
            double tx = Math.Round(X(v)) + 0.5;
            ctx.DrawLine(new Pen(Palette.Brush(p.BorderStrong), 1), new(tx, TrackY + TrackH + 5), new(tx, TrackY + TrackH + 9));
            var t = Draw.Text(Draw.Tick(v, step), FontFamily, 10.5, faint);
            ctx.DrawText(t, new(Math.Max(0, Math.Min(tx - t.Width / 2, Bounds.Width - t.Width)), TrackY + TrackH + 11));
        }

        // the limit mark
        if (!double.IsNaN(LimitAt) && LimitAt > Minimum && LimitAt < Maximum)
        {
            double lx = Math.Round(limitX) + 0.5;
            using var faded = ctx.PushOpacity(Stale ? StaleOpacity : 1);
            ctx.DrawLine(new Pen(Palette.Brush(p.Danger), 1.6, lineCap: PenLineCap.Round), new(lx, TrackY - 6), new(lx, TrackY + TrackH + 4));
            var t = Draw.Text(LimitLabel, FontFamily, 9.5, Palette.Brush(p.Danger), FontWeight.SemiBold);
            ctx.DrawText(t, new(Draw.Within(lx - t.Width / 2, 0, Bounds.Width - t.Width), TrackY - 8 - t.Height));
        }

        // the thumb (none while there is no charge to move)
        if (!IsEffectivelyEnabled || !hasValue) return;
        var at = new Point(X(Value), TrackY + TrackH / 2);
        var tone = Value >= LimitAt ? p.Danger : p.Accent;
        if (_dragging || IsFocused) ctx.DrawEllipse(Palette.Brush(Palette.Mix(tone, 0.22)), null, at, 14, 14);
        ctx.DrawEllipse(Palette.Brush(p.Surface), new Pen(Palette.Brush(tone), 2.5), at, 8, 8);
        ctx.DrawEllipse(Palette.Brush(tone), null, at, 2.5, 2.5);
    }

    double ValueAt(double x) => Minimum + (Maximum - Minimum) * Math.Clamp((x - Pad) / TrackW, 0, 1);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragging = true;
        e.Pointer.Capture(this);
        Focus();
        DragStarted?.Invoke();
        Raise(ValueAt(e.GetPosition(this).X));
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging) Raise(ValueAt(e.GetPosition(this).X));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        e.Pointer.Capture(null);
        End();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_dragging) End();
    }

    void End()
    {
        _dragging = false;
        DragEnded?.Invoke();
        InvalidateVisual();
    }

    /// <summary>What an arrow key moves (Shift: ten times as much); 0 for a tenth of the tick step.</summary>
    public double KeyStep { get; set; }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        double step = (KeyStep > 0 ? KeyStep : (TickStep > 0 ? TickStep : 1) / 10) * (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1);
        if (e.Key is Key.Left or Key.Down) { Raise(Value - step); e.Handled = true; }
        else if (e.Key is Key.Right or Key.Up) { Raise(Value + step); e.Handled = true; }
        else if (e.Key == Key.Home) { Raise(Minimum); e.Handled = true; }
        else if (e.Key == Key.End) { Raise(Maximum); e.Handled = true; }
    }

    protected override void OnGotFocus(FocusChangedEventArgs e) { base.OnGotFocus(e); InvalidateVisual(); }
    protected override void OnLostFocus(FocusChangedEventArgs e) { base.OnLostFocus(e); InvalidateVisual(); }
}
