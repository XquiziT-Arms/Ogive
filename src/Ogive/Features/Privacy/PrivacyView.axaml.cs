using Avalonia.Controls;

namespace Ogive.Features.Privacy;

public sealed partial class PrivacyView : UserControl
{
    public PrivacyView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as PrivacyViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
    }
}
