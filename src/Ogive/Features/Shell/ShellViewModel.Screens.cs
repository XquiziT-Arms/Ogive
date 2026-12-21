using Ogive.Core;
using Ogive.Features.Palette;
using Ogive.Features.Screens;

namespace Ogive.Features.Shell;

/// <summary>The pop-out windows' place in the shell. The windows themselves live in
/// <see cref="ScreenWindows"/> (set by the main window as <see cref="PopOuts"/>); the shell only lists them in the
/// search box and runs a second opinion for them.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The window service; null in a host without windows (the view-model tests).</summary>
    public IPopOuts? PopOuts { get; set; }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void ShowWall() => PopOuts?.ShowWall();

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void PopOut(string? tileId) { if (tileId != null) PopOuts?.PopOut(tileId); }

    /// <summary>Runs a second opinion of a popped-out window's own on the open load, with the model as set now.</summary>
    internal void RunOpinion(SecondOpinion.SecondOpinionViewModel opinion)
    {
        opinion.CurrentLoad = () => Session;
        if (Session is { Settings: var m })   // The open load's model
            opinion.Open(Units, m.Model == Grt.Engine.InteriorModel.Bnp1, m.Bnp1HeatLoss, m.Bnp1Covolume, Model.StorePath);
        else opinion.Open(Units, Bnp1, HeatLoss, Covolume, Model.StorePath);
    }

    /// <summary>The search box's actions: pop out each tile (those that need a load only with one open), the wall view,
    /// and the next window while any is popped out.</summary>
    IEnumerable<PaletteItem> ScreensActions(string g)
    {
        if (PopOuts is not { } pop) yield break;
        foreach (var tile in ScreenTiles.All)
        {
            if (tile.NeedsLoad && Session == null) continue;
            string id = tile.Id;
            yield return new("export", Loc.F("Screens.PopOut0", tile.Title), Loc.T("Screens.PopOutDetail"), "", g, () => { Palette.Close(); pop.PopOut(id); });
        }
        yield return new("canvas", Loc.T("Screens.Wall"), Loc.T("Screens.WallDetail"), "", g, () => { Palette.Close(); pop.ShowWall(); });
        if (pop.Count > 0)
            yield return new("swap", Loc.T("Screens.NextWindow"), Loc.T("Screens.NextWindowDetail"), Mac ? "⌃F6" : "Ctrl+F6", g, () => { Palette.Close(); pop.Step(false); });
    }
}
