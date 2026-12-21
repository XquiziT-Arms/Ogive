using Avalonia.Controls;
using Avalonia.Threading;

namespace Ogive.Features.Wildcat;

public sealed partial class WildcatView : UserControl
{
    public WildcatView()
    {
        InitializeComponent();
        Ogive.Controls.SheetFocus.GiveBack(this);
        Scrim.PointerPressed += (_, _) => (DataContext as WildcatViewModel)?.Close();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && IsVisible)
                Dispatcher.UIThread.Post(() => QueryBox.Focus(), DispatcherPriority.Input);
        };
    }
}
