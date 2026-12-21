using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The patterns sheet's place in the shell. Kept apart from the shell's main file, which
/// only lists the sheet with the others and calls <see cref="InsightsActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public Insights.InsightsViewModel Insights { get; } = new();

    /// <summary>Opens the patterns in the user's own measured data: the open loads as they are now, the loads folder, the
    /// recent loads and every load a side file links to. Nothing is written; a load behind a pattern opens in a tab.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenInsights()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Insights.Say = Say;
        Insights.OpenLoads = () => Tabs.Select(t => t.Session).ToList();
        Insights.LoadPaths = InsightPaths;
        Insights.SettingsNow = () => Settings;
        Insights.OpenLoad = path => OpenPath(path);
        Insights.Open(Units);
    }

    // the loads folder's load files (as the library lists them, up to 300) and the recent loads
    IReadOnlyList<string> InsightPaths()
    {
        var list = new List<string>();
        try
        {
            if (Directory.Exists(_loadsFolder))
                list.AddRange(Directory.EnumerateFiles(_loadsFolder, "*.grtload", SearchOption.AllDirectories)
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Take(300));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { LoadsUnread(e); }
        list.AddRange(Prefs.Recent.Select(r => r.Path));
        return list;
    }

    /// <summary>The search box's action for it: open the patterns.</summary>
    IEnumerable<PaletteItem> InsightsActions(string g)
    {
        yield return new("wave", Loc.T("Insights.Title"), Loc.T("Insights.Detail"), "", g, OpenInsights);
    }
}
