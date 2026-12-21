using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Test plan sheet's place in the shell. Kept apart from the shell's main file, which only lists
/// the sheet with the others and calls <see cref="PlanActions"/>.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>Opens Test plan on the open load. The side file is read the first time (and only then).</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenPlan()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        WirePlan();
        Plan.Open(Session, Units, Features.Card.CardPapers.Parse(Prefs.CardPaper));
    }

    void WirePlan()
    {
        Plan.Say = Say;
        Plan.SayProblem = (text, e) => SayProblem(text, e);
        Plan.LadderCharges = PlanLadderCharges;
        Plan.LadderIsChosen = PlanLadderIsChosen;
        Plan.OverLimit = PlanOverLimit;
        Plan.PaperChosen = paper => { Prefs.CardPaper = Features.Card.CardPapers.Key(paper); Prefs.Save(); };
        Plan.PickSave = (title, name) => Host?.PickSaveFileAsync(title, name, (Loc.T("Plan.PdfKind"), "pdf")) ?? Task.FromResult<string?>(null);
    }

    /// <summary>The open load's ladder charges (kg, lowest first): the Ladder page's charge steps (the ladder is attached
    /// to the open load and forgets its steps when another load is opened), else the load's own saved ladder.</summary>
    IReadOnlyList<double>? PlanLadderCharges()
    {
        if (Ladder.Sweep is { Axis: LadderAxis.Charge } sweep && sweep.Points.Count > 0)
            return sweep.Points.Select(p => p.Value).Where(v => v > 0).Distinct().Order().ToList();
        return Session is { } s ? LadderSweep.SavedCharges(s.Doc.Snapshot()) : null;
    }

    /// <summary>True when the ladder's charges were chosen for the load: the Ladder page's charge steps are the load's
    /// saved ladder or a range the user set, or (no steps on the page) the load has a saved ladder.</summary>
    bool PlanLadderIsChosen()
    {
        if (Ladder.Sweep is { Axis: LadderAxis.Charge } sweep && sweep.Points.Count > 0) return sweep.Saved || Ladder.RangeIsMine;
        return Session is { } s && LadderSweep.SavedCharges(s.Doc.Snapshot()) is { Count: > 0 };
    }

    /// <summary>Whether the simulation puts each charge over the pressure limit (GMP's check, as the Ladder page marks a
    /// step), run on the load as it is now; null when there is no load or a run fails.</summary>
    IReadOnlyList<bool>? PlanOverLimit(IReadOnlyList<double> chargesKg)
    {
        if (Session is not { } s) return null;
        try
        {
            var snapshot = s.Doc.Snapshot();
            return chargesKg.Select(kg => Simulation.RunAt(snapshot, s.Settings, kg).Level == PressureLevel.Over).ToList();
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    /// <summary>The newest plan of the load with charges, for the Import sheet's offer.</summary>
    Core.Store.RangePlan? PlanForImport(LoadSession session)
    {
        WirePlan();   // the plan file read here first: its notice is said now
        try { return Plan.LatestFor(session); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The search box's actions for it: open Test plan, and start a plan.</summary>
    IEnumerable<PaletteItem> PlanActions(string g)
    {
        yield return new("target", Loc.T("Plan.Title"), Loc.T("Plan.Detail"), "", g, OpenPlan);
        if (Session != null)
            yield return new("plus", Loc.T("Plan.NewPlanAction"), Loc.T("Plan.NewPlanDetail"), "", g, () =>
            {
                OpenPlan();
                if (Plan.IsOpen && Plan.CanMake) Plan.NewPlan();
            });
    }
}
