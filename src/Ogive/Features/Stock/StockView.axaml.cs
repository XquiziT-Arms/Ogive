using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ogive.Features.Stock;

public sealed partial class StockView : UserControl
{
    StockViewModel? _vm;

    public StockView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as StockViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // a box is written when it is left (one undo step)
        foreach (var boxes in new Control[] { ItemBoxes, LotBoxes, FiringsRow })
            boxes.AddHandler(LostFocusEvent, (_, _) => (DataContext as StockViewModel)?.Commit(), RoutingStrategies.Bubble);
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.Reloaded -= OnReloaded;
            _vm = DataContext as StockViewModel;
            if (_vm != null) _vm.Reloaded += OnReloaded;
        };
    }

    // when the control that had the keyboard went away with the change (a component deleted), the keys go to the chosen
    // entry's row, or to the cost entry
    void OnReloaded()
    {
        if (!IsVisible || TopLevel.GetTopLevel(this) is not { } top) return;
        var before = top.FocusManager?.GetFocusedElement() as Control;
        if (before != null && !this.IsVisualAncestorOf(before)) return;
        var how = before != null ? Ogive.Controls.SheetFocus.HowFocused(before) : NavigationMethod.Unspecified;
        Dispatcher.UIThread.Post(() =>
        {
            if (top.FocusManager?.GetFocusedElement() is Control now && now.IsEffectivelyEnabled && now.IsEffectivelyVisible && now.IsAttachedToVisualTree()) return;
            var on = List.GetVisualDescendants().OfType<Ogive.Controls.SegButton>().FirstOrDefault(b => b.IsOn && b.IsEffectivelyVisible);
            ((Control?)on ?? CostButton).Focus(how);
        });
    }
}
