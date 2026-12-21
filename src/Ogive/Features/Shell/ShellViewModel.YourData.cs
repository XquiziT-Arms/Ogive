using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Your data sheet's place in the shell (history, compare, bundles, backups). Kept
/// apart from the shell's main file, which only lists the sheet with the others, keeps a version after each save and open
/// (<see cref="KeepVersion"/>), and calls <see cref="YourDataActions"/>. Nothing here leaves the computer.</summary>
public sealed partial class ShellViewModel
{
    public YourData.YourDataViewModel YourData { get; } = new();

    bool _yourDataWired;

    void WireYourData()
    {
        if (_yourDataWired) return;
        _yourDataWired = true;
        YourData.Say = Say;
        YourData.SayProblem = (text, e) => SayProblem(text, e);
        YourData.CurrentLoad = () => Session;
        YourData.OpenLoads = () => Tabs.Select(t => t.Session).ToList();
        YourData.Settings = () => Settings;
        YourData.Confirm = (title, text, primary, secondary, cancel, danger) => ConfirmAsync(title, text, primary, secondary, cancel, danger);
        YourData.PickSave = (title, name, kind, ext) => Host?.PickSaveFileAsync(title, name, (kind, ext)) ?? Task.FromResult<string?>(null);
        YourData.PickOpen = (title, kind, exts) => Host?.PickOpenFileAsync(title, kind, exts) ?? Task.FromResult<string?>(null);
        YourData.PickFolder = title => Host?.PickFolderAsync(title) ?? Task.FromResult<string?>(null);
        YourData.OpenLoad = OpenYourDataLoad;
        YourData.FileReplaced = ReloadReplaced;
        YourData.LoadsFolder = () => _loadsFolder;
        YourData.UserDbFolder = () => UserEntries.Folder;
        YourData.PrefsFile = () => Ogive.Core.Prefs.DefaultFile;
        YourData.CommitSheets = CommitBundleDrafts;
    }

    /// <summary>Writes what is typed on every sheet whose records a bundle carries, as a box being
    /// left does, so a bundle holds what the sheets show. False when a box does not read (it stays marked on its sheet).</summary>
    bool CommitBundleDrafts()
    {
        bool ok = true;
        if (Brass.HasDraft) ok &= Brass.Commit();
        if (Plan.HasDraft) ok &= Plan.Commit();
        if (Conditions.HasDraft) ok &= Conditions.Commit();
        if (Spreads.HasDraft) ok &= Spreads.Commit();
        if (Explorer.HasDraft) { ok &= Explorer.Commit(); ok &= Explorer.CommitTarget(); }
        if (Downrange.HasDraft) ok &= Downrange.Commit();
        if (Rifles.HasDraft) ok &= Rifles.Commit();
        if (Workup.HasDraft) ok &= Workup.Commit();
        // The sheets whose records a bundle carries too
        if (GroupStats.HasDraft) ok &= GroupStats.Commit();
        if (Handguns.HasDraft) ok &= Handguns.Commit();
        if (Cast.HasDraft) ok &= Cast.Commit();
        if (Equipment.HasDraft) ok &= Equipment.Commit();
        if (Weather.HasDraft) ok &= Weather.Commit();
        if (Optics.HasDraft) ok &= Optics.Commit();
        if (Checklists.HasDraft) ok &= Checklists.Commit();
        if (Suppressor.HasDraft) ok &= Suppressor.Commit();
        if (Match.HasDraft) ok &= Match.Commit();
        return ok;
    }

    /// <summary>Opens Your data on one of its regions (History when none is named).</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenYourData(string? tab = null)
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        WireYourData();
        YourData.Open(Units, tab is { Length: > 0 } ? tab : Features.YourData.YourDataViewModel.HistoryTab);
    }

    /// <summary>Keeps the file of <paramref name="s"/> as a version in the load history (after a save or an open); the
    /// compressing and the history write run off the screen's thread and are waited for on closing.</summary>
    void KeepVersion(LoadSession s, string how)
    {
        WireYourData();
        YourData.KeepLater(s, how);
    }

    /// <summary>An imported load: the sheet closes, the load opens in a tab (or its tab is shown).</summary>
    void OpenYourDataLoad(string path)
    {
        YourData.Close();
        if (YourData.IsOpen) return;
        OpenPath(path);
    }

    /// <summary>A file written back by a restore or an import: an open tab on it reads it again with GMP's own refresh
    /// (<see cref="GrtLoadFile.Reload"/>; the restore asked first when the tab had changes).</summary>
    void ReloadReplaced(string path)
    {
        string full = System.IO.Path.GetFullPath(path);
        foreach (var tab in Tabs.Where(t => t.Session.Path is { } p && BrassLots.PathComparer.Equals(System.IO.Path.GetFullPath(p), full)))
        {
            try
            {
                GrtLoadFile.Reload(tab.Session.Doc);
                NoteDisk(tab.Session);
                if (ModelPerTab)   // As when it is opened: the model this file keeps, or the one the tab ran
                {
                    Give(tab, LoadModel.Read(tab.Session.Doc.Snapshot()) ?? tab.Model ?? Choice, switched: false);
                    if (tab == ActiveTab) ShowTab(tab);
                    RefreshTags();
                }
            }
            catch (Exception e) when (Trouble.IsFileProblem(e) || e is System.Xml.XmlException or FileTooLargeException)
            {
                Trouble.Log("reload " + System.IO.Path.GetFileName(path), e);
                SayProblem(CouldntOpen(path, e), e);
            }
        }
        ShowTitle();
    }

    /// <summary>Makes the day's backup of the side files once, when Ogive starts, off the screen's thread.</summary>
    public Task DailyBackup(SideStore? store = null) => Task.Run(() => Backups.Daily(store ?? new SideStore()));

    /// <summary>The search box's actions for it: history, compare, bundles, backups.</summary>
    IEnumerable<PaletteItem> YourDataActions(string g)
    {
        yield return new("clock", Loc.T("YourData.Action.History"), Loc.T("YourData.Action.HistoryDetail"), "", g, () => OpenYourData(Features.YourData.YourDataViewModel.HistoryTab));
        yield return new("swap", Loc.T("YourData.Action.Compare"), Loc.T("YourData.Action.CompareDetail"), "", g, () => OpenYourData(Features.YourData.YourDataViewModel.CompareTab));
        yield return new("export", Loc.T("YourData.Action.Bundles"), Loc.T("YourData.Action.BundlesDetail"), "", g, () => OpenYourData(Features.YourData.YourDataViewModel.BundlesTab));
        yield return new("shield", Loc.T("YourData.Action.Backups"), Loc.T("YourData.Action.BackupsDetail"), "", g, () => OpenYourData(Features.YourData.YourDataViewModel.BackupsTab));
        yield return new("folder", Loc.T("YourData.Action.Open"), Loc.T("YourData.Action.OpenDetail"), "", g, () => OpenYourData(Features.YourData.YourDataViewModel.OpenTab));
    }
}
