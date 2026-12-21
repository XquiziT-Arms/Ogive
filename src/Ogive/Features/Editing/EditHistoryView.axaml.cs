using Avalonia.Controls;

namespace Ogive.Features.Editing;

public sealed partial class EditHistoryView : UserControl
{
    public EditHistoryView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as EditHistoryViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
    }
}
