using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Second opinion sheet's place in the shell. Kept apart from the shell's main file, which only
/// lists the sheet with the others and calls <see cref="SecondOpinionActions"/>.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The open load through GMP's models side by side: Gordon's and BNP1 at each heat loss GMP offers.</summary>
    public SecondOpinion.SecondOpinionViewModel SecondOpinion { get; } = new();

    /// <summary>The Library's Second opinion tile. With no load open it says what the sheet needs
    /// instead of doing nothing, as the barrel planner's tile does.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenSecondOpinionTile()
    {
        if (Session == null) { Say(Loc.T("HelpR77.SecondNoLoad")); return; }
        OpenSecondOpinion();
    }

    /// <summary>Opens the sheet on the open load: the model in use is marked, BNP1 runs with the covolume as set, and the
    /// BNP1 powders are read from the app's file into a store of the sheet's own (the app's store is not touched).</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenSecondOpinion()
    {
        if (Session == null || ConfirmOpen || TourOpen || (SheetHoldsLoad && !SecondOpinion.IsOpen) || Entries.IsOpen || Entry.IsOpen) return;
        Palette.Close();
        AboutOpen = ModelOpen = ShortcutsOpen = false;
        SecondOpinion.CurrentLoad = () => Session;
        var m = Session.Settings;   // The open load's model ("This tab only" may give it its own)
        SecondOpinion.Open(Units, m.Model == Grt.Engine.InteriorModel.Bnp1, m.Bnp1HeatLoss, m.Bnp1Covolume, Model.StorePath);
    }

    /// <summary>The search box's action for it (with a load open).</summary>
    IEnumerable<PaletteItem> SecondOpinionActions(string g)
    {
        if (Session == null) yield break;
        yield return new("swap", Loc.T("Second.Title"), Loc.T("Second.Detail"), "", g, OpenSecondOpinion);
    }
}
