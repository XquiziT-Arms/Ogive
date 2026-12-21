using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Downrange sheet's place in the shell. Kept apart from the shell's main file, which
/// only lists the sheet with the others and calls <see cref="DownrangeActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public Downrange.DownrangeViewModel Downrange { get; } = new();

    /// <summary>Opens Downrange: the open load's trajectory, dope card and vertical spread. The side file is read the first
    /// time; the dope card's paper is the card's own choice, kept with it.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenDownrange()
    {
        if (Session == null) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Downrange.Say = Say;
        Downrange.SayProblem = (text, e) => SayProblem(text, e);
        Downrange.CurrentLoad = () => Session;
        Downrange.PickSave = (title, name, ext) => Host?.PickSaveFileAsync(title, name, (Loc.T("Plan.PdfKind"), "pdf")) ?? Task.FromResult<string?>(null);
        Downrange.PaperChosen = paper => { Prefs.CardPaper = Features.Card.CardPapers.Key(paper); Prefs.Save(); };
        Downrange.SetPaper(Features.Card.CardPapers.Parse(Prefs.CardPaper));
        Downrange.ClockChosen = clock => { Prefs.DownrangeClock = clock; Prefs.Save(); };   // app-wide, as GMP's
        Downrange.ShowClock(Prefs.DownrangeClock);
        Downrange.Open(Units);
    }

    /// <summary>The search box's action for it: open Downrange (with a load open).</summary>
    IEnumerable<PaletteItem> DownrangeActions(string g)
    {
        if (Session == null) yield break;
        yield return new("target", Loc.T("Downrange.Title"), Loc.T("Downrange.Detail"), "", g, OpenDownrange);
    }
}
