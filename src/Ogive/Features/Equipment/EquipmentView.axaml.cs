using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ogive.Features.Equipment;

public sealed partial class EquipmentView : UserControl
{
    /// <summary>A list of numbers gets a taller box than a note.</summary>
    public static readonly IValueConverter BoxHeight = new FuncValueConverter<bool, double>(numbers => numbers ? 150 : double.NaN);

    EquipmentViewModel? _vm;

    public EquipmentView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as EquipmentViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // a record's box is written when it is left (one undo step)
        Boxes.AddHandler(LostFocusEvent, (_, _) => (DataContext as EquipmentViewModel)?.Commit(), RoutingStrategies.Bubble);
        // Enter in the reading box logs the check
        ReadBox.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter || DataContext is not EquipmentViewModel vm) return;
            vm.AddCheck();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.Reloaded -= OnReloaded;
            _vm = DataContext as EquipmentViewModel;
            if (_vm != null) _vm.Reloaded += OnReloaded;
        };
    }

    // when the control that had the keyboard went away with the change (a record deleted, a region changed), the keys go
    // to the chosen record's row, or to the New button when there is none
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
            for (int i = 0; i < _vm.Rows.Count; i++) if (_vm.Rows[i].On) at = i;
            Control? target = at >= 0 && List.ContainerFromIndex(at) is { } c
                ? (c.Focusable ? c : c.GetVisualDescendants().OfType<Control>().FirstOrDefault(x => x.Focusable && x.IsEffectivelyEnabled))
                : AddButton;
            target?.Focus(how);
        });
    }
}
