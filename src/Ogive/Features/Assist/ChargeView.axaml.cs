using Avalonia.Controls;

namespace Ogive.Features.Assist;

public sealed partial class ChargeView : UserControl
{
    public ChargeView()
    {
        InitializeComponent();
        AssistView.Wire(this, Scrim);
    }
}
