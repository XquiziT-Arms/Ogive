using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Find sheet's place in the shell. Kept apart from the shell's main file, which only
/// lists the sheet with the others and calls <see cref="FindActions"/>. A hit opens where it lives: a GMP load in a tab,
/// a record on its sheet (its load opened first when it names one that is there).</summary>
public sealed partial class ShellViewModel
{
    public Find.FindViewModel Find { get; } = new();

    /// <summary>The most load files Find reads from the loads folder (the recent loads come on top).</summary>
    public const int FindLoadsMax = 2000;

    /// <summary>Opens Find on everything the user wrote: the side files and the loads folder's and recent loads.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenFind()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Find.Say = Say;
        Find.SayProblem = (text, e) => SayProblem(text, e);
        string folder = _loadsFolder;
        var recent = Prefs.Recent.Select(r => r.Path).ToList();
        Find.LoadPaths = () => FindPaths(folder, recent, unread: LoadsUnread);
        Find.OpenHit = OpenFindHit;
        Find.Open(Units);
    }

    /// <summary>The loads Find reads: the recent ones, then the loads folder's. The crash-recovery drafts (kept as
    /// .grtload files in the data folder's drafts folder, which a loads folder may hold) are never listed as loads; a
    /// what-if copy has no file at all.</summary>
    internal static IReadOnlyList<string> FindPaths(string folder, IReadOnlyList<string> recent, string? drafts = null, Action<Exception>? unread = null)
    {
        string skip = Path.TrimEndingDirectorySeparator(FullOr(drafts ?? Ogive.Core.Editing.Drafts.Folder)) + Path.DirectorySeparatorChar;
        var cmp = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        bool Draft(string p) => FullOr(p).StartsWith(skip, cmp);
        var list = recent.Where(p => !Draft(p)).ToList();
        try
        {
            if (Directory.Exists(folder))
                list.AddRange(Directory.EnumerateFiles(folder, "*.grtload", SearchOption.AllDirectories)
                    .Where(p => !Draft(p))
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Take(FindLoadsMax));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { unread?.Invoke(e); }
        return list;

        static string FullOr(string p)
        {
            try { return Path.GetFullPath(p); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return p; }
        }
    }

    /// <summary>Opens a hit where it lives.</summary>
    public void OpenFindHit(FindHit hit)
    {
        if (hit.Sheet == Core.Find.LoadSheet) { OpenPath(hit.Id); return; }
        if (hit.LoadPath is { Length: > 0 } path && File.Exists(path)) OpenPath(path, quiet: true);
        if (FindOpener(hit.Sheet) is { } open) open();
    }

    /// <summary>The sheet a side file's records are kept on (null for a file no sheet shows).</summary>
    Action? FindOpener(string sheet) => sheet switch
    {
        "ammo-labels" => () => OpenPaper(Ogive.Features.Paper.PaperKind.Labels),
        "batch-recipes" => OpenBatch,
        "brass-cases" => () => OpenCases(),
        "brass-lots" => OpenBrass,
        "bullets" => OpenBullets,
        "cast" => OpenCast,
        "checklists" => OpenChecklists,
        "db-changes" => OpenDbChange,
        "downrange" => OpenDownrange,
        "equipment" => () => OpenEquipment(),
        "explorer" => OpenExplorer,
        "group-stats" => OpenGroupStats,
        "handguns" => OpenHandguns,
        "load-history" or "your-data" => () => OpenYourData(),
        "lots" => OpenLots,
        "manual-loads" => OpenManual,
        "matches" => OpenMatches,
        "optics" => OpenOptics,
        "pressure-traces" => OpenTraces,
        "range-days" => OpenConditions,
        "range-hands" or "range-waits" => OpenRangeHands,
        "range-plans" => OpenPlan,
        "rifles" => OpenRifles,
        "spreads" or "string-days" => OpenSpreads,
        "stock" => OpenStock,
        "string-conditions" or "weather-logs" => OpenWeather,
        "suppressors" => OpenSuppressor,
        "typo-checks" => OpenTypo,
        "workups" => OpenWorkup,
        _ => null,
    };

    /// <summary>The search box's action for it: open Find.</summary>
    IEnumerable<PaletteItem> FindActions(string g)
    {
        // its own id: in English "Find" is also the powder search's button (Synth.Find), so the title alone names neither
        yield return new("search", Loc.T("Find.Title"), Loc.T("Find.Detail"), "", g, OpenFind) { Id = "key:Find.Title" };
    }
}
