using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Ogive.Features.Bnp1List;

public sealed partial class ImportLinesView : UserControl
{
    IInputElement? _before;

    public ImportLinesView()
    {
        InitializeComponent();
        // Escape goes back to the list; Enter imports what is ticked unless a button has the keys
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (DataContext is not ImportLinesModel { IsOpen: true } ask) return;
            if (e.Key == Key.Escape) { ask.Back(); e.Handled = true; }
            else if (e.Key == Key.Enter && e.Source is not Button || e.Key == Key.Enter && e.Source is CheckBox) { ask.Import(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty) return;
            if (IsVisible)
            {
                _before = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
                Dispatcher.UIThread.Post(() => { if (IsVisible) Go.Focus(NavigationMethod.Tab); });
            }
            else
            {
                var back = _before;
                _before = null;
                Dispatcher.UIThread.Post(() =>
                {
                    if (!IsVisible && back is Control { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } c) c.Focus();
                });
            }
        };
    }
}
