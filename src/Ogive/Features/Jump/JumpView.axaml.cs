using Avalonia.Controls;
using Avalonia.Threading;

namespace Ogive.Features.Jump;

public sealed partial class JumpView : UserControl
{
    public JumpView()
    {
        InitializeComponent();
        Ogive.Controls.SheetFocus.GiveBack(this);
        Scrim.PointerPressed += (_, _) => (DataContext as JumpViewModel)?.Close();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && IsVisible) Dispatcher.UIThread.Post(() => Read.Focus(), DispatcherPriority.Input);
        };
    }
}
