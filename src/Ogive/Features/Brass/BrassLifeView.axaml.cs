using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Ogive.Features.Brass;

/// <summary>The Brass sheet's Life part (see <see cref="BrassViewModel"/>'s Life partial).</summary>
public sealed partial class BrassLifeView : UserControl
{
    public BrassLifeView()
    {
        InitializeComponent();
        // a rule box is written when it is left (one undo step), like the lot's boxes
        RuleBoxes.AddHandler(LostFocusEvent, (_, _) => (DataContext as BrassViewModel)?.Commit(), RoutingStrategies.Bubble);
    }
}
