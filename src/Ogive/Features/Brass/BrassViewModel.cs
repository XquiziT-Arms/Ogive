using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Brass;

/// <summary>A lot in the list, kept and updated in place while the lot is there.</summary>
public sealed partial class BrassLotRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty] bool _on;
    public string Spoken => Detail.Length > 0 ? $"{Title}, {Detail}" : Title;
    public override string ToString() => Spoken;
}

/// <summary>An entry of the lot's log.</summary>
public sealed record BrassEventRow(string Id, string Kind, string DateText, string Detail, string Note)
{
    public bool HasDetail => Detail.Length > 0;
    public bool HasNote => Note.Length > 0;
    public string Spoken => string.Join(", ", new[] { Kind, DateText, Detail, Note }.Where(x => x.Length > 0));
}

/// <summary>A load that uses the lot, and where it is now.</summary>
public sealed record BrassLoadRow(string Path, string Title, string StateText, LinkState State)
{
    public bool CanFind => State == LinkState.Moved;
    public bool CanKeep => State == LinkState.Changed;
    public bool IsFound => State == LinkState.Found;
    public string Spoken => $"{Title}, {StateText}";
}

/// <summary>A kind of log entry to add, as a choice.</summary>
public sealed partial class BrassKindChoice(string kind) : ObservableObject
{
    public string Kind { get; } = kind;
    public string Title => Loc.T("Brass.Kind." + Kind);
    [ObservableProperty] bool _on;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>The Brass sheet. The user's lots of cases (name, headstamp or maker, cartridge, count, date bought,
/// notes), each with a dated log of firings, trims, anneals and losses; the firings and the cases left follow from the
/// log. The open load can name the lot it uses. Everything lives in brass-lots.json, a side file (<see cref="SideStore"/>);
/// every change is one step of the sheet's own undo and is written at once. A box is written when it is left.</summary>
public sealed partial class BrassViewModel : ObservableObject
{
    SideBook<BrassFile>? _book;
    string _selected = "";
    (string Name, string Maker, string Cartridge, string Count, string Bought, string Notes) _stored = ("", "", "", "", "", "");

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>Today, for a new entry's date (tests set it).</summary>
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    /// <summary>Folders to look in for a moved load besides its own (the Loads folder, the folders of recent loads).</summary>
    public Func<IEnumerable<string>> SearchFolders { get; set; } = () => [];
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    public Func<string, Task<string?>>? PickOpen { get; set; }
    public Func<string, string, Task<string?>>? PickSave { get; set; }
    public Func<string, Task<string?>>? PickFolder { get; set; }

    UnitSet _units = UnitSet.Metric;

