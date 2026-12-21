using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.YourData;

/// <summary>A region of the Your data sheet: History, Compare, Bundles, Backups.</summary>
public sealed partial class YourDataTab(string id, string key) : ObservableObject
{
    public string Id { get; } = id;
    public string Title => Loc.T(key);
    [ObservableProperty] bool _on;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>The Your data sheet. Everything here stays on this computer: nothing is sent anywhere.
/// <list type="bullet">
/// <item>History: every save of a load is kept (<see cref="LoadHistory"/>, a side file and a folder of compressed copies);
/// two versions are compared field by field (<see cref="LoadDiff"/>) and one can be restored, which writes the file back
/// and keeps that as a new version (never a silent overwrite).</item>
/// <item>Compare: two to four loads side by side (open tabs, files, kept versions): inputs, GMP's results, curves overlaid.</item>
/// <item>Bundles: one file with the load (byte for byte) and its side records (<see cref="Bundles"/>); an import asks before
/// it replaces anything.</item>
/// <item>Backups: dated copies of the side files (<see cref="Backups"/>), made once a day and on demand, with restore.</item>
/// </list>
/// The sheet is modal like the other side sheets; a late background result never writes into a closed sheet
/// (<see cref="RunGate"/>).</summary>
public sealed partial class YourDataViewModel : ObservableObject
{
    public const string HistoryTab = "history", CompareTab = "compare", BundlesTab = "bundles", BackupsTab = "backups";

    UnitSet _units = UnitSet.Metric;
    SideStore? _store;
    SideBook<HistoryFile>? _history;
    SideBook<YourDataFile>? _prefs;

    // ── what the shell gives it ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>Where the side files are (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    /// <summary>Every open tab's load, in tab order.</summary>
    public Func<IReadOnlyList<LoadSession>> OpenLoads { get; set; } = () => [];
    /// <summary>GMP's engine settings the loads are run with.</summary>
    public Func<Grt.Engine.Settings> Settings { get; set; } = () => new Grt.Engine.Settings();
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    /// <summary>Asks a question: title, text, the button that goes ahead, a second choice ("" for none), the button that goes
    /// back (null: Cancel), whether going ahead loses something. Returns "primary", "secondary" or "cancel".</summary>
    public Func<string, string, string, string, string?, bool, Task<string>> Confirm { get; set; } =
        (_, _, _, _, _, _) => Task.FromResult("cancel");
    /// <summary>Asks where to save a file (title, suggested name, kind, extension without the dot).</summary>
    public Func<string, string, string, string, Task<string?>> PickSave { get; set; } = (_, _, _, _) => Task.FromResult<string?>(null);
    /// <summary>Asks for a file to open (title, kind, extensions without the dot).</summary>
    public Func<string, string, string[], Task<string?>> PickOpen { get; set; } = (_, _, _) => Task.FromResult<string?>(null);
    /// <summary>Asks for a folder (title).</summary>
    public Func<string, Task<string?>> PickFolder { get; set; } = _ => Task.FromResult<string?>(null);
    /// <summary>Opens a load file in a tab (the sheet is closed first by the shell).</summary>
    public Action<string>? OpenLoad { get; set; }
    /// <summary>A load file was written back (a restore, an import that replaced it): an open tab on it reads it again.</summary>
    public Action<string>? FileReplaced { get; set; }
    /// <summary>Runs file work (a bundle, a backup) off the screen's thread; tests and the screenshots run it at once.</summary>
    public Func<Func<object?>, Task<object?>> FileWork { get; set; } = work => Task.Run(work);
    /// <summary>Runs the keeping of a version (compressing the copy, writing the history) off the screen's
    /// thread; a test can run it at once.</summary>
    public Func<Action, Task> KeepWork { get; set; } = work => Task.Run(work);

    public IReadOnlyList<YourDataTab> Tabs { get; } =
    [
        new(HistoryTab, "YourData.Tab.History"), new(CompareTab, "YourData.Tab.Compare"),
        new(BundlesTab, "YourData.Tab.Bundles"), new(BackupsTab, "YourData.Tab.Backups"),
        new(OpenTab, "YourData.Tab.Open"),
    ];

