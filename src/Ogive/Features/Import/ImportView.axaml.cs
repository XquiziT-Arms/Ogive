using Avalonia.Controls;

namespace Ogive.Features.Import;

public sealed partial class ImportView : UserControl
{
    public ImportView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as ImportViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
    }
}
