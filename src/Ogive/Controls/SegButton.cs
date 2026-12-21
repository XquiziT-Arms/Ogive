using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Ogive.Controls;

/// <summary>One choice of a segmented control (Imperial | Metric, Curves | Burn | …, the four places): it looks and
/// works as a <see cref="Button"/> (same "o seg" style, same command), sets its own "on" class from <see cref="IsOn"/>,
/// and tells a screen reader it is a radio button that is selected or not, and when that changes.
/// The choice itself is the view model's: <see cref="IsOn"/> follows the data and is never set here. In a
/// <see cref="SegGroup"/> the segments work as a radio group: one Tab stop, the one that is on,
/// and Left, Right, Home and End move to a segment and choose it.</summary>
public sealed class SegButton : Button
{
    public static readonly StyledProperty<bool> IsOnProperty = AvaloniaProperty.Register<SegButton, bool>(nameof(IsOn));

    public bool IsOn { get => GetValue(IsOnProperty); set => SetValue(IsOnProperty, value); }

    protected override Type StyleKeyOverride => typeof(Button);

    protected override AutomationPeer OnCreateAutomationPeer() => new SegButtonPeer(this);

    internal SegGroup? Group => this.FindAncestorOfType<SegGroup>();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Group?.Restop();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty || change.Property == IsEffectivelyEnabledProperty) { Group?.Restop(); return; }
        if (change.Property != IsOnProperty) return;
        Classes.Set("on", change.GetNewValue<bool>());
        Group?.Restop();
        if (ControlAutomationPeer.FromElement(this) is SegButtonPeer peer) peer.Changed(change.GetOldValue<bool>(), change.GetNewValue<bool>());
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Left or Key.Right or Key.Home or Key.End) || Group is not { } group) return;
        var all = group.Segments().Where(b => b.IsEffectivelyEnabled).ToList();
        int i = all.IndexOf(this);
        int to = e.Key switch { Key.Left => i - 1, Key.Right => i + 1, Key.Home => 0, _ => all.Count - 1 };
        e.Handled = true;
        if (i < 0 || to < 0 || to >= all.Count || to == i) return;
        var next = all[to];
        next.Focus(NavigationMethod.Directional);
        if (!next.IsOn) next.OnClick();   // as a click: the command makes the choice, the "on" follows the data
    }
}

/// <summary>A radio button to a screen reader: name, whether it is the chosen one, and a select that does what a click
/// does (the button's command, which makes the choice, so the state follows from the data).</summary>
public sealed class SegButtonPeer(SegButton owner) : ButtonAutomationPeer(owner), ISelectionItemProvider
{
    SegButton Button => (SegButton)Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.RadioButton;

    public bool IsSelected => Button.IsOn;

    public ISelectionProvider? SelectionContainer =>
        Button.Group is { } group ? CreatePeerForElement(group) as ISelectionProvider : null;

    public void Select() { if (!Button.IsOn && Button.IsEffectivelyEnabled) Invoke(); }

    public void AddToSelection() => Select();

    public void RemoveFromSelection() { }

    public void Changed(bool old, bool now) =>
        RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, old, now);
}
