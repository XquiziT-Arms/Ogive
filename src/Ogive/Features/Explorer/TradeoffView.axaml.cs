using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Ogive.Features.Explorer;

/// <summary>The Trade-off region. Enter in the typed powder's box adds it.</summary>
public sealed partial class TradeoffView : UserControl
{
    public TradeoffView()
    {
        InitializeComponent();
        TypedBox.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter || DataContext is not TradeoffViewModel vm) return;
            vm.AddTypedCommand.Execute(null);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }
}
