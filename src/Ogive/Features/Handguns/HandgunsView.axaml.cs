using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ogive.Features.Handguns;

public sealed partial class HandgunsView : UserControl
{
    HandgunsViewModel? _vm;

    public HandgunsView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as HandgunsViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // a box is written when it is left (the changed boxes together: one undo step), and when Enter is pressed in it
        foreach (var area in new Control[] { LoadArea, GunArea })
        {
            area.AddHandler(LostFocusEvent, (_, _) => (DataContext as HandgunsViewModel)?.Commit(), RoutingStrategies.Bubble);
            area.AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key == Key.Enter && e.Source is TextBox { AcceptsReturn: false } && DataContext is HandgunsViewModel vm) { vm.Commit(); e.Handled = true; }
            }, RoutingStrategies.Tunnel);
        }
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.Reloaded -= OnReloaded;
            _vm = DataContext as HandgunsViewModel;
            if (_vm != null) _vm.Reloaded += OnReloaded;
        };
    }

    // when the control that had the keyboard went away with the change (a gun or an entry deleted), the keys go to the chosen
    // gun's row, or to New handgun when there is none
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
            for (int i = 0; i < _vm.Guns.Count; i++) if (_vm.Guns[i].On) at = i;
            Control? target = at >= 0 && List.ContainerFromIndex(at) is { } c
                ? (c.Focusable ? c : c.GetVisualDescendants().OfType<Control>().FirstOrDefault(x => x.Focusable && x.IsEffectivelyEnabled))
                : AddButton;
            target?.Focus(how);
        });
    }
}