    public YourDataViewModel()
    {
        Tabs[0].On = true;
        CompareInit();
    }

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] string _tab = HistoryTab;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty] bool _busy;

    public bool HasFileNote => FileNote.Length > 0;
    public bool IsHistoryTab => Tab == HistoryTab;
    public bool IsCompareTab => Tab == CompareTab;
    public bool IsBundlesTab => Tab == BundlesTab;
    public bool IsBackupsTab => Tab == BackupsTab;
    public UnitSet Units => _units;
    /// <summary>The folder the side files are in (shown so the user knows where their data is).</summary>
    public string DataFolder => StoreNow.Folder;

    partial void OnTabChanged(string value)
    {
        foreach (var t in Tabs) t.On = t.Id == value;
        OnPropertyChanged(nameof(IsHistoryTab));
        OnPropertyChanged(nameof(IsCompareTab));
        OnPropertyChanged(nameof(IsBundlesTab));
        OnPropertyChanged(nameof(IsBackupsTab));
        OnPropertyChanged(nameof(IsOpenDataTab));
        if (IsOpen) ShowTab();
    }

    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && KeepText != _storedKeep;

    SideStore StoreNow => _store ??= Store();

    /// <summary>The history file (read once; read again when replaced from outside, as every side book is).</summary>
    internal SideBook<HistoryFile> History => _history ??= LoadHistory.Open(StoreNow);
    internal SideBook<YourDataFile> Prefs => _prefs ??= Backups.Open(StoreNow);

    // ── opening and closing ──────────────────────────────────────────────────────────────────────────────────────

    public void Open(UnitSet units, string tab = HistoryTab)
    {
        _units = units;
        var notice = History.Notice ?? Prefs.Notice;
        FileNote = notice ?? "";
        if (notice != null) SayProblem?.Invoke(notice, null);
        IsOpen = true;
        OnPropertyChanged(nameof(DataFolder));
        if (Tab == tab) ShowTab(); else Tab = tab;
    }

    /// <summary>Closes the sheet; a keep-count that does not read keeps it open, marked. A compare going on is cancelled, and
    /// its result, should it come, is dropped.</summary>
    [RelayCommand]
    public void Close()
    {
        if (!CommitKeep()) return;
        StopCompare();
        IsOpen = false;
        OnPropertyChanged(nameof(HasDraft));
    }

    public void Relocalize()
    {
        foreach (var t in Tabs) t.Relocalize();
        if (IsOpen) ShowTab();
    }

    public void SetUnits(UnitSet units)
    {
        _units = units;
        if (IsOpen) ShowTab();
    }

    [RelayCommand]
    public void ChooseTab(YourDataTab tab) => Tab = tab.Id;

    void ShowTab()
    {
        switch (Tab)
        {
            case HistoryTab: ShowHistory(); break;
            case CompareTab: ShowCompare(); break;
            case BundlesTab: ShowBundles(); break;
            case BackupsTab: ShowBackups(); break;
            case OpenTab: ShowOpenData(); break;
        }
    }

    [RelayCommand]
    public void ShowDataFolder() => Reveal.InFolder(StoreNow.PathOf(LoadHistory.Name));

    // ── keeping every save ───────────────────────────────────────────────────────────────────────────────────────

    bool _keepProblemSaid;

    // The history is written by one keep at a time, in the order asked, and by nothing else meanwhile (a restore,
    // a replace, a bundle import or a backup restore waits for the keep in hand). The screen reads History.Data freely: a
    // change is made on a copy and put in place whole (SideBook.Change).
    readonly object _historyGate = new();
    Task _keeping = Task.CompletedTask;
    bool _flushed;

    /// <summary>The keeps asked for so far (done when it completes; it never fails: a problem is said instead).</summary>
    public Task Keeping => _keeping;

    /// <summary>Keeps the load's file as it is on disk now as a version (the shell calls it after a save and after an open).
    /// The file is read at once (so the version is the file as it was saved); the compressing and the history write run off
    /// the screen's thread, one at a time, and the shell waits for them on closing (<see cref="Flush"/>). Each write is atomic
    /// (GMP's AtomicFile, the side store's write), so a close in the middle leaves the history as it was, never half
    /// written. A file problem is logged and said once; it never stops the save or the open, which have already happened.</summary>
    public void KeepLater(LoadSession s, string how)
    {
        if (s.Path is not { Length: > 0 } path) return;
        byte[] bytes;
        try { bytes = BoundedFile.ReadAllBytes(path, LoadHistory.MaxLoadBytes); }
        catch (Exception e) when (Trouble.IsFileProblem(e) || e is FileTooLargeException) { NotKept(e); return; }
        var id = LoadLinks.IdentityOf(s);
        var (book, store) = (History, StoreNow);
        var ui = SynchronizationContext.Current;
        void Job()
        {
            LoadVersion? kept = null;
            Exception? problem = null;
            try { lock (_historyGate) kept = LoadHistory.Keep(book, store, path, bytes, id, how); }
            catch (Exception e) when (Trouble.IsFileProblem(e)) { problem = e; }
            void Tell()
            {
                if (_flushed) return;
                if (problem != null) NotKept(problem);
                else if (kept != null && IsOpen && Tab == HistoryTab && ReferenceEquals(book, _history)) ShowHistory();
            }
            if (ui == null || ui == SynchronizationContext.Current) Tell(); else ui.Post(_ => Tell(), null);
        }
        var prior = _keeping;
        _keeping = prior.IsCompleted ? Safe(KeepWork(Job)) : prior.ContinueWith(_ => Safe(KeepWork(Job)), TaskScheduler.Default).Unwrap();
    }

    /// <summary>Waits for the keeps already asked for, without blocking the screen (a restore, a bundle
    /// import or a backup restore runs after them, so a save's version still queued can no longer land on top of the
    /// restored one). A keep asked for meanwhile is waited for too.</summary>
    async Task KeepsDone()
    {
        while (!_keeping.IsCompleted)
        {
            try { await _keeping; } catch (Exception e) when (e is not OutOfMemoryException) { }
        }
    }

    static async Task Safe(Task work)
    {
        try { await work.ConfigureAwait(false); }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("keep a version", e); }
    }

    /// <summary>Waits for the keeps asked for (the shell calls it on closing, so a save's version is written before the app
    /// goes). Nothing is said after it.</summary>
    public void Flush()
    {
        _flushed = true;
        try { _keeping.Wait(); } catch (AggregateException) { }
    }

    void NotKept(Exception e)
    {
        Trouble.Log("keep a version", e);
        if (!_keepProblemSaid) SayProblem?.Invoke(Loc.T("YourData.History.NotKept"), e);
        _keepProblemSaid = true;
    }

    /// <summary>Keeps the load's file as it is on disk now as a version, at once (tests; the shell uses <see cref="KeepLater"/>).
    /// A file problem is logged and said once.</summary>
    public LoadVersion? Keep(LoadSession s, string how)
    {
        if (s.Path is not { Length: > 0 } path) return null;
        try
        {
            var bytes = BoundedFile.ReadAllBytes(path, LoadHistory.MaxLoadBytes);
            LoadVersion? kept;
            lock (_historyGate) kept = LoadHistory.Keep(History, StoreNow, path, bytes, LoadLinks.IdentityOf(s), how);
            if (kept != null && IsOpen && Tab == HistoryTab) ShowHistory();
            return kept;
        }
        catch (Exception e) when (Trouble.IsFileProblem(e) || e is FileTooLargeException)
        {
            NotKept(e);
            return null;
        }
    }

    /// <summary>Keeps the bytes of a file about to be written over (a restore, an import that replaces it), so nothing is lost.</summary>
    void KeepBeforeReplace(string path)
    {
        if (!File.Exists(path)) return;
        var bytes = BoundedFile.ReadAllBytes(path, LoadHistory.MaxLoadBytes);
        var id = LoadLinks.Read(path) ?? new LoadIdentity("", "", "", Path.GetFileNameWithoutExtension(path));
        lock (_historyGate) LoadHistory.Keep(History, StoreNow, path, bytes, id, LoadHistory.HowReplaced);
    }

    /// <summary>A size in words: KB under a megabyte, MB above.</summary>
    internal static string SizeText(long bytes) =>
        bytes < 1 << 20
            ? Loc.F("YourData.Kb0", Math.Max(1, (bytes + 1023) / 1024).ToString(Loc.Culture))
            : Loc.F("YourData.Mb0", (bytes / 1048576.0).ToString("0.0", Loc.Culture));

    /// <summary>A time to the second (two saves in one minute no longer read the same).</summary>
    internal static string WhenText(DateTime utc) =>
        utc == DateTime.MinValue ? "—" : utc.ToLocalTime().ToString("G", Loc.Culture);
}
