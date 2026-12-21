using Avalonia.Controls;

namespace Ogive.Features.Assist;

public sealed partial class TempCoeffView : UserControl
{
    public TempCoeffView()
    {
        InitializeComponent();
        AssistView.Wire(this, Scrim);
    }
}
