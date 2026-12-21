using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Ogive.Features.TextAsk;

public sealed partial class TextAskView : UserControl
{
    IInputElement? _before;

    public TextAskView()
    {
        InitializeComponent();
        // Enter in the box answers and Escape anywhere in the panel goes back; neither reaches the sheet behind it
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (DataContext is not TextAskModel { IsOpen: true } ask) return;
            if (e.Key == Key.Enter && e.Source is TextBox) { ask.Done(); e.Handled = true; }
            else if (e.Key == Key.Escape) { ask.Back(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty) return;
            if (IsVisible)
            {
                _before = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
                Dispatcher.UIThread.Post(() =>
                {
                    if (!IsVisible) return;
                    AskBox.Focus(NavigationMethod.Tab);
                    AskBox.SelectAll();
                });
            }
            else
            {
                // the keys go back to where they were in the sheet (a next question takes them again)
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
