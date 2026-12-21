using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Ogive.Controls;

/// <summary>One load's tab in the tab strip. It looks as the "tab" border always did, and
/// adds what a keyboard and a screen reader need: it takes focus (only the active tab is a Tab stop, the arrows move
/// between tabs and show them), Enter or Space shows it, Delete closes it, and a screen reader hears a tab item that
/// is selected or not. It sets its own "on" class from <see cref="IsSelected"/>; which tab is active stays the view
/// model's.</summary>
public sealed class TabChip : Border
{
    public static readonly StyledProperty<bool> IsSelectedProperty = AvaloniaProperty.Register<TabChip, bool>(nameof(IsSelected));
    public static readonly StyledProperty<ICommand?> ActivateCommandProperty = AvaloniaProperty.Register<TabChip, ICommand?>(nameof(ActivateCommand));
    public static readonly StyledProperty<ICommand?> CloseCommandProperty = AvaloniaProperty.Register<TabChip, ICommand?>(nameof(CloseCommand));

    public bool IsSelected { get => GetValue(IsSelectedProperty); set => SetValue(IsSelectedProperty, value); }
    public ICommand? ActivateCommand { get => GetValue(ActivateCommandProperty); set => SetValue(ActivateCommandProperty, value); }
    public ICommand? CloseCommand { get => GetValue(CloseCommandProperty); set => SetValue(CloseCommandProperty, value); }

    protected override Type StyleKeyOverride => typeof(Border);

    public TabChip()
    {
        Focusable = true;
        IsTabStop = false;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new TabChipPeer(this);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsSelectedProperty) return;
        bool on = change.GetNewValue<bool>();
        Classes.Set("on", on);
        IsTabStop = on;
        if (ControlAutomationPeer.FromElement(this) is TabChipPeer peer) peer.Changed(change.GetOldValue<bool>(), on);
    }

    internal void Activate() { if (ActivateCommand?.CanExecute(null) == true) ActivateCommand.Execute(null); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None) return;
        switch (e.Key)
        {
            case Key.Enter or Key.Space: Activate(); break;
            case Key.Delete or Key.Back: if (CloseCommand?.CanExecute(null) == true) CloseCommand.Execute(null); break;
            case Key.Left or Key.Right or Key.Home or Key.End: Step(e.Key); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>Moves to the tab beside this one (or the first or last) and shows it, as tabs do.</summary>
    void Step(Key key)
    {
        var strip = this.FindAncestorOfType<ItemsControl>();
        if (strip == null) return;
        var chips = strip.GetVisualDescendants().OfType<TabChip>().Where(c => c.IsEffectivelyVisible).ToList();
        int i = chips.IndexOf(this);
        int to = key switch { Key.Left => i - 1, Key.Right => i + 1, Key.Home => 0, _ => chips.Count - 1 };
        if (i < 0 || to < 0 || to >= chips.Count || to == i) return;
        chips[to].Activate();
        chips[to].Focus(NavigationMethod.Directional);
    }
}

/// <summary>A tab item to a screen reader: its name (the load, and "unsaved changes" when it has them), whether it is
/// the one shown, and a select that shows it.</summary>
public sealed class TabChipPeer(TabChip owner) : ControlAutomationPeer(owner), ISelectionItemProvider
{
    TabChip Chip => (TabChip)Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TabItem;
    protected override bool IsContentElementCore() => true;
    protected override bool IsControlElementCore() => true;

    public bool IsSelected => Chip.IsSelected;

    public ISelectionProvider? SelectionContainer => null;

    public void Select() => Chip.Activate();

    public void AddToSelection() => Select();

    public void RemoveFromSelection() { }

    public void Changed(bool old, bool now) =>
        RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, old, now);
}
