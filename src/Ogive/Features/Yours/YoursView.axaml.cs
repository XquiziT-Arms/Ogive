using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ogive.Features.Yours;

public sealed partial class YoursView : UserControl
{
    YoursViewModel? _vm;

    public YoursView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as YoursViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // Enter in the name box keeps the layout
        LayoutNameBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || DataContext is not YoursViewModel vm) return;
            vm.SaveLayout();
            e.Handled = true;
        };
        // a command waiting for its keys stops waiting when its button loses the keys (Tab, a click elsewhere)
        KeyList.AddHandler(LostFocusEvent, (_, e) =>
        {
            if ((e.Source as Control)?.DataContext is KeyRow row && e.Source is Button b && b.Classes.Contains("key-change")) row.LostKeys();
        }, RoutingStrategies.Bubble);
        // A moved tile or panel keeps the keys on its arrow (the other one at the end of the
        // list), a key put back on Reset moves them to that row's Change, and Reset all keys to the first Change
        foreach (var list in new ItemsControl[] { TileList, PanelList, KeyList })
            list.AddHandler(GotFocusEvent, (_, e) =>
            {
                if (e.Source is Button b && b.DataContext is OrderRow or KeyRow) _rowFocus = (new(b), b.DataContext, Grid.GetColumn(b));
            }, RoutingStrategies.Bubble);
        Ogive.Controls.SheetFocus.Rehome(this, lost =>
        {
            if (ReferenceEquals(lost, ResetAllButton)) return ButtonIn(KeyList, 0, 2);
            if (_rowFocus is not ({ } where, var item, int column) || !where.TryGetTarget(out var was) || !ReferenceEquals(was, lost) || _vm == null)
                return Ogive.Controls.SheetFocus.FirstLive(LayoutNameBox);
            if (item is KeyRow key) return ButtonIn(KeyList, _vm.KeyRows.IndexOf(key), 2);
            var order = (OrderRow)item;
            bool tile = _vm.Tiles.Contains(order);
            var list = tile ? TileList : PanelList;
            int at = tile ? _vm.Tiles.IndexOf(order) : _vm.Panels.IndexOf(order);
            return ButtonIn(list, at, column) ?? ButtonIn(list, at, column == 1 ? 2 : 1);
        });
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.Reloaded -= OnReloaded;
            _vm = DataContext as YoursViewModel;
            if (_vm != null) _vm.Reloaded += OnReloaded;
        };
    }

    (WeakReference<Button> Where, object Item, int Column)? _rowFocus;

    /// <summary>The live button in column <paramref name="column"/> of row <paramref name="at"/> of <paramref name="list"/>.</summary>
    static Control? ButtonIn(ItemsControl list, int at, int column) =>
        at >= 0 && list.ContainerFromIndex(at) is { } row
            ? Ogive.Controls.SheetFocus.FirstLive(row.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => Grid.GetColumn(b) == column))
            : null;

    // when the control that had the keys went away with the change (a layout kept or deleted, a favourite taken
    // away), the keys go to the sheet's first control rather than leave it
    void OnReloaded()
    {
        if (!IsVisible || TopLevel.GetTopLevel(this) is not { } top) return;
        var before = top.FocusManager?.GetFocusedElement() as Control;
        if (before != null && !this.IsVisualAncestorOf(before)) return;
        var how = before != null ? Ogive.Controls.SheetFocus.HowFocused(before) : NavigationMethod.Unspecified;
        Dispatcher.UIThread.Post(() =>
        {
            if (top.FocusManager?.GetFocusedElement() is Control now && now.IsEffectivelyEnabled && now.IsEffectivelyVisible && now.IsAttachedToVisualTree()) return;
            if (_vm is not { IsOpen: true }) return;
            LayoutNameBox.Focus(how);
        });
    }
}
