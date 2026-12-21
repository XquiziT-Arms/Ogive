using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The season summary's place in the shell. Kept apart from the shell's main file, which
/// only lists the sheet with the others and calls <see cref="SeasonActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public Season.SeasonViewModel Season { get; } = new();

    /// <summary>Opens the summary of this year so far from the user's own records (the open loads as they are now, the
    /// loads folder, the recent loads and every load a side file links to). Nothing is written; it prints as a PDF.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenSeason()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Season.Say = Say;
        Season.SayProblem = (text, e) => SayProblem(text, e);
        Season.OpenLoads = () => Tabs.Select(t => t.Session).ToList();
        Season.LoadPaths = InsightPaths;
        Season.SettingsNow = () => Settings;
        Season.PickSave = (title, name, ext) => Host?.PickSaveFileAsync(title, name, (Loc.T("Plan.PdfKind"), "pdf")) ?? Task.FromResult<string?>(null);
        Season.PaperChosen = paper => { Prefs.CardPaper = Features.Card.CardPapers.Key(paper); Prefs.Save(); };
        Season.SetPaper(Features.Card.CardPapers.Parse(Prefs.CardPaper));
        Season.Open(Units);
    }

    /// <summary>The search box's action for it: open the season summary.</summary>
    IEnumerable<PaletteItem> SeasonActions(string g)
    {
        yield return new("clock", Loc.T("Season.Title"), Loc.T("Season.Detail"), "", g, OpenSeason);
    }
}
