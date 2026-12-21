using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;

namespace Ogive.Controls;

/// <summary>A button that stands for a tick: it looks and works as a <see cref="Button"/> (same style, same command),
/// but tells a screen reader it is a check box, with its on/off state, and reports a change of it. The visual state
/// ("on" class) stays the XAML's business; <see cref="IsOn"/> only feeds the peer.</summary>
public sealed class StateButton : Button
{
    public static readonly StyledProperty<bool> IsOnProperty = AvaloniaProperty.Register<StateButton, bool>(nameof(IsOn));

    public bool IsOn { get => GetValue(IsOnProperty); set => SetValue(IsOnProperty, value); }

    protected override Type StyleKeyOverride => typeof(Button);

    protected override AutomationPeer OnCreateAutomationPeer() => new StateButtonPeer(this);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsOnProperty && ControlAutomationPeer.FromElement(this) is StateButtonPeer peer)
            peer.Changed(change.GetOldValue<bool>(), change.GetNewValue<bool>());
    }
}

/// <summary>A check box to a screen reader: name, toggle state, and a toggle that does what a click does (the button's
/// command, which writes the change, so the state follows from the data and is never set here).</summary>
public sealed class StateButtonPeer(StateButton owner) : ButtonAutomationPeer(owner), IToggleProvider
{
    StateButton Button => (StateButton)Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.CheckBox;

    public ToggleState ToggleState => Button.IsOn ? ToggleState.On : ToggleState.Off;

    public void Toggle() { if (Button.IsEffectivelyEnabled) Invoke(); }

    public void Changed(bool old, bool now) =>
        RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty, old ? ToggleState.On : ToggleState.Off, now ? ToggleState.On : ToggleState.Off);
}
