using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Match;

/// <summary>A match or an ammo lot in a list, kept and updated in place while it is there.</summary>
public sealed partial class MatchRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty] bool _on;
    public string Spoken => Detail.Length > 0 ? $"{Title}, {Detail}" : Title;
    public override string ToString() => Spoken;
}

/// <summary>A choice of an ammo lot for a match, or of a brass lot for an ammo lot ("" is none).</summary>
public sealed partial class MatchChoice(string id, string title) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty] string _title = title;
    [ObservableProperty] bool _on;
    public override string ToString() => Title;
}

/// <summary>A line of an ammo lot's results: one match it went to.</summary>
public sealed record MatchLine(string Id, string Text);

/// <summary>A stage of the shown match. Its boxes are drafts until left; a miss is tagged with one click and written at
/// once (one undo step).</summary>
public sealed partial class StageRow(string id, MatchViewModel owner) : ObservableObject
{
    public string Id { get; } = id;
    internal (string Name, string Score, string Notes) Stored;
    [ObservableProperty] string _name = "";
    [ObservableProperty] string _score = "";
    [ObservableProperty] string _notes = "";
    [ObservableProperty] string _heading = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasWind))] int _missWind;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasMe))] int _missMe;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasAmmo))] int _missAmmo;
    public bool HasWind => MissWind > 0;
    public bool HasMe => MissMe > 0;
    public bool HasAmmo => MissAmmo > 0;
    [ObservableProperty] string _windText = "";
    [ObservableProperty] string _meText = "";
    [ObservableProperty] string _ammoText = "";
    internal bool Draft => (Name, Score, MatchViewModel.Lines(Notes)) != Stored;

    [RelayCommand] void WindUp() => owner.Bump(Id, MissCause.Wind, 1);
    [RelayCommand] void WindDown() => owner.Bump(Id, MissCause.Wind, -1);
    [RelayCommand] void MeUp() => owner.Bump(Id, MissCause.Me, 1);
    [RelayCommand] void MeDown() => owner.Bump(Id, MissCause.Me, -1);
    [RelayCommand] void AmmoUp() => owner.Bump(Id, MissCause.Ammo, 1);
    [RelayCommand] void AmmoDown() => owner.Bump(Id, MissCause.Ammo, -1);
    [RelayCommand] void Remove() => owner.RemoveStage(this);
}

/// <summary>What a miss is put down to, as the user tags it.</summary>
public enum MissCause { Wind, Me, Ammo }

/// <summary>The Match log sheet. Matches (date, place, discipline, the conditions as typed, which rifle and
/// which ammo lot went, rounds fired, score and stage notes, misses tagged wind / me / ammo) and the ammo lots they were
/// shot with, with each lot's results across its matches. Kept in matches.json, a side file (<see cref="SideStore"/>);
/// every change is one step of the sheet's own undo and is written at once, a box when it is left. There are no scoring
/// rules: a score is the user's own text, never added up. Nothing is sent anywhere.</summary>
public sealed partial class MatchViewModel : ObservableObject
{
    SideBook<MatchFile>? _book;
    string _selected = "", _selectedLot = "";
    MatchBoxes _stored = MatchBoxes.Empty;
    LotBoxes _storedLot = LotBoxes.Empty;
    UnitSet _units = UnitSet.Metric;

    record struct MatchBoxes(string Date, string Place, string Discipline, string Rifle, string Rounds, string Air, string Humidity,
        string Wind, string From, string Conditions, string Score, string Notes)
    {
        public static readonly MatchBoxes Empty = new("", "", "", "", "", "", "", "", "", "", "", "");
    }

