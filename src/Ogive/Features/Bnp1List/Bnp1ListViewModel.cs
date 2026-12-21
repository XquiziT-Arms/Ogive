using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Editing;
using Ogive.Features.TextAsk;

namespace Ogive.Features.Bnp1List;

/// <summary>A line of the Kolbe powders list (GMP's list window). The Ba box saves a typed Ba as
/// the user's own when it loses focus or Enter is pressed; a Kolbe default is locked (read-only, never faded). The line
/// keeps its place when the store changes: <see cref="Update"/> puts the new values in.</summary>
public sealed partial class Bnp1ListRow : ObservableObject
{
    readonly Bnp1ListViewModel? _owner;
    string _baText = "", _lineText = "";

    internal Bnp1ListRow(Bnp1ListViewModel? owner, Bnp1ListPowder powder, bool isLoad)
    {
        _owner = owner;
        Powder = powder;
        Fill(powder, isLoad);
    }

    public Bnp1ListPowder Powder { get; private set; }
    public string Maker => Powder.Maker;
    public string Name => Powder.Name;
    public string Title { get; private set; } = "";
    /// <summary>The powder of the load the list was opened for.</summary>
    public bool IsLoad { get; private set; }
    public bool IsOwn => Powder.IsOwn;
    /// <summary>The powder, and the User line's name when it is one: "Hodgdon H4350: 6.5 CM 140".</summary>
    public string Full => IsOwn ? Title + ": " + _lineText : Title;
    public bool IsUserPropellant => Powder.Row.IsUserPropellant;
    /// <summary>A Kolbe default: read-only (Ogive has no Edit database mode).</summary>
    public bool IsLocked => Powder.IsLocked;
    public bool CanEditBa => !IsLocked;
    /// <summary>A User line's name can be changed; a Kolbe default has none of its own.</summary>
    public bool CanEditName => IsOwn;
    public bool ShowLineText => !IsOwn;
    /// <summary>The base can change on the user's own entry only (saved as theirs).</summary>
    public bool CanEditBase => Powder.Row.Own is not null;
    public bool ShowBaseText => !CanEditBase;
    /// <summary>"Use this powder" has a database entry to apply.</summary>
    public bool CanPick => Powder.Item is not null;

    /// <summary>The User line's name, else "Kolbe default", or nothing for a powder seeded per load. Set by the view
    /// as the Ba box is; only a User line's is saved (empty puts the name back).</summary>
    public string LineText
    {
        get => _lineText;
        set
        {
            value ??= "";
            if (_lineText == value) return;
            SetProperty(ref _lineText, value);
            _owner?.CommitName(this, value);
        }
    }

