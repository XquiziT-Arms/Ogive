using Avalonia.Controls;

namespace Ogive.Features.AutoFit;

public sealed partial class AutoFitView : UserControl
{
    public AutoFitView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as AutoFitViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
    }
}
