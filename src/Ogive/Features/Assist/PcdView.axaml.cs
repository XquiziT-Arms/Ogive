using Avalonia.Controls;

namespace Ogive.Features.Assist;

public sealed partial class PcdView : UserControl
{
    public PcdView()
    {
        InitializeComponent();
        AssistView.Wire(this, Scrim);
    }
}
