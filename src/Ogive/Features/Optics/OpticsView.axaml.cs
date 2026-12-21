using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ogive.Features.Optics;

public sealed partial class OpticsView : UserControl
{
    OpticsViewModel? _vm;

    public OpticsView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as OpticsViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // a scope's box is written when it is left (one undo step)
        ScopeBoxes.AddHandler(LostFocusEvent, (_, _) => (DataContext as OpticsViewModel)?.Commit(), RoutingStrategies.Bubble);
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.Reloaded -= OnReloaded;
            _vm = DataContext as OpticsViewModel;
            if (_vm != null) _vm.Reloaded += OnReloaded;
        };
    }

    // when the control that had the keyboard went away with the change (a scope deleted), the keys go to the chosen scope's
    // row, or to New scope when there is none
    void OnReloaded()
    {
        if (!IsVisible || TopLevel.GetTopLevel(this) is not { } top) return;
        var before = top.FocusManager?.GetFocusedElement() as Control;
        if (before != null && !this.IsVisualAncestorOf(before)) return;
        var how = before != null ? Ogive.Controls.SheetFocus.HowFocused(before) : NavigationMethod.Unspecified;
        Dispatcher.UIThread.Post(() =>
        {
            if (top.FocusManager?.GetFocusedElement() is Control now && now.IsEffectivelyEnabled && now.IsEffectivelyVisible && now.IsAttachedToVisualTree()) return;
            if (_vm == null) return;
            int at = -1;
            for (int i = 0; i < _vm.Scopes.Count; i++) if (_vm.Scopes[i].On) at = i;
            Control? target = at >= 0 && List.ContainerFromIndex(at) is { } c
                ? (c.Focusable ? c : c.GetVisualDescendants().OfType<Control>().FirstOrDefault(x => x.Focusable && x.IsEffectivelyEnabled))
                : AddButton;
            target?.Focus(how);
        });
    }
}
