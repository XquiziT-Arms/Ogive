using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Spreads sheet's place in the shell. Kept apart from the shell's main file, which only lists the
/// sheet with the others and calls <see cref="SpreadsActions"/>.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>Opens Spreads: the Monte Carlo of the open load's own variation. The side file is read the first time.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenSpreads()
    {
        if (Session == null) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Spreads.Say = Say;
        Spreads.SayProblem = (text, e) => SayProblem(text, e);
        Spreads.CurrentLoad = () => Session;
        WireDistribution();
        Spreads.Open(Units);
    }

    /// <summary>The search box's action for it: open Spreads (with a load open).</summary>
    IEnumerable<PaletteItem> SpreadsActions(string g)
    {
        if (Session == null) yield break;
        yield return new("sliders", Loc.T("Spreads.Title"), Loc.T("Spreads.Detail"), "", g, OpenSpreads);
    }
}
