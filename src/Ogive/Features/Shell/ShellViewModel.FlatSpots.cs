using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Flat spots sheet's place in the shell. Kept apart from the shell's main file, which
/// only lists the sheet with the others and calls <see cref="FlatSpotsActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public FlatSpots.FlatSpotsViewModel FlatSpots { get; } = new();

    /// <summary>Opens Flat spots: where the open load's measured velocities changed least per charge step.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenFlatSpots()
    {
        if (Session == null) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        FlatSpots.CurrentLoad = () => Session;
        FlatSpots.ShowOnLadder = ShowFlatSpotsOnLadder;
        FlatSpots.Open(Units);
    }

    /// <summary>Group statistics on its ladder target view, where the stretches are shaded behind the charge plot.</summary>
    void ShowFlatSpotsOnLadder()
    {
        OpenGroupStats();
        if (GroupStats.IsOpen) GroupStats.ShowLadderCommand.Execute(null);
    }

    /// <summary>The search box's action for it: open Flat spots (with a load open).</summary>
    IEnumerable<PaletteItem> FlatSpotsActions(string g)
    {
        if (Session == null) yield break;
        yield return new("ladder", Loc.T("FlatSpots.Title"), Loc.T("FlatSpots.Detail"), "", g, OpenFlatSpots);
    }
}
