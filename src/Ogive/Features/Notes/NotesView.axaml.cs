using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ogive.Features.Notes;

public sealed partial class NotesView : UserControl
{
    NotesViewModel? _vm;

    public NotesView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as NotesViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // a title or text is written when its box is left (one undo step), as GMP's note is when it loses focus
        TitleBox.LostFocus += (_, _) => (DataContext as NotesViewModel)?.Commit();
        BodyBox.LostFocus += (_, _) => (DataContext as NotesViewModel)?.Commit();
        AddHandler(KeyDownEvent, OnKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.Reloaded -= OnReloaded;
            _vm = DataContext as NotesViewModel;
            if (_vm != null) _vm.Reloaded += OnReloaded;
        };
    }

    /// <summary>The command key with Z takes back the load's last step (a note deleted), with Shift (or Y)
    /// puts it back, as the header's buttons do; the window's own Undo is shut while the sheet holds the load. A text box
    /// with typing of its own to take back undoes that first.</summary>
    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || DataContext is not NotesViewModel vm || !vm.IsOpen) return;
        var top = TopLevel.GetTopLevel(this);
        var hot = Avalonia.Application.Current?.PlatformSettings?.HotkeyConfiguration;
        bool undo = hot?.Undo is { Count: > 0 } u ? u.Any(k => k.Matches(e)) : Ogive.Features.Calib.CalibView.UndoKey(e.Key, e.KeyModifiers, OperatingSystem.IsMacOS());
        bool redo = !undo && (hot?.Redo is { Count: > 0 } r ? r.Any(k => k.Matches(e)) : RedoKey(e.Key, e.KeyModifiers, OperatingSystem.IsMacOS()));
        if (!undo && !redo) return;
        if (top?.FocusManager?.GetFocusedElement() is TextBox box && (undo ? box.CanUndo : box.CanRedo)) return;
        if (undo && vm.CanUndo) vm.Undo();
        else if (redo && vm.CanRedo) vm.Redo();
        e.Handled = true;
    }

    /// <summary>The Redo key when the system names none: Shift+⌘Z on the Mac, Ctrl+Y or Shift+Ctrl+Z elsewhere.</summary>
    internal static bool RedoKey(Key key, KeyModifiers mods, bool mac) => mac
        ? key == Key.Z && mods == (KeyModifiers.Meta | KeyModifiers.Shift)
        : key == Key.Y && mods == KeyModifiers.Control || key == Key.Z && mods == (KeyModifiers.Control | KeyModifiers.Shift);

    // When the control that had the keyboard went away with the change (a note deleted, Move up
    // now disabled at the top, a row taken out), the keys go to the chosen note's row, or to Add when there is none,
    // with the ring when they were on a control reached by the keyboard. A pick keeps its own row, which is not rebuilt.
    void OnReloaded()
    {
        if (!IsVisible || TopLevel.GetTopLevel(this) is not { } top) return;
        var before = top.FocusManager?.GetFocusedElement() as Control;
        if (before != null && !this.IsVisualAncestorOf(before)) return;   // the keys are elsewhere: leave them
        var how = before != null ? Ogive.Controls.SheetFocus.HowFocused(before) : NavigationMethod.Unspecified;
        Dispatcher.UIThread.Post(() =>
        {
            if (top.FocusManager?.GetFocusedElement() is Control now && now.IsEffectivelyEnabled && now.IsEffectivelyVisible && now.IsAttachedToVisualTree()) return;
            FocusChosen(how);
        });
    }

    /// <summary>Gives the keys to the chosen note's row, or to Add when the load has no notes.</summary>
    internal void FocusChosen(NavigationMethod how)
    {
        if (_vm == null) return;
        int at = -1;
        for (int i = 0; i < _vm.Rows.Count; i++) if (_vm.Rows[i].On) at = i;
        Control? target = at >= 0 ? List.ContainerFromIndex(at) is { } c ? FirstFocusable(c) : null : AddButton;
        target?.Focus(how);
    }

    static Control? FirstFocusable(Control c) =>
        c.Focusable ? c : c.GetVisualDescendants().OfType<Control>().FirstOrDefault(x => x.Focusable && x.IsEffectivelyEnabled);
}
