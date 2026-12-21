using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Access;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Accessibility page's place in the shell. Kept apart from the shell's main file,
/// which only lists the sheet with the others, calls <see cref="WireAccess"/> and <see cref="AccessActions"/>.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The Accessibility page: the reading options, charts as tables, less motion, the chart colours.</summary>
    public AccessViewModel Access { get; } = new();

    /// <summary>The page's options come from the preferences, are saved as they are switched and put to work at once:
    /// the window's look through the host, every chart's table through <see cref="DrawnChart.TablesAlways"/>.</summary>
    void WireAccess()
    {
        // wired before the shell settles its own motion setting: take it the way the shell will
        Access.Load(Prefs, Prefs.ReduceMotion ?? OsMotion.Known ?? true);
        DrawnChart.TablesAlways = Prefs.ChartTables;
        Access.Changed = a =>
        {
            Prefs.EasyRead = a.EasyRead;
            Prefs.WideSpacing = a.WideSpacing;
            Prefs.BigTargets = a.BigTargets;
            Prefs.ChartTables = a.ChartTables;
            Prefs.Save();
            DrawnChart.TablesAlways = a.ChartTables;
            Host?.ApplyAccess(a.Look);
        };
        Access.MotionChanged = reduced => ReduceMotion = reduced;
        Access.ShowKeys = () => { Access.Close(); ShowShortcuts(); };
        PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ReduceMotion)) Access.ShowMotion(ReduceMotion); };
        Access.PropertyChanged += (who, e) =>
        {
            if (e.PropertyName is not ("IsOpen" or null or "")) return;
            OnPropertyChanged(nameof(SheetHoldsLoad));
            CrashLog.NoteSheet(Page.ToString(), who);
        };
    }

    /// <summary>Opens the page. Not under another sheet, a question or the tour.</summary>
    public void OpenAccess()
    {
        if (ConfirmOpen || TourOpen || (SheetHoldsLoad && !Access.IsOpen) || Entries.IsOpen || Entry.IsOpen) return;
        Palette.Close();
        AboutOpen = ModelOpen = ShortcutsOpen = false;
        Access.ShowMotion(ReduceMotion);
        Access.Open();
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void ShowAccess() => OpenAccess();

    /// <summary>The search box's actions: the page, and each option switched straight from the search box.</summary>
    IEnumerable<PaletteItem> AccessActions(string g)
    {
        // A switch's title says on or off, so each switch has one id of its own (the recent list keeps it)
        yield return new("eye", Loc.T("Access.Title"), Loc.T("Access.ActionDetail"), "", g, OpenAccess) { Id = "key:Access.Title", Aliases = ["accessibility"] };
        yield return new("eye", Loc.T(Access.EasyRead ? "Access.EasyReadOff" : "Access.EasyReadOn"), Loc.T("Access.EasyReadDetail"), "", g, () => Access.EasyRead = !Access.EasyRead) { Id = "access:easyread", Aliases = ["easy read", "font"] };
        yield return new("eye", Loc.T(Access.WideSpacing ? "Access.WideSpacingOff" : "Access.WideSpacingOn"), Loc.T("Access.WideSpacingDetail"), "", g, () => Access.WideSpacing = !Access.WideSpacing) { Id = "access:widespacing", Aliases = ["wide spacing"] };
        yield return new("eye", Loc.T(Access.BigTargets ? "Access.BigTargetsOff" : "Access.BigTargetsOn"), Loc.T("Access.BigTargetsDetail"), "", g, () => Access.BigTargets = !Access.BigTargets) { Id = "access:bigtargets", Aliases = ["big targets"] };
        yield return new("eye", Loc.T(Access.ChartTables ? "Access.ChartTablesOff" : "Access.ChartTablesOn"), Loc.T("Access.ChartTablesDetail"), "", g, () => Access.ChartTables = !Access.ChartTables) { Id = "access:charttables", Aliases = ["charts as tables"] };
    }
}