    /// <summary>The Ba box: the row's Ba, empty when the powder is seeded per load. Set by the view when the box loses focus
    /// or Enter is pressed: saved in the User line (empty puts it back; Delete User line… deletes).</summary>
    public string BaText
    {
        get => _baText;
        set
        {
            value ??= "";
            if (_baText == value && Problem is null) return;
            SetProperty(ref _baText, value);
            _owner?.Commit(this, value);
        }
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(BaTip), nameof(HasProblem))] string? _problem;
    public bool HasProblem => Problem is not null;
    public string BaTip { get => Problem ?? (IsLocked ? Loc.T("KolbeList.Locked") : _baTip); }
    string _baTip = "";
    public string StartingText { get; private set; } = "";
    public string StartingTip { get; private set; } = "";
    public string BaseText { get; private set; } = "";
    public string BaseTip { get; private set; } = "";
    public IReadOnlyList<string> BaseChoices { get; private set; } = [];
    public string BaseFromText { get; private set; } = "";
    public string BaseFromTip { get; private set; } = "";
    /// <summary>A User line's own note, else the powder's. Set by the view as the name is; only a User line's is
    /// saved, and emptied it shows the powder's again.</summary>
    public string NoteText
    {
        get => _noteText;
        set
        {
            value ??= "";
            if (_noteText == value) return;
            SetProperty(ref _noteText, value);
            _owner?.CommitNote(this, value);
        }
    }
    string _noteText = "";
    public bool CanEditNote => IsOwn;
    public bool ShowNoteText => !IsOwn;
    public string SourceText { get; private set; } = "";
    public string SourceTip { get; private set; } = "";
    public string ChangedText { get; private set; } = "";
    public string Spoken { get; private set; } = "";

    /// <summary>The base box: 0 single, 1 double; a change on the user's own entry is saved as theirs.</summary>
    public int BaseIndex
    {
        get => (int)Powder.Row.Base;
        set
        {
            if (value == (int)Powder.Row.Base || value is < 0 or > 1) return;
            _owner?.CommitBase(this, (Bnp1Base)value);
        }
    }

    internal void Update(Bnp1ListPowder powder, bool isLoad)
    {
        Powder = powder;
        Fill(powder, isLoad);
        foreach (var p in Names) OnPropertyChanged(p);
    }

    /// <summary>Puts the shown name back.</summary>
    internal void RevertName() => SetProperty(ref _lineText, Powder.LineText, nameof(LineText));

    /// <summary>Puts the shown note back.</summary>
    internal void RevertNote() => SetProperty(ref _noteText, Bnp1Powders.NoteOf(Powder.Row), nameof(NoteText));

    /// <summary>Puts the shown Ba back (a locked row, or the same value typed).</summary>
    internal void Revert()
    {
        Problem = null;
        SetProperty(ref _baText, Powder.Entry is { } e ? Bnp1Powders.Show(e.Ba) : "", nameof(BaText));
    }

    internal void Reject(string why) => Problem = why;

    static readonly string[] Names = [nameof(Powder), nameof(Title), nameof(IsLoad), nameof(IsOwn), nameof(IsUserPropellant), nameof(IsLocked),
        nameof(CanEditBa), nameof(CanEditBase), nameof(ShowBaseText), nameof(CanPick), nameof(BaTip), nameof(StartingText), nameof(StartingTip),
        nameof(BaseText), nameof(BaseTip), nameof(BaseChoices), nameof(BaseIndex), nameof(BaseFromText), nameof(BaseFromTip), nameof(NoteText),
        nameof(SourceText), nameof(SourceTip), nameof(ChangedText), nameof(Spoken), nameof(Maker), nameof(Name),
        nameof(Full), nameof(CanEditName), nameof(ShowLineText), nameof(CanEditNote), nameof(ShowNoteText)];

    void Fill(Bnp1ListPowder p, bool isLoad)
    {
        var row = p.Row;
        IsLoad = isLoad;
        Problem = null;
        Title = string.Join(" ", new[] { p.Maker, p.Name }.Where(x => x.Length > 0));
        SetProperty(ref _baText, row.Shown is { } e ? Bnp1Powders.Show(e.Ba) : "", nameof(BaText));
        SetProperty(ref _lineText, p.LineText, nameof(LineText));
        _baTip = row.Shown is null ? Loc.T("KolbeList.SeededTip") : Loc.T("KolbeList.BaTip");
        StartingText = row.Own is not null && row.Starting is { } s ? Bnp1Powders.Show(s.Ba) : "";
        if (StartingText.Length > 0) _baTip = Loc.T("KolbeList.DefaultLine") + ": " + StartingText + "\n" + _baTip;
        StartingTip = row.Own is null ? "" : row.Starting is { } st ? Bnp1Powders.SourceWords(st) : Loc.T("KolbeList.SeededTip");
        BaseText = Bnp1Powders.BaseName(row.Base);
        BaseChoices = [Bnp1Powders.BaseName(Bnp1Base.Single), Bnp1Powders.BaseName(Bnp1Base.Double)];
        (BaseFromText, BaseFromTip) = Bnp1Powders.BaseWords(row);
        BaseTip = IsLocked ? Loc.T("KolbeList.Locked") : BaseFromTip;
        SetProperty(ref _noteText, Bnp1Powders.NoteOf(row), nameof(NoteText));
        SourceText = row.Shown is { } shown ? Bnp1Powders.SourceWords(shown)
            : Loc.T(row.IsUserPropellant ? "KolbeList.YourPropellant" : "KolbeList.Seeded");
        // the tip's first line is the whole source, so a narrow window's "…" in the cell hides nothing
        SourceTip = row.Shown is null ? SourceText + "\n" + Loc.T("KolbeList.SeededTip")
            : row.Shown.FittedFrom is { Length: > 0 } from ? SourceText + "\n" + from : SourceText;
        if (row.Own is { HeatLoss: { } heat, Covolume: { } covolume }) SourceTip += "\n" + Bnp1Powders.SettingsText(heat, covolume);
        // A powder Kolbe's book does not list, its value fitted to load data only
        if (row.Own is null && row.Shown is { Source: not Bnp1Entry.EditedSource } && Bnp1Book.IsExtra(row.Powder))
            SourceTip += "\n" + Loc.T("KolbeList.NotInBook");
        ChangedText = (row.Own ?? (p.IsEditedDefault ? row.Starting : null)) is { } own && own.Date > DateTime.MinValue
            ? own.Date.ToLocalTime().ToString("d", Loc.Culture) : "";
        Spoken = Loc.F("KolbeList.RowSpoken", _lineText.Length > 0 ? Title + ", " + _lineText : Title, BaseText, _baText.Length > 0 ? _baText : "–", SourceText);
    }

    /// <summary>A list row with no name of its own is read by its ToString(): the words, never a record dump (0.11, A1).</summary>
    public override string ToString() => Spoken;
}

