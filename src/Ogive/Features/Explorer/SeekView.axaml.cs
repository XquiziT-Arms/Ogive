using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Ogive.Features.Explorer;

/// <summary>The Goal seek region of the Explorer sheet.</summary>
public sealed partial class SeekView : UserControl
{
    public SeekView()
    {
        InitializeComponent();
        // the target is written when its box is left or Enter is pressed (one undo step)
        TargetBox.AddHandler(LostFocusEvent, (_, _) => (DataContext as ExplorerViewModel)?.CommitTarget(), RoutingStrategies.Bubble);
        TargetText.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && DataContext is ExplorerViewModel vm) { vm.CommitTarget(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
    }
}
