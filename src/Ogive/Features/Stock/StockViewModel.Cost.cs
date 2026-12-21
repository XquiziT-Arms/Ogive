using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using StockData = Ogive.Core.Store.Stock;

namespace Ogive.Features.Stock;

/// <summary>A buy of a component as the sheet lists it.</summary>
public sealed record StockBuyRow(string Id, string DateText, string Shop, string PriceText, string SizeText, string PerText)
{
    public bool HasShop => Shop.Length > 0;
    public string Spoken => string.Join(", ", new[] { DateText, PriceText, SizeText, PerText, Shop }.Where(x => x.Length > 0));
}

/// <summary>A load with picks, costed for the number of rounds typed.</summary>
public sealed record StockLoadCostRow(string Title, string Detail, string PerRound, string ForRounds, bool Known)
{
    public bool Missing => !Known;
    public string Spoken => string.Join(", ", new[] { Title, PerRound, ForRounds, Detail }.Where(x => x.Length > 0));
}

/// <summary>A ladder step costed.</summary>
public sealed record StockStepRow(string Charge, string PerRound, string Total)
{
    public string Spoken => $"{Charge}, {PerRound}, {Total}";
}

/// <summary>A part of a round, the load's own and with the "what if" picks.</summary>
public sealed record StockWhatIfRow(string Part, string Load, string WhatIf, bool Changed)
{
    public string Spoken => $"{Part}, {Load}, {WhatIf}";
}

/// <summary>Cost on the Stock sheet. What each pack bought cost (the buys of a component, the newest being the
/// pack price), a lot's date, shop note and what its price is spread over, and the Costs page: a round and N rounds of
/// every load with picks, the open load's ladder, "what if" with other components, and what the "Use stock" entries
/// between two days cost. The figures come from <see cref="Cost"/>; this file only shows them.</summary>
public sealed partial class StockViewModel
{
    public const string CostsId = "costs";
    /// <summary>The "what if" choice that keeps the load's own component.</summary>
    public const string AsLoad = "=";

    (string Bought, string Shop) _storedLotBuy = ("", "");
    readonly Dictionary<string, (DateTime Written, long Size, double Kg)> _charges = new(BrassLots.PathComparer);

    /// <summary>The open load's ladder charges in kilograms (the shell: the Ladder page's steps, else the saved ladder;
    /// both GMP's); null: none.</summary>
    public Func<IReadOnlyList<double>?> LadderCharges { get; set; } = () => null;
    /// <summary>The open load's newest test plan (null: none).</summary>
    public Func<RangePlan?> PlanFor { get; set; } = () => null;
    /// <summary>The preferences the money region is kept in (null: kept for this run only).</summary>
    public Prefs? Prefs { get; set; }
    /// <summary>Reads a load file's charge in kilograms (tests count the reads).</summary>
    public Func<string, double> ChargeReader { get; set; } = Cost.ChargeOf;

    public StockRow CostsRow { get; } = new(CostsId);

    [ObservableProperty] bool _showsCosts;

