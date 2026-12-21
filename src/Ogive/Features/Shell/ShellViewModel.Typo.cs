using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The typo check's place in the shell. Kept apart from the shell's main file, which only
/// lists the sheet with the others, calls <see cref="TypoActions"/> and tells the check of each run.</summary>
public sealed partial class ShellViewModel
{
    public Typo.TypoViewModel Typo { get; } = new();

    bool _typoWired;

    void WireTypo()
    {
        if (_typoWired) return;
        _typoWired = true;
        Typo.Say = Say;
        Typo.SayProblem = (text, e) => SayProblem(text, e);
        Typo.CurrentLoad = () => Session;
        Typo.Db = () => Db;
        Typo.ShowField = f => { Page = Page.Canvas; Canvas.FocusField(f); };
    }

    /// <summary>A run of the open load: the flags (and the canvas's chip) are worked out again.</summary>
    void TypoSimulated(Simulation sim)
    {
        WireTypo();
        Typo.Refresh(sim);
    }

    /// <summary>Opens the typo check on the open load.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenTypo()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        WireTypo();
        Typo.OpenSheet(Units);
    }

    /// <summary>The search box's action for it: open the typo check.</summary>
    IEnumerable<PaletteItem> TypoActions(string g)
    {
        yield return new("alert", Loc.T("Typo.Title"), Loc.T("Typo.Detail"), "", g, OpenTypo);
    }
}
