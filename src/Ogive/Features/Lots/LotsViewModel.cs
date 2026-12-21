using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Lots;

/// <summary>A lot in the list, kept and updated in place while the lot is there.</summary>
public sealed partial class LotRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty] bool _on;
    [ObservableProperty] bool _isPrimer;
    public string Spoken => Detail.Length > 0 ? $"{Title}, {Detail}" : Title;
    public override string ToString() => Spoken;
}

/// <summary>A choice in one of the sheet's lists (a stock item, a lot, the model alone): "" is none.</summary>
public sealed record LotChoice(string Id, string Title)
{
    /// <summary>What a narrow picker shows when closed: the lot number, else the title.</summary>
    public string Short { get; init; } = Title;
    public override string ToString() => Title;
}

/// <summary>A measured string of the open load, with the powder lot and primer lot it was shot with.</summary>
public sealed partial class LotStringRow(MeasuredString s, Action<LotStringRow, string> picked) : ObservableObject
{
    internal bool Loading;
    public MeasuredString String { get; } = s;
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    public ObservableCollection<LotChoice> PowderChoices { get; } = [];
    public ObservableCollection<LotChoice> PrimerChoices { get; } = [];
    [ObservableProperty] LotChoice? _powderPick;
    [ObservableProperty] LotChoice? _primerPick;
    [ObservableProperty] bool _canPick;
    /// <summary>Shot with the lot the sheet has open.</summary>
    [ObservableProperty] bool _mine;
    public string PowderName => Loc.F("Lots.PowderLotOf", Title);
    public string PrimerName => Loc.F("Lots.PrimerLotOf", Title);
    partial void OnPowderPickChanged(LotChoice? value) { if (!Loading && value != null) picked(this, Lot.Powder); }
    partial void OnPrimerPickChanged(LotChoice? value) { if (!Loading && value != null) picked(this, Lot.Primer); }
}

/// <summary>A kept check of the lot open.</summary>
public sealed record LotCheckRow(string Id, string DateText, string Detail, string Note)
{
    public bool HasNote => Note.Length > 0;
    public string Spoken => string.Join(", ", new[] { DateText, Detail, Note }.Where(x => x.Length > 0));
}

