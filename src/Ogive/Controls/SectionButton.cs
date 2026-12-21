using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;

namespace Ogive.Controls;

/// <summary>A button that opens and closes a section. It looks and works as a <see cref="Button"/> (same
/// style, same command) and tells a screen reader it is expanded or collapsed. The open state is the data's; this only
/// feeds the peer.</summary>
public sealed class SectionButton : Button
{
    public static readonly StyledProperty<bool> IsOpenProperty = AvaloniaProperty.Register<SectionButton, bool>(nameof(IsOpen));

    public bool IsOpen { get => GetValue(IsOpenProperty); set => SetValue(IsOpenProperty, value); }

    protected override Type StyleKeyOverride => typeof(Button);

    protected override AutomationPeer OnCreateAutomationPeer() => new SectionButtonPeer(this);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsOpenProperty && ControlAutomationPeer.FromElement(this) is SectionButtonPeer peer)
            peer.Changed(change.GetOldValue<bool>(), change.GetNewValue<bool>());
    }
}

/// <summary>A button with an expanded/collapsed state; expanding or collapsing runs the button's command (which writes the
/// state), so the state follows from the data and is never set here.</summary>
public sealed class SectionButtonPeer(SectionButton owner) : ButtonAutomationPeer(owner), IExpandCollapseProvider
{
    SectionButton Section => (SectionButton)Owner;

    public ExpandCollapseState ExpandCollapseState => Section.IsOpen ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;
    public bool ShowsMenu => false;

    public void Expand() { if (!Section.IsOpen && Section.IsEffectivelyEnabled) Invoke(); }
    public void Collapse() { if (Section.IsOpen && Section.IsEffectivelyEnabled) Invoke(); }

    public void Changed(bool old, bool now) =>
        RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty,
            old ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed, now ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed);
}
