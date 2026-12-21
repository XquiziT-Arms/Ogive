using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using StockData = Ogive.Core.Store.Stock;

namespace Ogive.Features.Stock;

/// <summary>An entry in the list: the open load's cost, a component, or a brass lot. Kept and updated in place.</summary>
public sealed partial class StockRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] bool _low;
    [ObservableProperty] bool _on;
    public string LowText => Loc.T("Stock.Low");
    public string Spoken => string.Join(", ", new[] { Title, Detail, Low ? LowText : "" }.Where(x => x.Length > 0));
    public override string ToString() => Spoken;
}

/// <summary>A component to pick for the load ("None" has an empty id).</summary>
public sealed record StockChoice(string Id, string Title)
{
    public override string ToString() => Title;
}

/// <summary>One part of a round's cost as the sheet shows it.</summary>
public sealed record StockCostRow(string Part, string How, string PerRound, string Per100, bool Known)
{
    public bool Missing => !Known;
    public string Spoken => Known ? $"{Part}, {PerRound}, {How}" : $"{Part}, {How}";
}

/// <summary>An entry of the use log.</summary>
public sealed record StockLogRow(string Id, string DateText, string Title, string Taken)
{
    public string Spoken => $"{DateText}, {Title}, {Taken}";
}

/// <summary>The Stock sheet. The user's components on hand (powder by mass in the user's own units, primers
/// and bullets by count) with what a pack cost, the price of each brass lot (the lots are the Brass sheet's), and for
/// the open load: the cost of a round, part by part, in the user's own currency; how many rounds the stock makes and
/// what runs out first; and "Use stock", which takes off what a range session or a loading run used. Everything lives
/// in stock.json, a side file (<see cref="SideStore"/>); every change is one step of the sheet's own undo and is written
/// at once. A box is written when it is left. Money is decimal throughout (<see cref="Money"/>).</summary>
public sealed partial class StockViewModel : ObservableObject
{
    public const string CostId = "cost";
    const string LotPrefix = "lot:";

