using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The barrel length planner's place in the shell. Kept apart from the shell's main file, which
/// only lists the sheet with the others and calls <see cref="BarrelActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public BarrelPlanner.BarrelViewModel Barrel { get; } = new();

    /// <summary>Opens the barrel length planner on the open load (the load's own powder, nothing run).</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenBarrel()
    {
        if (Session == null) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Barrel.Say = Say;
        Barrel.CurrentLoad = () => Session;
        Barrel.PowderRows = () => PowderSynth.Rows(Db, User);
        Barrel.Open(Units);
    }

    /// <summary>The Library's tile. With no load open it says to open one (the planner runs the open load),
    /// so the tile is never a silent button and stays in the Tab order.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenBarrelTile()
    {
        if (Session == null) { Say(Loc.T("LibraryTiles.BarrelNoLoad")); return; }
        OpenBarrel();
    }

    /// <summary>The search box's action for it: open the planner (with a load open).</summary>
    IEnumerable<PaletteItem> BarrelActions(string g)
    {
        if (Session == null) yield break;
        yield return new("ladder", Loc.T("BarrelPlan.Title"), Loc.T("BarrelPlan.Detail"), "", g, OpenBarrel);
    }
}
