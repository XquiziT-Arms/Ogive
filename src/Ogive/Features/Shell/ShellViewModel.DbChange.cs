using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Database changes sheet's place in the shell. Kept apart from the shell's main
/// file, which only lists the sheet with the others and calls <see cref="DbChangeActions"/>.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>After a GMP database update: the entries of the user's loads that changed, each load with the old and the
    /// new data, and the user's choice for each (keep the old, use the new).</summary>
    public DbChange.DbChangeViewModel DbChange { get; } = new();

    /// <summary>Opens Database changes and checks the loads (the loads folder's and the recent ones) against the newest
    /// copy GMP's updater kept beside the database in use.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenDbChange()
    {
        if (WaitForDatabase(OpenDbChange)) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        WireDbChange();
        DbChange.Open(Units);
    }

    void WireDbChange()
    {
        WireYourData();
        DbChange.Database = () => Db;
        DbChange.LoadPaths = InsightPaths;
        DbChange.OpenLoads = () => Tabs.Select(t => t.Session).ToList();
        DbChange.Settings = () => Settings;
        DbChange.History = () => YourData.History;   // one load history: Your data lists every version the sheet keeps
        DbChange.Say = Say;
        DbChange.SayProblem = (text, e) => SayProblem(text, e);
        DbChange.FileReplaced = ReloadReplaced;
        DbChange.PickOpen = (title, kind, exts) => Host?.PickOpenFileAsync(title, kind, exts) ?? Task.FromResult<string?>(null);
        DbChange.PickFolder = title => Host?.PickFolderAsync(title) ?? Task.FromResult<string?>(null);
        DbChange.OpenLoad = path =>
        {
            DbChange.Close();
            OpenPath(path);
        };
    }

    /// <summary>The search box's action for it.</summary>
    IEnumerable<PaletteItem> DbChangeActions(string g)
    {
        yield return new("library", Loc.T("DbChange.Title"), Loc.T("DbChange.Detail"), "", g, OpenDbChange);
    }
}