/// <summary>The Kolbe powders list, level with GMP's list window. Every database powder and the user's own propellants (<see
/// cref="Bnp1Powders"/>): the Kolbe default is one row and each of the user's named User lines another, with the Ba, the
/// starting value beside the user's own, the base and where it comes from, the grain-type note, the source and the date. A
/// filter, Only mine and Kolbe defaults narrow it. A User line's name, Ba and base are typed in its row; Add and Delete User
/// line…, Back to starting value (an edited default), Delete propellant…, Remove old seeded entries, the two exports and
/// Import… make GMP's calls. The Kolbe defaults stay read-only. Using a row puts it into the load (with GMP's own database
/// apply when the powder is another), as one undo step, and closes the sheet; a load keeps the Ba it was given whatever
/// happens to the list. The sheet holds the load while it is open (the shell keeps every other way to the load
/// closed).</summary>
public sealed partial class Bnp1ListViewModel : ObservableObject
{
    IReadOnlyList<Bnp1ListPowder> _all = [];
    readonly Dictionary<string, Bnp1ListRow> _byKey = new(StringComparer.Ordinal);
    LoadSession? _session;
    long _epoch;
    IReadOnlyList<Bnp1ListRow> _picked = [];

    /// <summary>Where a list built off the UI thread comes back (tests: run in place).</summary>
    public Action<Action> Post { get; set; } = UiJobs.Post;
    /// <summary>The newest list being built, its result shown or dropped included (tests wait on it).</summary>
    public Task Listing { get; private set; } = Task.CompletedTask;

    /// <summary>Makes the chosen powder the load's (the shell: GMP's database apply); false = it could not, and said so.</summary>
    public Func<LoadSession, DbItem, bool> Pick { get; set; } = (_, _) => false;

    /// <summary>Asks for a User line's name and Ba, over the sheet.</summary>
    public TextAskModel TextAsk { get; } = new();
    /// <summary>The tick list of a User lines file being imported, over the sheet.</summary>
    public ImportLinesModel ImportLines { get; } = new();
    /// <summary>One of the two is asking over the sheet: the list behind it waits.</summary>
    public bool AskOpen => TextAsk.IsOpen || ImportLines.IsOpen;

