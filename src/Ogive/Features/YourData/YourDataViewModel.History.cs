using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.YourData;

/// <summary>A load the history has versions of, as the picker shows it.</summary>
public sealed record HistoryLoadChoice(string Path, string Title, string Detail);

/// <summary>A kept version, as the list shows it (newest first). <paramref name="Number"/> counts the load's versions from the
/// oldest (1), so two saves in one minute read apart.</summary>
public sealed record VersionRow(LoadVersion Version, int Number, string When, string How, string Size, bool Latest)
{
    public string Id => Version.Id;
    public string NumberText => Loc.F("YourData.History.Number0", Format.Number(Number, 0));
    public string Spoken => $"{NumberText}, {When}, {How}, {Size}";
    public string Title => $"{NumberText} · {When} · {How}";
    /// <summary>The row's buttons say which version they act on.</summary>
    public string CompareName => Loc.F("YourData.History.CompareSpoken0", $"{NumberText}, {When}");
    public string RestoreName => Loc.F("YourData.History.RestoreSpoken0", $"{NumberText}, {When}");
}

/// <summary>One line of the comparison of two versions, as the table shows it.</summary>
public sealed record DiffLine(string Label, string Before, string After, bool Changed)
{
    public string Spoken => Changed ? Loc.F("YourData.Diff.SpokenChanged", Label, Before, After) : Loc.F("YourData.Diff.SpokenSame", Label, Before);
}

public sealed partial class YourDataViewModel
{
    public ObservableCollection<HistoryLoadChoice> HistoryLoads { get; } = [];
    public ObservableCollection<VersionRow> Versions { get; } = [];
    public ObservableCollection<DiffLine> DiffLines { get; } = [];

