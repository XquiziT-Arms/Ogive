using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Ogive.Features.Spreads;

public sealed partial class SpreadsView : UserControl
{
    public SpreadsView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as SpreadsViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // a box is written when it is left (one undo step)
        Boxes.AddHandler(LostFocusEvent, (_, _) => (DataContext as SpreadsViewModel)?.Commit(), RoutingStrategies.Bubble);
    }
}
