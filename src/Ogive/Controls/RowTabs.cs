using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Ogive.Controls;

/// <summary>Late merge: Tab through a virtual list of rows (<c>ItemsControl.rows</c>, the virtual lists) row by row.
/// Such a list makes only the rows in view, so Tab from the last button in view went on past the rows under it (Manual
/// check at 1366 x 768 never reached its last published loads). From a row's last stop Tab brings the next row with a stop
/// into view and gives it the keys, and Shift+Tab from a row's first stop does the same upward; past the first or last
/// row Tab leaves the list.</summary>
public static class RowTabs
{
    static bool _installed;

    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        InputElement.KeyDownEvent.AddClassHandler<ItemsControl>(OnKeyDown, RoutingStrategies.Tunnel);
        Control.LoadedEvent.AddClassHandler<ItemsControl>((list, _) => Hook(list));
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ItemsControl, object> Hooked = new();

    // the panel keeps its rows in the order it made them, not their order in the list, and Tab goes by the panel's
    // order; each row is put in its place for Tab (a tab index local to the list)
    static void Hook(ItemsControl list)
    {
        if (!Walked(list) || Hooked.TryGetValue(list, out _)) return;
        Hooked.Add(list, list);
        list.ContainerPrepared += (_, e) => Order(e.Container, e.Index);
        list.ContainerIndexChanged += (_, e) => Order(e.Container, e.NewIndex);
        foreach (var c in list.GetRealizedContainers()) Order(c, list.IndexFromContainer(c));
    }

    static void Order(Control row, int index)
    {
        KeyboardNavigation.SetTabNavigation(row, KeyboardNavigationMode.Local);
        KeyboardNavigation.SetTabIndex(row, index);
        if (row.GetVisualParent() is VirtualizingStackPanel panel) KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Local);
    }

    static void OnKeyDown(ItemsControl list, KeyEventArgs e)
    {
        if (e.Key != Key.Tab || e.Handled || !Walked(list) || list.ItemsPanelRoot is not VirtualizingStackPanel panel
            || e.Source is not Visual source || source is SegButton) return;   // a list of segments: the arrows walk it
        var row = source.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(c => ReferenceEquals(c.GetVisualParent(), panel));
        if (row == null) return;
        int at = list.IndexFromContainer(row);
        if (at < 0) return;
        bool back = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        var stops = Stops(row);
        if (stops.Count == 0 || !ReferenceEquals(back ? stops[0] : stops[^1], source)) return;   // inside the row: Tab as ever
        for (int i = back ? at - 1 : at + 1; i >= 0 && i < list.ItemCount; i += back ? -1 : 1)
        {
            list.ScrollIntoView(i);
            list.UpdateLayout();
            if (list.ContainerFromIndex(i) is not { } next || Stops(next) is not { Count: > 0 } theirs) continue;
            (back ? theirs[^1] : theirs[0]).Focus(NavigationMethod.Tab, e.KeyModifiers);
            e.Handled = true;
            return;
        }
        list.ScrollIntoView(at);   // no row past it takes the keys: the row that has them back in view, and Tab leaves the list
        list.UpdateLayout();
    }

    /// <summary>The controls in <paramref name="row"/> Tab stops on, in the order it meets them.</summary>
    /// <summary>A list of rows Tab goes through; a list that keeps its own Tab (Batch's table: one stop, the arrows
    /// move the rows) is left to it.</summary>
    static bool Walked(ItemsControl list) =>
        list.Classes.Contains("rows") && KeyboardNavigation.GetTabNavigation(list) == KeyboardNavigationMode.Continue;

    static List<InputElement> Stops(Visual row) =>
        row.GetVisualDescendants().OfType<InputElement>()
            .Where(c => c.Focusable && KeyboardNavigation.GetIsTabStop(c) && c.IsEffectivelyEnabled && c.IsEffectivelyVisible)
            .ToList();
}
