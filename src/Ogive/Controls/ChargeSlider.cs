using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Ogive.Core;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>The charge as a track you drag. The track shows where the load comes near the pressure limit and where
/// it goes over (hatched, with a mark), so the safe room is seen before the thumb gets there. With
/// <see cref="BandAt"/> the track carries the pressure charts' colours at the charges that give those peak pressures:
/// full up to the thumb, dimmed after it, with marked bars at Pmax −25 %, −15 % and the limit.</summary>
public sealed class ChargeSlider : Control
{
    protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new ChargeSliderPeer(this);

    public static readonly StyledProperty<double> MinimumProperty = AvaloniaProperty.Register<ChargeSlider, double>(nameof(Minimum));
    public static readonly StyledProperty<double> MaximumProperty = AvaloniaProperty.Register<ChargeSlider, double>(nameof(Maximum), 1);
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<ChargeSlider, double>(nameof(Value));
    public static readonly StyledProperty<double> NearAtProperty = AvaloniaProperty.Register<ChargeSlider, double>(nameof(NearAt), double.NaN);
    /// <summary>The charges where the pressure colours change: their start, Pmax −25, −15, −10 and −5 % (NaN: past
    /// the end). Empty: the plain track with the near-the-limit zone at <see cref="NearAt"/>.</summary>
    public static readonly StyledProperty<double[]> BandAtProperty = AvaloniaProperty.Register<ChargeSlider, double[]>(nameof(BandAt), []);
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
        LimitAtProperty, TickStepProperty, LimitLabelProperty, StaleProperty, BandAtProperty);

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
    public double[] BandAt { get => GetValue(BandAtProperty); set => SetValue(BandAtProperty, value); }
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

        var bandX = BandXs(limitX, right);
        double vx = hasValue ? X(Value) : left;

        // the track, in its zones
        using (ctx.PushClip(new RoundedRect(new Rect(left, TrackY, TrackW, TrackH), TrackH / 2)))
        {
            ctx.FillRectangle(Palette.Brush(p.Border), new Rect(left, TrackY, TrackW, TrackH));
            if (bandX != null)
            {
                // the plain fill to the thumb (it shows through where the colours fade in), the colours over it
                var fill0 = Value >= LimitAt ? p.Danger : p.Accent;
                if (IsEffectivelyEnabled && hasValue) ctx.FillRectangle(Palette.Brush(fill0), new Rect(left, TrackY, Math.Min(vx, limitX) - left, TrackH));
                using (ctx.PushOpacity(Stale ? StaleOpacity : 1))
                {
                    bool on = IsEffectivelyEnabled && hasValue;
                    using (ctx.PushClip(new Rect(left, TrackY, Math.Max(0, (on ? vx : left) - left), TrackH)))
                        Bands(ctx, bandX, limitX);
                    using (ctx.PushClip(new Rect(on ? vx : left, TrackY, Math.Max(0, right - (on ? vx : left)), TrackH)))
                    using (ctx.PushOpacity(PressureBands.SliderDim))
                        Bands(ctx, bandX, limitX);
                    if (right > limitX)
                    {
                        ctx.FillRectangle(Palette.Brush(Palette.Mix(p.Danger, 0.35)), new Rect(limitX, TrackY, right - limitX, TrackH));
                        var hatch = new Pen(Palette.Brush(Palette.Mix(p.Danger, 0.9)), 1.2);
                        for (double hx = limitX - TrackH; hx < right; hx += 5) ctx.DrawLine(hatch, new(hx, TrackY + TrackH), new(hx + TrackH, TrackY));
                        if (on && vx > limitX) ctx.FillRectangle(Palette.Brush(p.Danger), new Rect(limitX, TrackY, vx - limitX, TrackH));
                    }
                }
            }
            else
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
            var fill = Value >= LimitAt ? p.Danger : p.Accent;
            if (bandX == null && IsEffectivelyEnabled && hasValue) ctx.FillRectangle(Palette.Brush(fill), new Rect(left, TrackY, vx - left, TrackH));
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

        // the bars at Pmax −25 % and −15 %, then the limit's (its words win where they would meet)
        var taken = new List<(double L, double R)>();
        if (!double.IsNaN(LimitAt) && LimitAt > Minimum && LimitAt < Maximum)
        {
            var lt = Draw.Text(LimitLabel, FontFamily, 9.5, Brushes.Transparent, FontWeight.SemiBold);
            double l0 = Draw.Within(Math.Round(limitX) + 0.5 - lt.Width / 2, 0, Bounds.Width - lt.Width);
            taken.Add((l0, l0 + lt.Width));
        }
        if (bandX != null)
        {
            using var faded = ctx.PushOpacity(Stale ? StaleOpacity : 1);
            var bar = new Pen(Palette.Brush(p.TextMuted), 1.2, lineCap: PenLineCap.Round);
            foreach (var (i, share) in new[] { (2, PressureBands.High), (1, PressureBands.Low) })
            {
                double bv = BandAt[i];
                if (double.IsNaN(bv) || !(bv > Minimum) || !(bv < Maximum) || bandX[i] >= limitX - 1) continue;
                double bx = Math.Round(bandX[i]) + 0.5;
                ctx.DrawLine(bar, new(bx, TrackY - 5), new(bx, TrackY + TrackH + 3));
                var t = Draw.Text(Loc.F("Common.Percent", share == PressureBands.Low ? "−25" : "−15"), FontFamily, 9.5, Palette.Brush(p.TextMuted), FontWeight.Medium);
                double tl = Draw.Within(bx - t.Width / 2, 0, Bounds.Width - t.Width);
                if (taken.Any(r => tl < r.R + 4 && tl + t.Width > r.L - 4)) continue;
                taken.Add((tl, tl + t.Width));
                ctx.DrawText(t, new(tl, TrackY - 8 - t.Height));
            }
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

    /// <summary>The screen x of each colour change (NaN or past the end: the limit's x, or the right end), or null for
    /// the plain track: no colours given, or a test of fewer than five.</summary>
    internal double[]? BandXs(double limitX, double right)
    {
        var at = BandAt;
        if (at is not { Length: >= 5 }) return null;
        var xs = new double[5];
        for (int i = 0; i < 5; i++)
        {
            xs[i] = double.IsNaN(at[i]) ? Math.Min(limitX, right) : Math.Min(X(at[i]), limitX);
            if (i > 0) xs[i] = Math.Max(xs[i], xs[i - 1]);
        }
        return xs;
    }

    /// <summary>The colours from their start to the limit at full strength: silver fading in, silver, silver to orange,
    /// orange, orange to red.</summary>
    static void Bands(DrawingContext ctx, double[] xs, double limitX)
    {
        Color s = PressureBands.Silver, o = PressureBands.Orange, r = PressureBands.Red;
        var stretches = new (double A, double B, Color Ca, double Aa, Color Cb, double Ab)[]
        {
            (xs[0], xs[1], s, 0, s, 1), (xs[1], xs[2], s, 1, s, 1), (xs[2], xs[3], s, 1, o, 1), (xs[3], xs[4], o, 1, o, 1), (xs[4], limitX, o, 1, r, 1),
        };
        foreach (var (a, b, ca, aa, cb, ab) in stretches)
        {
            if (!(b - a > 0.01)) continue;
            IBrush brush = ca == cb && aa == ab ? Palette.Brush(ca)
                : new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(PressureBands.WithAlpha(ca, aa), 0), new GradientStop(PressureBands.WithAlpha(cb, ab), 1) },
                };
            ctx.FillRectangle(brush, new Rect(a, TrackY, b - a, TrackH));
        }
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
