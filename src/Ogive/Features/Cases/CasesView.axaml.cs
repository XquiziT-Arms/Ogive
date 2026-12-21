using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ogive.Features.Cases;

public sealed partial class CasesView : UserControl
{
    CasesViewModel? _vm;

    public CasesView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as CasesViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // A width that does not read is said when the box loses the keys
        WidthBox.LostFocus += (_, _) => _vm?.SayWidthBad();
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.Reloaded -= OnReloaded;
            _vm = DataContext as CasesViewModel;
            if (_vm != null) _vm.Reloaded += OnReloaded;
        };
    }

    // when the control that had the keyboard went away with the change (a case, set or entry deleted), the keys go to the
    // chosen lot's row, or to Show file when there is none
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
            for (int i = 0; i < _vm.Lots.Count; i++) if (_vm.Lots[i].On) at = i;
            // The lot list makes only the rows in view, so the chosen row is brought into view first
            if (at >= 0 && List.ContainerFromIndex(at) == null) List.ScrollIntoView(at);
            Control? target = at >= 0 && List.ContainerFromIndex(at) is { } c
                ? (c.Focusable ? c : c.GetVisualDescendants().OfType<Control>().FirstOrDefault(x => x.Focusable && x.IsEffectivelyEnabled))
                : FileButton;
            target?.Focus(how);
        });
    }
}
