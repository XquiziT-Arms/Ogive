using Ogive.Core;
using Ogive.Features.Palette;
using Ogive.Features.Workup;

namespace Ogive.Features.Shell;

/// <summary>The Workup guide's place in the shell. Kept apart from the shell's main file, which
/// only lists the sheet with the others and calls <see cref="WorkupActions"/>. The guide's steps open the sheets Ogive
/// already has (<see cref="WorkupGoTo"/>); its plans come from the Test plan sheet's file.</summary>
public sealed partial class ShellViewModel
{
    public Workup.WorkupViewModel Workup { get; } = new();

    /// <summary>Opens the Workup guide for the open load. The side file is read the first time.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenWorkup()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Workup.Say = Say;
        Workup.SayProblem = (text, e) => SayProblem(text, e);
        Workup.CurrentLoad = () => Session;
        Workup.Plans = WorkupPlans;
        Workup.PlanTitle = ConditionPlanTitle;
        Workup.PlanCharges = WorkupPlanCharges;
        Workup.Barrels = WorkupBarrels;
        Workup.LoadBarrel = link => Core.Store.Rifles.UseOf(RifleData(), link)?.Barrel;
        Workup.Go = WorkupGoTo;
        WirePlan();
        Workup.Open(Units);
    }

    IReadOnlyList<WorkupPlanChoice> WorkupPlans(Core.Store.LoadLink? load)
    {
        try { return Plan.ChoicesFor(load).Select(p => new WorkupPlanChoice(p.Id, p.Title)).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>the rifles, read once (through the Rifles sheet's own book, so both see one file).</summary>
    Core.Store.RifleFile RifleData()
    {
        Rifles.SayProblem ??= (text, e) => SayProblem(text, e);
        return Rifles.Current();
    }

    IReadOnlyList<WorkupBarrelChoice> WorkupBarrels()
    {
        var f = RifleData();
        return f.Rifles.SelectMany(r => r.Barrels.Select(b => new WorkupBarrelChoice(b.Id,
            Loc.F("Workup.BarrelTitle", r.Name.Length > 0 ? r.Name : Loc.T("Workup.BarrelUnnamed"), b.Name.Length > 0 ? b.Name : Loc.T("Workup.BarrelUnnamed")),
            Core.Store.Rifles.Rounds(b)))).ToList();
    }

    /// <summary>the barrels for Batch and Manual check: titled as the workup titles them, with the length and
    /// twist they set on a load copy.</summary>
    IReadOnlyList<Core.Store.BarrelSetup> BarrelSetups()
    {
        var f = RifleData();
        return f.Rifles.SelectMany(r => r.Barrels.Select(b => new Core.Store.BarrelSetup(b.Id,
            Loc.F("Workup.BarrelTitle", r.Name.Length > 0 ? r.Name : Loc.T("Workup.BarrelUnnamed"), b.Name.Length > 0 ? b.Name : Loc.T("Workup.BarrelUnnamed")),
            b.LengthM, b.TwistM))).ToList();
    }

    IReadOnlyList<double>? WorkupPlanCharges(string id)
    {
        try { return Plan.Data is { } f && Core.Store.RangePlans.Find(f, id) is { } p ? p.Charges.Select(c => c.MassKg).ToList() : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A step of the guide opens its sheet or page (the guide has closed itself first).</summary>
    void WorkupGoTo(WorkupGo where)
    {
        switch (where)
        {
            case WorkupGo.Plan: OpenPlan(); break;
            case WorkupGo.RangeDays: OpenConditions(); break;
            case WorkupGo.Import: if (HasLoad) OpenImport(); break;
            case WorkupGo.Stats: if (HasLoad && !PlacesShut) { Page = Page.Measured; Measure.ShowStats = true; } break;
            case WorkupGo.RangeMode: if (Workup.SelectedId.Length > 0) OpenRangeMode(Workup.SelectedId); break;
        }
    }

    /// <summary>The search box's actions for it: open the Workup guide, and start a workup.</summary>
    IEnumerable<PaletteItem> WorkupActions(string g)
    {
        yield return new("ladder", Loc.T("Workup.Title"), Loc.T("Workup.Detail"), "", g, OpenWorkup);
        yield return new("plus", Loc.T("Workup.NewAction"), Loc.T("Workup.NewActionDetail"), "", g, () =>
        {
            OpenWorkup();
            if (Workup.IsOpen && Workup.CanEdit && Workup.HasLoad) Workup.NewWorkup();
        });
    }
}
