using Avalonia.Controls;
using Ogive.Features.Shell;

namespace Ogive.Features.Ladder;

public sealed partial class LadderGridView : UserControl
{
    public LadderGridView()
    {
        InitializeComponent();
        Cells.Picked += i => Vm?.Select(i);
        Cells.DoubleTapped += (_, _) => (DataContext as ShellViewModel)?.ApplyLadderStepCommand.Execute(null);
        // Enter on a cell (or a screen reader's invoke): the same apply as the button, with its over-limit question
        Cells.Activated += _ => (DataContext as ShellViewModel)?.ApplyLadderStepCommand.Execute(null);
    }

    LadderGridViewModel? Vm => (DataContext as ShellViewModel)?.Ladder.TwoWay;
}
