using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ogive.Features.Bullets;

public sealed partial class BulletsView : UserControl
{
    BulletsViewModel? _vm;

    public BulletsView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as BulletsViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // a lot's box or a seating tool is written when it is left (one undo step)
        LotBoxes.AddHandler(LostFocusEvent, (_, _) => (DataContext as BulletsViewModel)?.Commit(), RoutingStrategies.Bubble);
        ToolBoxes.AddHandler(LostFocusEvent, (_, _) => (DataContext as BulletsViewModel)?.Commit(), RoutingStrategies.Bubble);
        // the bin width makes the groups again when it is left or Enter is pressed
        BinBox.LostFocus += (_, _) => (DataContext as BulletsViewModel)?.ApplyBin();
        BinBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) (DataContext as BulletsViewModel)?.ApplyBin(); };
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.Reloaded -= OnReloaded;
            _vm = DataContext as BulletsViewModel;
            if (_vm != null) _vm.Reloaded += OnReloaded;
        };
    }

    // when the control that had the keyboard went away with the change (a lot or a bullet deleted), the keys go to the
    // chosen lot's row, or to New lot when there is none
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
            Control? target = at >= 0 && List.ContainerFromIndex(at) is { } c
                ? (c.Focusable ? c : c.GetVisualDescendants().OfType<Control>().FirstOrDefault(x => x.Focusable && x.IsEffectivelyEnabled))
                : AddButton;
            target?.Focus(how);
        });
    }
}
