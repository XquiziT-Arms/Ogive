using Ogive.Core;
using Ogive.Features.Learn;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Explain and help sheet's place in the shell. Kept apart from the shell's main file, which
/// only lists the sheet with the others and calls <see cref="LearnActions"/>.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The Explain and help sheet: why the last edit moved the result, what each input does, the glossary and
    /// Ogive's own help with its safety page.</summary>
    public LearnViewModel Learn { get; } = new();

    /// <summary>Opens the sheet at a part (<see cref="LearnViewModel.WhyTab"/> …). Not under another sheet, a question or
    /// the tour.</summary>
    public void OpenLearn(string tab = LearnViewModel.WhyTab, string? term = null, string? page = null)
    {
        if (ConfirmOpen || TourOpen || (SheetHoldsLoad && !Learn.IsOpen) || Entries.IsOpen || Entry.IsOpen) return;
        Palette.Close();
        AboutOpen = ModelOpen = ShortcutsOpen = false;
        Learn.CurrentLoad = () => Session;
        Learn.KeyHint = KeyHint;   // {{key:ID}} in a page names the key the user has now
        Learn.CheckUpdates = () => _ = CheckForUpdatesAsync();
        Learn.Open(Units, tab, term, page);
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenExplain() => OpenLearn(Session != null ? LearnViewModel.WhyTab : LearnViewModel.GlossaryTab);

    /// <summary>Opens the glossary, at an entry when one is given (F1 on an input's tip).</summary>
    public void OpenGlossary(string? term = null) => OpenLearn(LearnViewModel.GlossaryTab, term);

    /// <summary>Opens the help at a page; the safety page by default when asked for on its own.</summary>
    public void OpenHelp(string? page = null) => OpenLearn(LearnViewModel.HelpTab, page: page);

    /// <summary>The help page of the sheet that is open (F1 inside it); null when its sheet has no page of its own.
    /// Every sheet to 75 has a page too. The sheets are tried in the order
    /// <see cref="Escape"/> closes them, so the page is the one of the sheet that F1 closes. Range mode keeps the Workup
    /// guide's page and F1 never closes it.
    /// The sheets of 1.0 and Make it yours now land on a page too, where a paragraph of their own
    /// (<see cref="HelpPage.Extra"/>) names them; Round76HelpUiTests fails for a sheet added later until it is mapped here.</summary>
    public string? OpenSheetHelpPage =>
        RangeMode.IsOpen ? null   // At the bench F1 never closes range mode; the Workup guide's page covers it
        : Entry.IsOpen || Entries.IsOpen ? HelpPages.Database   // your own cartridges, bullets and powders
        : Jump.IsOpen || Bore.IsOpen || Assists.Any(a => a.IsOpen) ? "inputs"   // each works out one input of the canvas
        : Synth.IsOpen ? "model"   // runs the model; its results open as new loads, the open load is not changed
        : Group.IsOpen ? "atrange"   // the hits Group statistics reads
        : Notes.IsOpen ? "days"
        : CardExtra.IsOpen ? "files"
        : Imports.IsOpen ? "days"
        : BurnRate.IsOpen || Bnp1List.IsOpen ? HelpPages.Database   // BNP1's values per powder
        : Brass.IsOpen ? (Brass.ShowsLife ? "gear" : "lots")   // Brass life is on the gear page
        : Cases.IsOpen ? "cases"
        : Plan.IsOpen ? "lots"
        : Stock.IsOpen ? (Stock.ShowsCosts ? "gear" : "lots")   // Costs is on the gear page
        : Conditions.IsOpen ? "days"
        : Equipment.IsOpen ? "gear"
        : Spreads.IsOpen ? "spreads"
        : Explorer.IsOpen ? "explorer"
        : Downrange.IsOpen ? "downrange"
        : Lots.IsOpen ? "bench"
        : Insights.IsOpen ? "model"
        : Weather.IsOpen ? "atrange"
        : Barrel.IsOpen || Typo.IsOpen || Trust.IsOpen ? "model"
        : PaperSheet.IsOpen ? "yourfiles"
        : Workup.IsOpen ? "workup"
        : Traces.IsOpen ? "model"
        : Handguns.IsOpen ? "gear"
        : Find.IsOpen ? "yourfiles"
        : Optics.IsOpen ? "atrange"
        : Privacy.IsOpen || Profiles.IsOpen ? "yourfiles"
        // Batch runs, Cases by lot and Manual check have their pages too
        : Batch.IsOpen ? "batch"
        : Manual.IsOpen ? "manual"
        : YourData.IsOpen ? "yourdata"
        : GroupStats.IsOpen ? "atrange"
        : FlatSpots.IsOpen ? "model"
        : Rifles.IsOpen ? "rifles"
        : Bullets.IsOpen ? "bench"
        : Yours.IsOpen ? "start"
        : MoveIn.IsOpen || EditHistory.IsOpen ? "yourfiles"
        : RangeHands.IsOpen ? "atrange"
        : Cast.IsOpen ? "bench"
        : Lessons.IsOpen ? "model"
        : Access.IsOpen ? "yourfiles"
        : SecondOpinion.IsOpen || Wildcat.IsOpen || BulletDrag.IsOpen ? "model"
        : Checklists.IsOpen ? "gear"
        : Match.IsOpen ? "atrange"
        : Suppressor.IsOpen ? "gear"
        : Season.IsOpen || DbChange.IsOpen || Transfer.IsOpen ? "yourfiles"   // Transfer
        : Calib.IsOpen || AutoFit.IsOpen ? "tools"   // EscapeFit closes them last; reached from the Measured place
        : null;

    /// <summary>F1 inside a sheet. The sheet closes the way Escape closes it (one that must stay open, such as a
    /// box that does not read, keeps its place and the help does not open), then its help page opens. True when it ran.</summary>
    public bool OpenHelpFromSheet()
    {
        if (OpenSheetHelpPage is not { } page || ConfirmOpen || TourOpen) return false;
        if (Imports.IsOpen) Imports.Park();   // Its files wait for it, as the other sheets' work does
        else if (Batch.IsOpen) Batch.Park();   // A run and its table wait for it too
        else Escape();
        if (SheetHoldsLoad || ConfirmOpen) return true;   // Manual check asks first about a typed line
        OpenHelp(page);
        return true;
    }

    /// <summary>The Help button in the top bar, the About sheet and the Library's first page. Inside a
    /// sheet with a page of its own it opens that page, as F1 does; elsewhere the help's first page.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void ShowHelp()
    {
        if (OpenSheetHelpPage != null && OpenHelpFromSheet()) return;
        OpenHelp(HelpPages.All[0].Id);
    }

    /// <summary>The help page on the database (the Library's foot when none was found).</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void ShowDatabaseHelp() => OpenHelp(HelpPages.Database);

    /// <summary>The help, with the keys in its search box (Ctrl+F inside the help, the palette's line).</summary>
    public void SearchHelp()
    {
        if (!Learn.IsOpen) OpenHelp(Learn.PageId.Length > 0 ? Learn.PageId : HelpPages.All[0].Id);
        if (Learn.IsOpen) Learn.StartSearch();
    }

    /// <summary>The search box's actions: the sheet, the glossary, the help and the safety page.</summary>
    IEnumerable<PaletteItem> LearnActions(string g)
    {
        if (Session != null) yield return new("info", Loc.T("Learn.Title"), Loc.T("Learn.WhyDetail"), "", g, OpenExplain);
        yield return new("search", Loc.T("Learn.Tab.Glossary"), Loc.T("Learn.GlossaryDetail"), "", g, () => OpenGlossary());
        yield return new("file", Loc.T("Learn.Tab.Help"), Loc.T("Learn.HelpDetail"), "", g, () => OpenHelp(HelpPages.All[0].Id));
        yield return new("search", Loc.T("HelpR79.PaletteSearch"), Loc.T("HelpR79.PaletteSearchDetail"), "", g, SearchHelp);
        yield return new("shield", Loc.T("Guide.safety.Title"), Loc.T("Learn.SafetyDetail"), "", g, () => OpenHelp(HelpPages.Safety));
    }
}
