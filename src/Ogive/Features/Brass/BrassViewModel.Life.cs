using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Brass;

/// <summary>One of a row of choices on the Brass sheet (its parts, a primer pocket's feel).</summary>
public sealed partial class BrassChoice(string key, string titleKey) : ObservableObject
{
    public string Key { get; } = key;
    public string Title => Loc.T(titleKey);
    [ObservableProperty] bool _on;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
    public override string ToString() => Title;
}

/// <summary>A range day shot with a load that uses the lot, not yet a firing in its log.</summary>
public sealed record BrassDayRow(string Id, string DateText, string Detail)
{
    public string Spoken => Detail.Length > 0 ? $"{DateText}, {Detail}" : DateText;
}

/// <summary>The Brass sheet's Life part. For the chosen lot: firings since annealing and trimming, the
/// range days of its loads added as firings, case lengths (measured and trimmed to) with a growth chart, anneals, primer-pocket
/// feel notes, the user's own retire rules shown as reminders, retirement with the history kept, and what the case
/// measurements hold. Every entry goes in the lot's log in brass-lots.json, one undo step each. Reminders only: nothing here
/// blocks anything, and the rules are the user's own numbers.</summary>
public sealed partial class BrassViewModel
{
    public const string LotPart = "lot", LifePart = "life";

    public IReadOnlyList<BrassChoice> Parts { get; } = [new(LotPart, "Brass.Life.Part.Lot"), new(LifePart, "Brass.Life.Part.Life")];
    public IReadOnlyList<BrassChoice> Feels { get; } = BrassLife.Feels.Select(k => new BrassChoice(k, "Brass.Life.Feel." + k)).ToList();

    /// <summary>The range days (the file), asked as the sheet opens: the shell gives the Range days sheet's own data
    /// when that sheet has read it; null (or no seam) reads the file as it is, changing nothing.</summary>
    public Func<RangeDayFile?>? RangeDayData { get; set; }
    /// <summary>the case measurements: the shell gives the Cases sheet's book; null (or no seam) reads the file as it
    /// is, changing nothing.</summary>
    public Func<CasesFile?>? CasesData { get; set; }

    RangeDayFile? _days;
    (string Firings, string Anneal, string Trim, bool Loose) _storedRules = ("", "", "", false);
    bool _filling;