    public ObservableCollection<BrassLotRow> Lots { get; } = [];
    public ObservableCollection<BrassEventRow> Events { get; } = [];
    public ObservableCollection<BrassLoadRow> Loads { get; } = [];
    public IReadOnlyList<BrassKindChoice> Kinds { get; } = BrassEvent.Kinds.Select(k => new BrassKindChoice(k)).ToList();

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoLots))] bool _hasLots;
    [ObservableProperty] bool _hasSelected;
    [ObservableProperty] bool _hasEvents;
    [ObservableProperty] bool _hasLoads;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty] bool _searching;
    /// <summary>The file was found damaged or could not be read: the calm sentence, shown on the sheet as well as said.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";

    // the boxes' drafts: what is typed, not yet written
    [ObservableProperty] string _name = "";
    [ObservableProperty] string _maker = "";
    [ObservableProperty] string _cartridge = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CountBad))] string _countText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BoughtBad))] string _boughtText = "";
    [ObservableProperty] string _notesText = "";

    [ObservableProperty] string _firingsText = "";
    [ObservableProperty] string _leftText = "";
    [ObservableProperty] string _careText = "";

    // the new log entry
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsLength), nameof(ShowsCases))] string _newKind = BrassEvent.Fired;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewDateBad))] string _newDate = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewAmountBad))] string _newAmount = "";
    [ObservableProperty] string _newNote = "";

    // the open load
    [ObservableProperty] string _openLoadText = "";
    [ObservableProperty] bool _canUseForOpenLoad;
    [ObservableProperty] bool _openLoadUsesThis;

    public bool NoLots => !HasLots;
    public bool CanEdit => !ReadOnly;
    public bool HasFileNote => FileNote.Length > 0;
    public bool ShowsLength => NewKind == BrassEvent.Trimmed;
    public bool ShowsCases => NewKind == BrassEvent.Lost;
    public string LengthUnit => Format.Label(LengthUnitDef);
    public string DateHint => Loc.F("Brass.DateHint", EntryDates.Example(Loc.Culture));
    public string SelectedId => _selected;
    public string File => _book?.File ?? "";

    public bool CountBad => CountText.Trim().Length > 0 && ParseCount(CountText) == null;
    public bool BoughtBad => BoughtText.Trim().Length > 0 && EntryDates.Store(BoughtText, Loc.Culture) == null;
    public bool NewDateBad => EntryDates.Store(NewDate, Loc.Culture) == null;
    public bool NewAmountBad => (ShowsLength || ShowsCases) && NewAmount.Trim().Length > 0 && ParseAmount() == null;

    UnitDef LengthUnitDef => Format.UnitOf(Fields.CaseLength, _units);

    /// <summary>The data as it is now (tests).</summary>
    public BrassFile? Data => _book?.Data;

    public void Open(UnitSet units)
    {
        _units = units;
        OnPropertyChanged(nameof(LengthUnit));
        Current();
        if (NewDate.Length == 0) NewDate = EntryDates.Show(EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)), Loc.Culture);
        PickKind(NewKind);
        OpenLife();
        Reload();
        IsOpen = true;
    }

    /// <summary>The lots as they are now, read the first time it is asked (the Stock sheet prices them without this
    /// sheet being opened).</summary>
    public BrassFile Current()
    {
        if (_book == null)
        {
            _book = BrassLots.Open(Store());
            ReadOnly = _book.ReadOnly;
            FileNote = _book.Notice ?? "";
            if (_book.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        return _book.Data;
    }

    [RelayCommand]
    public void Close()
    {
        // a box that does not read keeps the sheet open, marked; a write that failed closes it (the edit is dropped and
        // "could not be written, so nothing was changed" was said): a full disk or a lost folder never traps the sheet
        // or the quit
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        IsOpen = false;
    }

    /// <summary>The language changed: texts made here are made again.</summary>
    public void Relocalize()
    {
        foreach (var k in Kinds) k.Relocalize();
        RelocalizeLife();
        OnPropertyChanged(nameof(DateHint));
        if (IsOpen) Reload();
    }

    public void SetUnits(UnitSet units)
    {
        _units = units;
        OnPropertyChanged(nameof(LengthUnit));
        if (IsOpen) Reload();
    }

    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && HasSelected && (LotDraft || RulesDraft);

    bool LotDraft => (Name, Maker, Cartridge, CountText, BoughtText, Lines(NotesText)) != _stored;

    static string Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    static int? ParseCount(string text) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && v >= 0 && v <= BrassLots.MaxCount && Math.Abs(v - Math.Round(v)) < 1e-9 ? (int)Math.Round(v) : null;

    /// <summary>Writes what was typed in the boxes as one undo step; the sheet calls it as a box is left. A count that is
    /// not a whole number, or a date that is not one, is not written and stays in its box marked. True when the boxes were
    /// written or there was nothing to write; false when a box does not read or the write failed (Close keeps the sheet
    /// open on a box that does not read).</summary>
    public bool Commit()
    {
        if (_book == null || !HasDraft || ReadOnly) return true;
        string id = _selected;
        int? count = CountText.Trim().Length == 0 ? 0 : ParseCount(CountText);
        string? bought = BoughtText.Trim().Length == 0 ? "" : EntryDates.Store(BoughtText, Loc.Culture);
        string name = Name, maker = Maker, cartridge = Cartridge, notes = Lines(NotesText);
        var keep = (Name, Maker, Cartridge, CountText, BoughtText, NotesText);
        // The rule boxes are written in the same step; a rule box that does not read is not written
        bool rulesDraft = RulesDraft, rulesRead = ReadRules(out var rules);
        var keepRules = RuleDrafts;
        if (!rulesRead && !LotDraft) return false;
        bool done = Change(f =>
        {
            if (BrassLots.Find(f, id) is not { } lot) return;
            (lot.Name, lot.Maker, lot.Cartridge, lot.Notes) = (name, maker, cartridge, notes);
            if (count is { } c) lot.Count = c;
            if (bought != null) lot.Bought = bought;
            if (rulesDraft && rulesRead) ApplyRules(lot, rules);
        });
        if (done && count != null && bought != null && rulesRead) return true;
        // a refused write, or a box that does not read: what was typed stays
        (Name, Maker, Cartridge, CountText, BoughtText, NotesText) = keep;
        if (!done || !rulesRead) RuleDrafts = keepRules;
        return false;
    }

    /// <summary>The last write was refused (Close then closes rather than trapping the sheet: R1).</summary>
    bool _writeFailed;

    bool Change(Action<BrassFile> edit)
    {
        if (_book == null || ReadOnly) return false;
        bool done = _book.Change(edit, out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Brass.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload();
        return done;
    }

    void Reload()
    {
        if (_book is not { } book) return;
        var f = book.Data;
        if (f.Lots.All(l => l.Id != _selected)) _selected = f.Lots.Count > 0 ? f.Lots[0].Id : "";
        for (int i = Lots.Count - 1; i >= 0; i--)
            if (f.Lots.All(l => l.Id != Lots[i].Id)) Lots.RemoveAt(i);
        // Retired lots go last, their history kept
        var order = f.Lots.Where(l => !BrassLife.IsRetired(l)).Concat(f.Lots.Where(BrassLife.IsRetired)).ToList();
        for (int i = 0; i < order.Count; i++)
        {
            var lot = order[i];
            int at = -1;
            for (int j = 0; j < Lots.Count; j++) if (Lots[j].Id == lot.Id) { at = j; break; }
            BrassLotRow row;
            if (at < 0) Lots.Insert(i, row = new BrassLotRow(lot.Id));
            else { row = Lots[at]; if (at != i) Lots.Move(at, i); }
            row.Title = lot.Name.Trim().Length > 0 ? lot.Name : Loc.T("Brass.Unnamed");
            // the counts first, so a narrow list still shows them
            int due = BrassLife.Reminders(lot).Count;
            row.Detail = string.Join(" · ", new[] { Loc.F("Brass.FiredLeftShort", BrassLots.Firings(lot), BrassLots.CasesLeft(lot)),
                BrassLife.IsRetired(lot) ? Loc.T("Brass.Life.RetiredShort") : due > 0 ? Loc.F("Brass.Life.RemindersShort", due) : "",
                lot.Cartridge.Trim(), lot.Maker.Trim() }.Where(x => x.Length > 0));
            row.On = lot.Id == _selected;
        }
        HasLots = f.Lots.Count > 0;
        var sel = BrassLots.Find(f, _selected);
        HasSelected = sel != null;
        if (sel != null)
        {
            _stored = (sel.Name, sel.Maker, sel.Cartridge, sel.Count == 0 ? "" : sel.Count.ToString(Loc.Culture),
                EntryDates.Show(sel.Bought, Loc.Culture), sel.Notes);
            (Name, Maker, Cartridge, CountText, BoughtText, NotesText) = _stored;
            int fired = BrassLots.Firings(sel), lost = BrassLots.CasesLost(sel), left = BrassLots.CasesLeft(sel);
            FiringsText = Loc.F("Brass.FiredTimes", fired);
            LeftText = lost > 0 ? Loc.F("Brass.LeftOfLost", left, sel.Count, lost) : Loc.F("Brass.LeftOf", left, sel.Count);
            CareText = Loc.F("Brass.TrimmedAnnealed", BrassLots.Trims(sel), BrassLots.Anneals(sel));
            Events.Clear();
            foreach (var e in BrassLots.Log(sel)) Events.Add(RowOf(e));
            Loads.Clear();
            foreach (var u in BrassLots.UsesOf(f, sel.Id)) Loads.Add(LoadRowOf(u));
        }
        else
        {
            _stored = ("", "", "", "", "", "");
            (Name, Maker, Cartridge, CountText, BoughtText, NotesText) = _stored;
            (FiringsText, LeftText, CareText) = ("", "", "");
            Events.Clear();
            Loads.Clear();
        }
        HasEvents = Events.Count > 0;
        HasLoads = Loads.Count > 0;
        CanUndo = book.CanUndo;
        CanRedo = book.CanRedo;
        ReloadLife(f, sel);
        ShowOpenLoad();
        Reloaded?.Invoke();
    }

    /// <summary>Raised after the sheet was filled again (the view puts the focus back when its control went away).</summary>
    public event Action? Reloaded;

    BrassEventRow RowOf(BrassEvent e)
    {
        string detail = e.Kind switch
        {
            BrassEvent.Trimmed when e.LengthM is { } m => Loc.F("Brass.TrimmedTo", Format.In(m, LengthUnitDef, LengthUnitDef.Decimals), LengthUnit),
            BrassEvent.Lost when e.Cases is { } c => Loc.F("Brass.CasesLost", c),
            BrassEvent.Measured when e.LengthM is { } m => $"{Format.In(m, LengthUnitDef, LengthUnitDef.Decimals)} {LengthUnit}",
            BrassEvent.Pocket => e.Feel is { } feel ? FeelTitle(feel) : "",
            BrassEvent.Fired when e.Day != null => Loc.T("Brass.Life.FromRangeDay"),
            _ => "",
        };
        string kind = BrassEvent.AllKinds.Contains(e.Kind) ? Loc.T("Brass.Kind." + e.Kind) : e.Kind;
        return new(e.Id, kind, EntryDates.Show(e.Date, Loc.Culture), detail, e.Note);
    }

    /// <summary>The loads' link checks, remembered by file so a reload does not open an unchanged load again.</summary>
    public LinkChecks Links { get; } = new();

    BrassLoadRow LoadRowOf(BrassUse u)
    {
        var state = Links.Check(u.Load);
        string title = string.Join(" · ", new[] { u.Load.FileName, u.Load.Caliber, u.Load.Powder }.Where(x => x.Trim().Length > 0));
        string text = state switch
        {
            LinkState.Found => Loc.T("Brass.LoadFound"),
            LinkState.Changed => Loc.T("Brass.LoadChanged"),
            _ => Loc.T("Brass.LoadMoved"),
        };
        return new(u.Load.Path, title.Length > 0 ? title : u.Load.Path, text, state);
    }

    void ShowOpenLoad()
    {
        var s = CurrentLoad();
        var link = s != null ? LoadLinks.For(s) : null;
        CanUseForOpenLoad = link != null && HasSelected && !ReadOnly;
        if (s == null) { OpenLoadText = Loc.T("Brass.NoOpenLoad"); OpenLoadUsesThis = false; return; }
        if (link == null) { OpenLoadText = Loc.T("Brass.OpenLoadNotSaved"); OpenLoadUsesThis = false; return; }
        var use = _book is { } b ? BrassLots.UseOf(b.Data, link) : null;
        var lot = use != null && _book != null ? BrassLots.Find(_book.Data, use.Lot) : null;
        OpenLoadUsesThis = lot != null && lot.Id == _selected;
        OpenLoadText = lot == null ? Loc.F("Brass.OpenLoadUsesNone", s.Title)
            : Loc.F("Brass.OpenLoadUses", s.Title, lot.Name.Trim().Length > 0 ? lot.Name : Loc.T("Brass.Unnamed"));
        // A retired lot is said, never refused
        if (lot != null && BrassLife.IsRetired(lot)) OpenLoadText += " " + Loc.T("Brass.Life.OpenLoadRetired");
    }

    // ── commands ─────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    void Select(BrassLotRow row)
    {
        if (row.Id == _selected) return;
        Commit();
        _selected = row.Id;
        Reload();
    }

    [RelayCommand]
    public void NewLot()
    {
        Commit();
        string id = BrassLots.NewId();
        string today = EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue));
        var load = CurrentLoad();
        string cartridge = load?.Text("caliber", "CaliberName").Trim() ?? "";
        if (Change(f => f.Lots.Add(new BrassLot { Id = id, Name = Loc.T("Brass.NewLotName"), Cartridge = cartridge, Bought = today })))
        {
            _selected = id;
            Reload();
        }
    }

    [RelayCommand]
    public void DeleteLot()
    {
        if (!HasSelected) return;
        string id = _selected;
        if (Change(f => BrassLots.Delete(f, id))) Say?.Invoke(Loc.T("Brass.Deleted"));
    }

    public void PickKind(string kind)
    {
        NewKind = BrassEvent.Kinds.Contains(kind) ? kind : BrassEvent.Fired;
        foreach (var k in Kinds) k.On = k.Kind == NewKind;
    }

    [RelayCommand] void ChooseKind(BrassKindChoice choice) => PickKind(choice.Kind);

    double? ParseAmount()
    {
        if (!Format.TryParseShown(NewAmount, Loc.Culture, out double v)) return null;
        if (ShowsCases) return v >= 1 && v <= BrassLots.MaxCount && Math.Abs(v - Math.Round(v)) < 1e-9 ? Math.Round(v) : null;
        double m = LengthUnitDef.ToBase(v);
        return double.IsFinite(m) && m > 0 && m <= 1 ? m : null;
    }

    /// <summary>Adds the entry typed in the new-entry row to the chosen lot's log. A trim needs its length and a loss its
    /// count; a date that is not one is not taken.</summary>
    [RelayCommand]
    public void AddEvent()
    {
        if (!HasSelected || ReadOnly) return;
        Commit();
        string? date = EntryDates.Store(NewDate, Loc.Culture);
        double? amount = ParseAmount();
        if (date == null) { Say?.Invoke(Loc.F("Brass.DateNotRead", EntryDates.Example(Loc.Culture))); return; }
        if ((ShowsLength || ShowsCases) && amount == null)
        {
            Say?.Invoke(ShowsLength ? Loc.F("Brass.LengthNeeded", LengthUnit) : Loc.T("Brass.CasesNeeded"));
            return;
        }
        string id = _selected, kind = NewKind, note = NewNote.Trim();
        var e = new BrassEvent { Id = BrassLots.NewId(), Kind = kind, Date = date, Note = note };
        if (kind == BrassEvent.Trimmed) e.LengthM = amount;
        if (kind == BrassEvent.Lost) e.Cases = (int)amount!.Value;
        if (Change(f => BrassLots.Find(f, id)?.Events.Add(e))) (NewAmount, NewNote) = ("", "");
    }

    [RelayCommand]
    public void DeleteEvent(BrassEventRow row)
    {
        string id = _selected;
        Change(f => BrassLots.Find(f, id)?.Events.RemoveAll(e => e.Id == row.Id));
    }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Brass.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Brass.NotWritten"), problem);
        Reload();
    }

    /// <summary>The open load uses the chosen lot (one lot per load; an earlier choice is replaced).</summary>
    [RelayCommand]
    public void UseForOpenLoad()
    {
        if (CurrentLoad() is not { } s || LoadLinks.For(s) is not { } link || !HasSelected) return;
        Commit();
        string id = _selected;
        if (Change(f => BrassLots.Use(f, id, link))) Say?.Invoke(Loc.F("Brass.NowUses", s.Title));
    }

    [RelayCommand]
    public void StopUsing(BrassLoadRow row)
    {
        Commit();
        Change(f => BrassLots.StopUsing(f, row.Path));
    }

    /// <summary>The load is at its path but no longer the one linked (its caliber, bullet or powder changed): keep the link
    /// to it as it is now.</summary>
    [RelayCommand]
    public void KeepLink(BrassLoadRow row)
    {
        if (LoadLinks.Read(row.Path) is not { } id) { Reload(); return; }
        Change(f => BrassLots.Relink(f, row.Path, row.Path, id));
    }

    /// <summary>Looks for a moved load by its identity: near where it was, in the Loads folder and the folders of recent
    /// loads; when it is not there, in a folder the user picks.</summary>
    [RelayCommand]
    public async Task FindAgain(BrassLoadRow row)
    {
        if (_book == null || Searching) return;
        var use = _book.Data.Uses.FirstOrDefault(u => BrassLots.PathComparer.Equals(u.Load.Path, row.Path));
        if (use == null) return;
        var link = use.Load;
        Searching = true;
        string? found;
        try
        {
            var folders = LoadLinks.NearFolders(link).Concat(SearchFolders()).ToList();
            found = await Task.Run(() => LoadLinks.FindAgain(link, folders));
            if (found == null && PickFolder != null && await PickFolder(Loc.T("Brass.FindInFolder")) is { } picked)
                found = await Task.Run(() => LoadLinks.FindAgain(link, [picked]));
        }
        finally { Searching = false; }
        if (found == null || LoadLinks.Read(found) is not { } id) { Say?.Invoke(Loc.F("Brass.NotFound", link.FileName)); return; }
        if (Change(f => BrassLots.Relink(f, row.Path, found, id))) Say?.Invoke(Loc.F("Brass.FoundAt", found));
    }

    [RelayCommand]
    public async Task Export()
    {
        if (_book == null || !HasSelected || PickSave == null) return;
        Commit();
        var lot = BrassLots.Find(_book.Data, _selected);
        if (lot == null) return;
        string suggested = Format.FileName(lot.Name.Trim().Length > 0 ? lot.Name : Loc.T("Brass.Unnamed"), "Brass") + BrassLots.Extension;
        if (await PickSave(Loc.T("Brass.ExportTitle"), suggested) is not { } path) return;
        try
        {
            SideStore.WriteOne(BrassLots.Kind, BrassLots.Export(_book.Data, lot.Id), path);
            Say?.Invoke(Loc.F("Brass.Exported", Path.GetFileName(path)));
        }
        catch (Exception e) when (Trouble.IsFileProblem(e)) { SayProblem?.Invoke(Loc.T("Brass.NotExported"), e); }
    }

    [RelayCommand]
    public async Task Import()
    {
        if (_book == null || ReadOnly || PickOpen == null) return;
        Commit();
        if (await PickOpen(Loc.T("Brass.ImportTitle")) is not { } path) return;
        Import(path);
    }

    /// <summary>Adds the lot in an exported file as a new lot (a calm refusal when the file is not one lot).</summary>
    public void Import(string path)
    {
        var lot = BrassLots.ImportOne(path);
        if (lot == null) { SayProblem?.Invoke(Loc.F("Brass.NotALot", Path.GetFileName(path)), null); return; }
        if (Change(f => f.Lots.Add(lot)))
        {
            _selected = lot.Id;
            Reload();
            Say?.Invoke(Loc.F("Brass.Imported", lot.Name.Trim().Length > 0 ? lot.Name : Loc.T("Brass.Unnamed")));
        }
    }

    /// <summary>Shows the folder the side files are in.</summary>
    [RelayCommand]
    void ShowFile()
    {
        if (_book != null) Reveal.InFolder(System.IO.File.Exists(_book.File) ? _book.File : Path.GetDirectoryName(_book.File)!);
    }
}