    // a component's buys
    public ObservableCollection<StockBuyRow> BuyRows { get; } = [];
    [ObservableProperty] bool _hasBuys;
    [ObservableProperty] string _buysPaidText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BuyDateBad))] string _buyDate = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BuyPriceBad))] string _buyPrice = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BuySizeBad))] string _buySize = "";
    [ObservableProperty] string _buyShop = "";
    [ObservableProperty] bool _buyAddsStock = true;

    // a lot's buy
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LotBoughtBad))] string _lotBoughtText = "";
    [ObservableProperty] string _lotShopText = "";
    public ObservableCollection<StockChoice> SpreadChoices { get; } = [];
    [ObservableProperty] StockChoice? _spreadPick;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLotSpreadNote))] string _lotSpreadNote = "";

    // the Costs page
    public ObservableCollection<StockLoadCostRow> LoadCostRows { get; } = [];
    [ObservableProperty] bool _hasLoadCosts;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CostRoundsBad))] string _costRoundsText = "100";
    [ObservableProperty] string _forRoundsHeader = "";
    [ObservableProperty] string _loadsNote = "";

    public ObservableCollection<StockStepRow> StepRows { get; } = [];
    [ObservableProperty] bool _hasLadder;
    [ObservableProperty] string _ladderSource = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PerStepBad))] string _perStepText = "";
    [ObservableProperty] string _ladderTotalText = "";
    [ObservableProperty] string _ladderRoundsText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLadderNote))] string _ladderNote = "";

    public ObservableCollection<StockChoice> WhatIfPowders { get; } = [];
    public ObservableCollection<StockChoice> WhatIfPrimers { get; } = [];
    public ObservableCollection<StockChoice> WhatIfBullets { get; } = [];
    public ObservableCollection<StockChoice> WhatIfLots { get; } = [];
    [ObservableProperty] StockChoice? _whatIfPowder;
    [ObservableProperty] StockChoice? _whatIfPrimer;
    [ObservableProperty] StockChoice? _whatIfBullet;
    [ObservableProperty] StockChoice? _whatIfLot;
    public ObservableCollection<StockWhatIfRow> WhatIfRows { get; } = [];
    [ObservableProperty] string _whatIfLoadTotal = "";
    [ObservableProperty] string _whatIfTotal = "";
    [ObservableProperty] string _whatIfDifference = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasWhatIfNote))] string _whatIfNote = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(SpentFromBad))] string _spentFrom = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SpentToBad))] string _spentTo = "";
    [ObservableProperty] string _spentRoundsText = "";
    [ObservableProperty] string _spentTotalText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSpentNote))] string _spentNote = "";

    public ObservableCollection<StockChoice> MoneyChoices { get; } = [];
    [ObservableProperty] StockChoice? _moneyPick;
    [ObservableProperty] string _moneySample = "";

    public bool BuyDateBad => BuyDate.Trim().Length > 0 && EntryDates.Store(BuyDate, Loc.Culture) == null;
    public bool BuyPriceBad => Bad(BuyPrice, t => Money.TryParse(t, Money.Culture, out _));
    public bool BuySizeBad => Bad(BuySize, t => ParseSize(t, SelectedItem) != null);
    public bool LotBoughtBad => LotBoughtText.Trim().Length > 0 && EntryDates.Store(LotBoughtText, Loc.Culture) == null;
    public bool CostRoundsBad => Bad(CostRoundsText, t => ParseWhole(t, StockData.MaxCount) is > 0);
    public bool PerStepBad => Bad(PerStepText, t => ParseWhole(t, Cost.MaxPerStep) is > 0);
    public bool SpentFromBad => EntryDates.Store(SpentFrom, Loc.Culture) == null;
    public bool SpentToBad => EntryDates.Store(SpentTo, Loc.Culture) == null;
    public bool HasLotSpreadNote => LotSpreadNote.Length > 0;
    public bool HasLadderNote => LadderNote.Length > 0;
    public bool HasWhatIfNote => WhatIfNote.Length > 0;
    public bool HasSpentNote => SpentNote.Length > 0;

    (string, string) LotBuyDraft => (LotBoughtText, LotShopText);

    // ── the list entry and the page ─────────────────────────────────────────────────────────────────────────

    void FillCostsRow(StockFile f)
    {
        CostsRow.Title = Loc.T("Cost.Title");
        CostsRow.Detail = Loc.T("Cost.Detail");
        CostsRow.On = _selected == CostsId;
    }

    /// <summary>The Costs page's inputs start at: 100 rounds, the plan's shots per step, this year so far.</summary>
    void StartCosts()
    {
        var today = Today().ToDateTime(TimeOnly.MinValue);
        if (SpentFrom.Length == 0) SpentFrom = EntryDates.Show(EntryDates.Stored(new DateTime(today.Year, 1, 1)), Loc.Culture);
        if (SpentTo.Length == 0) SpentTo = EntryDates.Show(EntryDates.Stored(today), Loc.Culture);
        if (BuyDate.Length == 0) BuyDate = TodayShown();
    }

    /// <summary>A Costs page box or pick changed: its figures are made again (nothing is written).</summary>
    void RefreshCosts()
    {
        if (_filling || _book is not { } book || !ShowsCosts) return;
        _filling = true;
        try { FillCosts(book.Data); }
        finally { _filling = false; }
    }

    partial void OnCostRoundsTextChanged(string value) => RefreshCosts();
    partial void OnPerStepTextChanged(string value) => RefreshCosts();
    partial void OnSpentFromChanged(string value) => RefreshCosts();
    partial void OnSpentToChanged(string value) => RefreshCosts();
    partial void OnWhatIfPowderChanged(StockChoice? value) => RefreshCosts();
    partial void OnWhatIfPrimerChanged(StockChoice? value) => RefreshCosts();
    partial void OnWhatIfBulletChanged(StockChoice? value) => RefreshCosts();
    partial void OnWhatIfLotChanged(StockChoice? value) => RefreshCosts();

    void FillCosts(StockFile f)
    {
        FillMoney();
        if (!ShowsCosts) return;
        var culture = Money.Culture;
        FillLoadCosts(f, culture);
        var s = CurrentLoad();
        var link = s != null ? LoadLinks.For(s) : null;
        var load = link != null ? StockData.LoadOf(f, link) : null;
        double charge = s?.GetBase(Fields.Charge) ?? double.NaN;
        var lot = link != null ? CurrentLot() : null;
        FillLadder(f, s, link, load, lot, culture);
        FillWhatIf(f, link, load, charge, lot, culture);
        FillSpent(f, culture);
    }

    // ── a round and N rounds of each load ───────────────────────────────────────────────────────────────────

    void FillLoadCosts(StockFile f, CultureInfo culture)
    {
        long n = ParseWhole(CostRoundsText, StockData.MaxCount) is { } typed and > 0 ? typed : 100;
        ForRoundsHeader = Loc.F("Cost.ForRounds", n.ToString("N0", Loc.Culture));
        var open = CurrentLoad();
        var openLink = open != null ? LoadLinks.For(open) : null;
        var brass = BrassData();
        var rows = new List<StockLoadCostRow>();
        bool anyMissingFile = false;
        foreach (var l in f.Loads.Where(l => l.Powder.Length > 0 || l.Primer.Length > 0 || l.Bullet.Length > 0))
        {
            bool isOpen = openLink != null && BrassLots.PathComparer.Equals(openLink.Path, l.Load.Path);
            double charge = isOpen ? open!.GetBase(Fields.Charge) : ChargeAt(l.Load.Path);
            bool gone = !isOpen && double.IsNaN(charge) && !System.IO.File.Exists(l.Load.Path);
            anyMissingFile |= gone;
            var lot = brass != null && BrassLots.UseOf(brass, l.Load) is { } use ? BrassLots.Find(brass, use.Lot) : null;
            var cost = Cost.OfRounds(f, l, charge, lot, n);
            string title = l.Load.FileName.Trim().Length > 0 ? l.Load.FileName : Path.GetFileNameWithoutExtension(l.Load.Path);
            var notes = new List<string>();
            if (gone) notes.Add(Loc.T("Cost.LoadGone"));
            else if (double.IsFinite(charge) && charge > 0) notes.Add(Charge(charge));
            var missing = cost.Per.Parts.Where(p => !p.Known).Select(p => Loc.T("Stock.Part." + p.Part)).ToList();
            if (cost.Per.Any && missing.Count > 0) notes.Add(Loc.F("Cost.Without", string.Join(Loc.T("Stock.ListAnd"), missing)));
            if (!cost.Per.Any) notes.Add(Loc.T("Cost.NoPrices"));
            rows.Add(new(title, string.Join(" · ", notes), cost.Per.Any ? Money.Show(cost.Per.Total, culture) : "",
                cost.Total is { } t ? Money.Show(t, culture) : "", cost.Per.Complete));
        }
        Replace(LoadCostRows, rows);
        HasLoadCosts = rows.Count > 0;
        LoadsNote = rows.Count == 0 ? Loc.T("Cost.NoLoads") : anyMissingFile ? Loc.T("Cost.LoadGoneNote") : "";
    }

    /// <summary>A load file's charge, read again only when the file changed.</summary>
    double ChargeAt(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) { _charges.Remove(path); return double.NaN; }
            if (_charges.TryGetValue(path, out var known) && known.Written == info.LastWriteTimeUtc && known.Size == info.Length) return known.Kg;
            double kg = ChargeReader(path);
            _charges[path] = (info.LastWriteTimeUtc, info.Length, kg);
            return kg;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return double.NaN; }
    }

    // ── the ladder ──────────────────────────────────────────────────────────────────────────────────────────

    void FillLadder(StockFile f, LoadSession? s, LoadLink? link, StockLoad? load, BrassLot? lot, CultureInfo culture)
    {
        StepRows.Clear();
        (LadderTotalText, LadderRoundsText, LadderNote) = ("", "", "");
        HasLadder = false;
        if (s == null || link == null)
        {
            LadderSource = Loc.T(s == null ? "Cost.LadderNoLoad" : "Stock.NotSaved");
            return;
        }
        var plan = SafePlan();
        var charges = SafeLadder();
        string source;
        if (charges is { Count: > 0 }) source = Loc.T("Cost.LadderFromLadder");
        else if (plan is { Charges.Count: > 0 })
        {
            charges = plan.Charges.Select(c => c.MassKg).Where(v => double.IsFinite(v) && v > 0).ToList();
            source = Loc.F("Cost.LadderFromPlan", plan.Name.Trim().Length > 0 ? plan.Name : Loc.T("Cost.Plan"));
        }
        else { LadderSource = Loc.T("Cost.LadderNone"); return; }
        if (charges.Count == 0) { LadderSource = Loc.T("Cost.LadderNone"); return; }
        LadderSource = source;
        int defaultPerStep = plan?.Shots is { } shots and > 0 ? Math.Min(shots, Cost.MaxPerStep) : RangePlans.DefaultShots;
        if (PerStepText.Length == 0) PerStepText = defaultPerStep.ToString(CultureInfo.InvariantCulture);
        int perStep = ParseWhole(PerStepText, Cost.MaxPerStep) is { } typed and > 0 ? typed : defaultPerStep;
        var cost = Cost.Ladder(f, load, lot, charges, perStep);
        foreach (var step in cost.Steps)
            StepRows.Add(new(Charge(step.ChargeKg), step.Per.Any ? Money.Show(step.Per.Total, culture) : Loc.T("Cost.NoPrices"),
                step.Total is { } t ? Money.Show(t, culture) : ""));
        HasLadder = StepRows.Count > 0;
        LadderRoundsText = Loc.F("Cost.LadderRounds", cost.Steps.Count, perStep, cost.Rounds.ToString("N0", Loc.Culture));
        LadderTotalText = cost.Total is { } total ? Money.Show(total, culture) : "";
        var notes = new List<string>();
        if (load == null) notes.Add(Loc.T("Cost.PickFirst"));
        else if (cost.Any && !cost.Complete) notes.Add(Loc.T("Stock.PartTotal"));
        if (LadderRounded(cost, culture)) notes.Add(Loc.T("Stock.RoundedNote"));
        LadderNote = string.Join(" ", notes);
    }

    /// <summary>The ladder's rows are each rounded on their own and its total is the exact sum, so it
    /// is said, as the per-round section says it (Stock.RoundedNote), when the shown rows do not add up: the step totals
    /// against the shown total, or a step's shown cost of a round times its rounds against its shown total.</summary>
    internal static bool LadderRounded(LadderCost cost, CultureInfo culture)
    {
        if (!cost.Any || cost.Total is not { } total) return false;
        decimal shownSum = 0m;
        foreach (var step in cost.Steps)
        {
            if (step.Total is not { } t) continue;
            decimal shown = Money.Round(t, culture);
            shownSum += shown;
            if (Money.Round(step.Per.Total, culture) * step.Rounds != shown) return true;
        }
        return shownSum != Money.Round(total, culture);
    }

    IReadOnlyList<double>? SafeLadder()
    {
        try { return LadderCharges(); }
        catch (Exception e) when (e is not OutOfMemoryException and not StackOverflowException) { return null; }
    }

    RangePlan? SafePlan()
    {
        try { return PlanFor(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { return null; }
    }

    // ── what if ─────────────────────────────────────────────────────────────────────────────────────────────

    void FillWhatIf(StockFile f, LoadLink? link, StockLoad? load, double charge, BrassLot? lot, CultureInfo culture)
    {
        WhatIfChoices(WhatIfPowders, StockData.OfKind(f, StockItem.Powder).Select(i => (i.Id, ItemTitle(i))));
        WhatIfChoices(WhatIfPrimers, StockData.OfKind(f, StockItem.Primer).Select(i => (i.Id, ItemTitle(i))));
        WhatIfChoices(WhatIfBullets, StockData.OfKind(f, StockItem.Bullet).Select(i => (i.Id, ItemTitle(i))));
        var brass = BrassData();
        WhatIfChoices(WhatIfLots, (brass?.Lots ?? []).Select(l => (l.Id, l.Name.Trim().Length > 0 ? l.Name : Loc.T("Brass.Unnamed"))));
        WhatIfPowder = Keep(WhatIfPowders, WhatIfPowder);
        WhatIfPrimer = Keep(WhatIfPrimers, WhatIfPrimer);
        WhatIfBullet = Keep(WhatIfBullets, WhatIfBullet);
        WhatIfLot = Keep(WhatIfLots, WhatIfLot);

        WhatIfRows.Clear();
        (WhatIfLoadTotal, WhatIfTotal, WhatIfDifference) = ("", "", "");
        if (link == null) { WhatIfNote = Loc.T("Cost.WhatIfNoLoad"); return; }
        var picks = new WhatIfPicks(PickOf(WhatIfPowder), PickOf(WhatIfPrimer), PickOf(WhatIfBullet), PickOf(WhatIfLot));
        var own = Cost.Round(f, load, charge, lot);
        var other = Cost.WhatIf(f, load, charge, lot, picks, brass);
        for (int i = 0; i < own.Parts.Count; i++)
        {
            var a = own.Parts[i];
            var b = other.Parts[i];
            WhatIfRows.Add(new(Loc.T("Stock.Part." + a.Part), PartText(a, culture), PartText(b, culture), a.PerRound != b.PerRound || a.Missing != b.Missing));
        }
        WhatIfLoadTotal = own.Any ? Money.Show(own.Total, culture) : "";
        WhatIfTotal = other.Any ? Money.Show(other.Total, culture) : "";
        if (Cost.Difference(own, other) is { } diff)
            WhatIfDifference = Loc.F(diff > 0 ? "Cost.MoreBy" : diff < 0 ? "Cost.LessBy" : "Cost.Same",
                Money.Show(Math.Abs(diff), culture), StockData.Hundred(Math.Abs(diff)) is { } d100 ? Money.Show(d100, culture) : "");
        else WhatIfDifference = Loc.T("Cost.NoDifference");
        WhatIfNote = Loc.T("Cost.WhatIfNote");
    }

    static string? PickOf(StockChoice? c) => c == null || c.Id == AsLoad ? null : c.Id;

    string PartText(PartCost p, CultureInfo culture) => p.PerRound is { } v ? Money.Show(v, culture) : Loc.T("Stock.Missing." + p.Missing);

    static string ItemTitle(StockItem i) => i.Name.Trim().Length > 0 ? i.Name : Loc.T("Stock.Unnamed");

    static void WhatIfChoices(ObservableCollection<StockChoice> into, IEnumerable<(string Id, string Title)> items)
    {
        var want = new List<StockChoice> { new(AsLoad, Loc.T("Cost.AsLoad")), new("", Loc.T("Stock.None")) };
        want.AddRange(items.Select(i => new StockChoice(i.Id, i.Title)));
        if (into.SequenceEqual(want)) return;
        into.Clear();
        foreach (var c in want) into.Add(c);
    }

    static StockChoice Keep(ObservableCollection<StockChoice> choices, StockChoice? was) =>
        choices.FirstOrDefault(c => c.Id == was?.Id) ?? choices[0];

    // ── spent between two days ──────────────────────────────────────────────────────────────────────────────

    void FillSpent(StockFile f, CultureInfo culture)
    {
        if (EntryDates.Parse(EntryDates.Store(SpentFrom, Loc.Culture)) is not { } from || EntryDates.Parse(EntryDates.Store(SpentTo, Loc.Culture)) is not { } to)
        {
            (SpentRoundsText, SpentTotalText, SpentNote) = ("", "", Loc.F("Stock.DateNotRead", EntryDates.Example(Loc.Culture)));
            return;
        }
        if (to < from) (from, to) = (to, from);
        var spent = Cost.Spent(f, from, to);
        SpentRoundsText = Loc.F("Cost.SpentRounds", spent.Uses.Count, spent.Rounds.ToString("N0", Loc.Culture));
        SpentTotalText = spent.Uses.Count > 0 ? Money.Show(spent.Total, culture) : "";
        var notes = new List<string>();
        if (spent.Uses.Count == 0) notes.Add(Loc.T("Cost.SpentNone"));
        if (spent.Unpriced.Count > 0)
            notes.Add(Loc.F("Cost.SpentUnpriced", string.Join(Loc.T("Stock.ListAnd"), spent.Unpriced.Select(n => n.Trim().Length > 0 ? n : Loc.T("Stock.Unnamed")))));
        notes.Add(Loc.T("Cost.SpentNoBrass"));
        SpentNote = string.Join(" ", notes);
    }

    // ── money ───────────────────────────────────────────────────────────────────────────────────────────────

    void FillMoney()
    {
        if (MoneyChoices.Count == 0)
        {
            MoneyChoices.Add(new("", Loc.F("Cost.MoneySystem", Money.SystemCulture.NativeName)));
            foreach (var c in Money.Regions()) MoneyChoices.Add(new(c.Name, $"{c.NativeName} · {Money.Show(1234.5m, c)}"));
        }
        string chosen = Money.Chosen?.Name ?? "";
        MoneyPick = MoneyChoices.FirstOrDefault(c => string.Equals(c.Id, chosen, StringComparison.OrdinalIgnoreCase)) ?? MoneyChoices[0];
        MoneySample = Loc.F("Cost.MoneySample", Money.Show(1234.5m));
    }

    partial void OnMoneyPickChanged(StockChoice? value)
    {
        if (_filling || value == null) return;
        Commit();
        Money.Chosen = value.Id.Length > 0 ? Money.Region(value.Id) : null;
        if (Prefs != null)
        {
            Prefs.MoneyRegion = Money.Chosen?.Name ?? "";
            Prefs.Save();
        }
        OnPropertyChanged(nameof(CurrencyHint));
        Reload();
    }

    /// <summary>Puts the money region kept in the preferences to use (the shell, as Stock opens).</summary>
    public void UseMoneyRegion(Prefs prefs)
    {
        Prefs = prefs;
        Money.Chosen = prefs.MoneyRegion.Length > 0 ? Money.Region(prefs.MoneyRegion) : null;
    }

    // ── a component's buys ──────────────────────────────────────────────────────────────────────────────────

    void FillBuys(StockItem? item)
    {
        BuyRows.Clear();
        if (item == null) { (HasBuys, BuysPaidText, _buysFor) = (false, "", ""); return; }
        var culture = Money.Culture;
        bool powder = StockData.IsPowder(item);
        foreach (var b in Cost.NewestFirst(item))
        {
            string per = b.Price is { } p && b.Size is { } s && s > 0
                ? powder ? StockData.Over(p, PowderUnit.FromBase(s)) is { } u ? Loc.F("Stock.PerUnit", Money.Show(u, culture), Format.Label(PowderUnit)) : ""
                         : StockData.Over(p, s) is { } piece ? Loc.F("Stock.PerPiece", Money.Show(piece, culture)) : ""
                : "";
            BuyRows.Add(new(b.Id, b.Date.Length > 0 ? EntryDates.Show(b.Date, Loc.Culture) : Loc.T("Cost.NoDate"), b.Shop.Trim(),
                b.Price is { } price ? Money.Show(price, culture) : Loc.T("Cost.NoPrice"), b.Size is { } size ? Amount(item, size) : "", per));
        }
        HasBuys = BuyRows.Count > 0;
        BuysPaidText = Cost.Paid(item) is { Count: > 1 } paid && paid.Amount > 0
            ? powder
                ? StockData.Over(paid.Paid, PowderUnit.FromBase(paid.Amount)) is { } avg ? Loc.F("Cost.PaidAverage", paid.Count, Money.Show(paid.Paid, culture), Loc.F("Stock.PerUnit", Money.Show(avg, culture), Format.Label(PowderUnit))) : ""
                : StockData.Over(paid.Paid, paid.Amount) is { } avgPiece ? Loc.F("Cost.PaidAverage", paid.Count, Money.Show(paid.Paid, culture), Loc.F("Stock.PerPiece", Money.Show(avgPiece, culture))) : ""
            : "";
        // another component: the form starts again, its pack size as the component's
        if (_buysFor != item.Id)
        {
            _buysFor = item.Id;
            (BuyPrice, BuyShop) = ("", "");
            BuySize = item.PackSize is { } ps ? AmountBox(item, ps) : "";
        }
        if (BuyDate.Length == 0) BuyDate = TodayShown();
    }

    string _buysFor = "";

    /// <summary>Logs the buy typed for the component shown: one undo step. The newest buy is the pack price the cost of a
    /// round uses; "Add to on hand" adds the pack to what is on hand.</summary>
    [RelayCommand]
    public void LogBuy()
    {
        if (_book == null || ReadOnly || SelectedItem is not { } item) return;
        Commit();
        if (!Money.TryParse(BuyPrice, Money.Culture, out var price)) { Say?.Invoke(Loc.T("Cost.PriceNeeded")); return; }
        double? size = BuySize.Trim().Length == 0 ? null : ParseSize(BuySize, item);
        if (BuySize.Trim().Length > 0 && size == null) { Say?.Invoke(Loc.T("Cost.SizeNotRead")); return; }
        string? date = BuyDate.Trim().Length == 0 ? "" : EntryDates.Store(BuyDate, Loc.Culture);
        if (date == null) { Say?.Invoke(Loc.F("Stock.DateNotRead", EntryDates.Example(Loc.Culture))); return; }
        string id = item.Id, shop = BuyShop.Trim();
        bool adds = BuyAddsStock && size != null;
        if (!Change(f => Cost.AddBuy(f, id, new StockBuy { Date = date, Price = price, Size = size, Shop = shop }, adds))) return;
        (BuyPrice, BuyShop) = ("", "");
        Say?.Invoke(adds ? Loc.T("Cost.BuyLoggedAdded") : Loc.T("Cost.BuyLogged"));
    }

    [RelayCommand]
    public void DeleteBuy(StockBuyRow? row)
    {
        if (row == null || _book == null || ReadOnly || SelectedItem is not { } item) return;
        string id = item.Id;
        bool tookBack = false;
        if (Change(f => tookBack = Cost.DeleteBuy(f, id, row.Id))) Say?.Invoke(Loc.T(tookBack ? "Cost.BuyDeletedTaken" : "Cost.BuyDeleted"));
    }

    // ── a lot's buy and spread ──────────────────────────────────────────────────────────────────────────────

    void FillLotCost(StockFile f, BrassLot? lot)
    {
        if (lot == null)
        {
            _storedLotBuy = ("", "");
            (LotBoughtText, LotShopText) = _storedLotBuy;
            LotSpreadNote = "";
            return;
        }
        var b = StockData.BrassOf(f, lot.Id);
        _storedLotBuy = (b?.Bought is { } d ? EntryDates.Show(d, Loc.Culture) : "", b?.Shop ?? "");
        (LotBoughtText, LotShopText) = _storedLotBuy;
        int fired = BrassLots.Firings(lot);
        var want = new List<StockChoice>
        {
            new(Cost.Fired, Loc.F("Cost.SpreadFired", fired)),
            new(Cost.Expected, b?.Firings is { } n ? Loc.F("Cost.SpreadExpected", n) : Loc.T("Cost.SpreadExpectedNone")),
        };
        if (!SpreadChoices.SequenceEqual(want)) { SpreadChoices.Clear(); foreach (var c in want) SpreadChoices.Add(c); }
        string spread = Cost.SpreadOf(b);
        SpreadPick = SpreadChoices.First(c => c.Id == spread);
        var cost = Cost.Brass(lot, b);
        LotSpreadNote = cost.Missing switch
        {
            CostMissing.NoFiringsYet or CostMissing.NoFirings when spread == Cost.Fired => Loc.T("Cost.NoFiringsYetLong"),
            CostMissing.NoFirings => Loc.T("Stock.Missing.NoFirings"),
            _ => "",
        };
    }

    partial void OnSpreadPickChanged(StockChoice? value)
    {
        if (_filling || value == null || _book == null || ReadOnly) return;
        string lot = SelectedLot;
        if (lot.Length == 0) return;
        Commit();
        Change(f => StockData.BrassFor(f, lot).Spread = value.Id);
    }

    /// <summary>The lot's date and shop note typed, read for <see cref="CommitLot"/>: (set, value) each; a date that does
    /// not read is not taken.</summary>
    (bool Ok, string? Bought, string? Shop) ReadLotBuy()
    {
        string? shop = LotShopText.Trim().Length > 0 ? LotShopText.Trim() : null;
        if (LotBoughtText.Trim().Length == 0) return (true, null, shop);
        return EntryDates.Store(LotBoughtText, Loc.Culture) is { } d ? (true, d, shop) : (false, null, shop);
    }

    /// <summary>How the brass part of a round is worked out, as the spread says.</summary>
    string HowBrass(StockBrass? price, BrassLot? lot) => price switch
    {
        { PackPrice: { } p, PackSize: { } s } when Cost.SpreadOf(price) == Cost.Fired && lot != null && BrassLots.Firings(lot) > 0 =>
            Loc.F("Cost.How.BrassFired", Money.Show(p, Money.Culture), Count(s), BrassLots.Firings(lot)),
        { PackPrice: { } p, PackSize: { } s, Firings: { } n } => Loc.F("Stock.How.Brass", Money.Show(p, Money.Culture), Count(s), n),
        _ => "",
    };

    static void Replace<T>(ObservableCollection<T> into, IReadOnlyList<T> want)
    {
        if (into.SequenceEqual(want)) return;
        into.Clear();
        foreach (var x in want) into.Add(x);
    }
}