    public ObservableCollection<string> Reminders { get; } = [];
    public ObservableCollection<BrassDayRow> Days { get; } = [];
    public ObservableCollection<BrassEventRow> LengthRows { get; } = [];
    public ObservableCollection<BrassEventRow> AnnealRows { get; } = [];
    public ObservableCollection<BrassEventRow> PocketRows { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsLot), nameof(ShowsLife))] string _part = LotPart;
    [ObservableProperty] bool _hasReminders;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(InUse))] bool _isRetired;
    [ObservableProperty] string _retiredText = "";
    [ObservableProperty] string _retireNote = "";
    [ObservableProperty] string _lifeFiringsText = "";
    [ObservableProperty] string _daysText = "";
    [ObservableProperty] bool _hasDays;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LifeDateBad))] string _lifeDate = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(MeasuredBad))] string _measuredText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TrimmedBad))] string _trimmedText = "";
    [ObservableProperty] string _lengthNote = "";
    [ObservableProperty] BrassLengthModel _lengthChart = BrassLengthModel.Empty;
    [ObservableProperty] string _chartName = "";
    [ObservableProperty] string _growthText = "";
    [ObservableProperty] bool _hasLengths;
    [ObservableProperty] bool _hasAnneals;
    [ObservableProperty] bool _hasPockets;
    [ObservableProperty] string _annealNote = "";
    [ObservableProperty] string _feel = BrassLife.Firm;
    [ObservableProperty] string _pocketNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RuleFiringsBad))] string _ruleFiringsText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RuleAnnealBad))] string _ruleAnnealText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RuleTrimBad))] string _ruleTrimText = "";
    [ObservableProperty] bool _ruleLoose;
    [ObservableProperty] string _casesText = "";
    /// <summary>The Lot part's line on the lot's life: retired, or how many reminders (empty: nothing to say).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLotLifeNote))] string _lotLifeNote = "";
    public bool HasLotLifeNote => LotLifeNote.Length > 0;

    public bool ShowsLot => Part == LotPart;
    public bool ShowsLife => Part == LifePart;
    public bool InUse => !IsRetired;
    public bool LifeDateBad => EntryDates.Store(LifeDate, Loc.Culture) == null;
    public bool MeasuredBad => MeasuredText.Trim().Length > 0 && ParseLength(MeasuredText) == null;
    public bool TrimmedBad => TrimmedText.Trim().Length > 0 && ParseLength(TrimmedText) == null;
    public bool RuleFiringsBad => RuleFiringsText.Trim().Length > 0 && ParseFirings(RuleFiringsText) == null;
    public bool RuleAnnealBad => RuleAnnealText.Trim().Length > 0 && ParseFirings(RuleAnnealText) == null;
    public bool RuleTrimBad => RuleTrimText.Trim().Length > 0 && ParseLength(RuleTrimText) == null;
    /// <summary>A rule's box label with its unit.</summary>
    public string RuleTrimLabel => Loc.F("Brass.Life.RuleTrim", LengthUnit);

    /// <summary>A rule box is typed and not yet written.</summary>
    bool RulesDraft => (RuleFiringsText.Trim(), RuleAnnealText.Trim(), RuleTrimText.Trim(), RuleLoose) != (_storedRules.Firings, _storedRules.Anneal, _storedRules.Trim, _storedRules.Loose);

    static int? ParseFirings(string text) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && v >= 1 && v <= BrassLife.MaxFirings && Math.Abs(v - Math.Round(v)) < 1e-9 ? (int)Math.Round(v) : null;

    double? ParseLength(string text)
    {
        if (!Format.TryParseShown(text, Loc.Culture, out double v)) return null;
        double m = LengthUnitDef.ToBase(v);
        return double.IsFinite(m) && m > 0 && m <= 1 ? m : null;
    }

    /// <summary>The rule boxes as typed: false when one does not read (it is not written and stays marked).</summary>
    bool ReadRules(out BrassRules? rules)
    {
        rules = null;
        int? fire = RuleFiringsText.Trim().Length == 0 ? null : ParseFirings(RuleFiringsText);
        int? anneal = RuleAnnealText.Trim().Length == 0 ? null : ParseFirings(RuleAnnealText);
        double? trim = RuleTrimText.Trim().Length == 0 ? null : ParseLength(RuleTrimText);
        if (RuleFiringsBad || RuleAnnealBad || RuleTrimBad) return false;
        if (fire == null && anneal == null && trim == null && !RuleLoose) return true;
        rules = new BrassRules { RetireFirings = fire, AnnealEvery = anneal, TrimAtM = trim, RemindLoose = RuleLoose ? true : null };
        return true;
    }

    /// <summary>Puts typed rules on a lot, keeping fields a later Ogive wrote there.</summary>
    static void ApplyRules(BrassLot lot, BrassRules? rules)
    {
        if (rules == null && lot.Rules?.Extra is not { Count: > 0 }) { lot.Rules = null; return; }
        lot.Rules ??= new BrassRules();
        (lot.Rules.RetireFirings, lot.Rules.AnnealEvery, lot.Rules.TrimAtM, lot.Rules.RemindLoose) =
            (rules?.RetireFirings, rules?.AnnealEvery, rules?.TrimAtM, rules?.RemindLoose);
    }

    (string, string, string, bool) RuleDrafts
    {
        get => (RuleFiringsText, RuleAnnealText, RuleTrimText, RuleLoose);
        set { _filling = true; (RuleFiringsText, RuleAnnealText, RuleTrimText, RuleLoose) = value; _filling = false; }
    }

    // the check box is written at once, like a choice
    partial void OnRuleLooseChanged(bool value)
    {
        if (!_filling && IsOpen) Commit();
    }

    /// <summary>As the sheet opens: the range days read again, today's date in the date box, the part chosen.</summary>
    void OpenLife()
    {
        try { _days = RangeDayData?.Invoke() ?? SideStore.ReadOne(RangeDays.Kind, Store().PathOf(RangeDays.Name)); }
        catch (Exception e) when (Trouble.IsFileProblem(e)) { _days = null; }
        if (LifeDate.Length == 0) LifeDate = EntryDates.Show(EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)), Loc.Culture);
        Pick(Parts, Part);
        Pick(Feels, Feel);
    }

    static void Pick(IEnumerable<BrassChoice> choices, string key)
    {
        foreach (var c in choices) c.On = c.Key == key;
    }

    void RelocalizeLife()
    {
        foreach (var c in Parts.Concat(Feels)) c.Relocalize();
        OnPropertyChanged(nameof(RuleTrimLabel));
    }

    [RelayCommand]
    public void ChoosePart(BrassChoice c)
    {
        Commit();
        Part = c.Key;
        Pick(Parts, Part);
    }

    /// <summary>Chooses the lot the open load uses, when it names one (else the choice stays).</summary>
    public void ChooseLotOfOpenLoad()
    {
        if (_book == null || CurrentLoad() is not { } s || LoadLinks.For(s) is not { } link) return;
        if (BrassLots.UseOf(_book.Data, link)?.Lot is not { } id || id == _selected || BrassLots.Find(_book.Data, id) == null) return;
        Commit();
        _selected = id;
        Reload();
    }

    [RelayCommand]
    public void ChooseFeel(BrassChoice c)
    {
        Feel = c.Key;
        Pick(Feels, Feel);
    }

    /// <summary>Fills the Life part for the chosen lot (null: none chosen). Called at the end of every reload.</summary>
    void ReloadLife(BrassFile f, BrassLot? lot)
    {
        OnPropertyChanged(nameof(RuleTrimLabel));
        Reminders.Clear(); Days.Clear(); LengthRows.Clear(); AnnealRows.Clear(); PocketRows.Clear();
        if (lot == null)
        {
            (IsRetired, RetiredText, LifeFiringsText, DaysText, GrowthText, ChartName, CasesText, LotLifeNote) = (false, "", "", "", "", "", "", "");
            LengthChart = BrassLengthModel.Empty;
            _storedRules = ("", "", "", false);
            RuleDrafts = _storedRules;
            (HasReminders, HasDays, HasLengths, HasAnneals, HasPockets) = (false, false, false, false, false);
            return;
        }
        var unit = LengthUnitDef;
        string Len(double m) => Format.In(m, unit, unit.Decimals);

        // reminders and retirement
        foreach (var r in BrassLife.Reminders(lot))
            Reminders.Add(r.Kind switch
            {
                BrassReminderKind.Firings => Loc.F("Brass.Life.RemindFirings", (int)r.Now, (int)r.Limit),
                BrassReminderKind.Anneal => Loc.F("Brass.Life.RemindAnneal", (int)r.Now, (int)r.Limit),
                BrassReminderKind.Trim => Loc.F("Brass.Life.RemindTrim", Len(r.Now), Len(r.Limit), LengthUnit),
                _ => Loc.T("Brass.Life.RemindPockets"),
            });
        HasReminders = Reminders.Count > 0;
        IsRetired = BrassLife.IsRetired(lot);
        RetiredText = !IsRetired ? "" : lot.RetiredNote is { Length: > 0 } why
            ? Loc.F("Brass.Life.RetiredOnWhy", EntryDates.Show(lot.Retired!, Loc.Culture), why)
            : Loc.F("Brass.Life.RetiredOn", EntryDates.Show(lot.Retired!, Loc.Culture));
        LotLifeNote = IsRetired ? RetiredText : HasReminders ? Loc.F("Brass.Life.LotReminders", Reminders.Count) : "";

        // firings
        int fired = BrassLots.Firings(lot);
        var sinceAnneal = BrassLife.FiringsSince(lot, BrassEvent.Annealed);
        var sinceTrim = BrassLife.FiringsSince(lot, BrassEvent.Trimmed);
        LifeFiringsText = string.Join(" · ", Loc.F("Brass.FiredTimes", fired),
            sinceAnneal is { } a ? Loc.F("Brass.Life.SinceAnneal", a) : Loc.T("Brass.Life.NotAnnealed"),
            sinceTrim is { } t ? Loc.F("Brass.Life.SinceTrim", t) : Loc.T("Brass.Life.NotTrimmed"));
        var notLogged = BrassLife.DaysNotLogged(f, _days, lot.Id);
        foreach (var d in notLogged)
        {
            string load = d.Load is { } l ? l.FileName : "";
            Days.Add(new(d.Id, EntryDates.Show(d.Date, Loc.Culture), string.Join(" · ", new[] { d.Place.Trim(), load }.Where(x => x.Length > 0))));
        }
        HasDays = Days.Count > 0;
        int fromDays = lot.Events.Count(e => e.Kind == BrassEvent.Fired && e.Day != null);
        DaysText = HasDays ? Loc.F("Brass.Life.DaysToAdd", Days.Count)
            : fromDays > 0 ? Loc.F("Brass.Life.DaysAllIn", fromDays)
            : Loc.T("Brass.Life.NoDays");

        // lengths
        var points = BrassLife.Lengths(lot);
        LengthChart = new BrassLengthModel(points.Select(p => new BrassLengthDot(p.Firing, unit.FromBase(p.LengthM), p.Trim)).ToList(),
            lot.Rules?.TrimAtM is { } at ? unit.FromBase(at) : null, LengthUnit)
        {
            FiringName = Loc.T("Brass.Life.AxisFirings"),
            LengthName = Loc.T("Brass.Life.AxisLength"),
            TrimAtName = Loc.T("Brass.Life.TrimLine"),
        };
        HasLengths = points.Count > 0;
        ChartName = Loc.F("Brass.Life.ChartName", points.Count == 0 ? Loc.T("Brass.Life.NoLengths")
            : string.Join("; ", points.TakeLast(12).Select(p => Loc.F(p.Trim ? "Brass.Life.DotTrimmed" : "Brass.Life.DotMeasured", p.Firing, Len(p.LengthM), LengthUnit))));
        GrowthText = BrassLife.GrowthPerFiring(points) is { } g
            ? Loc.F("Brass.Life.Growth", Format.Signed((g >= 0 ? "+" : "") + Format.Number(unit.FromBase(g) - unit.FromBase(0), unit.Decimals + 1)), LengthUnit)
            : Loc.T("Brass.Life.NoGrowth");

        // the life entries, newest first, each with the firings by then
        var firingsAt = new Dictionary<string, int>();
        int n = 0;
        foreach (var e in BrassLife.Oldest(lot)) { if (e.Kind == BrassEvent.Fired) n++; firingsAt[e.Id] = n; }
        foreach (var e in BrassLots.Log(lot))
        {
            string at2 = Loc.F("Brass.Life.AtFirings", firingsAt.GetValueOrDefault(e.Id));
            string date = EntryDates.Show(e.Date, Loc.Culture);
            switch (e.Kind)
            {
                case BrassEvent.Measured or BrassEvent.Trimmed when e.LengthM is { } m:
                    LengthRows.Add(new(e.Id, Loc.T("Brass.Kind." + e.Kind), date, $"{Len(m)} {LengthUnit} · {at2}", e.Note));
                    break;
                case BrassEvent.Annealed:
                    AnnealRows.Add(new(e.Id, Loc.T("Brass.Kind." + e.Kind), date, at2, e.Note));
                    break;
                case BrassEvent.Pocket:
                    PocketRows.Add(new(e.Id, FeelTitle(e.Feel), date, at2, e.Note));
                    break;
            }
        }
        (HasAnneals, HasPockets) = (AnnealRows.Count > 0, PocketRows.Count > 0);

        // rules
        var rules = lot.Rules;
        _storedRules = (rules?.RetireFirings?.ToString(Loc.Culture) ?? "", rules?.AnnealEvery?.ToString(Loc.Culture) ?? "",
            rules?.TrimAtM is { } tm ? Format.Editable(Format.In(tm, unit, unit.Decimals + 1)) : "", rules?.RemindLoose == true);
        RuleDrafts = _storedRules;

        // the case measurements
        var cs = BrassLife.Cases(SafeCases(), lot.Id);
        CasesText = cs.Any ? Loc.F("Brass.Life.Cases", cs.Weighed, cs.Runout, cs.NeckWall, cs.Headspace) : Loc.T("Brass.Life.NoCases");
    }

    CasesFile? SafeCases()
    {
        try { return CasesData?.Invoke() ?? SideStore.ReadOne(BrassCases.Kind, Store().PathOf(BrassCases.Name)); }
        catch (Exception e) when (Trouble.IsFileProblem(e)) { return null; }
    }

    static string FeelTitle(string? feel) => feel != null && BrassLife.Feels.Contains(feel) ? Loc.T("Brass.Life.Feel." + feel)
        : feel ?? Loc.T("Brass.Kind." + BrassEvent.Pocket);

    /// <summary>The date box's date ("yyyy-MM-dd"), or null (said) when it does not read.</summary>
    string? LifeDateOrSay()
    {
        if (EntryDates.Store(LifeDate, Loc.Culture) is { } d) return d;
        Say?.Invoke(Loc.F("Brass.DateNotRead", EntryDates.Example(Loc.Culture)));
        return null;
    }

    // ── commands ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Adds every range day listed as a firing of the lot (one undo step).</summary>
    [RelayCommand]
    public void AddDayFirings()
    {
        if (!HasSelected || ReadOnly || _book == null) return;
        Commit();
        string id = _selected;
        var days = BrassLife.DaysNotLogged(_book.Data, _days, id);
        if (days.Count == 0) return;
        int added = 0;
        if (Change(f => added = BrassLife.AddDayFirings(f, id, days))) Say?.Invoke(Loc.F("Brass.Life.DaysAdded", added));
    }

    /// <summary>Adds a length measured and/or a length trimmed to, on the date in the date box (one undo step). The
    /// measurement goes first, so a trim the same day reads as measured, then cut back.</summary>
    [RelayCommand]
    public void AddLength()
    {
        if (!HasSelected || ReadOnly) return;
        Commit();
        if (LifeDateOrSay() is not { } date) return;
        double? measured = MeasuredText.Trim().Length == 0 ? null : ParseLength(MeasuredText);
        double? trimmed = TrimmedText.Trim().Length == 0 ? null : ParseLength(TrimmedText);
        if (MeasuredBad || TrimmedBad || measured == null && trimmed == null) { Say?.Invoke(Loc.F("Brass.LengthNeeded", LengthUnit)); return; }
        string id = _selected, note = LengthNote.Trim();
        var add = new List<BrassEvent>();
        if (measured != null) add.Add(new BrassEvent { Id = BrassLots.NewId(), Kind = BrassEvent.Measured, Date = date, LengthM = measured, Note = note });
        if (trimmed != null) add.Add(new BrassEvent { Id = BrassLots.NewId(), Kind = BrassEvent.Trimmed, Date = date, LengthM = trimmed, Note = measured == null ? note : "" });
        if (Change(f => BrassLots.Find(f, id)?.Events.AddRange(add))) (MeasuredText, TrimmedText, LengthNote) = ("", "", "");
    }

    [RelayCommand]
    public void AddAnneal()
    {
        if (!HasSelected || ReadOnly) return;
        Commit();
        if (LifeDateOrSay() is not { } date) return;
        string id = _selected;
        var e = new BrassEvent { Id = BrassLots.NewId(), Kind = BrassEvent.Annealed, Date = date, Note = AnnealNote.Trim() };
        if (Change(f => BrassLots.Find(f, id)?.Events.Add(e))) AnnealNote = "";
    }

    [RelayCommand]
    public void AddPocket()
    {
        if (!HasSelected || ReadOnly) return;
        Commit();
        if (LifeDateOrSay() is not { } date) return;
        string id = _selected;
        var e = new BrassEvent { Id = BrassLots.NewId(), Kind = BrassEvent.Pocket, Date = date, Feel = Feel, Note = PocketNote.Trim() };
        if (Change(f => BrassLots.Find(f, id)?.Events.Add(e))) PocketNote = "";
    }

    /// <summary>Retires the lot on the date in the date box (today when it does not read): its log, loads and measurements
    /// are kept, and it can be brought back. One undo step.</summary>
    [RelayCommand]
    public void RetireLot()
    {
        if (!HasSelected || ReadOnly || IsRetired) return;
        Commit();
        string date = EntryDates.Store(LifeDate, Loc.Culture) ?? EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue));
        string id = _selected, note = RetireNote;
        if (Change(f => BrassLife.Retire(f, id, date, note))) { RetireNote = ""; Say?.Invoke(Loc.T("Brass.Life.Retired")); }
    }

    [RelayCommand]
    public void BringBack()
    {
        if (!HasSelected || ReadOnly || !IsRetired) return;
        Commit();
        string id = _selected;
        if (Change(f => BrassLife.BringBack(f, id))) Say?.Invoke(Loc.T("Brass.Life.BroughtBack"));
    }
}
