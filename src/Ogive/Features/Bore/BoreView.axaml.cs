using Avalonia.Controls;
using Avalonia.Threading;

namespace Ogive.Features.Bore;

public sealed partial class BoreView : UserControl
{
    public BoreView()
    {
        InitializeComponent();
        Ogive.Controls.SheetFocus.GiveBack(this);
        Scrim.PointerPressed += (_, _) => (DataContext as BoreViewModel)?.Close();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && IsVisible)
                Dispatcher.UIThread.Post(() => { ZBox.Focus(); ZBox.SelectAll(); }, DispatcherPriority.Input);
        };
    }
}
