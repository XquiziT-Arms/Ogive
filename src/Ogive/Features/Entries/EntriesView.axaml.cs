using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Ogive.Features.Entries;

public sealed partial class EntriesView : UserControl
{
    /// <summary>The sheet's greatest height: the window's, less the room above (the bar and tabs) and below.</summary>
    public static readonly IValueConverter Room = new FuncValueConverter<double, double>(h => Math.Max(420, h - 88));

    /// <summary>The sheet's greatest width: the window's, less its side margins, so a wide sheet narrows at the least window
    /// instead of running past both edges (2.0 access, A8).</summary>
    public static readonly IValueConverter Across = new FuncValueConverter<double, double>(w => Math.Max(420, w - 48));

    public EntriesView()
    {
        InitializeComponent();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // the picture picker, the UBCS chart and the link for all listed are sheets over this one: the keys go in, and back to the button
        Ogive.Controls.SheetFocus.Nested(this, PickerLayer);
        Ogive.Controls.SheetFocus.Nested(this, ChartLayer);
        Ogive.Controls.SheetFocus.Nested(this, LinkLayer);
        RowList.AddHandler(PointerPressedEvent, RowPressed, RoutingStrategies.Tunnel);
        RowList.AddHandler(KeyDownEvent, RowKey, RoutingStrategies.Tunnel);
        Scrim.PointerPressed += (_, _) => (DataContext as EntriesViewModel)?.CloseCommand.Execute(null);
    }

    static KeyModifiers Command => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    /// <summary>Ctrl (⌘ on a Mac)+click adds or drops a row, Shift+click selects up to it. A plain click is the
    /// button's own.</summary>
    async void RowPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not EntriesViewModel vm || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (!shift && !e.KeyModifiers.HasFlag(Command)) return;
        if ((e.Source as Visual)?.FindAncestorOfType<Button>(true) is not { DataContext: EntryRow row } button) return;
        e.Handled = true;
        button.Focus();
        await (shift ? vm.ExtendTo(row) : vm.Toggle(row));
    }

    /// <summary>Shift+Up and Shift+Down stretch the selection, Ctrl+A (⌘A) takes every row listed.</summary>
    async void RowKey(object? sender, KeyEventArgs e)
    {
        if (DataContext is not EntriesViewModel vm) return;
        if (e.KeyModifiers == KeyModifiers.Shift && e.Key is (Key.Up or Key.Down))
        {
            e.Handled = true;
            await vm.ExtendBy(e.Key == Key.Up ? -1 : 1);
            if (vm.Lead is { } lead) RowList.ContainerFromItem(lead)?.FindDescendantOfType<Button>(true)?.Focus(NavigationMethod.Directional);
        }
        else if (e.Key == Key.A && e.KeyModifiers == Command)
        {
            e.Handled = true;
            await vm.SelectAll();
        }
    }
}
