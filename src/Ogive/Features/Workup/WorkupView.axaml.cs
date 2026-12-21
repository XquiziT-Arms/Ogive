using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ogive.Features.Workup;

public sealed partial class WorkupView : UserControl
{
    WorkupViewModel? _vm;

    public WorkupView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as WorkupViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // Back from range mode, the keys go to the button that opened it (after the first box took them)
        PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty || !IsVisible) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (_vm is not { BackFromRangeMode: true } vm || !IsEffectivelyVisible) return;
                vm.BackFromRangeMode = false;
                if (RangeModeButton is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true })
                    RangeModeButton.Focus(Ogive.Controls.SheetFocus.ShowMethod(this));
            }, DispatcherPriority.Input);
        };
        // a box is written when it is left (one undo step)
        Boxes.AddHandler(LostFocusEvent, (_, e) =>
        {
            if (e.Source is TextBox) (DataContext as WorkupViewModel)?.Commit();
        }, RoutingStrategies.Bubble);
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.Reloaded -= OnReloaded;
            _vm = DataContext as WorkupViewModel;
            if (_vm != null) _vm.Reloaded += OnReloaded;
        };
    }

    // when the control that had the keyboard went away with the change (a workup or a shot deleted), the keys go to the
    // chosen workup's row, or to New workup when there is none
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
            for (int i = 0; i < _vm.Workups.Count; i++) if (_vm.Workups[i].On) at = i;
            Control? target = at >= 0 && List.ContainerFromIndex(at) is { } c
                ? (c.Focusable ? c : c.GetVisualDescendants().OfType<Control>().FirstOrDefault(x => x.Focusable && x.IsEffectivelyEnabled))
                : AddButton;
            target?.Focus(how);
        });
    }
}
