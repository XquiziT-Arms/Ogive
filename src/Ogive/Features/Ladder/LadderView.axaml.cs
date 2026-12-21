using Avalonia.Controls;
using Ogive.Features.Shell;

namespace Ogive.Features.Ladder;

public sealed partial class LadderView : UserControl
{
    public LadderView()
    {
        InitializeComponent();
        Chart.Picked += i => Vm?.Select(i);
        List.SelectionChanged += (_, _) => { if (List.SelectedIndex >= 0) Vm?.Select(List.SelectedIndex); };
        List.DoubleTapped += (_, _) => (DataContext as ShellViewModel)?.ApplyLadderStepCommand.Execute(null);
    }

    LadderViewModel? Vm => (DataContext as ShellViewModel)?.Ladder;
}
