using Ogive.Core;

namespace Ogive.Features.Shell;

/// <summary>The Spreads sheet's Distribution region in the shell: where its PDF and CSV are saved,
/// and the paper (the card's own choice, kept with it).</summary>
public sealed partial class ShellViewModel
{
    void WireDistribution()
    {
        var d = Spreads.Distribution;
        d.PickSave = (title, name, ext) => Host?.PickSaveFileAsync(title, name,
            ext == "csv" ? (Loc.T("Shell.CommaSeparatedValues"), "csv") : (Loc.T("Plan.PdfKind"), "pdf")) ?? Task.FromResult<string?>(null);
        d.PaperChosen = paper => { Prefs.CardPaper = Features.Card.CardPapers.Key(paper); Prefs.Save(); };
        d.SetPaper(Features.Card.CardPapers.Parse(Prefs.CardPaper));
    }
}
