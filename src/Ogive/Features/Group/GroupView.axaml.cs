using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ogive.Features.Group;

public sealed partial class GroupView : UserControl
{
    /// <summary>The sheet is never taller than the window less its margins (64 above, 24 below),
    /// so in a short window the target gets smaller and the column beside it scrolls instead of the card running off.</summary>
    public static readonly Avalonia.Data.Converters.IValueConverter Room = new Avalonia.Data.Converters.FuncValueConverter<double, double>(h => Math.Max(300, h - 88));
    GroupViewModel? _vm;
    // the shot row button the keys were on last: its row, which of the two it is, and how it was reached
    Button? _rowKey;
    int _rowIndex;
    bool _rowFlyer;
    NavigationMethod _rowMethod;

    public GroupView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as GroupViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        Target.Picked += (x, y, remove) => (DataContext as GroupViewModel)?.Pick(x, y, remove);
        Target.ShotMoved += (i, x, y) => (DataContext as GroupViewModel)?.MoveShot(i, x, y);
        // the distance is written on Enter as well as when the box loses focus (one undo step either way)
        DistanceBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || DataContext is not GroupViewModel vm) return;
            vm.DistanceText = DistanceBox.Text ?? "";
            e.Handled = true;
        };
        foreach (Control area in new Control[] { TargetArea, NoSheetArea })
        {
            DragDrop.SetAllowDrop(area, true);
            area.AddHandler(DragDrop.DragEnterEvent, OnPictureDrag);
            area.AddHandler(DragDrop.DragOverEvent, OnPictureDrag);
            area.AddHandler(DragDrop.DropEvent, OnPictureDrop);
        }
        ShotList.AddHandler(GotFocusEvent, (_, e) =>
        {
            if (e.Source is not Button { DataContext: GroupShot shot } b || _vm == null) return;
            (_rowKey, _rowIndex, _rowFlyer, _rowMethod) = (b, _vm.Shots.IndexOf(shot), b is Ogive.Controls.StateButton, e.NavigationMethod);
        }, handledEventsToo: true);
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) { _vm.Shots.CollectionChanged -= OnShotsChanged; _vm.Sheets.CollectionChanged -= OnSheetsChanged; }
            _vm = DataContext as GroupViewModel;
            if (_vm != null) { _vm.Shots.CollectionChanged += OnShotsChanged; _vm.Sheets.CollectionChanged += OnSheetsChanged; }
        };
    }

    /// <summary>The sheet row scrolls (many ShotMarker strings, a sheet each), so the sheet shown is scrolled
    /// into sight once the row is rebuilt.</summary>
    void OnSheetsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (_vm?.Sheets.FirstOrDefault(t => t.On) is { } on && SheetTabs.ContainerFromItem(on) is Control tab) tab.BringIntoView();
        }, DispatcherPriority.Background);

    // a load file is left to the window, which opens it
    static string? DroppedPicture(DragEventArgs e)
    {
        var paths = (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        return paths.Any(Grt.Core.GrtLoadFile.IsLoadPath) ? null : paths.FirstOrDefault();
    }

    static void OnPictureDrag(object? sender, DragEventArgs e)
    {
        if (DroppedPicture(e) == null) return;
        e.DragEffects = DragDropEffects.Copy;
        e.Handled = true;
    }

    void OnPictureDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is not GroupViewModel vm || DroppedPicture(e) is not { } path) return;
        e.Handled = true;
        _ = vm.DropPhotoAsync(path);
    }

    // rows are set in place, so only a removed row (the last ones) takes buttons away; when the keys were on one of
    // them, they go to the same button of the row now last, or to "Add shot" when no row is left
    void OnShotsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action is not (NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Reset) || _rowKey == null) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (_rowKey is not { } gone || gone.IsAttachedToVisualTree() || _vm is not { } vm) return;
            _rowKey = null;
            var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual;
            if (focused != null && focused.IsAttachedToVisualTree() && focused is not TopLevel) return;   // the keys are somewhere already
            int row = Math.Min(_rowIndex, vm.Shots.Count - 1);
            Control? next = row < 0 ? AddShotButton : ShotList.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(b => b.DataContext == vm.Shots[row] && (b is Ogive.Controls.StateButton) == _rowFlyer);
            (next ?? AddShotButton).Focus(_rowMethod);
        });
    }
}
