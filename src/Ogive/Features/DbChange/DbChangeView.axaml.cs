using Avalonia.Controls;

namespace Ogive.Features.DbChange;

public sealed partial class DbChangeView : UserControl
{
    public DbChangeView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as DbChangeViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
    }
}
