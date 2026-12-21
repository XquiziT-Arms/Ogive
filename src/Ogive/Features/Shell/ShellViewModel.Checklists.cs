using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Checklists sheet's place in the shell. Kept apart from the shell's main file, which only lists
/// the sheet with the others and calls <see cref="ChecklistsActions"/>.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The Checklists sheet: the user's step lists for a loading session and a range day, and the runs
    /// of them, kept in a side file. Reminders only.</summary>
    public Checklists.ChecklistsViewModel Checklists { get; } = new();

    /// <summary>Opens Checklists on the lists. The side file is read the first time (and only then).</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenChecklists()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        WireChecklists();
        Checklists.Open(Session, Features.Card.CardPapers.Parse(Prefs.CardPaper));
    }

    void WireChecklists()
    {
        Checklists.Say = Say;
        Checklists.SayProblem = (text, e) => SayProblem(text, e);
        Checklists.PaperChosen = paper => { Prefs.CardPaper = Features.Card.CardPapers.Key(paper); Prefs.Save(); };
        Checklists.PickSave = (title, name) => Host?.PickSaveFileAsync(title, name, (Loc.T("Plan.PdfKind"), "pdf")) ?? Task.FromResult<string?>(null);
    }

    /// <summary>The search box's actions for it: open Checklists, and open its runs.</summary>
    IEnumerable<PaletteItem> ChecklistsActions(string g)
    {
        yield return new("check", Loc.T("Checklists.Title"), Loc.T("Checklists.Detail"), "", g, OpenChecklists);
        yield return new("check", Loc.T("Checklists.RunsAction"), Loc.T("Checklists.RunsActionDetail"), "", g, () =>
        {
            Palette.Close();
            AboutOpen = ModelOpen = false;
            WireChecklists();
            Checklists.OpenRuns(Session, Features.Card.CardPapers.Parse(Prefs.CardPaper));
        });
    }
}
