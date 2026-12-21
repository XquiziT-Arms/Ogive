using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The search box's paths to GMP's result values and to the GMP tools Ogive leaves out.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The GMP tools Ogive has no screen for: each is found by name and says so, so a search for it
    /// ends in a reason, not in nothing. Keys of their names, in GMP's menu order.</summary>
    public static readonly string[] NotInOgive =
        ["Shell.NotInOgive.Converter", "Shell.NotInOgive.BlackPowder", "Shell.NotInOgive.Leakage", "Shell.NotInOgive.Drawing"];

    /// <summary>Puts a result tile on the canvas, after the tiles shown now (recoil and the rest of GMP's
    /// default result list are one search away, without opening Make it yours).</summary>
    public void ShowTile(string id)
    {
        var now = CanvasLayout;
        if (!ResultTiles.Offered.Contains(id) || now.Tiles.Contains(id)) return;
        SetCanvasLayout(now with { Tiles = [.. now.Tiles, id] });
    }

    IEnumerable<PaletteItem> ResultActions(string g)
    {
        var shown = CanvasLayout.Tiles;
        foreach (string id in ResultTiles.Extra.Where(t => !shown.Contains(t)))
        {
            string tile = id;
            yield return new("plus", Loc.F("Yours.ShowTile", ResultTiles.Label(tile)), Loc.T("Yours.ShowTileDetail"), "", g,
                () => { ShowTile(tile); if (HasLoad) Page = Page.Canvas; });
        }
        foreach (string key in NotInOgive)
            yield return new("info", Loc.T(key), Loc.T("Shell.NotInOgive.Detail"), "", g, () => { });
    }
}
