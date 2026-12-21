using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using ExplorerStore = Ogive.Core.Store.Explorer;

namespace Ogive.Features.Explorer;

/// <summary>A region of the Explorer sheet. "powders" is step A's; "seek" and "tradeoff" are the regions the step B fills:
/// each tab shows only once its region has something (<see cref="ExplorerViewModel.HasSeek"/>, <see
/// cref="ExplorerViewModel.HasTradeoff"/>).</summary>
public sealed partial class ExplorerTab(string id, string key) : ObservableObject
{
    public string Id { get; } = id;
    public string Title => Loc.T(key);
    [ObservableProperty] bool _on;
    [ObservableProperty] bool _shown = true;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>The Explorer sheet. It explores around the open load with GMP's own engine: the powder finder (every
/// powder of the database at the charge where the model reaches the ceiling), and the regions step B adds (goal seek,
/// trade-off). The pressure ceiling it uses is shown with where it comes from: the user's own, kept per load in
/// explorer.json (a side file; each change one step of the sheet's own undo), else the cartridge's maximum allowed pressure
/// from the load (GMP's pMaxZul). The load is never changed and nothing is written into it. A late result never writes
/// into a closed sheet or a changed load (<see cref="RunGate"/>).</summary>
public sealed partial class ExplorerViewModel : ObservableObject
{
    public const string PowdersTab = "powders", SeekTab = "seek", TradeoffTab = "tradeoff";

    SideBook<ExplorerFile>? _book;
    LoadExplorer? _loose;   // the ceiling of a load not yet saved: used for runs, not kept
    UnitSet _units = UnitSet.Metric;
    string _storedCeiling = "";

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }

    public IReadOnlyList<ExplorerTab> Tabs { get; } =
        [new(PowdersTab, "Explorer.Tab.Powders"), new(SeekTab, "Explorer.Tab.Seek"), new(TradeoffTab, "Explorer.Tab.Tradeoff")];

    /// <summary>Fired after the sheet filled again from its file or the load (step B's regions refresh on it).</summary>
    public event Action? Reloaded;

    public ExplorerViewModel()
    {
        Tabs[0].On = true;
        Tabs[1].Shown = HasSeek;
        Tabs[2].Shown = HasTradeoff;
        foreach (var c in Enum.GetValues<FinderColumn>()) Headers.Add(new FinderHeader(c, this));
        SeekInit();
    }

