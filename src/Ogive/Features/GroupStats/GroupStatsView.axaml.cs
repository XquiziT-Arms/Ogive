using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Ogive.Features.GroupStats;

public sealed partial class GroupStatsView : UserControl
{
    public GroupStatsView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as GroupStatsViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // a box (the shots, a charge) is written when it is left, and when Enter is pressed in it
        InputArea.AddHandler(LostFocusEvent, (_, e) => { if (e.Source is TextBox) (DataContext as GroupStatsViewModel)?.Commit(); }, RoutingStrategies.Bubble);
        InputArea.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && e.Source is TextBox && DataContext is GroupStatsViewModel vm) { vm.Commit(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
    }
}
