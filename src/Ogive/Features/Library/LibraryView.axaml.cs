using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Features.Library;

public sealed partial class LibraryView : UserControl
{
    LibraryViewModel? _library;

    public LibraryView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_library != null) _library.Removed -= FocusAfter;
            _library = (DataContext as ShellViewModel)?.Library;
            if (_library != null) _library.Removed += FocusAfter;
        };
    }

    // ── Remove from Recent loads ───────────────────────────────────────────────────────────────────

    void OnRemove(object? sender, RoutedEventArgs e) => Remove((sender as Control)?.DataContext);

    void Remove(object? card)
    {
        if (card is LoadCard c) (DataContext as ShellViewModel)?.RemoveFromRecent(c.Path);
    }

    /// <summary>A right click on a card offers it by name; the Menu key and Shift+F10 open the same menu at the ×.</summary>
    void OnLoadMenu(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control { DataContext: LoadCard card } load || RemoveButton(load) is not { } at) return;
        e.Handled = true;
        var item = new MenuItem { Header = Loc.T("Library.RemoveFromRecent"), Icon = new Icon { Kind = "close", Size = 12 } };
        item.Click += (_, _) => Remove(card);
        new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight, Items = { item } }.ShowAt(at, e.TryGetPosition(load, out _));
    }

    static Button? RemoveButton(Control load) => load.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains("unrecent"));

    /// <summary>The cards are new after one was taken off: the keys go to the × of the load now in its place, to the last
    /// one when it was the last, or to the page's first button when none is left.</summary>
    void FocusAfter(int index) => Dispatcher.UIThread.Post(() =>
    {
        if (!IsEffectivelyVisible) return;
        var to = RecentList.ItemCount > 0 && RecentList.ContainerFromIndex(Math.Min(index, RecentList.ItemCount - 1)) is { } load
            ? RemoveButton(load)
            : this.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && b.IsEffectivelyEnabled);
        to?.Focus(SheetFocus.ShowMethod(this));
    }, DispatcherPriority.Background);
}
