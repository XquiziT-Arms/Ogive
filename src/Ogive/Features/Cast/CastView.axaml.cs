using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ogive.Features.Cast;

public sealed partial class CastView : UserControl
{
    CastViewModel? _vm;

    public CastView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as CastViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // a casting's box is written when it is left (one undo step)
        CastBoxes.AddHandler(LostFocusEvent, (_, _) => (DataContext as CastViewModel)?.Commit(), RoutingStrategies.Bubble);
        SizeBox.AddHandler(LostFocusEvent, (_, _) => (DataContext as CastViewModel)?.Commit(), RoutingStrategies.Bubble);
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.Reloaded -= OnReloaded;
            _vm = DataContext as CastViewModel;
            if (_vm != null) _vm.Reloaded += OnReloaded;
        };
    }

    // when the control that had the keyboard went away with the change (a casting, slug, weight or note deleted), the keys
    // go to the chosen casting's row, or to New casting when there is none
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
            for (int i = 0; i < _vm.Casts.Count; i++) if (_vm.Casts[i].On) at = i;
            Control? target = at >= 0 && List.ContainerFromIndex(at) is { } c
                ? (c.Focusable ? c : c.GetVisualDescendants().OfType<Control>().FirstOrDefault(x => x.Focusable && x.IsEffectivelyEnabled))
                : AddButton;
            target?.Focus(how);
        });
    }
}