    record struct LotBoxes(string Name, string Loaded, string Rounds, string Notes)
    {
        public static readonly LotBoxes Empty = new("", "", "", "");
    }

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>Today, for a new match's or lot's date (tests set it).</summary>
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    /// <summary>The load open now (null: none), for a new lot's link.</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    /// <summary>Folders to look in for a moved load besides its own.</summary>
    public Func<IEnumerable<string>> SearchFolders { get; set; } = () => [];
    public Func<string, Task<string?>>? PickFolder { get; set; }
    /// <summary>The Brass sheet's lots, for an ammo lot's cases (null: none to choose from).</summary>
    public Func<BrassFile?> BrassData { get; set; } = () => null;
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }

    public ObservableCollection<MatchRow> Matches { get; } = [];
    public ObservableCollection<MatchRow> Lots { get; } = [];
    public ObservableCollection<StageRow> Stages { get; } = [];
    public ObservableCollection<MatchChoice> LotChoices { get; } = [];
    public ObservableCollection<MatchChoice> BrassChoices { get; } = [];
    public ObservableCollection<MatchLine> LotMatches { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowMatches))] bool _showLots;
    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoMatches))] bool _hasMatches;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoLots))] bool _hasLots;
    [ObservableProperty] bool _hasSelected;
    [ObservableProperty] bool _hasLot;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty] bool _searching;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty] string _matchCount = "";
    [ObservableProperty] string _lotCount = "";

    // a match's boxes: what is typed, not yet written
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DateBad))] string _dateText = "";
    [ObservableProperty] string _place = "";
    [ObservableProperty] string _discipline = "";
    [ObservableProperty] string _rifle = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RoundsBad))] string _roundsText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AirBad))] string _airText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HumidityBad))] string _humidityText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(WindBad))] string _windText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FromBad))] string _fromText = "";
    [ObservableProperty] string _conditionsNote = "";
    [ObservableProperty] string _score = "";
    [ObservableProperty] string _notesText = "";
    [ObservableProperty] string _missText = "";
    [ObservableProperty] string _rifleRounds = "";
    /// <summary>What the match's rounds cost at the prices typed in Stock (the <see cref="Cost.OfShots"/>); "" when the
    /// match has no lot with a load, no rounds or no price.</summary>
    [ObservableProperty] string _matchCost = "";
    [ObservableProperty] string _lotText = "";
    [ObservableProperty] bool _hasStages;
    [ObservableProperty] bool _hasLotChoices;

    // an ammo lot's boxes
    [ObservableProperty] string _lotName = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LotLoadedBad))] string _lotLoadedText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LotRoundsBad))] string _lotRoundsText = "";
    [ObservableProperty] string _lotNotes = "";
    [ObservableProperty] string _loadText = "";
    [ObservableProperty] string _loadStateText = "";
    [ObservableProperty] bool _hasLoad;
    [ObservableProperty] bool _canFindLoad;
    [ObservableProperty] bool _canKeepLoad;
    [ObservableProperty] bool _canLinkOpenLoad;
    [ObservableProperty] bool _hasBrassChoices;
    [ObservableProperty] string _brassText = "";
    [ObservableProperty] string _resultMatches = "";
    [ObservableProperty] string _resultFired = "";
    [ObservableProperty] string _resultLeft = "";
    [ObservableProperty] string _resultMisses = "";
    [ObservableProperty] bool _hasLotMatches;

    public bool ShowMatches => !ShowLots;
    public bool NoMatches => !HasMatches;
    public bool NoLots => !HasLots;
    public bool CanEdit => !ReadOnly;
    public bool HasFileNote => FileNote.Length > 0;
    public string TemperatureUnit => Format.Label(TempUnit);
    public string WindUnit => Format.Label(SpeedUnit);
    public string DateHint => Loc.F("Match.DateHint", EntryDates.Example(Loc.Culture));
    public string File => _book?.File ?? "";

    UnitDef TempUnit => RangeDays.TemperatureUnit(_units);
    UnitDef SpeedUnit => RangeDays.WindUnit(_units);

    public bool DateBad => BadDate(DateText);
    public bool LotLoadedBad => BadDate(LotLoadedText);
    public bool RoundsBad => RoundsText.Trim().Length > 0 && ReadRounds(RoundsText) == null;
    public bool LotRoundsBad => LotRoundsText.Trim().Length > 0 && ReadRounds(LotRoundsText) == null;
    public bool AirBad => Bad(AirText, t => TempUnit.ToBase(t), RangeDays.AirOk);
    public bool HumidityBad => Bad(HumidityText, h => h, RangeDays.HumidityOk);
    public bool WindBad => Bad(WindText, w => SpeedUnit.ToBase(w), RangeDays.WindOk);
    public bool FromBad => Bad(FromText, d => d, RangeDays.DirectionOk);

    static bool BadDate(string text) => text.Trim().Length > 0 && EntryDates.Store(text, Loc.Culture) == null;
    static double? Read(string text, Func<double, double> toBase, Func<double, bool> ok) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && toBase(v) is var b && ok(b) ? b : null;
    static bool Bad(string text, Func<double, double> toBase, Func<double, bool> ok) => text.Trim().Length > 0 && Read(text, toBase, ok) == null;
    /// <summary>A count of rounds: a whole number from 0 up to <see cref="MatchLog.MaxRounds"/>.</summary>
    static int? ReadRounds(string text) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && v == Math.Floor(v) && v >= 0 && v <= MatchLog.MaxRounds ? (int)v : null;

    /// <summary>The data as it is now (tests).</summary>
    public MatchFile? Data => _book?.Data;
    public string SelectedId => _selected;
    public string SelectedLotId => _selectedLot;

    public void Open(UnitSet units)
    {
        _units = units;
        UnitsChanged();
        if (_book == null)
        {
            _book = MatchLog.Open(Store());
            ReadOnly = _book.ReadOnly;
            FileNote = _book.Notice ?? "";
            if (_book.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        Reload();
        IsOpen = true;
    }

    [RelayCommand]
    public void Close()
    {
        // as Range days: a box that does not read keeps the sheet open, marked; a failed write lets it close (R1)
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        IsOpen = false;
    }

    public void Relocalize()
    {
        OnPropertyChanged(nameof(DateHint));
        if (IsOpen) Reload();
    }

    public void SetUnits(UnitSet units)
    {
        Commit();
        _units = units;
        UnitsChanged();
        if (IsOpen) Reload();
    }

    void UnitsChanged()
    {
        OnPropertyChanged(nameof(TemperatureUnit));
        OnPropertyChanged(nameof(WindUnit));
    }

    MatchBoxes Typed => new(DateText, Place, Discipline, Rifle, RoundsText, AirText, HumidityText, WindText, FromText,
        Lines(ConditionsNote), Score, Lines(NotesText));
    LotBoxes TypedLot => new(LotName, LotLoadedText, LotRoundsText, Lines(LotNotes));

    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && (HasSelected && (Typed != _stored || Stages.Any(s => s.Draft)) || HasLot && TypedLot != _storedLot);

    internal static string Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>Writes the boxes that were changed (the match's, its stages', the lot's) as one undo step; the sheet calls
    /// it as a box is left. A box that does not read is not written and stays marked; an emptied box clears. True when
    /// written or nothing to write; false when a box does not read or the write failed.</summary>
    public bool Commit()
    {
        if (_book == null || !HasDraft || ReadOnly) return true;
        string id = _selected, lotId = _selectedLot;
        var typed = Typed;
        var was = _stored;
        var typedLot = TypedLot;
        var wasLot = _storedLot;
        var stages = Stages.Where(s => s.Draft).Select(s => (s.Id, s.Name, s.Score, Notes: Lines(s.Notes))).ToList();
        var stageDrafts = Stages.ToDictionary(s => s.Id, s => (s.Name, s.Score, s.Notes));
        bool ok = true;
        (bool Set, double? Value) Num(string now, string before, Func<double, double> toBase, Func<double, bool> good)
        {
            if (now == before) return (false, null);
            if (now.Trim().Length == 0) return (true, null);
            var v = Read(now, toBase, good);
            if (v == null) { ok = false; return (false, null); }
            return (true, v);
        }
        (bool Set, int? Value) Count(string now, string before)
        {
            if (now == before) return (false, null);
            if (now.Trim().Length == 0) return (true, null);
            var v = ReadRounds(now);
            if (v == null) { ok = false; return (false, null); }
            return (true, v);
        }
        string? Date(string now, string before)
        {
            if (now == before) return null;
            if (now.Trim().Length == 0) return "";
            var d = EntryDates.Store(now, Loc.Culture);
            if (d == null) ok = false;
            return d;
        }
        bool matchOn = HasSelected, lotOn = HasLot;
        var air = Num(typed.Air, was.Air, t => TempUnit.ToBase(t), RangeDays.AirOk);
        var humidity = Num(typed.Humidity, was.Humidity, h => h, RangeDays.HumidityOk);
        var wind = Num(typed.Wind, was.Wind, w => SpeedUnit.ToBase(w), RangeDays.WindOk);
        var from = Num(typed.From, was.From, d => d, RangeDays.DirectionOk);
        var rounds = Count(typed.Rounds, was.Rounds);
        var date = Date(typed.Date, was.Date);
        var loaded = Date(typedLot.Loaded, wasLot.Loaded);
        var lotRounds = Count(typedLot.Rounds, wasLot.Rounds);
        bool done = Change(f =>
        {
            if (matchOn && MatchLog.Find(f, id) is { } m)
            {
                (m.Place, m.Discipline, m.Rifle, m.ConditionsNote, m.Score, m.Notes) =
                    (typed.Place, typed.Discipline, typed.Rifle, typed.Conditions, typed.Score, typed.Notes);
                if (date != null) m.Date = date;
                if (rounds.Set) m.RoundsFired = rounds.Value;
                if (air.Set) m.AirTempC = air.Value;
                if (humidity.Set) m.HumidityPct = humidity.Value;
                if (wind.Set) m.WindSpeedMs = wind.Value;
                if (from.Set) m.WindFromDeg = from.Value;
                foreach (var s in stages)
                    if (m.Stages.FirstOrDefault(x => x.Id == s.Id) is { } st) (st.Name, st.Score, st.Notes) = (s.Name, s.Score, s.Notes);
            }
            if (lotOn && MatchLog.FindLot(f, lotId) is { } l)
            {
                (l.Name, l.Notes) = (typedLot.Name, typedLot.Notes);
                if (loaded != null) l.Loaded = loaded;
                if (lotRounds.Set) l.Rounds = lotRounds.Value;
            }
        });
        if (done && ok) return true;
        // a refused write, or a box that does not read: what was typed stays
        (DateText, Place, Discipline, Rifle, RoundsText, AirText, HumidityText, WindText, FromText, ConditionsNote, Score, NotesText) = typed;
        (LotName, LotLoadedText, LotRoundsText, LotNotes) = typedLot;
        foreach (var s in Stages)
            if (stageDrafts.TryGetValue(s.Id, out var d)) (s.Name, s.Score, s.Notes) = d;
        return false;
    }

    /// <summary>The last write was refused (Close then closes rather than trapping the sheet: R1).</summary>
    bool _writeFailed;

    bool Change(Action<MatchFile> edit)
    {
        if (_book == null || ReadOnly) return false;
        bool done = _book.Change(edit, out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Match.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload();
        return done;
    }

    string ShowTemp(double? c) => c is { } v ? Format.In(v, TempUnit, 1) : "";
    string ShowWind(double? ms) => ms is { } v ? Format.In(v, SpeedUnit, 1) : "";
    static string ShowPlain(double? v, int decimals) => v is { } x ? Format.Number(x, decimals) : "";
    static string ShowCount(int? n) => n is { } x ? Format.Number(x, 0) : "";
    static string DateOr(string stored, string none) => EntryDates.Show(stored, Loc.Culture) is { } d && d.Trim().Length > 0 ? d : Loc.T(none);

    /// <summary>A lot's name as shown: its name, else its date loaded, else "Unnamed lot".</summary>
    static string LotTitle(AmmoLot l) =>
        l.Name.Trim().Length > 0 ? l.Name.Trim() : l.Loaded.Trim().Length > 0 ? EntryDates.Show(l.Loaded, Loc.Culture) : Loc.T("Match.UnnamedLot");

    static void Sync<T>(ObservableCollection<T> rows, IReadOnlyList<string> ids, Func<string, T> make, Func<T, string> idOf)
    {
        for (int i = rows.Count - 1; i >= 0; i--)
            if (!ids.Contains(idOf(rows[i]))) rows.RemoveAt(i);
        for (int i = 0; i < ids.Count; i++)
        {
            int at = -1;
            for (int j = 0; j < rows.Count; j++) if (idOf(rows[j]) == ids[i]) { at = j; break; }
            if (at < 0) rows.Insert(i, make(ids[i]));
            else if (at != i) rows.Move(at, i);
        }
    }

    void Reload()
    {
        if (_book is not { } book) return;
        var f = book.Data;
        var ordered = MatchLog.Ordered(f);
        var lots = MatchLog.OrderedLots(f);
        if (f.Matches.All(m => m.Id != _selected)) _selected = ordered.Count > 0 ? ordered[0].Id : "";
        if (f.Lots.All(l => l.Id != _selectedLot)) _selectedLot = lots.Count > 0 ? lots[0].Id : "";

        Sync(Matches, ordered.Select(m => m.Id).ToList(), id => new MatchRow(id), r => r.Id);
        foreach (var (row, m) in Matches.Zip(ordered))
        {
            row.Title = DateOr(m.Date, "Match.NoDate");
            row.Detail = string.Join(" · ", new[] { m.Discipline.Trim(), m.Place.Trim(), m.Score.Trim() }.Where(x => x.Length > 0));
            row.On = m.Id == _selected;
        }
        Sync(Lots, lots.Select(l => l.Id).ToList(), id => new MatchRow(id), r => r.Id);
        foreach (var (row, l) in Lots.Zip(lots))
        {
            var r = MatchLog.ResultOf(f, l.Id);
            row.Title = LotTitle(l);
            row.Detail = Loc.F("Match.LotRowDetail", Format.Number(r.Matches, 0), Format.Number(r.Fired, 0));
            row.On = l.Id == _selectedLot;
        }
        HasMatches = f.Matches.Count > 0;
        HasLots = f.Lots.Count > 0;
        MatchCount = Loc.F("Match.MatchCount", Format.Number(f.Matches.Count, 0));
        LotCount = Loc.F("Match.LotCount", Format.Number(f.Lots.Count, 0));

        var sel = MatchLog.Find(f, _selected);
        HasSelected = sel != null;
        _stored = sel == null ? MatchBoxes.Empty
            : new(EntryDates.Show(sel.Date, Loc.Culture), sel.Place, sel.Discipline, sel.Rifle, ShowCount(sel.RoundsFired), ShowTemp(sel.AirTempC),
                ShowPlain(sel.HumidityPct, 0), ShowWind(sel.WindSpeedMs), ShowPlain(sel.WindFromDeg, 0), sel.ConditionsNote, sel.Score, sel.Notes);
        (DateText, Place, Discipline, Rifle, RoundsText, AirText, HumidityText, WindText, FromText, ConditionsNote, Score, NotesText) = _stored;
        ShowStages(sel);
        ShowMatchLot(f, sel);

        var lot = MatchLog.FindLot(f, _selectedLot);
        HasLot = lot != null;
        _storedLot = lot == null ? LotBoxes.Empty : new(lot.Name, EntryDates.Show(lot.Loaded, Loc.Culture), ShowCount(lot.Rounds), lot.Notes);
        (LotName, LotLoadedText, LotRoundsText, LotNotes) = _storedLot;
        ShowLink(lot);
        ShowBrass(lot);
        ShowResults(f, lot);

        CanUndo = book.CanUndo;
        CanRedo = book.CanRedo;
        Reloaded?.Invoke();
    }

    /// <summary>Raised after the sheet was filled again (the view puts the focus back when its control went away).</summary>
    public event Action? Reloaded;

    void ShowStages(MatchEntry? sel)
    {
        var list = sel?.Stages ?? [];
        Sync(Stages, list.Select(s => s.Id).ToList(), id => new StageRow(id, this), r => r.Id);
        for (int i = 0; i < list.Count; i++)
        {
            var (row, s) = (Stages[i], list[i]);
            row.Stored = (s.Name, s.Score, s.Notes);
            (row.Name, row.Score, row.Notes) = row.Stored;
            row.Heading = Loc.F("Match.StageNumber", Format.Number(i + 1, 0));
            (row.MissWind, row.MissMe, row.MissAmmo) = (s.MissWind, s.MissMe, s.MissAmmo);
            row.WindText = Loc.F("Match.MissWindCount", Format.Number(s.MissWind, 0));
            row.MeText = Loc.F("Match.MissMeCount", Format.Number(s.MissMe, 0));
            row.AmmoText = Loc.F("Match.MissAmmoCount", Format.Number(s.MissAmmo, 0));
        }
        HasStages = list.Count > 0;
        var (w, me, a) = sel != null ? MatchLog.Misses(sel) : (0, 0, 0);
        MissText = sel == null ? "" : Loc.F("Match.MissTotals", Format.Number(w, 0), Format.Number(me, 0), Format.Number(a, 0));
    }

    void ShowMatchLot(MatchFile f, MatchEntry? sel)
    {
        LotChoices.Clear();
        if (sel != null)
        {
            LotChoices.Add(new MatchChoice("", Loc.T("Match.NoLot")) { On = sel.AmmoLot.Length == 0 });
            foreach (var l in MatchLog.OrderedLots(f)) LotChoices.Add(new MatchChoice(l.Id, LotTitle(l)) { On = l.Id == sel.AmmoLot });
        }
        HasLotChoices = LotChoices.Count > 1;
        LotText = sel == null ? "" : MatchLog.FindLot(f, sel.AmmoLot) is { } lot ? Loc.F("Match.LotShot", LotTitle(lot))
            : f.Lots.Count == 0 ? Loc.T("Match.NoLotsYet") : Loc.T("Match.NoLotChosen");
        var rifle = sel?.Rifle.Trim() ?? "";
        RifleRounds = rifle.Length == 0 ? ""
            : Loc.F("Match.RifleRounds", Format.Number(MatchLog.RoundsByRifle(f).FirstOrDefault(x => string.Equals(x.Rifle, rifle, StringComparison.CurrentCultureIgnoreCase)).Rounds, 0));
        MatchCost = CostOf(f, sel);
    }

    /// <summary>The match's rounds handed to the cost seam: the ammo lot's load at its charge now
    /// (GMP's reader), its components and brass lot as Stock and Brass link them. Read from the side files each time.</summary>
    string CostOf(MatchFile f, MatchEntry? sel)
    {
        if (sel is not { RoundsFired: > 0 and var rounds } || MatchLog.FindLot(f, sel.AmmoLot)?.Load is not { } link) return "";
        try
        {
            var store = Store();
            if (SideStore.ReadOne(Ogive.Core.Store.Stock.Kind, store.PathOf(Ogive.Core.Store.Stock.Name)) is not { } stock) return "";
            var brass = BrassData() ?? SideStore.ReadOne(BrassLots.Kind, store.PathOf(BrassLots.Name));
            var cost = Cost.OfShots(stock, brass, [new ShotsFired(sel.Date, link, Cost.ChargeOf(link.Path), rounds)]);
            if (!cost.Any || cost.Total is not { } total) return "";
            return Loc.F(cost.Complete ? "Match.Cost" : "Match.CostPartial", Money.Show(total));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>The loads' link checks, remembered by file so a reload does not open an unchanged load again.</summary>
    public LinkChecks Links { get; } = new();

    void ShowLink(AmmoLot? lot)
    {
        var s = CurrentLoad();
        var open = s != null ? LoadLinks.For(s) : null;
        HasLoad = lot?.Load != null;
        CanLinkOpenLoad = lot != null && open != null && !ReadOnly
            && !(lot.Load != null && BrassLots.PathComparer.Equals(lot.Load.Path, open.Path) && lot.Load.Fingerprint == open.Fingerprint);
        if (lot?.Load is { } link)
        {
            var state = Links.Check(link);
            string title = string.Join(" · ", new[] { link.FileName, link.Caliber, link.Powder }.Where(x => x.Trim().Length > 0));
            LoadText = title.Length > 0 ? title : link.Path;
            LoadStateText = state switch
            {
                LinkState.Found => Loc.T("Match.LoadFound"),
                LinkState.Changed => Loc.T("Match.LoadChanged"),
                _ => Loc.T("Match.LoadMoved"),
            };
            CanFindLoad = state == LinkState.Moved;
            CanKeepLoad = state == LinkState.Changed;
        }
        else
        {
            LoadText = Loc.T("Match.NoLoadLinked");
            LoadStateText = "";
            CanFindLoad = CanKeepLoad = false;
        }
    }

    void ShowBrass(AmmoLot? lot)
    {
        BrassChoices.Clear();
        BrassFile? brass = null;
        if (lot != null)
            try { brass = BrassData(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { brass = null; }
        var known = brass?.Lots.FirstOrDefault(b => lot != null && b.Id == lot.BrassLot);
        if (lot != null && brass != null && !ReadOnly)
        {
            BrassChoices.Add(new MatchChoice("", Loc.T("Match.NoBrass")) { On = lot.BrassLot.Length == 0 });
            foreach (var b in brass.Lots)
                BrassChoices.Add(new MatchChoice(b.Id, b.Name.Trim().Length > 0 ? b.Name.Trim() : Loc.T("Match.UnnamedBrass")) { On = b.Id == lot.BrassLot });
        }
        HasBrassChoices = BrassChoices.Count > 1;
        // a brass lot deleted on the Brass sheet keeps its id here (Undo there brings it back) and is said, not shown by id
        BrassText = lot == null ? "" : lot.BrassLot.Length == 0 ? (HasBrassChoices ? Loc.T("Match.BrassPick") : Loc.T("Match.NoBrassLots"))
            : known != null ? Loc.F("Match.BrassLinked", known.Name.Trim().Length > 0 ? known.Name.Trim() : Loc.T("Match.UnnamedBrass"))
            : Loc.T("Match.BrassGone");
    }

    void ShowResults(MatchFile f, AmmoLot? lot)
    {
        LotMatches.Clear();
        if (lot == null) { (ResultMatches, ResultFired, ResultLeft, ResultMisses) = ("", "", "", ""); HasLotMatches = false; return; }
        var r = MatchLog.ResultOf(f, lot.Id);
        ResultMatches = Loc.F("Match.ResultMatches", Format.Number(r.Matches, 0));
        ResultFired = Loc.F("Match.ResultFired", Format.Number(r.Fired, 0));
        ResultLeft = r.Left is { } left ? Loc.F("Match.ResultLeft", Format.Number(left, 0)) : Loc.T("Match.ResultLeftUnknown");
        ResultMisses = Loc.F("Match.MissTotals", Format.Number(r.MissWind, 0), Format.Number(r.MissMe, 0), Format.Number(r.MissAmmo, 0));
        foreach (var m in r.Shot)
        {
            var parts = new[] { DateOr(m.Date, "Match.NoDate"), m.Discipline.Trim(), m.Place.Trim(), m.Score.Trim(),
                m.RoundsFired is { } n ? Loc.F("Match.RoundsShort", Format.Number(n, 0)) : "" };
            LotMatches.Add(new MatchLine(m.Id, string.Join(" · ", parts.Where(x => x.Length > 0))));
        }
        HasLotMatches = LotMatches.Count > 0;
    }

    // ── commands ─────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    public void ShowMatchList()
    {
        if (!ShowLots) return;
        Commit();
        ShowLots = false;
    }

    [RelayCommand]
    public void ShowLotList()
    {
        if (ShowLots) return;
        Commit();
        ShowLots = true;
    }

    [RelayCommand]
    void Select(MatchRow row)
    {
        if (row.Id == _selected) return;
        Commit();
        _selected = row.Id;
        Reload();
    }

    [RelayCommand]
    void SelectLot(MatchRow row)
    {
        if (row.Id == _selectedLot) return;
        Commit();
        _selectedLot = row.Id;
        Reload();
    }

    /// <summary>Opens a match from a lot's results.</summary>
    [RelayCommand]
    public void OpenMatch(MatchLine line)
    {
        Commit();
        _selected = line.Id;
        ShowLots = false;
        Reload();
    }

    /// <summary>A new match, dated today, with the newest match's rifle, discipline and ammo lot (most matches follow
    /// the last one); everything else empty.</summary>
    [RelayCommand]
    public void NewMatch()
    {
        Commit();
        if (_book == null) return;
        var last = MatchLog.Ordered(_book.Data).FirstOrDefault();
        var m = new MatchEntry
        {
            Id = MatchLog.NewId(),
            Date = EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)),
            Rifle = last?.Rifle ?? "",
            Discipline = last?.Discipline ?? "",
            AmmoLot = last?.AmmoLot ?? "",
        };
        if (Change(f => f.Matches.Add(m)))
        {
            _selected = m.Id;
            ShowLots = false;
            Reload();
        }
    }

    /// <summary>A new ammo lot, loaded today, linked to the open load when it is saved.</summary>
    [RelayCommand]
    public void NewLot()
    {
        Commit();
        var s = CurrentLoad();
        var lot = new AmmoLot { Id = MatchLog.NewId(), Loaded = EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)), Load = s != null ? LoadLinks.For(s) : null };
        if (Change(f => f.Lots.Add(lot)))
        {
            _selectedLot = lot.Id;
            ShowLots = true;
            Reload();
        }
    }

    /// <summary>Fills the empty conditions boxes with the mean of the weather log readings over the
    /// match's date (<see cref="RangeConditions.Between"/> over the whole day, as a match keeps no time of day). A reading
    /// only near the day (the 10-minute slack past midnight) is not taken. Typed boxes stay; the filled boxes are written
    /// as one step, like typing them. The weather logs are only read.</summary>
    [RelayCommand]
    public void FillFromLogs()
    {
        if (!HasSelected || ReadOnly) return;
        if (EntryDates.Parse(EntryDates.Store(DateText, Loc.Culture)) is not { } day) { Say?.Invoke(Loc.T("Match.FromLogNoDate")); return; }
        static bool Empty(string s) => s.Trim().Length == 0;
        if (!Empty(AirText) && !Empty(HumidityText) && !Empty(WindText) && !Empty(FromText)) { Say?.Invoke(Loc.T("Match.FromLogFull")); return; }
        var logs = SideStore.ReadOne(WeatherLogs.Kind, Store().PathOf(WeatherLogs.Name));
        var c = RangeConditions.Between(logs, day.Date, day.Date.AddDays(1).AddTicks(-1));
        if (c == null || c.Nearest || (c.AirTempC ?? c.HumidityPct ?? c.WindSpeedMs ?? c.WindFromDeg) == null)
        {
            Say?.Invoke(Loc.T("Match.FromLogNone"));
            return;
        }
        if (Empty(AirText)) AirText = ShowTemp(c.AirTempC);
        if (Empty(HumidityText)) HumidityText = ShowPlain(c.HumidityPct, 0);
        if (Empty(WindText)) WindText = ShowWind(c.WindSpeedMs);
        if (Empty(FromText)) FromText = ShowPlain(c.WindFromDeg, 0);
        if (Commit()) Say?.Invoke(Loc.F("Match.FromLogDone", Format.Number(c.Readings, 0)));
    }

    [RelayCommand]
    public void DeleteMatch()
    {
        if (!HasSelected) return;
        string id = _selected;
        if (Change(f => MatchLog.Delete(f, id))) Say?.Invoke(Loc.T("Match.Deleted"));
    }

    [RelayCommand]
    public void DeleteLot()
    {
        if (!HasLot) return;
        Commit();
        string id = _selectedLot;
        if (Change(f => MatchLog.DeleteLot(f, id))) Say?.Invoke(Loc.T("Match.LotDeleted"));
    }

    [RelayCommand]
    public void ChooseLot(MatchChoice c) => SetMatch(m => m.AmmoLot = c.Id);

    [RelayCommand]
    public void ChooseBrass(MatchChoice c) => SetLot(l => l.BrassLot = c.Id);

    [RelayCommand]
    public void AddStage()
    {
        string id = MatchLog.NewId();
        SetMatch(m => m.Stages.Add(new MatchStage { Id = id }));
    }

    internal void RemoveStage(StageRow row) => SetMatch(m => m.Stages.RemoveAll(s => s.Id == row.Id));

    /// <summary>Tags one more (or one less) miss on a stage to a cause; a count never goes below 0.</summary>
    internal void Bump(string stageId, MissCause cause, int by)
    {
        SetMatch(m =>
        {
            if (m.Stages.FirstOrDefault(s => s.Id == stageId) is not { } s) return;
            int Next(int n) => Math.Clamp(n + by, 0, MatchLog.MaxMisses);
            switch (cause)
            {
                case MissCause.Wind: s.MissWind = Next(s.MissWind); break;
                case MissCause.Me: s.MissMe = Next(s.MissMe); break;
                default: s.MissAmmo = Next(s.MissAmmo); break;
            }
        });
    }

    void SetMatch(Action<MatchEntry> edit)
    {
        if (!HasSelected || ReadOnly) return;
        Commit();
        string id = _selected;
        Change(f => { if (MatchLog.Find(f, id) is { } m) edit(m); });
    }

    void SetLot(Action<AmmoLot> edit)
    {
        if (!HasLot || ReadOnly) return;
        Commit();
        string id = _selectedLot;
        Change(f => { if (MatchLog.FindLot(f, id) is { } l) edit(l); });
    }

    [RelayCommand]
    public void LinkOpenLoad()
    {
        if (CurrentLoad() is not { } s || LoadLinks.For(s) is not { } link) return;
        SetLot(l => l.Load = link);
    }

    [RelayCommand]
    public void UnlinkLoad() => SetLot(l => l.Load = null);

    [RelayCommand]
    public void KeepLoad()
    {
        if (_book == null || MatchLog.FindLot(_book.Data, _selectedLot)?.Load is not { } link || LoadLinks.Read(link.Path) is not { } id) { Reload(); return; }
        string lot = _selectedLot;
        Change(f => MatchLog.Relink(f, lot, link.Path, id));
    }

    [RelayCommand]
    public async Task FindLoad()
    {
        if (_book == null || Searching || MatchLog.FindLot(_book.Data, _selectedLot)?.Load is not { } link) return;
        string lot = _selectedLot;
        Searching = true;
        string? found;
        try
        {
            var folders = LoadLinks.NearFolders(link).Concat(SearchFolders()).ToList();
            found = await Task.Run(() => LoadLinks.FindAgain(link, folders));
            if (found == null && PickFolder != null && await PickFolder(Loc.T("Match.FindInFolder")) is { } picked)
                found = await Task.Run(() => LoadLinks.FindAgain(link, [picked]));
        }
        finally { Searching = false; }
        if (found == null || LoadLinks.Read(found) is not { } id) { Say?.Invoke(Loc.F("Match.NotFound", link.FileName)); return; }
        if (Change(f => MatchLog.Relink(f, lot, found, id))) Say?.Invoke(Loc.F("Match.FoundAt", found));
    }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Match.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Match.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    void ShowFile()
    {
        if (_book != null) Reveal.InFolder(System.IO.File.Exists(_book.File) ? _book.File : Path.GetDirectoryName(_book.File)!);
    }
}
