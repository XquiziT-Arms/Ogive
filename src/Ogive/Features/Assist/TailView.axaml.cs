using Avalonia.Controls;

namespace Ogive.Features.Assist;

public sealed partial class TailView : UserControl
{
    public TailView()
    {
        InitializeComponent();
        AssistView.Wire(this, Scrim);
    }
}