    SideBook<StockFile>? _book;
    string _selected = CostId;
    bool _filling;
    (string Name, string OnHand, string Price, string Size, string Low, string Notes) _storedItem = ("", "", "", "", "", "");
    (string Price, string Size, string Firings, string Low) _storedLot = ("", "", "", "");
    string _storedCostFirings = "";

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>Today, for a use's date (tests set it).</summary>
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    /// <summary>The brass lots as the Brass sheet holds them (null: none read).</summary>
    public Func<BrassFile?> BrassData { get; set; } = () => null;
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }

    UnitSet _units = UnitSet.Metric;

    public ObservableCollection<StockRow> Powders { get; } = [];
    public ObservableCollection<StockRow> Primers { get; } = [];
    public ObservableCollection<StockRow> Bullets { get; } = [];
    public ObservableCollection<StockRow> Lots { get; } = [];
    public StockRow CostRow { get; } = new(CostId);
    public ObservableCollection<StockChoice> PowderChoices { get; } = [];
    public ObservableCollection<StockChoice> PrimerChoices { get; } = [];
    public ObservableCollection<StockChoice> BulletChoices { get; } = [];
    public ObservableCollection<StockCostRow> CostRows { get; } = [];
    public ObservableCollection<StockLogRow> LogRows { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty] bool _hasPowders;
    [ObservableProperty] bool _hasPrimers;
    [ObservableProperty] bool _hasBullets;
    [ObservableProperty] bool _hasLots;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";

    // what the right side shows
    [ObservableProperty] bool _showsCost = true;
    [ObservableProperty] bool _showsItem;
    [ObservableProperty] bool _showsLot;

    // a component's boxes (drafts)
    [ObservableProperty] string _itemHeading = "";
    [ObservableProperty] string _name = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(OnHandBad))] string _onHandText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PriceBad))] string _priceText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SizeBad))] string _sizeText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LowBad))] string _lowText = "";
    [ObservableProperty] string _notesText = "";
    [ObservableProperty] string _amountUnit = "";
    [ObservableProperty] bool _itemLow;
    [ObservableProperty] string _itemPerText = "";

    // a lot's boxes (drafts)
    [ObservableProperty] string _lotHeading = "";
    [ObservableProperty] string _lotLeftText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LotPriceBad))] string _lotPriceText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LotSizeBad))] string _lotSizeText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LotFiringsBad))] string _lotFiringsText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LotLowBad))] string _lotLowText = "";
    [ObservableProperty] string _lotFiredText = "";
    [ObservableProperty] bool _lotLow;
    [ObservableProperty] string _lotPerText = "";

    // the open load's cost
    [ObservableProperty] string _loadText = "";
    [ObservableProperty] bool _hasLoad;
    [ObservableProperty] StockChoice? _powderPick;
    [ObservableProperty] StockChoice? _primerPick;
    [ObservableProperty] StockChoice? _bulletPick;
    [ObservableProperty] string _brassText = "";
    [ObservableProperty] bool _hasBrassLot;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CostFiringsBad))] string _costFiringsText = "";
    [ObservableProperty] string _costFiredText = "";
    [ObservableProperty] string _totalText = "";
    [ObservableProperty] string _total100Text = "";
    [ObservableProperty] string _costNote = "";
    [ObservableProperty] string _roundsText = "";
    [ObservableProperty] string _roundsNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(UseRoundsBad))] string _useRounds = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(UseDateBad))] string _useDate = "";
    [ObservableProperty] bool _canUse;
    [ObservableProperty] bool _hasLog;

    public bool CanEdit => !ReadOnly;
    public bool HasFileNote => FileNote.Length > 0;
    public bool HasCostNote => CostNote.Length > 0;
    public bool HasRoundsNote => RoundsNote.Length > 0;
    public string DateHint => Loc.F("Stock.DateHint", EntryDates.Example(Loc.Culture));
    public string CurrencyHint => Loc.F("Stock.PriceHint", Money.Culture.NumberFormat.CurrencySymbol);
    public string SelectedId => _selected;
    public string File => _book?.File ?? "";

    public bool OnHandBad => Bad(OnHandText, t => ParseAmount(t, SelectedItem) != null);
    public bool PriceBad => Bad(PriceText, t => Money.TryParse(t, Money.Culture, out _));
    public bool SizeBad => Bad(SizeText, t => ParseSize(t, SelectedItem) != null);
    public bool LowBad => Bad(LowText, t => ParseLow(t, SelectedItem) != null);
    public bool LotPriceBad => Bad(LotPriceText, t => Money.TryParse(t, Money.Culture, out _));
    public bool LotSizeBad => Bad(LotSizeText, t => ParseWhole(t, BrassLots.MaxCount) is > 0);
    public bool LotFiringsBad => Bad(LotFiringsText, t => ParseWhole(t, StockData.MaxFirings) is > 0);
    public bool LotLowBad => Bad(LotLowText, t => ParseWhole(t, BrassLots.MaxCount) != null);
    public bool CostFiringsBad => Bad(CostFiringsText, t => ParseWhole(t, StockData.MaxFirings) is > 0);
    public bool UseRoundsBad => Bad(UseRounds, t => ParseWhole(t, StockData.MaxCount) is > 0);
    public bool UseDateBad => EntryDates.Store(UseDate, Loc.Culture) == null;

    static bool Bad(string text, Func<string, bool> reads) => text.Trim().Length > 0 && !reads(text);

    /// <summary>The data as it is now (tests).</summary>
    public StockFile? Data => _book?.Data;

    StockItem? SelectedItem => _book != null ? StockData.Find(_book.Data, _selected) : null;
    string SelectedLot => _selected.StartsWith(LotPrefix, StringComparison.Ordinal) ? _selected[LotPrefix.Length..] : "";

    /// <summary>The unit a powder's mass on hand and pack are shown in (kg or lb, as GMP shows a gun's mass).</summary>
    UnitDef PowderUnit => _units[Quantity.GunMass];
    UnitDef ChargeUnit => Format.ChargeUnit(_units);

    public void Open(UnitSet units)
    {
        _units = units;
        if (_book == null)
        {
            _book = StockData.Open(Store());
            ReadOnly = _book.ReadOnly;
            FileNote = _book.Notice ?? "";
            if (_book.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        if (UseDate.Length == 0) UseDate = TodayShown();
        StartCosts();
        _selected = CostId;
        Reload();
        IsOpen = true;
    }

    string TodayShown() => EntryDates.Show(EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)), Loc.Culture);

    /// <summary>Closes the sheet after writing what is typed. A box that does not read keeps the sheet open, so what was
    /// typed is not lost without a word; a write that failed was already said, and the sheet closes.</summary>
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
        OnPropertyChanged(nameof(DateHint));
        OnPropertyChanged(nameof(CurrencyHint));
        if (IsOpen) Reload();
    }

    public void SetUnits(UnitSet units)
    {
        Commit();
        _units = units;
        if (IsOpen) Reload();
    }

    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && (ShowsItem && ItemDraft != _storedItem || ShowsLot && LotDraft != _storedLot
        || ShowsCost && HasBrassLot && CostFiringsText != _storedCostFirings || ShowsLot && LotBuyDraft != _storedLotBuy);

    (string, string, string, string, string, string) ItemDraft => (Name, OnHandText, PriceText, SizeText, LowText, Lines(NotesText));
    (string, string, string, string) LotDraft => (LotPriceText, LotSizeText, LotFiringsText, LotLowText);

    static string Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    // ── reading what is typed ───────────────────────────────────────────────────────────────────────────────

    /// <summary>A typed amount of a component: a powder's mass in the unit shown, converted to kilograms by GMP's unit
    /// code; else a whole count. Null when it does not read or is out of range.</summary>
    double? ParseAmount(string text, StockItem? item)
    {
        if (item == null || !Format.TryParseShown(text, Loc.Culture, out double v) || v < 0) return null;
        if (!StockData.IsPowder(item)) return ParseWhole(text, StockData.MaxCount);
        double kg = PowderUnit.ToBase(v);
        return double.IsFinite(kg) && kg <= StockData.MaxKg ? kg : null;
    }

    /// <summary>A typed pack size: above nothing, and a powder's at least <see cref="StockData.MinPowderKg"/> (one grain).</summary>
    double? ParseSize(string text, StockItem? item) =>
        ParseAmount(text, item) is double v && v > 0 && (item == null || !StockData.IsPowder(item) || StockData.PowderMassOk(v)) ? v : null;

    /// <summary>A typed low mark: a powder's is nothing or at least one grain.</summary>
    double? ParseLow(string text, StockItem? item) =>
        ParseAmount(text, item) is double v && (item == null || !StockData.IsPowder(item) || v == 0 || StockData.PowderMassOk(v)) ? v : null;

    static int? ParseWhole(string text, int max) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && v >= 0 && v <= max && Math.Abs(v - Math.Round(v)) < 1e-9 ? (int)Math.Round(v) : null;

    /// <summary>A powder mass for a box: the unit shown, to a thousandth, no thousands separators.</summary>
    string MassBox(double kg) => PowderUnit.FromBase(kg).ToString("0.###", Loc.Culture);
    /// <summary>A powder mass to read: the unit shown, to a thousandth, with its unit.</summary>
    string Mass(double kg) => $"{PowderUnit.FromBase(kg).ToString("#,0.###", Loc.Culture)} {Format.Label(PowderUnit)}";
    static string Count(double n) => ((long)n).ToString("N0", Loc.Culture);
    string Amount(StockItem item, double v) => StockData.IsPowder(item) ? Mass(v) : Count(v);
    string AmountBox(StockItem item, double v) => StockData.IsPowder(item) ? MassBox(v) : ((long)v).ToString(CultureInfo.InvariantCulture);
    string Charge(double kg) => $"{Format.Charge(kg, _units)} {Format.Label(ChargeUnit)}";

    // ── writing ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Writes what was typed in the boxes as one undo step; the sheet calls it as a box is left. A box that does
    /// not read is not written and stays marked. True when it was written or there was nothing to write; false when a box
    /// did not read or the write failed (what was typed stays in the boxes).</summary>
    public bool Commit()
    {
        if (_book == null || ReadOnly || !HasDraft) return true;
        if (ShowsItem) return CommitItem();
        if (ShowsLot) return CommitLot();
        if (ShowsCost) return CommitCostFirings();
        return true;
    }

    bool CommitItem()
    {
        if (SelectedItem is not { } item) return true;
        string id = item.Id;
        var keep = ItemDraft;
        var was = _storedItem;
        bool ok = true;
        // a box is written only when its text is not what it last showed, so a mass shown to a thousandth never replaces
        // the stored figure when another box is edited; an emptied box clears
        (bool Set, T Value) Box<T>(string now, string before, Func<string, (bool, T)> read, T empty)
        {
            if (now == before) return (false, empty);
            if (now.Trim().Length == 0) return (true, empty);
            var (reads, v) = read(now);
            if (!reads) { ok = false; return (false, empty); }
            return (true, v);
        }
        var onHand = Box<double>(OnHandText, was.OnHand, t => ParseAmount(t, item) is double v ? (true, v) : (false, 0), 0);
        var price = Box<decimal?>(PriceText, was.Price, t => Money.TryParse(t, Money.Culture, out var p) ? (true, p) : (false, null), null);
        var size = Box<double?>(SizeText, was.Size, t => ParseSize(t, item) is double v ? (true, v) : (false, null), null);
        var low = Box<double?>(LowText, was.Low, t => ParseLow(t, item) is double v ? (true, v) : (false, null), null);
        string name = Name, notes = Lines(NotesText);
        bool done = Change(f =>
        {
            if (StockData.Find(f, id) is not { } it) return;
            (it.Name, it.Notes) = (name, notes);
            if (onHand.Set) it.OnHand = onHand.Value;
            if (price.Set) it.PackPrice = price.Value;
            if (size.Set) it.PackSize = size.Value;
            if (low.Set) it.Low = low.Value;
        });
        if (done && ok) return true;
        (Name, OnHandText, PriceText, SizeText, LowText, NotesText) = keep;
        return false;
    }

    bool CommitLot()
    {
        string lot = SelectedLot;
        if (lot.Length == 0) return true;
        var keep = LotDraft;
        var keepBuy = LotBuyDraft;
        var (buyOk, bought, shop) = ReadLotBuy();   // The lot's date and shop note
        var (price, priceOk) = ReadPrice(LotPriceText);
        var (size, sizeOk) = ReadWhole(LotSizeText, BrassLots.MaxCount, 1);
        var (firings, firingsOk) = ReadWhole(LotFiringsText, StockData.MaxFirings, 1);
        var (low, lowOk) = ReadWhole(LotLowText, BrassLots.MaxCount, 0);
        bool done = Change(f =>
        {
            var b = StockData.BrassFor(f, lot);
            if (priceOk) b.PackPrice = price;
            if (sizeOk) b.PackSize = size;
            if (firingsOk) b.Firings = firings;
            if (lowOk) b.Low = low;
            if (buyOk) b.Bought = bought;
            b.Shop = shop;
        });
        if (done && priceOk && sizeOk && firingsOk && lowOk && buyOk) return true;
        (LotPriceText, LotSizeText, LotFiringsText, LotLowText) = keep;
        (LotBoughtText, LotShopText) = keepBuy;
        return false;
    }

    bool CommitCostFirings()
    {
        if (CurrentLot() is not { } lot) return true;
        string keep = CostFiringsText;
        var (firings, ok) = ReadWhole(CostFiringsText, StockData.MaxFirings, 1);
        if (!ok) return false;
        bool done = Change(f => StockData.BrassFor(f, lot.Id).Firings = firings);
        if (!done) CostFiringsText = keep;
        return done;
    }

    /// <summary>An empty box is "none" (null); a box that does not read is not taken (false).</summary>
    static (decimal?, bool) ReadPrice(string text) =>
        text.Trim().Length == 0 ? (null, true) : Money.TryParse(text, Money.Culture, out var v) ? (v, true) : (null, false);

    static (int?, bool) ReadWhole(string text, int max, int min) =>
        text.Trim().Length == 0 ? (null, true) : ParseWhole(text, max) is { } v && v >= min ? (v, true) : (null, false);

    /// <summary>The last write was refused (Close then closes rather than trapping the sheet: R1).</summary>
    bool _writeFailed;

    bool Change(Action<StockFile> edit)
    {
        if (_book == null || ReadOnly) return false;
        bool done = _book.Change(edit, out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Stock.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload();
        return done;
    }

    // ── filling the sheet ───────────────────────────────────────────────────────────────────────────────────

    void Reload()
    {
        if (_book is not { } book) return;
        _filling = true;
        try { Fill(book.Data); }
        finally { _filling = false; }
        CanUndo = book.CanUndo;
        CanRedo = book.CanRedo;
        Reloaded?.Invoke();
    }

    /// <summary>Raised after the sheet was filled again (the view puts the focus back when its control went away).</summary>
    public event Action? Reloaded;

    BrassLot? CurrentLot()
    {
        if (CurrentLoad() is not { } s || LoadLinks.For(s) is not { } link || BrassData() is not { } brass) return null;
        return BrassLots.UseOf(brass, link) is { } use ? BrassLots.Find(brass, use.Lot) : null;
    }

    void Fill(StockFile f)
    {
        var brass = BrassData();
        var lots = brass?.Lots ?? [];
        bool known = _selected is CostId or CostsId || StockData.Find(f, _selected) is { } i && StockItem.Kinds.Contains(i.Kind)
            || SelectedLot.Length > 0 && lots.Any(l => l.Id == SelectedLot);
        if (!known) _selected = CostId;

        // the list
        CostRow.Title = Loc.T("Stock.CostOfLoad");
        CostRow.On = _selected == CostId;
        FillCostsRow(f);
        Sync(Powders, StockData.OfKind(f, StockItem.Powder));
        Sync(Primers, StockData.OfKind(f, StockItem.Primer));
        Sync(Bullets, StockData.OfKind(f, StockItem.Bullet));
        SyncLots(f, lots);
        (HasPowders, HasPrimers, HasBullets, HasLots) = (Powders.Count > 0, Primers.Count > 0, Bullets.Count > 0, Lots.Count > 0);

        var item = StockData.Find(f, _selected) is { } found && StockItem.Kinds.Contains(found.Kind) ? found : null;
        var lot = lots.FirstOrDefault(l => l.Id == SelectedLot && SelectedLot.Length > 0);
        ShowsItem = item != null;
        ShowsLot = item == null && lot != null;
        ShowsCosts = item == null && lot == null && _selected == CostsId;
        ShowsCost = !ShowsItem && !ShowsLot && !ShowsCosts;
        FillItem(item);
        FillLot(f, lot);
        FillCost(f);
        FillLog(f);
        // Buys, a lot's date and spread, the Costs page
        FillBuys(item);
        FillLotCost(f, lot);
        FillCosts(f);
    }

    void Sync(ObservableCollection<StockRow> rows, IReadOnlyList<StockItem> items)
    {
        for (int i = rows.Count - 1; i >= 0; i--)
            if (items.All(x => x.Id != rows[i].Id)) rows.RemoveAt(i);
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var row = Place(rows, item.Id, i);
            row.Title = item.Name.Trim().Length > 0 ? item.Name : Loc.T("Stock.Unnamed");
            row.Detail = Loc.F("Stock.OnHandShort", Amount(item, item.OnHand));
            row.Low = StockData.IsLow(item);
            row.On = item.Id == _selected;
        }
    }

    void SyncLots(StockFile f, IReadOnlyList<BrassLot> lots)
    {
        for (int i = Lots.Count - 1; i >= 0; i--)
            if (lots.All(l => LotPrefix + l.Id != Lots[i].Id)) Lots.RemoveAt(i);
        for (int i = 0; i < lots.Count; i++)
        {
            var lot = lots[i];
            var row = Place(Lots, LotPrefix + lot.Id, i);
            int left = BrassLots.CasesLeft(lot);
            row.Title = lot.Name.Trim().Length > 0 ? lot.Name : Loc.T("Brass.Unnamed");
            row.Detail = Loc.F("Stock.CasesLeftShort", left);
            row.Low = StockData.IsLow(StockData.BrassOf(f, lot.Id), left);
            row.On = row.Id == _selected;
        }
    }

    static StockRow Place(ObservableCollection<StockRow> rows, string id, int i)
    {
        int at = -1;
        for (int j = 0; j < rows.Count; j++) if (rows[j].Id == id) { at = j; break; }
        StockRow row;
        if (at < 0) rows.Insert(i, row = new StockRow(id));
        else { row = rows[at]; if (at != i) rows.Move(at, i); }
        return row;
    }

    void FillItem(StockItem? item)
    {
        if (item == null)
        {
            _storedItem = ("", "", "", "", "", "");
            (Name, OnHandText, PriceText, SizeText, LowText, NotesText) = _storedItem;
            (ItemHeading, AmountUnit, ItemPerText, ItemLow) = ("", "", "", false);
            return;
        }
        _storedItem = (item.Name, AmountBox(item, item.OnHand), item.PackPrice is { } p ? Money.Edit(p, Money.Culture) : "",
            item.PackSize is { } s ? AmountBox(item, s) : "", item.Low is { } l ? AmountBox(item, l) : "", item.Notes);
        (Name, OnHandText, PriceText, SizeText, LowText, NotesText) = _storedItem;
        ItemHeading = Loc.T("Stock.Kind." + item.Kind);
        AmountUnit = StockData.IsPowder(item) ? Format.Label(PowderUnit) : Loc.T("Stock.Pieces");
        ItemLow = StockData.IsLow(item);
        // what one piece, or one charge-unit of powder, costs
        // a figure a decimal cannot hold (a pack next to nothing) shows nothing; it never throws
        ItemPerText = item.PackPrice is { } price && item.PackSize is { } size && size > 0
            ? StockData.IsPowder(item)
                ? StockData.Over(price, PowderUnit.FromBase(size)) is { } perUnit ? Loc.F("Stock.PerUnit", Money.Show(perUnit, Money.Culture), Format.Label(PowderUnit)) : ""
                : StockData.Over(price, size) is { } perPiece ? Loc.F("Stock.PerPiece", Money.Show(perPiece, Money.Culture)) : ""
            : "";
    }

    void FillLot(StockFile f, BrassLot? lot)
    {
        if (lot == null)
        {
            _storedLot = ("", "", "", "");
            (LotPriceText, LotSizeText, LotFiringsText, LotLowText) = _storedLot;
            (LotHeading, LotLeftText, LotFiredText, LotPerText, LotLow) = ("", "", "", "", false);
            return;
        }
        var b = StockData.BrassOf(f, lot.Id);
        int left = BrassLots.CasesLeft(lot);
        _storedLot = (b?.PackPrice is { } p ? Money.Edit(p, Money.Culture) : "", b?.PackSize?.ToString(CultureInfo.InvariantCulture) ?? "",
            b?.Firings?.ToString(CultureInfo.InvariantCulture) ?? "", b?.Low?.ToString(CultureInfo.InvariantCulture) ?? "");
        (LotPriceText, LotSizeText, LotFiringsText, LotLowText) = _storedLot;
        LotHeading = lot.Name.Trim().Length > 0 ? lot.Name : Loc.T("Brass.Unnamed");
        LotLeftText = Loc.F("Stock.LotLeft", left, lot.Count);
        LotFiredText = Loc.F("Stock.FiredSoFar", BrassLots.Firings(lot));
        LotLow = StockData.IsLow(b, left);
        var cost = Cost.Brass(lot, b);
        LotPerText = cost.PerRound is { } per ? Loc.F("Stock.PerFiring", Money.Show(per, Money.Culture)) : "";
    }

    void FillCost(StockFile f)
    {
        var s = CurrentLoad();
        var link = s != null ? LoadLinks.For(s) : null;
        double charge = s?.GetBase(Fields.Charge) ?? double.NaN;
        var load = link != null ? StockData.LoadOf(f, link) : null;
        var lot = link != null ? CurrentLot() : null;
        HasLoad = link != null;
        CostRow.Detail = s == null ? Loc.T("Stock.NoOpenLoad") : s.Title;

        LoadText = s == null ? Loc.T("Stock.NoOpenLoadLong")
            : link == null ? Loc.T("Stock.NotSaved")
            : double.IsFinite(charge) && charge > 0 ? Loc.F("Stock.LoadCharge", s.Title, Charge(charge)) : s.Title;

        Choices(PowderChoices, StockData.OfKind(f, StockItem.Powder));
        Choices(PrimerChoices, StockData.OfKind(f, StockItem.Primer));
        Choices(BulletChoices, StockData.OfKind(f, StockItem.Bullet));
        PowderPick = PowderChoices.FirstOrDefault(c => c.Id == (load?.Powder ?? "")) ?? PowderChoices[0];
        PrimerPick = PrimerChoices.FirstOrDefault(c => c.Id == (load?.Primer ?? "")) ?? PrimerChoices[0];
        BulletPick = BulletChoices.FirstOrDefault(c => c.Id == (load?.Bullet ?? "")) ?? BulletChoices[0];

        HasBrassLot = lot != null;
        var price = lot != null ? StockData.BrassOf(f, lot.Id) : null;
        BrassText = lot == null ? Loc.T("Stock.NoLot") : Loc.F("Stock.LotIs", lot.Name.Trim().Length > 0 ? lot.Name : Loc.T("Brass.Unnamed"));
        _storedCostFirings = price?.Firings?.ToString(CultureInfo.InvariantCulture) ?? "";
        CostFiringsText = _storedCostFirings;
        CostFiredText = lot != null ? Loc.F("Stock.FiredSoFar", BrassLots.Firings(lot)) : "";

        CostRows.Clear();
        var culture = Money.Culture;
        if (link == null)
        {
            (TotalText, Total100Text, CostNote, RoundsText, RoundsNote) = ("", "", "", "", "");
            CanUse = false;
            NotifyNotes();
            return;
        }
        var cost = StockData.CostOf(f, load, charge, lot);
        foreach (var part in cost.Parts)
        {
            var item = load == null ? null : part.Part switch
            {
                StockPart.Powder => StockData.Find(f, load.Powder),
                StockPart.Primer => StockData.Find(f, load.Primer),
                StockPart.Bullet => StockData.Find(f, load.Bullet),
                _ => null,
            };
            string how = part.Known ? How(part.Part, item, price, charge) : Loc.T("Stock.Missing." + part.Missing);
            CostRows.Add(new StockCostRow(Loc.T("Stock.Part." + part.Part), how,
                part.PerRound is { } r ? Money.Show(r, culture) : "",
                part.PerRound is { } h && StockData.Hundred(h) is { } h100 ? Money.Show(h100, culture) : "", part.Known));
        }
        TotalText = cost.Any ? Money.Show(cost.Total, culture) : "";
        Total100Text = cost.Any && StockData.Hundred(cost.Total) is { } t100 ? Money.Show(t100, culture) : "";
        var notes = new List<string>();
        if (cost.Any && !cost.Complete) notes.Add(Loc.T("Stock.PartTotal"));
        // the total is worked out before rounding; when the rounded parts add up to something else, it is said
        // (per round, and per 100 rounds, each column against its own total)
        decimal roundedSum = cost.Parts.Sum(p => p.PerRound is { } v ? Money.Round(v, culture) : 0m);
        decimal rounded100 = cost.Parts.Sum(p => p.PerRound is { } v && StockData.Hundred(v) is { } v100 ? Money.Round(v100, culture) : 0m);
        bool off = roundedSum != Money.Round(cost.Total, culture)
            || StockData.Hundred(cost.Total) is { } total100 && rounded100 != Money.Round(total100, culture);
        if (cost.Any && off) notes.Add(Loc.T("Stock.RoundedNote"));
        CostNote = string.Join(" ", notes);

        var left = StockData.RoundsOf(f, load, charge, lot);
        if (left.Rounds is { } n)
        {
            string first = string.Join(Loc.T("Stock.ListAnd"), left.First.Select(p => Loc.T("Stock.Part." + p)));
            RoundsText = Loc.F(left.First.Count == 1 ? "Stock.RoundsOne" : "Stock.RoundsMany", n.ToString("N0", Loc.Culture), first);
        }
        else RoundsText = Loc.T("Stock.RoundsNone");
        var roundsNotes = new List<string>();
        if (left.Rounds != null && left.NotPicked.Count > 0)
            roundsNotes.Add(Loc.F("Stock.NotCounted", string.Join(Loc.T("Stock.ListAnd"), left.NotPicked.Select(p => Loc.T("Stock.Part." + p)))));
        // a powder that is picked but not counted is not "nothing picked": the load has no charge
        if (left.PowderNoCharge) roundsNotes.Add(Loc.T("Stock.NotCountedNoCharge"));
        RoundsNote = string.Join(" ", roundsNotes);
        CanUse = load != null && (load.Powder.Length > 0 || load.Primer.Length > 0 || load.Bullet.Length > 0) && !ReadOnly;
        NotifyNotes();
    }

    void NotifyNotes()
    {
        OnPropertyChanged(nameof(HasCostNote));
        OnPropertyChanged(nameof(HasRoundsNote));
    }

    string How(StockPart part, StockItem? item, StockBrass? price, double charge) => part switch
    {
        StockPart.Powder when item is { PackPrice: { } p, PackSize: { } s } =>
            Loc.F("Stock.How.Powder", Charge(charge), Mass(s), Money.Show(p, Money.Culture)),
        StockPart.Primer or StockPart.Bullet when item is { PackPrice: { } p, PackSize: { } s } =>
            Loc.F("Stock.How.Piece", Money.Show(p, Money.Culture), Count(s)),
        StockPart.Brass => HowBrass(price, CurrentLot()),
        _ => "",
    };

    static void Choices(ObservableCollection<StockChoice> into, IReadOnlyList<StockItem> items)
    {
        var want = new List<StockChoice> { new("", Loc.T("Stock.None")) };
        want.AddRange(items.Select(i => new StockChoice(i.Id, i.Name.Trim().Length > 0 ? i.Name : Loc.T("Stock.Unnamed"))));
        if (into.SequenceEqual(want)) return;
        into.Clear();
        foreach (var c in want) into.Add(c);
    }

    void FillLog(StockFile f)
    {
        LogRows.Clear();
        foreach (var u in StockData.LogNewestFirst(f).Take(50))
        {
            string taken = string.Join(" · ", u.Taken.Select(t =>
                $"{(t.Name.Trim().Length > 0 ? t.Name : Loc.T("Stock.Unnamed"))} {(t.Kind == StockItem.Powder ? Mass(t.Amount) : Count(t.Amount))}"));
            string title = u.Load.Length > 0 ? Loc.F("Stock.LogRoundsOf", u.Rounds.ToString("N0", Loc.Culture), u.Load)
                : Loc.F("Stock.LogRounds", u.Rounds.ToString("N0", Loc.Culture));
            LogRows.Add(new StockLogRow(u.Id, EntryDates.Show(u.Date, Loc.Culture), title, taken));
        }
        HasLog = LogRows.Count > 0;
    }

    // ── picks ───────────────────────────────────────────────────────────────────────────────────────────────

    partial void OnPowderPickChanged(StockChoice? value) => Pick(StockPart.Powder, value);
    partial void OnPrimerPickChanged(StockChoice? value) => Pick(StockPart.Primer, value);
    partial void OnBulletPickChanged(StockChoice? value) => Pick(StockPart.Bullet, value);

    /// <summary>The open load uses this component (none: the empty choice).</summary>
    public void Pick(StockPart part, StockChoice? choice)
    {
        if (_filling || choice == null || _book == null || ReadOnly) return;
        if (CurrentLoad() is not { } s || LoadLinks.For(s) is not { } link) return;
        Change(f => StockData.Pick(f, link, part, choice.Id));
    }

    // ── commands ────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    void Select(StockRow row)
    {
        if (row.Id == _selected) return;
        Commit();
        _selected = row.Id;
        Reload();
    }

    [RelayCommand] public void NewPowder() => NewItem(StockItem.Powder);
    [RelayCommand] public void NewPrimer() => NewItem(StockItem.Primer);
    [RelayCommand] public void NewBullet() => NewItem(StockItem.Bullet);

    /// <summary>A new component, named as the open load names it (its powder, primer or bullet); the open load picks it
    /// when it has none of that kind picked yet.</summary>
    public void NewItem(string kind)
    {
        if (_book == null || ReadOnly) return;
        Commit();
        var s = CurrentLoad();
        string fromLoad = "";
        if (s != null)
        {
            var id0 = LoadLinks.IdentityOf(s);
            fromLoad = kind switch
            {
                StockItem.Powder => id0.Powder,
                StockItem.Bullet => id0.Bullet,
                _ => s.Text("propellant", "primer").Trim(),
            };
        }
        var link = s != null ? LoadLinks.For(s) : null;
        string id = StockData.NewId();
        var part = kind switch { StockItem.Powder => StockPart.Powder, StockItem.Primer => StockPart.Primer, _ => StockPart.Bullet };
        if (Change(f =>
        {
            f.Items.Add(new StockItem { Id = id, Kind = kind, Name = fromLoad.Length > 0 ? fromLoad : Loc.T("Stock.NewName." + kind) });
            if (link != null && fromLoad.Length > 0)
            {
                var l = StockData.LoadOf(f, link);
                string picked = l == null ? "" : part switch { StockPart.Powder => l.Powder, StockPart.Primer => l.Primer, _ => l.Bullet };
                if (picked.Length == 0) StockData.Pick(f, link, part, id);
            }
        }))
        {
            _selected = id;
            Reload();
        }
    }

    [RelayCommand]
    public void DeleteItem()
    {
        if (SelectedItem is not { } item) return;
        string id = item.Id;
        if (Change(f => StockData.Delete(f, id))) Say?.Invoke(Loc.T("Stock.Deleted"));
    }

    /// <summary>Takes off what the rounds typed used (the open load's charge of its powder, a primer and a bullet each),
    /// logged with the date typed: one undo step.</summary>
    [RelayCommand]
    public void UseStock()
    {
        if (_book == null || ReadOnly) return;
        Commit();
        if (CurrentLoad() is not { } s || LoadLinks.For(s) is not { } link || StockData.LoadOf(_book.Data, link) is null) return;
        if (ParseWhole(UseRounds, StockData.MaxCount) is not ({ } rounds and > 0)) { Say?.Invoke(Loc.T("Stock.RoundsNeeded")); return; }
        if (EntryDates.Store(UseDate, Loc.Culture) is not { } date) { Say?.Invoke(Loc.F("Stock.DateNotRead", EntryDates.Example(Loc.Culture))); return; }
        double charge = s.GetBase(Fields.Charge);
        string name = Path.GetFileNameWithoutExtension(link.Path);
        UseResult? result = null;
        if (!Change(f => { if (StockData.LoadOf(f, link) is { } l) result = StockData.Use(f, l, charge, rounds, date, name); }) || result == null) return;
        if (result.Taken.Count == 0) { Say?.Invoke(Loc.T(result.PowderNoCharge ? "Stock.UsedNoCharge" : "Stock.NothingTaken")); return; }
        UseRounds = "";
        string said = Loc.F("Stock.Used", rounds.ToString("N0", Loc.Culture), EntryDates.Show(date, Loc.Culture));
        if (result.Short.Count > 0)
            said += " " + Loc.F("Stock.Short", string.Join(Loc.T("Stock.ListAnd"), result.Short.Select(p => Loc.T("Stock.Part." + p))));
        if (result.PowderNoCharge) said += " " + Loc.T("Stock.UsedNoCharge");
        Say?.Invoke(said);
    }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Stock.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Stock.NotWritten"), problem);
        Reload();
    }

    /// <summary>Shows the folder the side files are in.</summary>
    [RelayCommand]
    void ShowFile()
    {
        if (_book != null) Reveal.InFolder(System.IO.File.Exists(_book.File) ? _book.File : Path.GetDirectoryName(_book.File)!);
    }

    /// <summary>Selects an entry by id (the cost, a component's id, or "lot:" and a lot's id).</summary>
    public void SelectId(string id)
    {
        Commit();
        _selected = id;
        Reload();
    }

    public static string LotId(string lotId) => LotPrefix + lotId;
}
