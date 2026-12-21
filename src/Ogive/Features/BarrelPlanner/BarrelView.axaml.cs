using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Ogive.Features.BarrelPlanner;

/// <summary>The barrel length planner sheet. Enter in the typed powder's box adds it.</summary>
public sealed partial class BarrelView : UserControl
{
    public BarrelView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as BarrelViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        TypedBox.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter || DataContext is not BarrelViewModel vm) return;
            vm.AddTypedCommand.Execute(null);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }
}