    public Bnp1ListViewModel()
    {
        TextAsk.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TextAskModel.IsOpen)) OnPropertyChanged(nameof(AskOpen)); };
        ImportLines.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ImportLinesModel.IsOpen)) OnPropertyChanged(nameof(AskOpen)); };
    }

    /// <summary>Escape: a question over the sheet goes first. True when there was one.</summary>
    public bool BackFromAsk()
    {
        if (!AskOpen) return false;
        TextAsk.Back();
        ImportLines.Back();
        return true;
    }

    // ── what the shell hands in ───────────────────────────────────────────────────────────────────
    /// <summary>GMP's store the list reads and writes; null = nothing can be changed.</summary>
    public Bnp1PowderStore? Store { get; set; }
    /// <summary>The user's propellants (Delete propellant…); null = none.</summary>
    public UserDb? User { get; set; }
    /// <summary>The rows again from the store as it is now; <c>true</c> = read the powders again too (after a delete).</summary>
    public Func<bool, IReadOnlyList<Bnp1ListPowder>>? Reread { get; set; }
    /// <summary>The source the check file is made from (the database's powders); null before the list came.</summary>
    public Func<Bnp1ListSource?> Source { get; set; } = () => null;
    /// <summary>Asks one question (title, text, the button that goes on, danger); true = go on.</summary>
    public Func<string, string, string, bool, Task<bool>> Ask { get; set; } = (_, _, _, _) => Task.FromResult(false);
    /// <summary>A file to write the check file to (suggested name); null = cancelled.</summary>
    public Func<string, Task<string?>> PickSave { get; set; } = _ => Task.FromResult<string?>(null);
    /// <summary>A checked file to read; null = cancelled.</summary>
    public Func<Task<string?>> PickOpen { get; set; } = () => Task.FromResult<string?>(null);
    /// <summary>The store or the base table changed: the shell computes the loads again and says <c>text</c>.</summary>
    public Action<string?> Changed { get; set; } = _ => { };
    /// <summary>Says a short line (a toast).</summary>
    public Action<string> Say { get; set; } = _ => { };

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] string _query = "";
    [ObservableProperty] int _selected = -1;
    [ObservableProperty] string _countText = "";
    [ObservableProperty] bool _isEmpty;
    /// <summary>The list is still being built: the sheet is open, its rows not yet there.</summary>
    [ObservableProperty] bool _busy;
    /// <summary>Only the user's own entries and propellants (clears Kolbe defaults).</summary>
    [ObservableProperty] bool _onlyMine;
    /// <summary>Only the Kolbe defaults (clears Only mine).</summary>
    [ObservableProperty] bool _kolbeDefaults;
    /// <summary>The store or a file could not be written or read (shown above the buttons).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] string? _error;
    public bool HasError => Error is not null;
    /// <summary>The old "seeded from Gordon's Reloading Tool" entries the store's file still holds.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasOldSeeded), nameof(RemoveSeededText))] int _oldSeeded;
    public bool HasOldSeeded => OldSeeded > 0;
    public string RemoveSeededText => Loc.F("KolbeList.RemoveSeeded", OldSeeded);
    [ObservableProperty] IReadOnlyList<Bnp1ListRow> _rows = [];
    /// <summary>The load the list was opened for; null while closed.</summary>
    public LoadSession? Session => _session;

    public bool CanBackToStarting => Targets().Any(r => r.Powder.IsEditedDefault);
    public bool CanDeletePropellant => User is not null && Targets().Any(r => r.IsUserPropellant);
    public bool CanDeleteLines => Targets().Any(r => r.IsOwn);
    public bool CanAddLine => Store is not null && Targets().Count == 1;
    public bool CanExportUser => _all.Any(p => p.IsOwn);
    public bool CanChoose => Targets() is [{ } row] && (row.CanPick || row.IsLoad);

    /// <summary>The rows picked in the list (the view sets it; several with Shift or Ctrl).</summary>
    public IReadOnlyList<Bnp1ListRow> Picked
    {
        get => _picked;
        set
        {
            _picked = value ?? [];
            OnPropertyChanged();
            Actions();
        }
    }

    partial void OnQueryChanged(string value) => Fill();
    partial void OnOnlyMineChanged(bool value)
    {
        if (value) KolbeDefaults = false;
        Fill();
    }
    partial void OnKolbeDefaultsChanged(bool value)
    {
        if (value) OnlyMine = false;
        Fill();
    }
    partial void OnSelectedChanged(int value) { if (_picked.Count <= 1) Actions(); }

    void Actions()
    {
        OnPropertyChanged(nameof(CanBackToStarting));
        OnPropertyChanged(nameof(CanDeletePropellant));
        OnPropertyChanged(nameof(CanDeleteLines));
        OnPropertyChanged(nameof(CanAddLine));
        OnPropertyChanged(nameof(CanExportUser));
        OnPropertyChanged(nameof(CanChoose));
    }

    /// <summary>The rows an action works on: the picked ones, else the selected one.</summary>
    IReadOnlyList<Bnp1ListRow> Targets() =>
        _picked.Count > 0 ? _picked.Where(Rows.Contains).ToList()
            : Selected >= 0 && Selected < Rows.Count ? [Rows[Selected]] : [];

    public void Open(LoadSession session, IReadOnlyList<Bnp1ListPowder> powders)
    {
        ++_epoch;
        (_session, _all, Busy) = (session, powders, false);
        Reset();
        Fill();
        GoToLoads();
        IsOpen = true;
    }

    /// <summary>Selects the load's powder as GMP's list does: the row of the Ba the load keeps (same Ba, base and name, else
    /// the same name), else the powder's first row.</summary>
    void GoToLoads()
    {
        if (_session is not { } s) return;
        var mine = Rows.Select((r, i) => (Row: r, At: i)).Where(x => x.Row.IsLoad).ToList();
        if (mine.Count == 0) return;
        var used = Bnp1LoadBa.Read(s.Doc.Snapshot());
        int at = mine[0].At;
        if (used is not null)
        {
            var same = mine.Where(x => x.Row.Powder.Row.Own is { } o && o.Ba == used.Ba && o.Base == used.Base && o.Name == used.Name).ToList();
            if (same.Count == 0) same = mine.Where(x => x.Row.Powder.Row.Own is { Name: { } n } && n == used.Name).ToList();
            if (same.Count > 0) at = same[0].At;
        }
        Selected = at;
    }

    void Reset()
    {
        TextAsk.Back();
        ImportLines.Back();
        _byKey.Clear();
        _picked = [];
        Error = null;
        (OnlyMine, KolbeDefaults) = (false, false);
        Query = "";
        OldSeeded = Store?.OldSeededCount() ?? 0;
    }

    /// <summary>Opens at once and builds the list off the UI thread (it reads every database powder and GMP's store for
    /// each). A list that comes back after the sheet closed or opened again is dropped; an empty one closes the sheet
    /// and <paramref name="none"/> says why.</summary>
    public void Open(LoadSession session, Func<IReadOnlyList<Bnp1ListPowder>> build, Action none)
    {
        long epoch = ++_epoch;
        (_session, _all, Busy) = (session, [], true);
        Reset();
        Rows = [];
        (Selected, IsEmpty, CountText) = (-1, false, "");
        IsOpen = true;
        Listing = Task.Run(() =>
        {
            IReadOnlyList<Bnp1ListPowder> list;
            try { list = build(); }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                System.Diagnostics.Trace.TraceError($"Ogive Kolbe powders list failed: {e.GetType().Name}");
                list = [];
            }
            Post(() =>
            {
                if (epoch != _epoch || !IsOpen || !ReferenceEquals(session, _session)) return;
                Busy = false;
                if (list.Count == 0) { Close(); none(); return; }
                _all = list;
                Fill();
                GoToLoads();
            });
        });
    }

    public void Relocalize()
    {
        if (!IsOpen || Busy) return;
        _byKey.Clear();
        Fill();
        OnPropertyChanged(nameof(RemoveSeededText));
    }

    void Fill()
    {
        if (Busy) return;   // the rows come with the list
        var own = _session is { } s ? new PowderName(s.Text("propellant", "mname"), s.Text("propellant", "pname")) : null;
        var keep = Rows.Count > 0 && Selected >= 0 && Selected < Rows.Count ? Rows[Selected].Powder.Row.RowKey : null;
        var rows = new List<Bnp1ListRow>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in _all)
        {
            bool isLoad = own is not null && own.Name.Length > 0 && p.Row.Powder.Equals(own);
            if (_byKey.TryGetValue(p.Row.RowKey, out var line)) line.Update(p, isLoad);
            else _byKey[p.Row.RowKey] = new Bnp1ListRow(this, p, isLoad);
            seen.Add(p.Row.RowKey);
        }
        foreach (var gone in _byKey.Keys.Where(k => !seen.Contains(k)).ToList()) _byKey.Remove(gone);
        foreach (var p in Bnp1Powders.Filter(_all, Query, OnlyMine, KolbeDefaults)) rows.Add(_byKey[p.Row.RowKey]);
        if (!rows.SequenceEqual(Rows)) Rows = rows;
        int at = keep is null ? -1 : rows.FindIndex(r => r.Powder.Row.RowKey == keep);
        // the row is gone (its first Ba made it a User line, or its line was deleted): stay on its powder
        if (at < 0 && keep is not null) at = rows.FindIndex(r => r.Powder.Row.Key == keep.Split('\n')[0]);
        Selected = at >= 0 ? at : rows.Count > 0 ? 0 : -1;
        _picked = _picked.Where(rows.Contains).ToList();
        IsEmpty = rows.Count == 0;
        CountText = Loc.F("Bnp1List.Count", rows.Count, _all.Count);
        Actions();
    }

    /// <summary>The rows again from the store (an edit keeps its place); <paramref name="again"/> reads the powders too.</summary>
    void Reload(bool again = false)
    {
        if (Reread is { } reread)
        {
            try { _all = reread(again); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Error = Loc.T("BurnRate.ThatCouldNotBeSaved") + e.Message; }
        }
        OldSeeded = Store?.OldSeededCount() ?? 0;
        Fill();
    }

    /// <summary>Up or down the list from the search box.</summary>
    public void Move(int by)
    {
        if (Rows.Count == 0) return;
        Selected = Math.Clamp(Selected + by, 0, Rows.Count - 1);
    }

    /// <summary>Puts a row into the load, as GMP's "Use in load" does: a User line's Ba is kept in the load with its name, the
    /// Kolbe default takes the load's own Ba out; another powder comes in first. One undo step.</summary>
    [RelayCommand]
    public void Choose(Bnp1ListRow? row = null)
    {
        row ??= Selected >= 0 && Selected < Rows.Count ? Rows[Selected] : null;
        if (row is null || Busy || _session is not { } s) return;
        Error = null;
        if (s.Doc.Locked) { Error = Loc.T("KolbeList.NoLoad"); return; }
        if (!row.IsLoad && row.Powder.Item is null) { Error = Loc.F("KolbeList.NoPropellant", row.Title); return; }
        var powder = row.Powder;
        string said = row.LineText.Length > 0 ? row.Title + ": " + row.LineText : row.Title;
        bool loads = row.IsLoad;
        Close();
        using (s.UndoStep())
        {
            if (!loads && !Pick(s, powder.Item!)) return;
            Bnp1Powders.UseInLoad(s.Doc, powder.Row);
        }
        Changed(Loc.F("Bnp1List.PowderSet", said));
    }

    [RelayCommand]
    public void Close()
    {
        ++_epoch;
        TextAsk.Back();
        ImportLines.Back();
        IsOpen = false;
        Busy = false;
        _session = null;
        Rows = [];
        _all = [];
        _byKey.Clear();
        _picked = [];
    }

    // ── what the list changes (GMP's calls) ───────────────────────────────────────────────────────

    /// <summary>Runs one write of the store: the file another program changed is kept first, and a write that fails says so
    /// above the buttons. The rows are read again either way.</summary>
    bool Write(Action<Bnp1PowderStore> write)
    {
        Error = null;
        if (Store is not { } store) return false;
        string? failed = null;
        try
        {
            OutsideCopies.BeforeBnp1Write(store);
            write(store);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            failed = Loc.T("BurnRate.ThatCouldNotBeSaved") + e.Message;
        }
        Reload();
        if (failed is null) return true;
        Error = failed;
        return false;
    }

    /// <summary>A row's typed Ba: saved in its User line (on a powder seeded per load, as its first one). Empty, a locked row
    /// or the shown value typed back puts the Ba back.</summary>
    internal void Commit(Bnp1ListRow row, string text)
    {
        Error = null;
        if (row.IsLocked || Store is not { } store || string.IsNullOrWhiteSpace(text)) { row.Revert(); return; }
        string? problem;
        bool changed;
        try
        {
            OutsideCopies.BeforeBnp1Write(store);
            problem = Bnp1Powders.SetBa(store, row.Powder.Row, text, out changed);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            row.Reject(Loc.T("BurnRate.ThatCouldNotBeSaved") + e.Message);
            return;
        }
        if (problem is not null) { row.Reject(problem); return; }
        if (!changed) { row.Revert(); return; }
        // The first Ba makes the row a User line, a row of its own: it stays the selected one, so "Use this
        // powder" clicked straight from the box takes it, not another powder
        bool first = !row.IsOwn && Selected >= 0 && Selected < Rows.Count && ReferenceEquals(Rows[Selected], row);
        Reload();
        if (first && store.Lines(row.Powder.Row.Powder).LastOrDefault() is { } line) Show(row.Powder.Row.Key, line.Id);
        Changed(Loc.F("KolbeList.BaSaved", row.Full));
    }

    /// <summary>A User line's new name; empty or the same name puts it back. The Ba and the loads stay.</summary>
    internal void CommitName(Bnp1ListRow row, string text)
    {
        Error = null;
        if (!row.IsOwn || string.IsNullOrWhiteSpace(text) || text.Trim() == row.Powder.LineText) { row.RevertName(); return; }
        if (!Write(store => Bnp1Powders.SetName(store, row.Powder.Row, text))) row.RevertName();
    }

    /// <summary>A User line's new note; emptied, the powder's note is shown again. The Ba and the loads stay.</summary>
    internal void CommitNote(Bnp1ListRow row, string text)
    {
        Error = null;
        if (!row.IsOwn || text.Trim() == Bnp1Powders.NoteOf(row.Powder.Row)) { row.RevertNote(); return; }
        bool changed = false;
        if (!Write(store => changed = Bnp1Powders.SetNote(store, row.Powder.Row, text)) || !changed) row.RevertNote();
    }

    /// <summary>A row's base changed: the User line keeps its Ba with the new base, saved as typed by the user.</summary>
    internal void CommitBase(Bnp1ListRow row, Bnp1Base value)
    {
        bool changed = false;
        if (Write(store => changed = Bnp1Powders.SetBase(store, row.Powder.Row, value)) && changed) Changed(Loc.F("KolbeList.BaSaved", row.Full));
    }

    /// <summary>Add User line…: a new Ba of the user's own under the one selected powder: asks for its name, then its Ba
    /// (the selected row's, else the one the load keeps, typed in). The Kolbe default and the loads stay.</summary>
    [RelayCommand]
    public async Task AddLine()
    {
        if (Store is not { } store || Targets() is not [{ } row] || _session is not { } s) return;
        Error = null;
        long epoch = _epoch;
        var r = row.Powder.Row;
        var from = r.Shown ?? (row.IsLoad ? Bnp1LoadBa.Read(s.Doc.Snapshot()) : null);
        string title = Loc.F("KolbeList.AddLineTitle", row.Title);
        string suggested = store.FreeName(r.Powder, row.IsLoad && s.Title.Trim() is { Length: > 0 } load ? load : Loc.T("KolbeList.LineUnnamed"));
        string? name = await TextAsk.Ask(title, Loc.T("KolbeList.AskLineName"), suggested, Loc.T("Lessons.Next"));
        if (string.IsNullOrWhiteSpace(name) || epoch != _epoch) return;
        string? ba = await TextAsk.Ask(title, Loc.T("KolbeList.AskLineBa"), from is null ? "" : Bnp1Powders.Show(from.Ba), Loc.T("Shell.Save"));
        if (ba is null || epoch != _epoch) return;
        string? problem = null;
        Bnp1Entry? line = null;
        if (!Write(st => problem = Bnp1Powders.AddLine(st, r, from, name, ba, out line))) return;
        if (problem is not null || line is null) { Error = problem; return; }
        Show(r.Key, line.Id);
        Changed(Loc.F("KolbeList.BaSaved", row.Title + ": " + Bnp1Powders.LineName(line)));
    }

    /// <summary>Selects one User line, clearing what hides it.</summary>
    void Show(string key, string? id)
    {
        bool Is(Bnp1ListRow x) => x.Powder.Row.Key == key && x.Powder.Row.Own?.Id == id;
        if (!Rows.Any(Is)) (Query, KolbeDefaults) = ("", false);
        for (int i = 0; i < Rows.Count; i++)
            if (Is(Rows[i])) { _picked = []; Selected = i; Actions(); return; }
    }

    /// <summary>Delete User line…: the picked User lines, after one question that names them. Kolbe defaults are never
    /// deleted; loads keep the Ba they were given.</summary>
    [RelayCommand]
    public async Task DeleteLines()
    {
        var own = Targets().Where(r => r.IsOwn).ToList();
        if (own.Count == 0 || Store is null) return;
        long epoch = _epoch;
        string ask = own.Count == 1 ? Loc.F("KolbeList.DeleteLinesAskOne", own[0].Full)
            : Loc.F("KolbeList.DeleteLinesAsk", own.Count) + "\n\n" + Listed(own.Select(r => r.Full).ToList());
        if (!await Ask(Loc.T("KolbeList.DeleteLines"), ask, Loc.T("Entries.Delete"), true) || epoch != _epoch) return;
        var rows = own.Select(r => r.Powder).ToList();
        int gone = 0;
        if (!Write(store => gone = Bnp1Powders.DeleteLines(store, rows))) return;
        Changed(Loc.F("KolbeList.LinesDeleted", gone));
    }

    /// <summary>Back to starting value: the picked Kolbe defaults an import changed go back to the values they came with,
    /// after one question. User lines and loads stay.</summary>
    [RelayCommand]
    public async Task BackToStarting()
    {
        var edited = Targets().Where(r => r.Powder.IsEditedDefault).ToList();
        if (edited.Count == 0) return;
        long epoch = _epoch;
        string ask = edited.Count == 1 ? Loc.F("KolbeList.ResetAskOne", edited[0].Title) : Loc.F("KolbeList.ResetAsk", edited.Count);
        if (!await Ask(Loc.T("KolbeList.Reset"), ask, Loc.T("KolbeList.Reset"), false) || epoch != _epoch) return;
        var rows = edited.Select(r => r.Powder).ToList();
        if (!Write(store => Bnp1Powders.ResetDefaults(store, rows))) return;
        Changed(rows.Count == 1 ? Loc.F("KolbeList.BackToStartingOne", rows[0].Row.Powder.ToString()) : Loc.F("KolbeList.BackToStartingMany", rows.Count));
    }

    /// <summary>Delete propellant…: the picked rows that are the user's own propellants, after one question that names
    /// them. Database powders are never deleted; open loads keep their values.</summary>
    [RelayCommand]
    public async Task DeletePropellant()
    {
        var mine = Targets().Where(r => r.IsUserPropellant).ToList();
        if (mine.Count == 0 || User is not { } user || Store is not { } store) return;
        string names = Listed(mine.Select(r => r.Title).ToList());
        if (!await Ask(Loc.T("KolbeList.Delete"), Loc.F("KolbeList.DeleteAsk", mine.Count) + "\n\n" + names, Loc.T("Entries.Delete"), true)) return;
        Error = null;
        var powders = mine.Select(r => r.Powder.Row.Powder).ToList();
        // A failed write says so (and Bnp1Powders leaves both files as they were), never "Deleted"
        try
        {
            OutsideCopies.BeforeBnp1Write(store);
            Bnp1Powders.DeletePropellants(user, store, powders);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error = Loc.T("BurnRate.ThatCouldNotBeSaved") + e.Message;
            Reload(again: true);
            return;
        }
        _picked = [];
        Reload(again: true);
        Changed(Loc.F("KolbeList.Deleted", mine.Count));
    }

    /// <summary>Deletes the old "seeded from Gordon's Reloading Tool" lines from the store's file (nothing used them).</summary>
    [RelayCommand]
    public void RemoveOldSeeded()
    {
        Write(st => st.RemoveOldSeeded());
    }

    /// <summary>Export defaults…: every database powder's base, starting Ba, source and note, as GMP's check file.</summary>
    [RelayCommand]
    public async Task Export()
    {
        Error = null;
        if (Store is not { } store || Source() is not { } source) return;
        if (await PickSave(Bnp1Powders.ExportName(DateTime.Now)) is not { } path) return;
        try
        {
            Bnp1Powders.Export(path, source, store);
            Say(Loc.F("Shell.Saved0", Path.GetFileName(path)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error = Loc.T("BurnRate.ThatCouldNotBeSaved") + e.Message; }
    }

    /// <summary>Export User lines…: all the User lines (whatever the list shows) in a file of their own, as a backup or for
    /// another copy.</summary>
    [RelayCommand]
    public async Task ExportUser()
    {
        Error = null;
        if (!CanExportUser) return;
        if (await PickSave(Bnp1Powders.ExportUserName(DateTime.Now)) is not { } path) return;
        try
        {
            Bnp1Powders.ExportUser(path, _all);
            Say(Loc.F("Shell.Saved0", Path.GetFileName(path)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error = Loc.T("BurnRate.ThatCouldNotBeSaved") + e.Message; }
    }

    /// <summary>Import…: takes either file. A User lines file opens a tick list and only the ticked lines come in (the Kolbe
    /// defaults stay). A check file's changes are listed and applied to the Kolbe defaults after one question (the User
    /// lines stay).</summary>
    [RelayCommand]
    public async Task Import()
    {
        Error = null;
        if (Store is not { } store || Source() is not { } source) return;
        long epoch = _epoch;
        if (await PickOpen() is not { } path || epoch != _epoch) return;
        IReadOnlyList<Bnp1UserLineChange>? user;
        IReadOnlyList<Bnp1CheckChange>? defaults;
        try { (user, defaults) = Bnp1Powders.ReadAny(path, source, store); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException)
        {
            Error = Loc.F("KolbeList.ImportBad", Path.GetFileName(path)) + " " + e.Message;   // GMP adds the reason
            return;
        }
        if (user is { Count: 0 } || defaults is { Count: 0 }) { Say(Loc.T("KolbeList.ImportNone")); return; }
        if (user is not null)
        {
            var chosen = await ImportLines.Ask(Path.GetFileName(path), user);
            if (chosen is not { Count: > 0 } || epoch != _epoch) return;
            if (Write(st => Bnp1UserLinesFile.Apply(st, chosen))) Changed(Loc.F("KolbeList.Imported", chosen.Count));
            return;
        }
        string list = Listed(defaults!.Select(Bnp1Powders.Describe).ToList());
        string ask = Loc.T("KolbeList.ImportOverwrite") + "\n\n" + Loc.F("KolbeList.ImportAsk", defaults!.Count) + "\n\n" + list;
        if (!await Ask(Loc.T("KolbeList.Import"), ask, Loc.T("Assist.Apply"), false) || epoch != _epoch) return;
        Apply(defaults);
    }

    /// <summary>Every line of a list for a question, as GMP's list question shows them (the question
    /// scrolls when they don't fit).</summary>
    internal static string Listed(IReadOnlyList<string> lines) => string.Join("\n", lines);

    /// <summary>An import's changes, as GMP applies them.</summary>
    internal void Apply(IReadOnlyList<Bnp1CheckChange> changes)
    {
        if (Store is not { } store) return;
        // A failed write says so (and Bnp1Powders leaves both files as they were), never "Imported"
        try
        {
            OutsideCopies.BeforeBnp1Write(store);
            Bnp1Powders.Apply(store, changes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentOutOfRangeException)
        {
            Error = Loc.T("BurnRate.ThatCouldNotBeSaved") + e.Message;
            Reload();
            return;
        }
        Reload();
        Changed(Loc.F("KolbeList.Imported", changes.Count));
    }
}
