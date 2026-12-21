using Avalonia.Controls;

namespace Ogive.Features.Trust;

/// <summary>The trust sheet.</summary>
public sealed partial class TrustView : UserControl
{
    public TrustView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as TrustViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
    }
}
