using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Brass sheet's Life part in the shell: it reads the range days the Range days sheet
/// holds and the case measurements the Cases sheet holds, and the search box finds it. Kept apart from the shell's main
/// file, which only calls <see cref="WireBrassLife"/> and <see cref="BrassLifeActions"/>.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>Called once from the constructor.</summary>
    void WireBrassLife()
    {
        Brass.RangeDayData = () => Conditions.Data;
        Brass.CasesData = () => Cases.Book().Data;
    }

    /// <summary>Opens Brass on the Life part of the open load's lot (else the chosen lot).</summary>
    public void OpenBrassLife()
    {
        OpenBrass();
        if (!Brass.IsOpen) return;
        Brass.ChooseLotOfOpenLoad();
        Brass.ChoosePart(Brass.Parts.First(p => p.Key == Features.Brass.BrassViewModel.LifePart));
    }

    /// <summary>The search box's actions for it.</summary>
    IEnumerable<PaletteItem> BrassLifeActions(string g)
    {
        yield return new("clock", Loc.T("Brass.Life.Action"), Loc.T("Brass.Life.ActionDetail"), "", g, OpenBrassLife);
    }
}
