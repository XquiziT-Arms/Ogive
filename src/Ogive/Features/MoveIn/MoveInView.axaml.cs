using Avalonia.Controls;

namespace Ogive.Features.MoveIn;

public sealed partial class MoveInView : UserControl
{
    public MoveInView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as MoveInViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
    }
}
