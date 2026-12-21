using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Ogive.Features.Calib;

public sealed partial class CalibView : UserControl
{
    /// <summary>The sheet's height limit: the window less a margin, so a long list scrolls inside the sheet.</summary>
    public static readonly IValueConverter Inset = new FuncValueConverter<double, double>(h => Math.Max(320, h - 48));

    public CalibView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => _ = (DataContext as CalibViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        // Enter in a value or the distance box takes what was typed, as leaving the box does; it does not start
        // a fit (the default button) with the value from before
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter || e.Handled || e.Source is not TextBox box || DataContext is not CalibViewModel { TextAsk.IsOpen: false }) return;
            if (BindingOperations.GetBindingExpressionBase(box, TextBox.TextProperty) is not { } text) return;
            text.UpdateSource();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }

    /// <summary>The command key with Z takes back this sheet's last Save, as its Undo button does. The
    /// sheet is modal, so the window's own Undo and the search box are shut while it is open. When the focused text
    /// box has typing of its own to take back, the key undoes that first (the sheet opens with the focus in a box).</summary>
    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || DataContext is not CalibViewModel vm || !vm.IsOpen || vm.TextAsk.IsOpen) return;
        var top = TopLevel.GetTopLevel(this);
        if (top?.FocusManager?.GetFocusedElement() is TextBox { CanUndo: true }) return;
        // the system's own Undo keys, as a text box has them; else ⌘Z on the Mac and Ctrl+Z elsewhere
        bool undo = Avalonia.Application.Current?.PlatformSettings?.HotkeyConfiguration.Undo is { Count: > 0 } keys
            ? keys.Any(k => k.Matches(e))
            : UndoKey(e.Key, e.KeyModifiers, OperatingSystem.IsMacOS());
        e.Handled = undo && vm.UndoCommand.CanExecute(null) && Run(vm);
    }

    static bool Run(CalibViewModel vm) { vm.UndoCommand.Execute(null); return true; }

    /// <summary>The Undo key when the system names none: ⌘Z on the Mac, Ctrl+Z elsewhere, without Shift or Alt.</summary>
    internal static bool UndoKey(Key key, KeyModifiers mods, bool mac) =>
        key == Key.Z && mods == (mac ? KeyModifiers.Meta : KeyModifiers.Control);
}
