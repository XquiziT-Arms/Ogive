using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Ogive.Features.Paper;

public sealed partial class PaperView : UserControl
{
    public PaperView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as PaperViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // a label box is written when it is left (one undo step)
        LabelBoxes.AddHandler(LostFocusEvent, (_, _) => (DataContext as PaperViewModel)?.Commit(), RoutingStrategies.Bubble);
    }
}
