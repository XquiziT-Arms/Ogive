using Ogive.Core;
using Ogive.Features.Palette;
using Ogive.Features.Paper;

namespace Ogive.Features.Shell;

/// <summary>The Paper sheet's place in the shell (ammo box labels, the workup report, binder pages).
/// Kept apart from the shell's main file, which only lists the sheet with the others and calls <see cref="PaperActions"/>.
/// The workups, rifles and brass lots are read through their own sheets' books, so every sheet sees one file.</summary>
public sealed partial class ShellViewModel
{
    public PaperViewModel PaperSheet { get; } = new();

    /// <summary>The Library's Paper tile opens the sheet on the labels; its switch reaches the report and the
    /// binder.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenPaperSheet() => OpenPaper(PaperKind.Labels);

    /// <summary>Opens the Paper sheet on <paramref name="kind"/>. The labels' side file is read the first time.</summary>
    public void OpenPaper(PaperKind kind)
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        var p = PaperSheet;
        p.Say = Say;
        p.SayProblem = (text, e) => SayProblem(text, e);
        p.CurrentLoad = () => Session;
        p.Settings = () => Settings;
        p.WorkupData = () =>
        {
            try { Workup.SayProblem ??= (text, e) => SayProblem(text, e); return Workup.Book().Data; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        };
        p.RifleData = () =>
        {
            try { return RifleData(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        };
        p.BrassData = () =>
        {
            try { return Brass.Current(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        };
        p.PlanTitle = ConditionPlanTitle;
        p.BinderLoads = BinderLoads;
        p.MadeLine = "Ogive " + Version + "  ·  " + EngineText;
        p.PaperChosen = paper => { Prefs.CardPaper = Features.Card.CardPapers.Key(paper); Prefs.Save(); };
        p.PickSave = (title, name) => Host?.PickSaveFileAsync(title, name, (Loc.T("Paper.PdfKind"), "pdf")) ?? Task.FromResult<string?>(null);
        p.Open(kind, Units, Features.Card.CardPapers.Parse(Prefs.CardPaper));
    }

    /// <summary>The binder's loads: the open tabs (as they are now, saved or not), then recent loads that are not open.</summary>
    IReadOnlyList<BinderSource> BinderLoads()
    {
        var list = new List<BinderSource>();
        var open = new HashSet<string>(Core.Store.BrassLots.PathComparer);
        int n = 0;
        foreach (var tab in Tabs)
        {
            var s = tab.Session;
            if (s.Path is { Length: > 0 } path) open.Add(System.IO.Path.GetFullPath(path));
            list.Add(new BinderSource("tab:" + n++, s.Path ?? "", s.Title, s.Doc.Snapshot()));
        }
        foreach (var r in Prefs.Recent)
        {
            string full;
            try { full = System.IO.Path.GetFullPath(r.Path); } catch (Exception e) when (e is ArgumentException or NotSupportedException or System.IO.PathTooLongException) { continue; }
            if (open.Contains(full) || !System.IO.File.Exists(full)) continue;
            open.Add(full);
            list.Add(new BinderSource("file:" + full, full, r.Title, null));
        }
        return list;
    }

    /// <summary>The search box's actions: the labels, the workup report and the binder pages.</summary>
    IEnumerable<PaletteItem> PaperActions(string g)
    {
        yield return new("file", Loc.T("Paper.LabelsAction"), Loc.T("Paper.LabelsActionDetail"), "", g, () => OpenPaper(PaperKind.Labels));
        yield return new("file", Loc.T("Paper.ReportAction"), Loc.T("Paper.ReportActionDetail"), "", g, () => OpenPaper(PaperKind.Report));
        yield return new("file", Loc.T("Paper.BinderAction"), Loc.T("Paper.BinderActionDetail"), "", g, () => OpenPaper(PaperKind.Binder));
    }
}
