using Avalonia.Controls;
using Avalonia.Threading;

namespace Ogive.Features.BurnRate;

public sealed partial class BurnRateView : UserControl
{
    public BurnRateView()
    {
        InitializeComponent();
        Ogive.Controls.SheetFocus.GiveBack(this);
        Scrim.PointerPressed += (_, _) => (DataContext as BurnRateViewModel)?.Close();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && IsVisible)
                Dispatcher.UIThread.Post(() => { BaBox.Focus(); BaBox.SelectAll(); }, DispatcherPriority.Input);
        };
    }
}
