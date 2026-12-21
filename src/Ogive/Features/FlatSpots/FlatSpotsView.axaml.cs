using Avalonia.Controls;

namespace Ogive.Features.FlatSpots;

public sealed partial class FlatSpotsView : UserControl
{
    public FlatSpotsView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as FlatSpotsViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
    }
}
