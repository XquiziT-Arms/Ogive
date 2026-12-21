using Avalonia.Controls;

namespace Ogive.Features.Transfer;

public sealed partial class TransferView : UserControl
{
    public TransferView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as TransferViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
    }
}
