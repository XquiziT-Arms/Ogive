using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Ogive.Features.Spreads;

/// <summary>The Distribution region. The ceiling box is written when it is left or Enter is pressed
/// (one undo step), through the sheet's own write so a box that does not read keeps the sheet open, as the others do.</summary>
public sealed partial class DistributionView : UserControl
{
    public DistributionView()
    {
        InitializeComponent();
        CeilingBox.AddHandler(LostFocusEvent, (_, _) => Commit(), RoutingStrategies.Bubble);
        CeilingBox.AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } }, RoutingStrategies.Tunnel);
    }

    void Commit()
    {
        if (DataContext is not DistributionViewModel vm) return;
        vm.CommitCeiling();
    }
}
