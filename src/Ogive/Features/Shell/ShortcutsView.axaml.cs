using Avalonia.Controls;
using Avalonia.Input;

namespace Ogive.Features.Shell;

/// <summary>The keyboard sheet: every key the app answers to, drawn from <see cref="Shortcuts.Groups"/>.</summary>
public sealed partial class ShortcutsView : UserControl
{
    public ShortcutsView()
    {
        InitializeComponent();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        Scrim.PointerPressed += (_, _) => { if (DataContext is ShellViewModel s) s.ShortcutsOpen = false; };
        // The list scrolls by keyboard
        First.KeyDown += (_, e) => e.Handled = Scroll(First, e.Key, e.KeyModifiers);
        // Ctrl+F (⌘F) puts the keys in the filter; Down from the filter goes to the list
        DataContextChanged += (_, _) =>
        {
            if (_shell != null) _shell.FocusShortcutFilter -= FocusFilter;
            _shell = DataContext as ShellViewModel;
            if (_shell != null) _shell.FocusShortcutFilter += FocusFilter;
        };
        Filter.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && e.KeyModifiers == KeyModifiers.None) { First.Focus(NavigationMethod.Directional); e.Handled = true; }
        };
    }

    ShellViewModel? _shell;

    void FocusFilter() => Avalonia.Threading.Dispatcher.UIThread.Post(() => { Filter.Focus(NavigationMethod.Tab); Filter.SelectAll(); });

    /// <summary>Up, Down, Page Up, Page Down, Home and End scroll <paramref name="list"/>; false for any other key.</summary>
    internal static bool Scroll(ScrollViewer list, Key key, KeyModifiers mods)
    {
        if (mods != KeyModifiers.None) return false;
        switch (key)
        {
            case Key.Down: list.LineDown(); return true;
            case Key.Up: list.LineUp(); return true;
            case Key.PageDown: list.PageDown(); return true;
            case Key.PageUp: list.PageUp(); return true;
            case Key.End: list.ScrollToEnd(); return true;
            case Key.Home: list.ScrollToHome(); return true;
            default: return false;
        }
    }
}
