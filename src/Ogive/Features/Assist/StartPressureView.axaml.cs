using Avalonia.Controls;

namespace Ogive.Features.Assist;

public sealed partial class StartPressureView : UserControl
{
    public StartPressureView()
    {
        InitializeComponent();
        AssistView.Wire(this, Scrim);
    }
}
