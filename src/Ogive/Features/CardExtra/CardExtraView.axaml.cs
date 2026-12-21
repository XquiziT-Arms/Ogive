using Avalonia.Controls;

namespace Ogive.Features.CardExtra;

public sealed partial class CardExtraView : UserControl
{
    public CardExtraView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as CardExtraViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
    }
}
