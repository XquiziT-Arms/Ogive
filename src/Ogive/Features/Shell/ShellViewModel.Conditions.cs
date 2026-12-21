using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Range days sheet's place in the shell. Kept apart from the shell's main file, which only lists
/// the sheet with the others and calls <see cref="ConditionsActions"/>. The test plans a day can be linked to come from
/// the Test plan sheet's file (<see cref="ConditionPlans"/>, <see cref="ConditionPlanTitle"/>): the plans of the day's
/// load, by its title; the day keeps only the plan's id.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>Opens Range days: the conditions of the user's days at the range. The side file is read the first time.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenConditions()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Conditions.Say = Say;
        Conditions.SayProblem = (text, e) => SayProblem(text, e);
        Conditions.CurrentLoad = () => Session;
        Conditions.SearchFolders = () => new[] { _loadsFolder }
            .Concat(Prefs.Recent.Select(r => SafeFolder(r.Path))).Where(f => f.Length > 0).Distinct(Core.Store.BrassLots.PathComparer).ToList();
        Conditions.PickFolder = title => Host?.PickFolderAsync(title) ?? Task.FromResult<string?>(null);
        Conditions.Plans = ConditionPlans;
        Conditions.PlanTitle = ConditionPlanTitle;
        WirePlan();   // The plan file read here first says its notice
        Conditions.Open(Units);
    }

    /// <summary>The test plans of a day's load (with charges, oldest first); none when the plan file cannot be read.</summary>
    IReadOnlyList<Features.Conditions.RangePlanChoice> ConditionPlans(Core.Store.LoadLink? load)
    {
        try { return Plan.ChoicesFor(load).Select(p => new Features.Conditions.RangePlanChoice(p.Id, p.Title)).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>A linked plan's title (null: no such plan, so the day says its plan was deleted).</summary>
    string? ConditionPlanTitle(string id)
    {
        try { return Plan.TitleOf(id); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The search box's actions for it: open Range days, and start a day.</summary>
    IEnumerable<PaletteItem> ConditionsActions(string g)
    {
        yield return new("target", Loc.T("RangeDay.Title"), Loc.T("RangeDay.Detail"), "", g, OpenConditions);
        yield return new("plus", Loc.T("RangeDay.NewDayAction"), Loc.T("RangeDay.NewDayDetail"), "", g, () =>
        {
            OpenConditions();
            if (Conditions.IsOpen && Conditions.CanEdit) Conditions.NewDay();
        });
    }
}