    /// <summary>The units the sheet shows (step B's regions show in them).</summary>
    public UnitSet Units => _units;

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty] string _loadTitle = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLoadNote))] string _loadNote = "";
    [ObservableProperty] string _tab = PowdersTab;

    // the ceiling
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CeilingBad), nameof(HasDraft))] string _ceilingText = "";
    [ObservableProperty] string _ceilingHint = "";
    [ObservableProperty] string _ceilingSource = "";

    public bool CanEdit => !ReadOnly && !Busy;
    public bool HasFileNote => FileNote.Length > 0;
    public bool HasLoadNote => LoadNote.Length > 0;
    public bool CeilingBad => CeilingText.Trim().Length > 0 && ReadCeiling(CeilingText) == null;
    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && (CeilingText != _storedCeiling || SeekTargetText != _storedTarget);
    public bool IsPowdersTab => Tab == PowdersTab;
    public bool IsSeekTab => Tab == SeekTab;
    public bool IsTradeoffTab => Tab == TradeoffTab;
    partial void OnTabChanged(string value)
    {
        foreach (var t in Tabs) t.On = t.Id == value;
        OnPropertyChanged(nameof(IsPowdersTab));
        OnPropertyChanged(nameof(IsSeekTab));
        OnPropertyChanged(nameof(IsTradeoffTab));
        if (value == SeekTab && _nodesStale) ShowNodes();
    }
    partial void OnReadOnlyChanged(bool value) => BusyChanged();

    /// <summary>Step B: its region has something; its tab shows then.</summary>
    public bool HasSeek => true;
    /// <summary>Step B: its region has something; its tab shows then.</summary>
    public bool HasTradeoff => true;
    /// <summary>More than one region to choose from: the tab strip shows.</summary>
    public bool HasTabs => Tabs.Count(t => t.Shown) > 1;

    public string PressureUnit => Format.Label(PressureDef);
    UnitDef PressureDef => _units.Result(Quantity.Pressure);
    public string File => _book?.File ?? "";
    /// <summary>The data as it is now (tests).</summary>
    public ExplorerFile? Data => _book?.Data;

    // ── opening and closing ──────────────────────────────────────────────────────────────────────────────────────

    public void Open(UnitSet units)
    {
        _units = units;
        UnitLabelsChanged();
        if (_book == null)
        {
            _book = Store is { } st ? ExplorerStore.Open(st()) : null;
            ReadOnly = _book?.ReadOnly ?? false;
            FileNote = _book?.Notice ?? "";
            if (_book?.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        _loose = null;
        _storedCeiling = CeilingText = "";
        ClearFinder();
        Tab = PowdersTab;
        Reload();
        IsOpen = true;
    }

    /// <summary>Closes the sheet; a ceiling that does not read keeps it open, marked (as the other side sheets). A run going
    /// on is cancelled, and its result, should it come, is dropped.</summary>
    [RelayCommand]
    public void Close()
    {
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        StopFinder();
        IsOpen = false;
    }

    public void Relocalize()
    {
        foreach (var t in Tabs) t.Relocalize();
        foreach (var h in Headers) h.Relocalize();
        if (IsOpen) { Reload(); ShowFinder(); }
    }

    public void SetUnits(UnitSet units)
    {
        Commit();
        _units = units;
        UnitLabelsChanged();
        if (IsOpen) { Reload(); ShowFinder(); }
    }

    // ── the load's record ────────────────────────────────────────────────────────────────────────────────────────

    LoadLink? Link => CurrentLoad() is { } s ? LoadLinks.For(s) : null;

    /// <summary>The open load's record (not changed here): from the file, the loose one of an unsaved load, or none yet.</summary>
    LoadExplorer? Current
    {
        get
        {
            if (CurrentLoad() == null) return null;
            if (ReadOnly && _loose != null) return _loose;   // a read-only file: the seek inputs are kept in memory
            if (Link is { } link) return _book != null ? ExplorerStore.LoadOf(_book.Data, link) : null;
            return _loose;
        }
    }

    /// <summary>A typed ceiling in bar, read in the shown pressure unit: above 0 and no more than the most kept. Null when it
    /// does not read.</summary>
    internal double? ReadCeiling(string text)
    {
        if (!Format.TryParseShown(text, Loc.Culture, out double v) || !(v > 0)) return null;
        double bar = PressureDef.ToBase(v);
        return double.IsFinite(bar) && bar > 0 && bar <= ExplorerStore.MaxCeilingBar ? bar : null;
    }

    string ShowCeiling(double bar) => bar > 0 ? PressureDef.FromBase(bar).ToString("0.##", Loc.Culture) : "";

    /// <summary>The cartridge's maximum allowed pressure in bar (GMP's pMaxZul, from the open load's caliber data); 0 for none.</summary>
    double CartridgeLimit()
    {
        if (CurrentLoad() is not { } s) return 0;
        double v = LoadEdit.GetBase(new LoadDocument(new XDocument(s.Doc.Snapshot())), Fields.MaxPressure);
        return v > 0 && double.IsFinite(v) ? v : 0;
    }

    /// <summary>The ceiling in use, bar: the user's, else the cartridge's; 0 for none. <paramref name="typed"/>: it is the
    /// user's. Step B's regions use it.</summary>
    public double Ceiling(out bool typed)
    {
        double own = Current?.Ceiling ?? 0;
        typed = own > 0;
        return typed ? own : CartridgeLimit();
    }

    /// <summary>The ceiling in use and where it comes from, as one plain line (exports and print use it).</summary>
    public string CeilingSourcePlain { get; private set; } = "";

    /// <summary>Writes the ceiling box when it was changed (one undo step); emptied, the cartridge's own limit is used
    /// again. False when it does not read (it stays as typed and marked) or the write failed.</summary>
    public bool Commit()
    {
        if (CeilingText == _storedCeiling) return true;
        if (!CanEdit) { CeilingText = _storedCeiling; return true; }
        string typed = CeilingText;
        double? bar = typed.Trim().Length == 0 ? 0 : ReadCeiling(typed);
        if (bar is not { } value) return false;
        if (Edit(r => r.Ceiling = value)) return true;
        CeilingText = typed;
        return false;
    }

    bool _writeFailed;

    /// <summary>Changes the open load's record: one undo step in explorer.json, or the loose record of an unsaved load.</summary>
    bool Edit(Action<LoadExplorer> edit)
    {
        if (CurrentLoad() == null) return false;
        if (ReadOnly || Link is not { } link)
        {
            // an unsaved load, or a file held by another program: the record is kept in memory, nothing is written
            if (_loose == null)
            {
                var stored = ReadOnly && Link is { } l && _book != null ? ExplorerStore.LoadOf(_book.Data, l) : null;
                _loose = stored == null ? new LoadExplorer() : new LoadExplorer { Load = stored.Load, Ceiling = stored.Ceiling, Seek = ExplorerSeeks.Copy(stored.Seek) };
            }
            edit(_loose);
            Reload(force: true);
            return true;
        }
        if (_book == null) return false;
        bool done = _book.Change(f => edit(ExplorerStore.For(f, link)), out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Explorer.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload(force: done);
        return done;
    }

    bool _hardReload;   // Undo or Redo: every box shows the stored value

    void Reload(bool force = false)
    {
        var s = CurrentLoad();
        LoadTitle = s == null ? "" : LoadLinks.IdentityOf(s) is var id && id.FileName.Length > 0 ? id.FileName : Loc.T("Explorer.Unsaved");
        LoadNote = s == null ? Loc.T("Explorer.NoLoad") : LoadLinks.For(s) == null ? Loc.T("Explorer.NotSaved") : "";
        // the box: the stored value, unless a draft is typed and the stored value did not change under it
        string storedText = ShowCeiling(Current?.Ceiling ?? 0);
        if (force || CeilingText == _storedCeiling || storedText != _storedCeiling) CeilingText = storedText;
        _storedCeiling = storedText;
        OnPropertyChanged(nameof(HasDraft));
        var pu = PressureDef;
        double limit = CartridgeLimit();
        string limitText = limit > 0 ? $"{Format.In(limit, pu, 0)} {Format.Label(pu)}" : "";
        CeilingHint = limit > 0 ? ShowCeiling(limit) : "";
        double ceiling = Ceiling(out bool typed);
        string ceilingText = ceiling > 0 ? $"{Format.In(ceiling, pu, 0)} {Format.Label(pu)}" : "";
        CeilingSource = typed
            ? limit > 0 ? Loc.F("Explorer.FromYou", ceilingText, limitText) : Loc.F("Explorer.FromYouNoLimit", ceilingText)
            : limit > 0 ? Loc.F("Explorer.FromCartridge", limitText) : Loc.T("Explorer.NoCeiling");
        CeilingSourcePlain = typed
            ? limit > 0 ? Loc.F("Explorer.Plain.FromYou", limitText) : Loc.T("Explorer.Plain.FromYouNoLimit")
            : limit > 0 ? Loc.T("Explorer.Plain.FromCartridge") : "";
        CanUndo = _book?.CanUndo == true && Link != null && !Busy;
        CanRedo = _book?.CanRedo == true && Link != null && !Busy;
        FinderStateChanged();
        Reloaded?.Invoke();
    }

    // ── commands ─────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    public void ChooseTab(ExplorerTab tab) => Tab = tab.Id;

    [RelayCommand]
    public void Undo()
    {
        if (_book == null || Link == null || Busy) return;
        Commit(); CommitTarget();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Explorer.NotWritten"), problem);
        _hardReload = true;
        try { Reload(force: true); } finally { _hardReload = false; }
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null || Link == null || Busy) return;
        Commit(); CommitTarget();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Explorer.NotWritten"), problem);
        _hardReload = true;
        try { Reload(force: true); } finally { _hardReload = false; }
    }

    [RelayCommand]
    public void ShowFile() { if (_book != null) Reveal.InFolder(_book.File); }
}
