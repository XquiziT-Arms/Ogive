using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;

namespace Ogive.Controls;

/// <summary>What a screen reader gets from a drawn progress bar (<see cref="Meter"/>, <see cref="PressureGauge"/>): the
/// progress bar role with its range and value (<see cref="IRangeValueProvider"/>), read only. Without the provider it
/// heard "progress bar" and no value. A value that is not a number reads as 0.</summary>
public sealed class ProgressPeer(Control owner, Func<double> value, double maximum) : ControlAutomationPeer(owner), IRangeValueProvider
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ProgressBar;
    protected override bool IsContentElementCore() => true;
    protected override bool IsControlElementCore() => true;

    public bool IsReadOnly => true;
    public double Minimum => 0;
    public double Maximum => maximum;
    public double Value => double.IsFinite(value()) ? Math.Clamp(value(), 0, maximum) : 0;
    public double SmallChange => maximum / 100;
    public double LargeChange => maximum / 10;
    public void SetValue(double v) { }   // progress is shown, never set by the reader

    /// <summary>The value changed: a reader that watches it hears of it.</summary>
    public void Changed(double old, double now) =>
        RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, old, now);
}
