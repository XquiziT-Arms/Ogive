using Avalonia.Controls;
using Avalonia.Threading;

namespace Ogive.Features.BulletDrag;

public sealed partial class BulletDragView : UserControl
{
    public BulletDragView()
    {
        InitializeComponent();
        Ogive.Controls.SheetFocus.GiveBack(this);
        Scrim.PointerPressed += (_, _) => (DataContext as BulletDragViewModel)?.Close();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && IsVisible)
                Dispatcher.UIThread.Post(() => NoseBox.Focus(), DispatcherPriority.Input);
        };
    }
}
