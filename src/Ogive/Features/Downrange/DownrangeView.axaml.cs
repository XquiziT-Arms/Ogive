using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Ogive.Features.Downrange;

public sealed partial class DownrangeView : UserControl
{
    public DownrangeView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as DownrangeViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // a box is written when it is left (the changed boxes together: one undo step), and when Enter is pressed in it
        InputArea.AddHandler(LostFocusEvent, (_, _) => (DataContext as DownrangeViewModel)?.Commit(), RoutingStrategies.Bubble);
        InputArea.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && e.Source is TextBox && DataContext is DownrangeViewModel vm) { vm.Commit(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
    }
}
