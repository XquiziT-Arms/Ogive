using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ogive.Features.Checklists;

public sealed partial class ChecklistsView : UserControl
{
    ChecklistsViewModel? _vm;

    public ChecklistsView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as ChecklistsViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // a box is written when it is left (one undo step)
        ListBoxes.AddHandler(LostFocusEvent, (_, _) => (DataContext as ChecklistsViewModel)?.Commit(), RoutingStrategies.Bubble);
        RunBoxes.AddHandler(LostFocusEvent, (_, _) => (DataContext as ChecklistsViewModel)?.Commit(), RoutingStrategies.Bubble);
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) { _vm.Reloaded -= OnReloaded; _vm.StepAdded -= OnStepAdded; }
            _vm = DataContext as ChecklistsViewModel;
            if (_vm != null) { _vm.Reloaded += OnReloaded; _vm.StepAdded += OnStepAdded; }
        };
    }

    // a new step: the keys go to its box
    void OnStepAdded(string id)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_vm == null || !IsVisible) return;
            int at = -1;
            for (int i = 0; i < _vm.Steps.Count; i++) if (_vm.Steps[i].Id == id) at = i;
            if (at >= 0 && StepList.ContainerFromIndex(at) is { } c && c.GetVisualDescendants().OfType<TextBox>().FirstOrDefault() is { } box)
            {
                box.BringIntoView();
                box.Focus(NavigationMethod.Tab);
            }
        }, DispatcherPriority.Loaded);
    }

    // when the control that had the keyboard went away with the change (a list or a step deleted), the keys go to the
    // chosen row, or to the first tab when there is none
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
            var rows = _vm.ShowRuns ? _vm.Runs : _vm.Lists;
            var list = _vm.ShowRuns ? RunList : ListList;
            int at = -1;
            for (int i = 0; i < rows.Count; i++) if (rows[i].On) at = i;
            Control? target = at >= 0 && list.ContainerFromIndex(at) is { } c
                ? (c.Focusable ? c : c.GetVisualDescendants().OfType<Control>().FirstOrDefault(x => x.Focusable && x.IsEffectivelyEnabled))
                : _vm.ShowRuns ? ListsTab : AddButton;
            target?.Focus(how);
        });
    }
}