    [ObservableProperty] HistoryLoadChoice? _historyLoad;
    [ObservableProperty] VersionRow? _diffFrom;
    [ObservableProperty] VersionRow? _diffTo;
    [ObservableProperty] bool _onlyChanges = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDiffNote))] string _diffNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasHistoryNote))] string _historyNote = "";

    public bool HasHistoryLoads => HistoryLoads.Count > 0;
    public bool HasVersions => Versions.Count > 0;
    public bool CanDiff => Versions.Count > 1;
    public bool HasDiffNote => DiffNote.Length > 0;
    public bool HasHistoryNote => HistoryNote.Length > 0;
    public string VersionCountText => Loc.F("YourData.History.Count0", Versions.Count.ToString(Loc.Culture));

    bool _filling;
    readonly Dictionary<string, LoadDocument?> _opened = new(StringComparer.Ordinal);   // versions read with GMP's reader, by hash

    /// <summary>Fills the picker (the open load's file first, then every other load with versions) and shows the chosen one.</summary>
    void ShowHistory()
    {
        _filling = true;
        try
        {
            string? keep = HistoryLoad?.Path;
            var data = History.Data;
            HistoryLoads.Clear();
            string? current = CurrentLoad()?.Path;
            LoadVersions? mine = null;
            if (current != null)
            {
                var s = CurrentLoad()!;
                mine = LoadHistory.Find(data, current, LoadLinks.IdentityOf(s).Fingerprint);
            }
            foreach (var r in data.Loads.OrderByDescending(r => ReferenceEquals(r, mine)).ThenByDescending(r => r.Versions.LastOrDefault()?.When ?? DateTime.MinValue))
            {
                string name = r.Load.FileName.Length > 0 ? r.Load.FileName : Path.GetFileNameWithoutExtension(r.Load.Path);
                string detail = string.Join(" · ", new[] { r.Load.Caliber, r.Load.Bullet, r.Load.Powder }.Where(x => x.Length > 0));
                HistoryLoads.Add(new(r.Load.Path, name, detail));
            }
            HistoryLoad = HistoryLoads.FirstOrDefault(c => mine != null && BrassLots.PathComparer.Equals(c.Path, mine.Load.Path))
                ?? HistoryLoads.FirstOrDefault(c => keep != null && BrassLots.PathComparer.Equals(c.Path, keep))
                ?? HistoryLoads.FirstOrDefault();
            HistoryNote = HistoryLoads.Count == 0 ? Loc.T("YourData.History.None")
                : current == null && CurrentLoad() != null ? Loc.T("YourData.History.NotSaved") : "";
            OnPropertyChanged(nameof(HasHistoryLoads));
        }
        finally { _filling = false; }
        ShowVersions();
    }

    partial void OnHistoryLoadChanged(HistoryLoadChoice? value) { if (!_filling) ShowVersions(); }
    partial void OnDiffFromChanged(VersionRow? value) { if (!_filling) ShowDiff(); }
    partial void OnDiffToChanged(VersionRow? value) { if (!_filling) ShowDiff(); }
    partial void OnOnlyChangesChanged(bool value) => ShowDiff();

    /// <summary>The chosen load's record (null: none).</summary>
    LoadVersions? Record => HistoryLoad is { } c ? History.Data.Loads.FirstOrDefault(r => BrassLots.PathComparer.Equals(r.Load.Path, c.Path)) : null;

    void ShowVersions()
    {
        _filling = true;
        try
        {
            Versions.Clear();
            if (Record is { } r)
            {
                var newest = r.Versions.LastOrDefault();
                for (int i = r.Versions.Count - 1; i >= 0; i--)
                {
                    var v = r.Versions[i];
                    Versions.Add(new(v, i + 1, WhenText(v.When), HowText(v, r), SizeText(v.Bytes), ReferenceEquals(v, newest)));
                }
            }
            DiffTo = Versions.ElementAtOrDefault(0);
            DiffFrom = Versions.ElementAtOrDefault(1);
            OnPropertyChanged(nameof(HasVersions));
            OnPropertyChanged(nameof(CanDiff));
            OnPropertyChanged(nameof(VersionCountText));
        }
        finally { _filling = false; }
        ShowDiff();
    }

    /// <summary>How a version came to be kept, in words (a restore names the version it brought back).</summary>
    static string HowText(LoadVersion v, LoadVersions r) => v.How switch
    {
        LoadHistory.HowOpened => Loc.T("YourData.How.Opened"),
        LoadHistory.HowReplaced => Loc.T("YourData.How.Replaced"),
        LoadHistory.HowRestored when r.Versions.FirstOrDefault(x => x.Id == v.From) is { } from => Loc.F("YourData.How.RestoredFrom0", WhenText(from.When)),
        LoadHistory.HowRestored => Loc.T("YourData.How.Restored"),
        _ => Loc.T("YourData.How.Saved"),
    };

    LoadDocument? OpenVersion(LoadVersion v)
    {
        if (_opened.TryGetValue(v.Hash, out var doc)) return doc;
        string ext = HistoryLoad is { } c ? GrtLoadFile.ExtensionOf(c.Path) : GrtLoadFile.Extension;
        doc = LoadHistory.OpenVersion(StoreNow, v, ext);
        if (_opened.Count > 64) _opened.Clear();
        return _opened[v.Hash] = doc;
    }

    /// <summary>The two chosen versions, field by field (only the lines that differ when <see cref="OnlyChanges"/>).</summary>
    void ShowDiff()
    {
        DiffLines.Clear();
        DiffNote = "";
        if (DiffFrom is not { } from || DiffTo is not { } to) return;
        if (from.Version.Hash == to.Version.Hash) { DiffNote = Loc.T("YourData.Diff.Same"); return; }
        var a = OpenVersion(from.Version);
        var b = OpenVersion(to.Version);
        if (a == null || b == null) { DiffNote = Loc.T("YourData.History.Missing"); return; }
        foreach (var row in LoadDiff.Of(a, b, _units, OnlyChanges)) DiffLines.Add(new(row.Label, row.Before, row.After, row.Changed));
        if (DiffLines.Count == 0) DiffNote = Loc.T("YourData.Diff.NoFieldChanged");
    }

    /// <summary>Writes a kept version back to its file, after asking. The file as it is now is kept first, and the restore is
    /// kept as a new version: nothing is overwritten without a copy. An open tab on the file reads it again.</summary>
    [RelayCommand]
    public async Task Restore(VersionRow? row)
    {
        if (row == null || HistoryLoad is not { } load || Busy) return;
        string path = load.Path;
        var bytes = LoadHistory.Get(StoreNow, row.Version.Hash);
        if (bytes == null) { SayProblem?.Invoke(Loc.T("YourData.History.Missing"), null); return; }
        var open = OpenLoads().FirstOrDefault(s => s.Path is { } p && BrassLots.PathComparer.Equals(Path.GetFullPath(p), path));
        string text = Loc.F("YourData.History.RestoreText", load.Title, row.When);
        if (open?.Changed == true) text += " " + Loc.T("YourData.History.RestoreUnsaved");
        string answer = await Confirm(Loc.T("YourData.History.RestoreTitle"), text, Loc.T("YourData.History.RestoreButton"), "", null, open?.Changed == true);
        if (answer != "primary" || !IsOpen) return;
        await KeepsDone();
        if (!IsOpen) return;
        try
        {
            KeepBeforeReplace(path);
            AtomicFile.WriteAllBytes(path, bytes);
            var id = LoadLinks.Read(path) ?? new LoadIdentity("", "", "", Path.GetFileNameWithoutExtension(path));
            lock (_historyGate) LoadHistory.Keep(History, StoreNow, path, bytes, id, LoadHistory.HowRestored, row.Version.Id);
        }
        catch (Exception e) when (Trouble.IsFileProblem(e) || e is FileTooLargeException)
        {
            Trouble.Log("restore a version", e);
            SayProblem?.Invoke(Loc.F("YourData.History.NotRestored0", Trouble.Reason(e)), e);
            ShowHistory();
            return;
        }
        FileReplaced?.Invoke(path);
        Say?.Invoke(Loc.F("YourData.History.Restored0", row.When));
        ShowHistory();
    }

    /// <summary>Puts the chosen version in Compare beside the newest one. The newest row has nothing to compare with itself,
    /// so its button is off and the command does nothing there (it used to fill only the first slot and
    /// leave the second as an earlier Compare had it).</summary>
    [RelayCommand(CanExecute = nameof(CanCompareVersion))]
    public void CompareVersion(VersionRow? row)
    {
        if (!CanCompareVersion(row) || HistoryLoad is not { } load) return;
        string ext = GrtLoadFile.ExtensionOf(load.Path);
        if (Versions.FirstOrDefault() is not { } newest || newest.Id == row!.Id) return;
        FillCompareSources();
        var slots = new List<CompareSource> { VersionSource(newest, load, ext), VersionSource(row, load, ext) };
        foreach (var s in slots) if (!CompareSources.Any(c => c.Key == s.Key)) CompareSources.Add(s);
        for (int i = 0; i < Slots.Count; i++)
            Slots[i].Source = i < slots.Count ? CompareSources.First(c => c.Key == slots[i].Key) : Slots[i].Source;
        Tab = CompareTab;
    }

    /// <summary>A row other than the newest (the Latest row's "Compare with latest" is off, as its Restore is).</summary>
    public static bool CanCompareVersion(VersionRow? row) => row is { Latest: false };
}
