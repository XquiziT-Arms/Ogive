using Ogive.Core;

namespace Ogive.Features.Shell;

/// <summary>The Explorer sheet's Trade-off region in the shell: where its PDF and CSV are saved,
/// and the paper (the card's own choice, kept with it).</summary>
public sealed partial class ShellViewModel
{
    void WireTradeoff()
    {
        var t = Explorer.Tradeoff;
        t.PickSave = (title, name, ext) => Host?.PickSaveFileAsync(title, name,
            ext == "csv" ? (Loc.T("Shell.CommaSeparatedValues"), "csv") : (Loc.T("Plan.PdfKind"), "pdf")) ?? Task.FromResult<string?>(null);
        t.PaperChosen = paper => { Prefs.CardPaper = Features.Card.CardPapers.Key(paper); Prefs.Save(); };
        t.SetPaper(Features.Card.CardPapers.Parse(Prefs.CardPaper));
    }
}
