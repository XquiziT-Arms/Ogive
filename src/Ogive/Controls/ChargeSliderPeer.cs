using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;

namespace Ogive.Controls;

/// <summary>What a screen reader gets from the charge slider: a slider with its range and value (<see cref="IRangeValueProvider"/>),
/// and the value with its unit as text (<see cref="IValueProvider"/>, "75.0 %"). Setting either asks for that value
/// the way a drag would; the owner decides what it does with it.</summary>
public sealed class ChargeSliderPeer(ChargeSlider owner) : ControlAutomationPeer(owner), IRangeValueProvider, IValueProvider
{
    ChargeSlider Slider => (ChargeSlider)Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
    protected override bool IsContentElementCore() => true;
    protected override bool IsControlElementCore() => true;

    /// <summary>Read only while the slider is disabled or sits in disabled content (the canvas under a sheet that
    /// holds the load), so nothing writes to the load behind the sheet.</summary>
    public bool IsReadOnly => !Slider.IsEffectivelyEnabled;
    public double Minimum => Slider.Minimum;
    public double Maximum => Slider.Maximum;
    public double Value => Slider.Value;
    public double SmallChange => Slider.TickStep / 10;
    public double LargeChange => Slider.TickStep;
    public void SetValue(double value) { if (!IsReadOnly) Slider.Raise(Math.Clamp(value, Minimum, Maximum)); }

    string IValueProvider.Value => Text(Slider.Value, Slider.UnitLabel);
    void IValueProvider.SetValue(string? value)
    {
        if (IsReadOnly) return;
        string t = (value ?? "").Trim();
        if (Slider.UnitLabel.Length > 0 && t.EndsWith(Slider.UnitLabel, StringComparison.Ordinal)) t = t[..^Slider.UnitLabel.Length].Trim();
        if (Ogive.Core.Format.TryParseShown(t, Ogive.Core.Loc.Culture, out double v)) SetValue(v);
    }

    /// <summary>The value as a screen reader says it: two decimals at most (a 2.65 g charge is said as 2.65, not
    /// 2.7), then the unit.</summary>
    public static string Text(double value, string unit) =>
        (Math.Round(value, 2).ToString("0.##", Ogive.Core.Loc.Culture) + " " + unit).Trim();

    /// <summary>The slider moved: both patterns a screen reader may watch hear of it.</summary>
    public void Changed(double old, double now)
    {
        RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, old, now);
        RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, Text(old, Slider.UnitLabel), Text(now, Slider.UnitLabel));
    }
}
