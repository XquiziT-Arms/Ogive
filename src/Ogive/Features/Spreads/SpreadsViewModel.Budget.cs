using Grt.Core;

namespace Ogive.Features.Spreads;

/// <summary>The Spreads sheet's seams for the tolerance budget. The Budget tab shows once there is a
/// result to share out (<see cref="HasBudget"/>), and goes back to the Result tab when the result is cleared.</summary>
public sealed partial class SpreadsViewModel
{
    /// <summary>The tolerance budget (the Budget region).</summary>
    public BudgetViewModel Budget { get; }

    /// <summary>The units the sheet shows now.</summary>
    internal UnitSet UnitsNow => _units;

    /// <summary>A run of the sheet or of the budget started or ended: the boxes, Run, Undo and Redo follow. While the budget
    /// runs they are locked rather than cancelling it (S5): a budget can take minutes, and the budget's Cancel is the one
    /// way to stop it, so a click on the Result tab never throws its work away.</summary>
    internal void BusyChanged()
    {
        OnPropertyChanged(nameof(CanEdit));
        foreach (var r in Rows) r.CanEdit = CanEdit;
        bool link = Link != null;
        CanUndo = _book?.CanUndo == true && link && !Busy;
        CanRedo = _book?.CanRedo == true && link && !Busy;
        CanRun = CurrentLoad() != null && !Busy;
    }

    /// <summary>The Budget tab shows or hides with the result.</summary>
    internal void BudgetShownChanged()
    {
        Tabs[2].Shown = HasBudget;
        OnPropertyChanged(nameof(HasBudget));
        OnPropertyChanged(nameof(HasTabs));
        if (!HasBudget && Tab == BudgetTab) Tab = ResultTab;
    }
}
