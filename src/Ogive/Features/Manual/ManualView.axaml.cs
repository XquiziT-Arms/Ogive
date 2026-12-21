using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Ogive.Controls;

namespace Ogive.Features.Manual;

public sealed partial class ManualView : UserControl
{
    ManualViewModel? _vm;
    // the table row (by place) and button (its place among the row's buttons: Edit, Delete) that last had the keys, for Rehome
    int _rowAt = -1, _rowButton = -1;
    WeakReference<Control>? _rowFocus;

    public ManualView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => _ = (DataContext as ManualViewModel)?.TryClose();   // A typed row is asked about
        SheetFocus.FocusFirstOnShow(this);
        // Enter in a box of the form adds the published load typed in (or saves the one being edited)
        FormArea.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && e.Source is TextBox && DataContext is ManualViewModel vm) { vm.SaveRow(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        // A deleted row's buttons, Cancel edit and Undo or Redo at the end of the steps take the
        // keys with them: they go to the next row's same button, the other of Undo and Redo, or Source
        LineList.AddHandler(GotFocusEvent, (_, e) =>
        {
            if (e.Source is not Button b || b.DataContext is not ManualLine line || DataContext is not ManualViewModel vm) return;
            _rowAt = IndexOf(vm, line);
            _rowButton = LineList.ContainerFromIndex(_rowAt) is { } row ? row.GetVisualDescendants().OfType<Button>().ToList().IndexOf(b) : 0;
            _rowFocus = new(b);
        }, RoutingStrategies.Bubble);
        // Delete asks nothing and the keys move on to the next row's Delete, so a held Enter (key repeat)
        // would delete row after row. One press deletes one row: the key must come up before Enter on a Delete acts again.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter || !IsDelete(e.Source)) return;
            if (_deleteKeyHeld) { e.Handled = true; return; }
            _deleteKeyHeld = true;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyUpEvent, (_, e) => { if (e.Key == Key.Enter) _deleteKeyHeld = false; }, RoutingStrategies.Tunnel, handledEventsToo: true);
        SheetFocus.Rehome(this, lost =>
            ReferenceEquals(lost, UndoButton) ? SheetFocus.FirstLive(RedoButton, SourceBox, CloseButton)
            : ReferenceEquals(lost, RedoButton) ? SheetFocus.FirstLive(UndoButton, SourceBox, CloseButton)
            : _rowFocus != null && _rowFocus.TryGetTarget(out var row) && ReferenceEquals(row, lost) && RowButton() is { } next ? next
            : SheetFocus.FirstLive(SourceBox, CloseButton));
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.EditStarted -= OnEditStarted;
            _vm = DataContext as ManualViewModel;
            if (_vm != null) _vm.EditStarted += OnEditStarted;
        };
    }

    bool _deleteKeyHeld;

    bool IsDelete(object? source) => source is Button { DataContext: ManualLine } b && DataContext is ManualViewModel vm
        && ReferenceEquals(b.Command, vm.DeleteRowCommand);

    static int IndexOf(ManualViewModel vm, ManualLine line)
    {
        for (int i = 0; i < vm.Lines.Count; i++) if (vm.Lines[i].Id == line.Id) return i;
        return -1;
    }

    /// <summary>The button the keys were on, in the row now at that place (the next row, after a delete), else the
    /// nearest row above with buttons; null when no row has them.</summary>
    Control? RowButton()
    {
        if (_rowAt < 0 || DataContext is not ManualViewModel vm || vm.Lines.Count == 0) return null;
        int from = Math.Min(_rowAt, vm.Lines.Count - 1);
        foreach (int i in Enumerable.Range(from, vm.Lines.Count - from).Concat(Enumerable.Range(0, from).Reverse()))
        {
            if (!vm.Lines[i].Mine || LineList.ContainerFromIndex(i) is not { } row) continue;
            var buttons = row.GetVisualDescendants().OfType<Button>().ToList();
            if (buttons.Count == 0) continue;
            if (SheetFocus.FirstLive(buttons[Math.Clamp(_rowButton, 0, buttons.Count - 1)]) is { } b) return b;
        }
        return null;
    }

    // Edit fills the form, so the keys go to its first box
    void OnEditStarted()
    {
        var how = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Control now ? SheetFocus.HowFocused(now) : NavigationMethod.Unspecified;
        if (SourceBox.IsEffectivelyEnabled && SourceBox.IsEffectivelyVisible)
        {
            SourceBox.Focus(how);
            SourceBox.SelectAll();
        }
    }
}