/// <summary>The Lots sheet. The user's powder jugs and primer boxes, each with its lot number, dates,
/// how much it held and the stock item it came from (the Stock); which lot each measured string of the open load
/// was shot with; each lot's measured velocity offset against the model (GMP's Chrono vs Sim, a model estimate); the
/// new-lot check through GMP's Powder Calibration, against the model or another lot; and the lot history chart. Lives in
/// lots.json through the side store, one undo step a change. Nothing here writes a load: the check only shows the
/// difference, and Powder Calibration opens on a copy, where the user decides.</summary>
public sealed partial class LotsViewModel : ObservableObject
{
    SideBook<LotsFile>? _book;
    string _selected = "";
    (string Product, string Number, string Bought, string Opened, string Finished, string Amount, string Notes) _stored = ("", "", "", "", "", "", "");
    bool _loading;

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    /// <summary>The user's stock, for the stock item a lot came from; null when it does not read.</summary>
    public Func<IReadOnlyList<StockItem>?> StockItems { get; set; } = () => null;
    /// <summary>The BNP1 powders (for a check in BNP1 mode, as Powder Calibration runs it).</summary>
    public Func<Bnp1PowderStore?> Bnp1Store { get; set; } = () => null;
    /// <summary>Opens Powder Calibration on a copy of the open load holding only the lot's strings (name, copy).</summary>
    public Action<string, LoadSession>? OpenCalibration { get; set; }
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }

    UnitSet _units = UnitSet.Metric;

    public ObservableCollection<LotRow> Lots { get; } = [];
    public ObservableCollection<LotChoice> StockChoices { get; } = [];
    public ObservableCollection<LotStringRow> Strings { get; } = [];
    public ObservableCollection<LotChoice> AgainstChoices { get; } = [];
    public ObservableCollection<LotCheckRow> Checks { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoLots))] bool _hasLots;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanCheck))] bool _hasSelected;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanKeep))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty] string _kindText = "";
    [ObservableProperty] bool _isPrimer;

    [ObservableProperty] string _product = "";
    [ObservableProperty] string _number = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BoughtBad))] string _boughtText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(OpenedBad))] string _openedText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FinishedBad))] string _finishedText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AmountBad))] string _amountText = "";
    [ObservableProperty] string _notesText = "";
    [ObservableProperty] LotChoice? _stockPick;
    [ObservableProperty] string _stockText = "";

    [ObservableProperty] string _openLoadText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanCheck))] bool _hasStrings;
    [ObservableProperty] string _offsetText = "";

    [ObservableProperty] LotChoice? _againstPick;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasResult), nameof(CanKeep))] string _resultText = "";
    [ObservableProperty] string _resultDetail = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanKeep))] bool _resultKept;
    [ObservableProperty] bool _hasChecks;
    [ObservableProperty] LotHistoryModel _history = LotHistoryModel.Empty;
    [ObservableProperty] bool _hasHistory;
    [ObservableProperty] string _historyName = "";

    public bool NoLots => !HasLots;
    public bool CanEdit => !ReadOnly;
    public bool HasFileNote => FileNote.Length > 0;
    public bool HasResult => ResultText.Length > 0;
    public bool CanCheck => HasSelected && HasStrings;
    public bool CanKeep => HasResult && !ResultKept && !ReadOnly && _reading != null && !_againstMissing;
    public string DateHint => Loc.F("Lots.DateHint", EntryDates.Example(Loc.Culture));
    public string AmountLabel => IsPrimer ? Loc.T("Lots.PrimersCaps") : Loc.F("Lots.PowderInCaps", Format.Label(MassUnit));
    public string AmountName => IsPrimer ? Loc.T("Lots.Primers") : Loc.F("Lots.PowderIn", Format.Label(MassUnit));
    public string SelectedId => _selected;
    public string File => _book?.File ?? "";

    public bool BoughtBad => DateBad(BoughtText);
    public bool OpenedBad => DateBad(OpenedText);
    public bool FinishedBad => DateBad(FinishedText);
    public bool AmountBad => AmountText.Trim().Length > 0 && ParseAmount(AmountText) == null;

    static bool DateBad(string text) => text.Trim().Length > 0 && EntryDates.Store(text, Loc.Culture) == null;

    UnitDef MassUnit => _units[Quantity.GunMass];
    UnitDef VelocityUnit => _units.Result(Quantity.Velocity);

    /// <summary>The data as it is now (tests).</summary>
    public LotsFile? Data => _book?.Data;

    public void Open(UnitSet units)
    {
        _units = units;
        Current();
        ClearResult();
        Reload();
        IsOpen = true;
    }

    public LotsFile Current()
    {
        if (_book == null)
        {
            _book = LotsData.Open(Store());
            ReadOnly = _book.ReadOnly;
            FileNote = _book.Notice ?? "";
            if (_book.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        return _book.Data;
    }

    [RelayCommand]
    public void Close()
    {
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        IsOpen = false;
    }

    public void Relocalize()
    {
        OnPropertyChanged(nameof(DateHint));
        OnPropertyChanged(nameof(AmountLabel));
        OnPropertyChanged(nameof(AmountName));
        if (IsOpen) { ClearResult(); Reload(); }
    }

    public void SetUnits(UnitSet units)
    {
        _units = units;
        OnPropertyChanged(nameof(AmountLabel));
        OnPropertyChanged(nameof(AmountName));
        if (IsOpen) { ClearResult(); Reload(); }
    }

    public bool HasDraft => IsOpen && HasSelected
        && (Product, Number, BoughtText, OpenedText, FinishedText, AmountText, Lines(NotesText)) != _stored;

    static string Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    double? ParseAmount(string text)
    {
        if (!Format.TryParseShown(text, Loc.Culture, out double v) || !(v >= 0) || !double.IsFinite(v)) return null;
        if (IsPrimer) return v <= LotsData.MaxCount && Math.Abs(v - Math.Round(v)) < 1e-9 ? Math.Round(v) : null;
        double kg = MassUnit.ToBase(v);
        return double.IsFinite(kg) && kg <= LotsData.MaxKg ? kg : null;
    }

    string AmountBox(double amount) =>
        amount <= 0 ? "" : IsPrimer ? amount.ToString("0", Loc.Culture) : MassUnit.FromBase(amount).ToString("0.###", Loc.Culture);

    /// <summary>Writes what was typed as one undo step (as a box is left). A date or an amount that does not read is not
    /// written and stays marked; false then, or when the write failed.</summary>
    public bool Commit()
    {
        if (_book == null || !HasDraft || ReadOnly) return true;
        string id = _selected;
        string? bought = Date(BoughtText), opened = Date(OpenedText), finished = Date(FinishedText);
        double? amount = AmountText.Trim().Length == 0 ? 0 : ParseAmount(AmountText);
        string product = Product, number = Number, notes = Lines(NotesText);
        var keep = (Product, Number, BoughtText, OpenedText, FinishedText, AmountText, NotesText);
        bool done = Change(f =>
        {
            if (LotsData.Find(f, id) is not { } lot) return;
            (lot.Product, lot.Number, lot.Notes) = (product, number, notes);
            if (bought != null) lot.Bought = bought;
            if (opened != null) lot.Opened = opened;
            if (finished != null) lot.Finished = finished;
            if (amount is { } a) lot.Amount = a;
        });
        if (done && bought != null && opened != null && finished != null && amount != null) return true;
        (Product, Number, BoughtText, OpenedText, FinishedText, AmountText, NotesText) = keep;
        return false;
    }

    static string? Date(string text) => text.Trim().Length == 0 ? "" : EntryDates.Store(text, Loc.Culture);

    bool _writeFailed;

    bool Change(Action<LotsFile> edit)
    {
        if (_book == null || ReadOnly) return false;
        bool done = _book.Change(edit, out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Lots.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload();
        return done;
    }

    string TitleOf(Lot lot) => LotsData.Title(lot, Loc.T("Lots.Unnamed"));

    void Reload()
    {
        if (_book is not { } book) return;
        _loading = true;
        try { Fill(book); }
        finally { _loading = false; }
        Reloaded?.Invoke();
    }

    void Fill(SideBook<LotsFile> book)
    {
        var f = book.Data;
        if (f.Lots.All(l => l.Id != _selected)) _selected = f.Lots.Count > 0 ? f.Lots[0].Id : "";
        for (int i = Lots.Count - 1; i >= 0; i--)
            if (f.Lots.All(l => l.Id != Lots[i].Id)) Lots.RemoveAt(i);
        for (int i = 0; i < f.Lots.Count; i++)
        {
            var lot = f.Lots[i];
            int at = -1;
            for (int j = 0; j < Lots.Count; j++) if (Lots[j].Id == lot.Id) { at = j; break; }
            LotRow row;
            if (at < 0) Lots.Insert(i, row = new LotRow(lot.Id));
            else { row = Lots[at]; if (at != i) Lots.Move(at, i); }
            row.Title = TitleOf(lot);
            row.IsPrimer = lot.Kind == Lot.Primer;
            row.Detail = string.Join(" · ", new[] { Loc.T(lot.Kind == Lot.Primer ? "Lots.Primer" : "Lots.Powder"),
                lot.Finished.Length > 0 ? Loc.T("Lots.FinishedShort") : lot.Opened.Length > 0 ? Loc.T("Lots.OpenedShort") : "" }.Where(x => x.Length > 0));
            row.On = lot.Id == _selected;
        }
        HasLots = f.Lots.Count > 0;
        var sel = LotsData.Find(f, _selected);
        HasSelected = sel != null;
        IsPrimer = sel?.Kind == Lot.Primer;
        OnPropertyChanged(nameof(AmountLabel));
        OnPropertyChanged(nameof(AmountName));
        if (sel != null)
        {
            KindText = Loc.T(IsPrimer ? "Lots.PrimerLot" : "Lots.PowderLot");
            _stored = (sel.Product, sel.Number, EntryDates.Show(sel.Bought, Loc.Culture), EntryDates.Show(sel.Opened, Loc.Culture),
                EntryDates.Show(sel.Finished, Loc.Culture), AmountBox(sel.Amount), sel.Notes);
            (Product, Number, BoughtText, OpenedText, FinishedText, AmountText, NotesText) = _stored;
        }
        else
        {
            KindText = "";
            _stored = ("", "", "", "", "", "", "");
            (Product, Number, BoughtText, OpenedText, FinishedText, AmountText, NotesText) = _stored;
        }
        FillStock(sel);
        FillStrings(f, sel);
        FillAgainst(f, sel);
        FillHistory(f, sel);
        CanUndo = book.CanUndo;
        CanRedo = book.CanRedo;
        OnPropertyChanged(nameof(CanKeep));
    }

    public event Action? Reloaded;

    void FillStock(Lot? sel)
    {
        StockChoices.Clear();
        StockChoices.Add(new("", Loc.T("Lots.NoStockItem")));
        var items = StockItems() ?? [];
        string kind = sel?.Kind == Lot.Primer ? StockItem.Primer : StockItem.Powder;
        foreach (var it in items.Where(i => i.Kind == kind))
            StockChoices.Add(new(it.Id, it.Name.Trim().Length > 0 ? it.Name : Loc.T("Lots.Unnamed")));
        if (sel != null && sel.Stock.Length > 0 && StockChoices.All(c => c.Id != sel.Stock))
            StockChoices.Add(new(sel.Stock, Loc.T("Lots.StockItemGone")));
        StockPick = StockChoices.FirstOrDefault(c => c.Id == (sel?.Stock ?? "")) ?? StockChoices[0];
        var item = sel != null ? items.FirstOrDefault(i => i.Id == sel.Stock) : null;
        StockText = item == null ? ""
            : item.Kind == StockItem.Powder ? Loc.F("Lots.StockOnHand", $"{MassUnit.FromBase(item.OnHand).ToString("#,0.###", Loc.Culture)} {Format.Label(MassUnit)}")
            : Loc.F("Lots.StockOnHand", item.OnHand.ToString("#,0", Loc.Culture));
    }

    partial void OnStockPickChanged(LotChoice? value)
    {
        if (_loading || value == null || !HasSelected) return;
        string id = _selected, stock = value.Id;
        if (LotsData.Find(Current(), id)?.Stock == stock) return;
        Commit();
        Change(f => { if (LotsData.Find(f, id) is { } lot) lot.Stock = stock; });
    }

    // ── the open load's strings ─────────────────────────────────────────────────────────────────────────────

    LoadSession? _session;
    LoadLink? _link;
    IReadOnlyList<MeasuredString> _strings = [];

    void FillStrings(LotsFile f, Lot? sel)
    {
        Strings.Clear();
        var s = CurrentLoad();
        _session = s;
        _link = s != null ? LoadLinks.For(s) : null;
        _strings = s != null ? MeasuredSpread.Strings(s.Doc) : [];
        if (s == null) OpenLoadText = Loc.T("Lots.NoOpenLoad");
        else if (_link == null) OpenLoadText = Loc.T("Lots.OpenLoadNotSaved");
        else if (_strings.Count == 0) OpenLoadText = Loc.F("Lots.OpenLoadNoStrings", s.Title);
        else OpenLoadText = Loc.F("Lots.OpenLoadStrings", s.Title);
        var powders = f.Lots.Where(l => l.Kind == Lot.Powder).Select(l => new LotChoice(l.Id, TitleOf(l)) { Short = l.Number.Trim() is { Length: > 0 } n ? n : TitleOf(l) }).Prepend(new("", Loc.T("Lots.NoLot"))).ToList();
        var primers = f.Lots.Where(l => l.Kind == Lot.Primer).Select(l => new LotChoice(l.Id, TitleOf(l)) { Short = l.Number.Trim() is { Length: > 0 } n ? n : TitleOf(l) }).Prepend(new("", Loc.T("Lots.NoLot"))).ToList();
        var chargeUnit = Format.ChargeUnit(_units);
        foreach (var m in _strings)
        {
            string title = m.Sheet.Trim().Length > 0 ? $"{m.Sheet.Trim()} · {m.Name}" : m.Name;
            string mass = m.MassKg > 0 ? $"{Format.Charge(m.MassKg, _units)} {Format.Label(chargeUnit)}" : "";
            string detail = string.Join(" · ", new[] { mass, Loc.F("Lots.Shots", m.Spread.Shots),
                m.Spread.MeanMs is { } v ? $"{Format.In(v, VelocityUnit, 0)} {Format.Label(VelocityUnit)}" : "" }.Where(x => x.Length > 0));
            var row = new LotStringRow(m, Picked) { Title = title, Detail = detail, Loading = true };
            foreach (var c in powders) row.PowderChoices.Add(c);
            foreach (var c in primers) row.PrimerChoices.Add(c);
            string pw = _link != null ? LotsData.LotOf(f, _link, m, Lot.Powder) : "", pr = _link != null ? LotsData.LotOf(f, _link, m, Lot.Primer) : "";
            row.PowderPick = row.PowderChoices.FirstOrDefault(c => c.Id == pw) ?? row.PowderChoices[0];
            row.PrimerPick = row.PrimerChoices.FirstOrDefault(c => c.Id == pr) ?? row.PrimerChoices[0];
            row.CanPick = _link != null && !ReadOnly;
            row.Mine = sel != null && (sel.Kind == Lot.Primer ? pr : pw) == sel.Id;
            row.Loading = false;
            Strings.Add(row);
        }
        var mine = MineStrings();
        HasStrings = mine.Count > 0;
        if (sel == null) { OffsetText = ""; return; }
        if (mine.Count == 0) { OffsetText = _link == null ? "" : Loc.T("Lots.NoStringsOfLot"); return; }
        var reading = OffsetOf(mine);
        OffsetText = reading.OffsetMs is { } o
            ? Loc.F("Lots.OffsetLine", Signed(o), Format.Label(VelocityUnit), reading.Strings, reading.Shots)
            : Loc.T("Lots.OffsetNone");
    }

    IReadOnlyList<MeasuredString> MineStrings() => MineStrings(_selected);

    IReadOnlyList<MeasuredString> MineStrings(string lotId)
    {
        if (_book == null || _link == null || LotsData.Find(_book.Data, lotId) is not { } lot) return [];
        return LotsData.StringsOf(_book.Data, _link, _strings, lot);
    }

    // the offset is worked out again only when the strings, their shots or the load's settings changed
    (string Key, Settings? Settings, LotReading Reading)? _offsetMemo;

    LotReading OffsetOf(IReadOnlyList<MeasuredString> strings)
    {
        if (_session is not { } s) return LotReading.None;
        string key = string.Join(";", strings.Select(x => FormattableString.Invariant($"{x.SheetPosition}/{x.Charge}/{x.MassKg:R}/{x.Spread.Shots}/{x.Spread.MeanMs:R}")))
            + "|" + s.Doc.Snapshot().ToString(System.Xml.Linq.SaveOptions.DisableFormatting).GetHashCode();
        if (_offsetMemo is { } m && m.Key == key && Equals(m.Settings, s.Settings)) return m.Reading;
        LotReading r;
        try { r = LotOffsets.Offset(s.Doc, s.Settings, strings); }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("Lots", e); r = new(strings.Count, strings.Sum(x => x.Spread.Shots), null, null, 0); }
        _offsetMemo = (key, s.Settings, r);
        return r;
    }

    string Signed(double ms)
    {
        double v = VelocityUnit.FromBase(ms) - VelocityUnit.FromBase(0);
        return v.ToString("+#,0.0;−#,0.0;0.0", Loc.Culture);
    }

    void Picked(LotStringRow row, string kind)
    {
        if (_loading || _link is not { } link || ReadOnly) return;
        var pick = kind == Lot.Primer ? row.PrimerPick : row.PowderPick;
        if (pick == null) return;
        var m = row.String;
        Commit();
        ClearResult();
        Change(f => LotsData.Tag(f, link, m.Sheet, m.TitleIndex, m.Charge, m.MassKg, kind, pick.Id));
    }

    /// <summary>Says the open load's string was shot with a lot ("" takes it away); for tests and the screenshots.</summary>
    public void Tag(int stringIndex, string kind, string lotId)
    {
        if (stringIndex < 0 || stringIndex >= Strings.Count) return;
        var row = Strings[stringIndex];
        var list = kind == Lot.Primer ? row.PrimerChoices : row.PowderChoices;
        if (list.FirstOrDefault(c => c.Id == lotId) is not { } c) return;
        if (kind == Lot.Primer) row.PrimerPick = c; else row.PowderPick = c;
    }

    // ── the new-lot check ───────────────────────────────────────────────────────────────────────────────────

    LotReading? _reading;
    double? _diff;
    string _against = "";
    // The other lot picked has no reading in the open load, so there is nothing to keep against it
    bool _againstMissing;

    void FillAgainst(LotsFile f, Lot? sel)
    {
        string keep = AgainstPick?.Id ?? "";
        AgainstChoices.Clear();
        AgainstChoices.Add(new("", Loc.T("Lots.AgainstModel")));
        if (sel != null)
            foreach (var l in f.Lots.Where(l => l.Id != sel.Id && l.Kind == sel.Kind).OrderBy(l => LotsData.SameProduct(l, sel) ? 0 : 1))
                AgainstChoices.Add(new(l.Id, TitleOf(l)));
        AgainstPick = AgainstChoices.FirstOrDefault(c => c.Id == keep) ?? AgainstChoices[0];
    }

    partial void OnAgainstPickChanged(LotChoice? value) { if (!_loading) ClearResult(); }

    void ClearResult()
    {
        _reading = null;
        _diff = null;
        _against = "";
        _againstMissing = false;
        ResultText = ResultDetail = "";
        ResultKept = false;
    }

    /// <summary>Runs the check: the lot's strings in the open load against the model (GMP's Chrono vs Sim and Powder
    /// Calibration), and against the other lot picked: its strings in the same load, else its newest check kept on this
    /// same load. A check kept on another load is never used (a model offset belongs to its load); with neither, the sheet
    /// says there is no difference and Keep stays off. Only shows the difference: nothing is written to the load.</summary>
    [RelayCommand]
    public void RunCheck()
    {
        if (_book == null || _session is not { } s || LotsData.Find(_book.Data, _selected) is not { } lot) return;
        Commit();
        var mine = MineStrings();
        if (mine.Count == 0) { Say?.Invoke(Loc.T("Lots.NoStringsOfLot")); return; }
        LotReading r;
        try { r = LotOffsets.Check(s.Doc, s.Settings, mine, LotOffsets.Bnp1Of(s.Settings, Bnp1Store(), s.Doc)); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Trouble.Log("Lots", e);
            SayProblem?.Invoke(Loc.T("Lots.CheckFailed"), null);
            return;
        }
        _reading = r;
        _against = AgainstPick?.Id ?? "";
        var unit = Format.Label(VelocityUnit);
        var lines = new List<string>();
        ResultText = r.OffsetMs is { } o ? Loc.F("Lots.ResultOffset", Signed(o), unit, r.Strings, r.Shots) : Loc.T("Lots.OffsetNone");
        if (r.VmaxDev is { } dev) lines.Add(Loc.F("Lots.ResultDeviation", (dev * 100).ToString("+0.00;−0.00;0.00", Loc.Culture)));
        _diff = null;
        _againstMissing = false;
        if (_against.Length > 0 && LotsData.Find(_book.Data, _against) is { } other)
        {
            var theirs = MineStrings(other.Id);
            double? otherMs = null;
            string source = "";
            if (theirs.Count > 0) { otherMs = OffsetOf(theirs).OffsetMs; source = Loc.F("Lots.OtherInLoad", theirs.Count); }
            if (otherMs == null && _link is { } link
                && LotsData.History(other).LastOrDefault(c => c.OffsetMs != null && LotsData.SameLoad(c, link)) is { } last)
            { otherMs = last.OffsetMs; source = Loc.F("Lots.OtherKept", EntryDates.Show(last.Date, Loc.Culture)); }
            if (otherMs is { } om)
            {
                lines.Add(Loc.F("Lots.OtherOffset", TitleOf(other), Signed(om), unit, source));
                if (r.OffsetMs is { } mo)
                {
                    _diff = mo - om;
                    lines.Add(Loc.F("Lots.Difference", Signed(_diff.Value), unit, TitleOf(other)));
                }
            }
            else { lines.Add(Loc.F("Lots.OtherNoReading", TitleOf(other))); _againstMissing = true; }
        }
        ResultDetail = string.Join("\n", lines);
        ResultKept = false;
        OnPropertyChanged(nameof(CanKeep));
    }

    /// <summary>Keeps the check's reading in the lot's history (one undo step). The load is not changed.</summary>
    [RelayCommand]
    public void KeepCheck()
    {
        if (_reading is not { } r || !CanKeep || _session is not { } s) return;
        string id = _selected;
        var other = _against.Length > 0 && _book != null ? LotsData.Find(_book.Data, _against) : null;
        var check = new LotCheck
        {
            Id = LotsData.NewId(),
            Date = EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)),
            Load = _link?.FileName ?? s.Title,
            Strings = r.Strings,
            Shots = r.Shots,
            OffsetMs = r.OffsetMs,
            DevPercent = r.VmaxDev * 100,
            Against = other?.Id ?? "",
            AgainstNumber = other != null ? TitleOf(other) : "",
            DiffMs = _diff,
        };
        var reading = _reading;
        var (text, detail, diff, against) = (ResultText, ResultDetail, _diff, _against);
        if (Change(f => LotsData.Find(f, id)?.Checks.Add(check)))
        {
            (_reading, ResultText, ResultDetail, _diff, _against) = (reading, text, detail, diff, against);
            ResultKept = true;
            Say?.Invoke(Loc.T("Lots.Kept"));
        }
    }

    /// <summary>Opens GMP's Powder Calibration on a copy of the open load holding only this lot's strings; what to do with
    /// it is the user's to decide there.</summary>
    [RelayCommand]
    public void ShowInCalibration()
    {
        if (_book == null || _session is not { } s || LotsData.Find(_book.Data, _selected) is not { } lot || OpenCalibration == null) return;
        var mine = MineStrings();
        if (mine.Count == 0) { Say?.Invoke(Loc.T("Lots.NoStringsOfLot")); return; }
        if (!Commit() && !_writeFailed) return;
        var copy = new LoadSession(LotOffsets.Filtered(s.Doc, mine), s.Settings, live: false);
        IsOpen = false;
        OpenCalibration(Loc.F("Lots.CalibName", s.Title, TitleOf(lot)), copy);
    }

    [RelayCommand]
    public void DeleteCheck(LotCheckRow row)
    {
        string id = _selected;
        ClearResult();
        Change(f => LotsData.Find(f, id)?.Checks.RemoveAll(c => c.Id == row.Id));
    }

    void FillHistory(LotsFile f, Lot? sel)
    {
        Checks.Clear();
        if (sel == null) { History = LotHistoryModel.Empty; HasHistory = HasChecks = false; HistoryName = ""; return; }
        var unit = Format.Label(VelocityUnit);
        foreach (var c in LotsData.History(sel).Reverse())
        {
            var parts = new List<string>();
            if (c.Load.Length > 0) parts.Add(c.Load);
            if (c.OffsetMs is { } o) parts.Add(Loc.F("Lots.CheckOffset", Signed(o), unit));
            if (c.DevPercent is { } d) parts.Add(Loc.F("Lots.CheckDeviation", d.ToString("+0.00;−0.00;0.00", Loc.Culture)));
            if (c.DiffMs is { } df) parts.Add(Loc.F("Lots.CheckDiff", Signed(df), unit, c.AgainstNumber));
            parts.Add(Loc.F("Lots.Shots", c.Shots));
            Checks.Add(new(c.Id, EntryDates.Show(c.Date, Loc.Culture), string.Join(" · ", parts), c.Note));
        }
        HasChecks = Checks.Count > 0;
        var series = new List<LotSeries>();
        foreach (var l in f.Lots.Where(l => l.Id == sel.Id || LotsData.SameProduct(l, sel)))
        {
            var pts = LotsData.History(l).Where(c => c.OffsetMs != null && EntryDates.Parse(c.Date) != null)
                .Select(c => (EntryDates.Parse(c.Date)!.Value, VelocityUnit.FromBase(c.OffsetMs!.Value) - VelocityUnit.FromBase(0))).ToList();
            if (pts.Count > 0) series.Add(new LotSeries(l.Number.Trim().Length > 0 ? l.Number.Trim() : TitleOf(l), pts, l.Id == sel.Id));
        }
        History = new LotHistoryModel(series)
        {
            ZeroLabel = Loc.T("Lots.ChartModel"),
            AxisName = Loc.F("Lots.ChartAxis", unit),
        };
        HasHistory = !History.IsEmpty;
        HistoryName = HasHistory
            ? Loc.F("Lots.ChartName", sel.Product.Trim().Length > 0 ? sel.Product.Trim() : TitleOf(sel), series.Sum(x => x.Points.Count))
            : "";
    }

    // ── commands ────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    void Select(LotRow row)
    {
        if (row.Id == _selected) return;
        Commit();
        _selected = row.Id;
        ClearResult();
        Reload();
    }

    [RelayCommand] public void NewPowderLot() => NewLot(Lot.Powder);
    [RelayCommand] public void NewPrimerLot() => NewLot(Lot.Primer);

    void NewLot(string kind)
    {
        Commit();
        string id = LotsData.NewId();
        string today = EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue));
        string product = kind == Lot.Powder ? CurrentLoad()?.Text("propellant", "pname").Trim() ?? "" : "";
        if (Change(f => f.Lots.Add(new Lot { Id = id, Kind = kind, Product = product, Bought = today })))
        {
            _selected = id;
            ClearResult();
            Reload();
        }
    }

    [RelayCommand]
    public void DeleteLot()
    {
        if (!HasSelected) return;
        string id = _selected;
        ClearResult();
        if (Change(f => LotsData.Delete(f, id))) Say?.Invoke(Loc.T("Lots.Deleted"));
    }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null) return;
        Commit();
        ClearResult();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Lots.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null) return;
        Commit();
        ClearResult();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Lots.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    void ShowFile()
    {
        if (_book != null) Reveal.InFolder(System.IO.File.Exists(_book.File) ? _book.File : Path.GetDirectoryName(_book.File)!);
    }
}
