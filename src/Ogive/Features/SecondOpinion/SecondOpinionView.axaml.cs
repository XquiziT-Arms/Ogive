using Avalonia.Controls;

namespace Ogive.Features.SecondOpinion;

public sealed partial class SecondOpinionView : UserControl
{
    public SecondOpinionView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as SecondOpinionViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
    }
}
