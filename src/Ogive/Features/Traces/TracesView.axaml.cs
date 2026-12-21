using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Ogive.Features.Traces;

public sealed partial class TracesView : UserControl
{
    public TracesView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as TracesViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // a box of the trace drawn is written when it is left (the changed boxes together: one undo step), and on Enter
        InputArea.AddHandler(LostFocusEvent, (_, _) => (DataContext as TracesViewModel)?.Commit(), RoutingStrategies.Bubble);
        InputArea.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && e.Source is TextBox && DataContext is TracesViewModel vm) { vm.Commit(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
    }
}
