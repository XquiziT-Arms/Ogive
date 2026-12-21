using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Rifles;

/// <summary>A rifle in the list, kept and updated in place while the rifle is there.</summary>
public sealed partial class RifleRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty] bool _on;
    public string Spoken => Detail.Length > 0 ? $"{Title}, {Detail}" : Title;
    public override string ToString() => Spoken;
}

/// <summary>A barrel of the chosen rifle, as a choice.</summary>
public sealed partial class BarrelChoice(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty] string _title = "";
    [ObservableProperty] bool _on;
    public override string ToString() => Title;
}

/// <summary>An entry of the barrel's log.</summary>
public sealed record BarrelEventRow(string Id, string Kind, string DateText, string Detail, string Note)
{
    public bool HasDetail => Detail.Length > 0;
    public bool HasNote => Note.Length > 0;
    public string Spoken => string.Join(", ", new[] { Kind, DateText, Detail, Note }.Where(x => x.Length > 0));
}

/// <summary>A load shot in the barrel, and where it is now.</summary>
public sealed record BarrelLoadRow(string Path, string Title, string StateText, LinkState State)
{
    public bool CanFind => State == LinkState.Moved;
    public bool CanKeep => State == LinkState.Changed;
    public string Spoken => $"{Title}, {StateText}";
}

/// <summary>A kind of log entry to add, as a choice.</summary>
public sealed partial class BarrelKindChoice(string kind) : ObservableObject
{
    public string Kind { get; } = kind;
    public string Title => Loc.T("Rifles.Kind." + Kind);
    [ObservableProperty] bool _on;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>The Rifles sheet. The user's rifles and their barrels (length, twist, throat, date fitted and the
/// rounds fired before the log), each barrel with a dated log of firings, cleanings and lands checks; the round count,
/// the distance to the lands over the rounds and the measured muzzle velocity over the rounds follow from the log and the
/// chrono data of the loads shot in it. The open load can name the barrel it is shot in. Below, the twist and stability
/// check: the Miller stability factor of the open load's bullet in this barrel's twist (GMP's own <c>MillerSg</c>), a
/// model estimate. Everything lives in rifles.json, a side file (<see cref="SideStore"/>); every change is one step of the
/// sheet's own undo and is written at once. A box is written when it is left.</summary>
public sealed partial class RiflesViewModel : ObservableObject
{
    SideBook<RifleFile>? _book;
    string _rifle = "", _barrel = "";
    (string Name, string Notes) _storedRifle = ("", "");
    (string Name, string Length, string Twist, string Throat, string Fitted, string Before, string Notes) _storedBarrel = ("", "", "", "", "", "", "");
    LoadSession? _watched;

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
    public Func<string, Task<string?>>? PickFolder { get; set; }

    UnitSet _units = UnitSet.Metric;

    public ObservableCollection<RifleRow> Rifles { get; } = [];
    public ObservableCollection<BarrelChoice> Barrels { get; } = [];
    public ObservableCollection<BarrelEventRow> Events { get; } = [];
    public ObservableCollection<BarrelLoadRow> Loads { get; } = [];
    public IReadOnlyList<BarrelKindChoice> Kinds { get; } = BarrelEvent.Kinds.Select(k => new BarrelKindChoice(k)).ToList();

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoRifles))] bool _hasRifles;
    [ObservableProperty] bool _hasSelected;
    [ObservableProperty] bool _hasBarrel;
    [ObservableProperty] bool _hasEvents;
    [ObservableProperty] bool _hasLoads;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty] bool _searching;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";

    // the rifle's boxes
    [ObservableProperty] string _name = "";
    [ObservableProperty] string _notesText = "";

    // the barrel's boxes
    [ObservableProperty] string _barrelName = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LengthBad))] string _lengthText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TwistBad))] string _twistText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ThroatBad))] string _throatText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FittedBad))] string _fittedText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BeforeBad))] string _beforeText = "";
    [ObservableProperty] string _barrelNotes = "";

    // what follows from the log
    [ObservableProperty] string _roundsText = "";
    [ObservableProperty] string _cleanText = "";
    [ObservableProperty] string _landsText = "";

    // the new log entry
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsRounds), nameof(ShowsLength), nameof(AmountUnit))] string _newKind = BarrelEvent.Fired;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewDateBad))] string _newDate = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewAmountBad))] string _newAmount = "";
    [ObservableProperty] string _newNote = "";

    // the charts
    [ObservableProperty] RoundsChartModel _velocityChart = RoundsChartModel.Empty;
    [ObservableProperty] RoundsChartModel _landsChart = RoundsChartModel.Empty;
    [ObservableProperty] bool _hasVelocity;
    [ObservableProperty] bool _hasLandsChart;
    [ObservableProperty] string _velocityCaption = "";
    [ObservableProperty] string _velocityNote = "";
    [ObservableProperty] string _velocitySpoken = "";
    [ObservableProperty] string _landsCaption = "";
    [ObservableProperty] string _landsSpoken = "";

    // the open load
    [ObservableProperty] string _openLoadText = "";
    [ObservableProperty] bool _canUseForOpenLoad;
    [ObservableProperty] bool _openLoadUsesThis;

    // the twist and stability check
    [ObservableProperty] bool _hasStability;
    [ObservableProperty] string _stabilityNote = "";
    [ObservableProperty] string _bulletText = "";
    [ObservableProperty] string _twistUsedText = "";
    [ObservableProperty] string _velocityHint = "";
    [ObservableProperty] string _velocityText = "";
    [ObservableProperty] string _airTempText = "";
    [ObservableProperty] string _pressureText = "";
    [ObservableProperty] string _humidityText = "";
    [ObservableProperty] string _sgText = "";
    [ObservableProperty] string _bandText = "";
    [ObservableProperty] string _twistForText = "";
    [ObservableProperty] bool _hasSg;
    [ObservableProperty] bool _sgLow;

    public bool NoRifles => !HasRifles;
    public bool CanEdit => !ReadOnly;
    public bool HasFileNote => FileNote.Length > 0;
    public bool ShowsRounds => NewKind == BarrelEvent.Fired;
    public bool ShowsLength => NewKind == BarrelEvent.Lands;
    public string LengthUnit => Format.Label(BarrelUnit);
    public string FineUnit => Format.Label(FineUnitDef);
    public string AmountUnit => ShowsLength ? FineUnit : ShowsRounds ? Loc.T("Rifles.RoundsUnit") : "";
    public string VelocityUnit => Format.Label(_units.Result(Quantity.Velocity));
    public string TempUnit => Format.Label(RangeDays.TemperatureUnit(_units));
    public string PressureUnit => Format.Label(RangeDays.PressureUnit(_units));
    public string DateHint => Loc.F("Rifles.DateHint", EntryDates.Example(Loc.Culture));
    public string SelectedId => _rifle;
    public string BarrelId => _barrel;
    public string File => _book?.File ?? "";

    public bool LengthBad => Bad(LengthText, BarrelUnit);
    public bool TwistBad => Bad(TwistText, BarrelUnit);
    public bool ThroatBad => Bad(ThroatText, FineUnitDef);
    public bool FittedBad => FittedText.Trim().Length > 0 && EntryDates.Store(FittedText, Loc.Culture) == null;
    public bool BeforeBad => BeforeText.Trim().Length > 0 && ParseRounds(BeforeText, 0) == null;
    public bool NewDateBad => EntryDates.Store(NewDate, Loc.Culture) == null;
    public bool NewAmountBad => (ShowsRounds || ShowsLength) && NewAmount.Trim().Length > 0 && ParseAmount() == null;

    /// <summary>The unit of a barrel's length and twist: the load's barrel length unit (mm or in).</summary>
    UnitDef BarrelUnit => Format.UnitOf(Fields.BarrelLength, _units);
    /// <summary>The unit of a throat or a distance to the lands: the overall length's (with its decimals).</summary>
    UnitDef FineUnitDef => Format.UnitOf(Fields.Oal, _units);

    /// <summary>The data as it is now (tests).</summary>
    public RifleFile? Data => _book?.Data;

    public void Open(UnitSet units)
    {
        _units = units;
        UnitsChanged();
        Current();
        if (NewDate.Length == 0) NewDate = EntryDates.Show(EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)), Loc.Culture);
        PickKind(NewKind);
        Watch(CurrentLoad());
        if (AirTempText.Length == 0 && PressureText.Length == 0 && HumidityText.Length == 0) StandardAir();
        Reload();
        IsOpen = true;
    }

    /// <summary>The rifles as they are now, read the first time it is asked.</summary>
    public RifleFile Current()
    {
        if (_book == null)
        {
            _book = Core.Store.Rifles.Open(Store());
            ReadOnly = _book.ReadOnly;
            FileNote = _book.Notice ?? "";
            if (_book.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        return _book.Data;
    }

    // a run that lands while the sheet is open shows its muzzle velocity in the check; one that lands after it closed
    // changes nothing (the sheet no longer listens)
    void Watch(LoadSession? s)
    {
        if (ReferenceEquals(s, _watched)) return;
        if (_watched != null) _watched.Simulated -= OnSimulated;
        _watched = s;
        if (s != null) s.Simulated += OnSimulated;
    }

    void OnSimulated(Simulation _)
    {
        if (IsOpen) ShowStability();
    }

    [RelayCommand]
    public void Close()
    {
        // as Brass: a box that does not read keeps the sheet open, marked; a write that failed closes it
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        IsOpen = false;
        Watch(null);
    }

    /// <summary>The language changed: texts made here are made again.</summary>
    public void Relocalize()
    {
        foreach (var k in Kinds) k.Relocalize();
        OnPropertyChanged(nameof(DateHint));
        OnPropertyChanged(nameof(AmountUnit));
        if (IsOpen) Reload();
    }

    public void SetUnits(UnitSet units)
    {
        if (IsOpen) Commit();
        // the air boxes are read in the old units and shown again in the new
        var air = ReadAir();
        _units = units;
        UnitsChanged();
        if (air is { } a) ShowAir(a.TempC, a.Pa, a.Pct);
        double? mv = VelocityText.Trim().Length > 0 && Format.TryParseShown(VelocityText, Loc.Culture, out double v) ? _oldVelocity.ToBase(v) : null;
        _oldVelocity = _units.Result(Quantity.Velocity);
        if (mv is { } ms) VelocityText = Format.In(ms, _oldVelocity, 0);
        if (IsOpen) Reload();
    }

    UnitDef _oldVelocity = UnitSet.Metric.Result(Quantity.Velocity);

    void UnitsChanged()
    {
        _oldVelocity = _units.Result(Quantity.Velocity);
        foreach (var n in new[] { nameof(LengthUnit), nameof(FineUnit), nameof(AmountUnit), nameof(VelocityUnit), nameof(TempUnit), nameof(PressureUnit) })
            OnPropertyChanged(n);
    }

    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && HasSelected
        && ((Name, Lines(NotesText)) != _storedRifle
            || HasBarrel && (BarrelName, LengthText, TwistText, ThroatText, FittedText, BeforeText, Lines(BarrelNotes)) != _storedBarrel);

    static string Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    static bool Bad(string text, UnitDef unit) => text.Trim().Length > 0 && ParseLength(text, unit) == null;

    static double? ParseLength(string text, UnitDef unit)
    {
        if (!Format.TryParseShown(text, Loc.Culture, out double v)) return null;
        double m = unit.ToBase(v);
        return Core.Store.Rifles.LengthOk(m) ? m : null;
    }

    static int? ParseRounds(string text, int min) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && v >= min && v <= Core.Store.Rifles.MaxRounds && Math.Abs(v - Math.Round(v)) < 1e-9
            ? (int)Math.Round(v) : null;

    /// <summary>Writes what was typed in the rifle's and the barrel's boxes as one undo step; the sheet calls it as a box
    /// is left. A length, date or count that does not read is not written and stays in its box marked. True when the
    /// boxes were written or there was nothing to write.</summary>
    public bool Commit()
    {
        if (_book == null || !HasDraft || ReadOnly) return true;
        string rifleId = _rifle, barrelId = _barrel;
        string name = Name, notes = Lines(NotesText);
        bool barrel = HasBarrel;
        string bName = BarrelName, bNotes = Lines(BarrelNotes);
        double? length = LengthText.Trim().Length == 0 ? null : ParseLength(LengthText, BarrelUnit);
        double? twist = TwistText.Trim().Length == 0 ? null : ParseLength(TwistText, BarrelUnit);
        double? throat = ThroatText.Trim().Length == 0 ? null : ParseLength(ThroatText, FineUnitDef);
        string? fitted = FittedText.Trim().Length == 0 ? "" : EntryDates.Store(FittedText, Loc.Culture);
        int? before = BeforeText.Trim().Length == 0 ? 0 : ParseRounds(BeforeText, 0);
        bool reads = !LengthBad && !TwistBad && !ThroatBad && fitted != null && before != null;
        // a box that reads is written as it is; one that does not keeps the stored value
        bool keepLength = LengthBad, keepTwist = TwistBad, keepThroat = ThroatBad;
        var keep = (Name, NotesText, BarrelName, LengthText, TwistText, ThroatText, FittedText, BeforeText, BarrelNotes);
        bool done = Change(f =>
        {
            if (Core.Store.Rifles.Find(f, rifleId) is not { } r) return;
            (r.Name, r.Notes) = (name, notes);
            if (!barrel || r.Barrels.FirstOrDefault(b => b.Id == barrelId) is not { } b) return;
            (b.Name, b.Notes) = (bName, bNotes);
            if (!keepLength) b.LengthM = length;
            if (!keepTwist) b.TwistM = twist;
            if (!keepThroat) b.ThroatM = throat;
            if (fitted != null) b.Fitted = fitted;
            if (before is { } n) b.RoundsBefore = n;
        });
        if (done && reads) return true;
        (Name, NotesText, BarrelName, LengthText, TwistText, ThroatText, FittedText, BeforeText, BarrelNotes) = keep;
        return false;
    }

    bool _writeFailed;

    bool Change(Action<RifleFile> edit)
    {
        if (_book == null || ReadOnly) return false;
        bool done = _book.Change(edit, out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Rifles.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload();
        return done;
    }

    string RifleTitle(Rifle r) => r.Name.Trim().Length > 0 ? r.Name : Loc.T("Rifles.Unnamed");
    string BarrelTitle(Barrel b, int i) => b.Name.Trim().Length > 0 ? b.Name : Loc.F("Rifles.BarrelN", i + 1);
    string Len(double m) => $"{Format.In(m, BarrelUnit)} {LengthUnit}";
    string Fine(double m) => $"{Format.In(m, FineUnitDef)} {FineUnit}";
    static string Count(int n) => n.ToString("N0", Loc.Culture);

    void Reload()
    {
        if (_book is not { } book) return;
        var f = book.Data;
        if (f.Rifles.All(r => r.Id != _rifle)) _rifle = f.Rifles.Count > 0 ? f.Rifles[0].Id : "";
        for (int i = Rifles.Count - 1; i >= 0; i--)
            if (f.Rifles.All(r => r.Id != Rifles[i].Id)) Rifles.RemoveAt(i);
        for (int i = 0; i < f.Rifles.Count; i++)
        {
            var r = f.Rifles[i];
            int at = -1;
            for (int j = 0; j < Rifles.Count; j++) if (Rifles[j].Id == r.Id) { at = j; break; }
            RifleRow row;
            if (at < 0) Rifles.Insert(i, row = new RifleRow(r.Id));
            else { row = Rifles[at]; if (at != i) Rifles.Move(at, i); }
            row.Title = RifleTitle(r);
            row.Detail = ListDetail(f, r);
            row.On = r.Id == _rifle;
        }
        HasRifles = f.Rifles.Count > 0;
        var sel = Core.Store.Rifles.Find(f, _rifle);
        HasSelected = sel != null;
        if (sel != null && sel.Barrels.All(b => b.Id != _barrel))
            _barrel = PreferredBarrel(f, sel);
        if (sel == null) _barrel = "";

        // the barrel choices, in place
        var barrels = sel?.Barrels ?? [];
        for (int i = Barrels.Count - 1; i >= 0; i--)
            if (barrels.All(b => b.Id != Barrels[i].Id)) Barrels.RemoveAt(i);
        for (int i = 0; i < barrels.Count; i++)
        {
            int at = -1;
            for (int j = 0; j < Barrels.Count; j++) if (Barrels[j].Id == barrels[i].Id) { at = j; break; }
            BarrelChoice c;
            if (at < 0) Barrels.Insert(i, c = new BarrelChoice(barrels[i].Id));
            else { c = Barrels[at]; if (at != i) Barrels.Move(at, i); }
            c.Title = BarrelTitle(barrels[i], i);
            c.On = barrels[i].Id == _barrel;
        }

        _storedRifle = sel != null ? (sel.Name, sel.Notes) : ("", "");
        (Name, NotesText) = _storedRifle;
        var barrel = sel?.Barrels.FirstOrDefault(b => b.Id == _barrel);
        HasBarrel = barrel != null;
        Events.Clear();
        Loads.Clear();
        if (barrel != null)
        {
            _storedBarrel = (barrel.Name, barrel.LengthM is { } l ? Format.In(l, BarrelUnit) : "", barrel.TwistM is { } t ? Format.In(t, BarrelUnit) : "",
                barrel.ThroatM is { } th ? Format.In(th, FineUnitDef) : "", EntryDates.Show(barrel.Fitted, Loc.Culture),
                barrel.RoundsBefore == 0 ? "" : barrel.RoundsBefore.ToString(Loc.Culture), barrel.Notes);
            ShowSummary(barrel);
            foreach (var e in Core.Store.Rifles.Log(barrel)) Events.Add(RowOf(e));
            foreach (var u in Core.Store.Rifles.UsesOf(f, barrel.Id)) Loads.Add(LoadRowOf(u));
        }
        else
        {
            _storedBarrel = ("", "", "", "", "", "", "");
            (RoundsText, CleanText, LandsText) = ("", "", "");
        }
        (BarrelName, LengthText, TwistText, ThroatText, FittedText, BeforeText, BarrelNotes) = _storedBarrel;
        HasEvents = Events.Count > 0;
        HasLoads = Loads.Count > 0;
        ShowCharts(f, barrel);
        CanUndo = book.CanUndo;
        CanRedo = book.CanRedo;
        ShowOpenLoad();
        ShowStability();
        Reloaded?.Invoke();
    }

    /// <summary>The rifle list's second line always gives the rounds of the barrel the rifle shows (the one
    /// the open load is shot in, else the newest fitted), and the barrel count after it when there are several.</summary>
    internal string ListDetail(RifleFile f, Rifle r)
    {
        if (r.Barrels.Count == 0) return Loc.T("Rifles.NoBarrelsShort");
        var id = PreferredBarrel(f, r);
        var b = r.Barrels.FirstOrDefault(x => x.Id == id) ?? r.Barrels[^1];
        var rounds = Loc.F("Rifles.RoundsShort", Count(Core.Store.Rifles.Rounds(b)));
        return r.Barrels.Count == 1 ? rounds : rounds + " · " + Loc.F("Rifles.BarrelsShort", Count(r.Barrels.Count));
    }

    /// <summary>The barrel shown when a rifle is chosen: the one the open load is shot in, if it is in this rifle, else the
    /// last (the newest fitted).</summary>
    string PreferredBarrel(RifleFile f, Rifle r)
    {
        if (CurrentLoad() is { } s && LoadLinks.For(s) is { } link && Core.Store.Rifles.UseOf(f, link) is { } use
            && r.Barrels.Any(b => b.Id == use.Barrel)) return use.Barrel;
        return r.Barrels.Count > 0 ? r.Barrels[^1].Id : "";
    }

    /// <summary>Raised after the sheet was filled again (the view puts the focus back when its control went away).</summary>
    public event Action? Reloaded;

    void ShowSummary(Barrel b)
    {
        int rounds = Core.Store.Rifles.Rounds(b);
        RoundsText = b.RoundsBefore > 0 ? Loc.F("Rifles.RoundsWithBefore", Count(rounds), Count(b.RoundsBefore)) : Loc.F("Rifles.Rounds", Count(rounds));
        int cleanings = Core.Store.Rifles.Cleanings(b);
        if (Core.Store.Rifles.LastCleaning(b) is { } last)
        {
            string date = EntryDates.Show(last.Date, Loc.Culture);
            CleanText = Loc.F("Rifles.Cleaned", cleanings, date.Trim().Length > 0 ? date : Loc.T("Rifles.NoDate"), Count(Core.Store.Rifles.RoundsSinceCleaning(b) ?? 0));
        }
        else CleanText = Loc.T("Rifles.NeverCleaned");
        var lands = Core.Store.Rifles.LandsLog(b);
        if (lands.Count == 0) LandsText = Loc.T("Rifles.NoLands");
        else
        {
            var first = lands[0];
            var latest = lands[^1];
            string when = EntryDates.Show(latest.Date, Loc.Culture);
            if (lands.Count == 1) LandsText = Loc.F("Rifles.LandsOne", Fine(latest.LengthM), when.Trim().Length > 0 ? when : Loc.T("Rifles.NoDate"));
            else
            {
                double moved = latest.LengthM - first.LengthM;
                string change = Format.In(Math.Abs(moved), FineUnitDef);
                LandsText = Loc.F(moved >= 0 ? "Rifles.LandsLonger" : "Rifles.LandsShorter", Fine(latest.LengthM),
                    when.Trim().Length > 0 ? when : Loc.T("Rifles.NoDate"), $"{change} {FineUnit}", Count(latest.Rounds - first.Rounds));
            }
        }
    }

    BarrelEventRow RowOf(BarrelEvent e)
    {
        string detail = e.Kind switch
        {
            BarrelEvent.Fired when e.Rounds is { } n => Loc.F("Rifles.FiredRounds", Count(n)),
            BarrelEvent.Lands when e.LengthM is { } m => Loc.F("Rifles.LandsAt", Fine(m)),
            _ => "",
        };
        string kind = BarrelEvent.Kinds.Contains(e.Kind) ? Loc.T("Rifles.Kind." + e.Kind) : e.Kind;
        return new(e.Id, kind, EntryDates.Show(e.Date, Loc.Culture), detail, e.Note);
    }

    /// <summary>The loads' link checks, remembered by file so a reload does not open an unchanged load again.</summary>
    public LinkChecks Links { get; } = new();

    BarrelLoadRow LoadRowOf(BarrelUse u)
    {
        var state = Links.Check(u.Load);
        string title = string.Join(" · ", new[] { u.Load.FileName, u.Load.Caliber, u.Load.Powder }.Where(x => x.Trim().Length > 0));
        string text = state switch
        {
            LinkState.Found => Loc.T("Rifles.LoadFound"),
            LinkState.Changed => Loc.T("Rifles.LoadChanged"),
            _ => Loc.T("Rifles.LoadMoved"),
        };
        return new(u.Load.Path, title.Length > 0 ? title : u.Load.Path, text, state);
    }

    // ── the charts ──────────────────────────────────────────────────────────────────────────────────────────────

    // the loads read for the velocity chart, by file, kept while the file is unchanged
    readonly Dictionary<string, (DateTime Written, LoadDocument? Doc)> _read = new(BrassLots.PathComparer);

    LoadDocument? Read(LoadLink link)
    {
        // the open load as it is now (with chrono data typed since it was saved)
        if (CurrentLoad() is { } s && LoadLinks.For(s) is { } open && BrassLots.PathComparer.Equals(open.Path, link.Path))
            return new LoadDocument(new System.Xml.Linq.XDocument(s.Doc.Snapshot()));
        try
        {
            if (!System.IO.File.Exists(link.Path)) return null;
            var written = System.IO.File.GetLastWriteTimeUtc(link.Path);
            if (_read.TryGetValue(link.Path, out var kept) && kept.Written == written) return kept.Doc;
            LoadDocument? doc;
            try { doc = GrtLoadFile.Open(link.Path); }
            catch (Exception e) when (e is not OutOfMemoryException) { doc = null; }
            _read[link.Path] = (written, doc);
            return doc;
        }
        catch (Exception e) when (Trouble.IsFileProblem(e)) { return null; }
    }

    T? ReadOne<T>(SideKind<T> kind, string name) where T : SideDoc, new()
    {
        try { var store = Store(); return SideStore.ReadOne(kind, store.PathOf(name)); }
        catch (Exception e) when (Trouble.IsFileProblem(e)) { return null; }
    }

    void ShowCharts(RifleFile f, Barrel? barrel)
    {
        string rounds = Loc.T("Rifles.RoundsAxis");
        if (barrel == null)
        {
            (VelocityChart, LandsChart) = (RoundsChartModel.Empty, RoundsChartModel.Empty);
            (HasVelocity, HasLandsChart, VelocityNote, VelocitySpoken, LandsSpoken) = (false, false, "", "", "");
            return;
        }
        // muzzle velocity: a line per load and charge
        var uses = Core.Store.Rifles.UsesOf(f, barrel.Id);
        var result = uses.Count == 0 ? BarrelVelocities.None
            : BarrelVelocity.For(barrel, uses.Select(u => (u.Load, Read(u.Load))).ToList(),
                ReadOne(RangeDays.Kind, RangeDays.Name), ReadOne(StringDays.Kind, StringDays.Name), ReadOne(RangePlans.Kind, RangePlans.Name));
        var v = _units.Result(Quantity.Velocity);
        bool several = result.Points.Select(p => p.Load).Distinct().Count() > 1;
        var series = new List<RoundsSeries>();
        foreach (var p in result.Points)
        {
            var into = series.FirstOrDefault(s => s.Name == SeriesName(p, several));
            var point = new RoundsPoint(p.Rounds, v.FromBase(p.MeanMs), p.SdMs is { } sd ? v.FromBase(sd) - v.FromBase(0) : null);
            if (into == null) series.Add(new(SeriesName(p, several), new List<RoundsPoint> { point }));
            else ((List<RoundsPoint>)into.Points).Add(point);
        }
        VelocityCaption = Loc.F("Rifles.VelocityCaption", VelocityUnit);
        VelocityChart = new(series, rounds, VelocityCaption);
        HasVelocity = result.Points.Count > 0;
        var notes = new List<string>();
        if (uses.Count == 0) notes.Add(Loc.T("Rifles.VelocityNoLoads"));
        else if (result.Points.Count == 0 && result.NotDated == 0 && result.BeforeFitted == 0) notes.Add(Loc.T("Rifles.VelocityNoStrings"));
        if (result.NotDated > 0) notes.Add(Loc.F("Rifles.VelocityNotDated", result.NotDated));
        if (result.BeforeFitted > 0) notes.Add(Loc.F("Rifles.VelocityBefore", result.BeforeFitted));
        if (result.Unread > 0) notes.Add(Loc.F("Rifles.VelocityUnread", result.Unread));
        VelocityNote = string.Join(" ", notes);
        VelocitySpoken = HasVelocity
            ? Loc.F("Rifles.VelocitySpoken", result.Points.Count, string.Join("; ", result.Points.Select(p =>
                Loc.F("Rifles.VelocityPointSpoken", SeriesName(p, several), Count(p.Rounds), Format.In(p.MeanMs, v, 0), VelocityUnit))))
            : VelocityNote;

        // the distance to the lands
        var lands = Core.Store.Rifles.LandsLog(barrel);
        LandsCaption = Loc.F("Rifles.LandsCaption", FineUnit);
        LandsChart = new(lands.Count > 0 ? [new(Loc.T("Rifles.Kind.lands"), lands.Select(l => new RoundsPoint(l.Rounds, FineUnitDef.FromBase(l.LengthM))).ToList())] : [],
            rounds, LandsCaption);
        HasLandsChart = lands.Count > 0;
        LandsSpoken = HasLandsChart
            ? Loc.F("Rifles.LandsSpoken", lands.Count, string.Join("; ", lands.Select(l => Loc.F("Rifles.LandsPointSpoken", Count(l.Rounds), Fine(l.LengthM)))))
            : Loc.T("Rifles.NoLands");
    }

    string SeriesName(VelocityPoint p, bool several)
    {
        string charge = p.MassKg > 0 ? $"{Format.Charge(p.MassKg, _units)} {Format.Label(Format.UnitOf(Fields.Charge, _units))}" : p.Charge;
        return several ? $"{p.Load} · {charge}" : charge;
    }

    void ShowOpenLoad()
    {
        var s = CurrentLoad();
        var link = s != null ? LoadLinks.For(s) : null;
        CanUseForOpenLoad = link != null && HasBarrel && !ReadOnly;
        if (s == null) { OpenLoadText = Loc.T("Rifles.NoOpenLoad"); OpenLoadUsesThis = false; return; }
        if (link == null) { OpenLoadText = Loc.T("Rifles.OpenLoadNotSaved"); OpenLoadUsesThis = false; return; }
        var f = _book?.Data;
        var use = f != null ? Core.Store.Rifles.UseOf(f, link) : null;
        var barrel = use != null && f != null ? Core.Store.Rifles.FindBarrel(f, use.Barrel) : null;
        OpenLoadUsesThis = barrel != null && barrel.Id == _barrel;
        if (barrel == null || f == null) { OpenLoadText = Loc.F("Rifles.OpenLoadUsesNone", s.Title); return; }
        var rifle = Core.Store.Rifles.RifleOf(f, barrel.Id)!;
        OpenLoadText = Loc.F("Rifles.OpenLoadUses", s.Title, RifleTitle(rifle), BarrelTitle(barrel, rifle.Barrels.IndexOf(barrel)));
    }

    // ── the twist and stability check ───────────────────────────────────────────────────────────────────────────

    (double TempC, double Pa, double Pct)? ReadAir()
    {
        var tu = RangeDays.TemperatureUnit(_units);
        var pu = RangeDays.PressureUnit(_units);
        if (!Format.TryParseShown(AirTempText, Loc.Culture, out double t) || !Format.TryParseShown(PressureText, Loc.Culture, out double p)) return null;
        double pct = 0;
        if (HumidityText.Trim().Length > 0 && !Format.TryParseShown(HumidityText, Loc.Culture, out pct)) return null;
        double c = tu.ToBase(t), pa = pu.ToBase(p);
        return RangeDays.AirOk(c) && RangeDays.PressureOk(pa) && RangeDays.HumidityOk(pct) ? (c, pa, pct) : null;
    }

    void ShowAir(double c, double pa, double pct)
    {
        _showingAir = true;
        try
        {
            AirTempText = Format.In(c, RangeDays.TemperatureUnit(_units), 1);
            PressureText = Format.In(pa, RangeDays.PressureUnit(_units));
            HumidityText = Format.Number(pct, 0);
        }
        finally { _showingAir = false; }
        ShowStability();
    }

    bool _showingAir;

    partial void OnAirTempTextChanged(string value) { if (!_showingAir && IsOpen) ShowStability(); }
    partial void OnPressureTextChanged(string value) { if (!_showingAir && IsOpen) ShowStability(); }
    partial void OnHumidityTextChanged(string value) { if (!_showingAir && IsOpen) ShowStability(); }
    partial void OnVelocityTextChanged(string value) { if (IsOpen) ShowStability(); }

    /// <summary>The standard air of Miller's correction (15 °C, 1013.25 hPa, dry).</summary>
    [RelayCommand]
    public void StandardAir() => ShowAir(TwistCheck.StandardTempC, TwistCheck.StandardPressurePa, TwistCheck.StandardHumidityPct);

    /// <summary>The air of the newest range day linked to the open load. A pressure read at sea level is not station
    /// pressure (Miller's correction wants the air at the rifle): it is left as it is, and said.</summary>
    [RelayCommand]
    public void AirFromRangeDay()
    {
        if (CurrentLoad() is not { } s || LoadLinks.For(s) is not { } link) return;
        var day = BarrelVelocity.DaysOf(ReadOne(RangeDays.Kind, RangeDays.Name), link).FirstOrDefault(d => d.AirTempC is { } c && RangeDays.AirOk(c));
        if (day == null) { Say?.Invoke(Loc.T("Rifles.NoRangeDay")); return; }
        var now = ReadAir() ?? (TwistCheck.StandardTempC, TwistCheck.StandardPressurePa, TwistCheck.StandardHumidityPct);
        bool station = day.PressureKind == RangeDay.Station && day.PressurePa is { } pa && RangeDays.PressureOk(pa);
        bool humid = day.HumidityPct is { } h && RangeDays.HumidityOk(h);
        double pressure = station ? day.PressurePa!.Value : now.Pa;
        double pct = humid ? day.HumidityPct!.Value : now.Pct;
        ShowAir(day.AirTempC!.Value, pressure, pct);
        string date = EntryDates.Show(day.Date, Loc.Culture);
        // Say which of the day's values were used, and which were left as they were
        bool seaLevel = !station && day.PressurePa is { } sl && RangeDays.PressureOk(sl);
        string key = (station, humid) switch
        {
            (true, true) => "Rifles.AirTaken",
            (false, true) => seaLevel ? "Rifles.AirTakenSeaLevel" : "Rifles.AirTakenNoPressure",
            (true, false) => "Rifles.AirTakenNoHumidity",
            _ => "Rifles.AirTakenTempOnly",
        };
        Say?.Invoke(Loc.F(key, date));
    }

    void ShowStability()
    {
        var s = CurrentLoad();
        (HasSg, SgText, BandText, TwistForText, SgLow) = (false, "", "", "", false);
        if (s == null) { (HasStability, StabilityNote, BulletText, TwistUsedText, VelocityHint) = (false, Loc.T("Rifles.StabilityNoLoad"), "", "", ""); return; }
        HasStability = true;
        var bullet = TwistCheck.BulletOf(s.Doc);
        var lu = Format.UnitOf(Fields.BulletLength, _units);
        var mu = Format.UnitOf(Fields.BulletWeight, _units);
        BulletText = bullet is { } bl
            ? Loc.F(bl.LengthEstimated ? "Rifles.BulletEstimated" : "Rifles.Bullet", $"{Format.In(bl.MassKg, mu)} {Format.Label(mu)}",
                $"{Format.In(bl.DiameterM, lu)} {Format.Label(lu)}", $"{Format.In(bl.LengthM, lu)} {Format.Label(lu)}", Format.Number(TwistCheck.Calibres(bl.LengthM, bl.DiameterM), 2))
            : Loc.T("Rifles.NoBullet");
        var barrel = _book is { } b ? Core.Store.Rifles.FindBarrel(b.Data, _barrel) : null;
        double? twist = barrel?.TwistM ?? TwistCheck.TwistOf(s.Doc);
        TwistUsedText = twist is { } t
            ? Loc.F(barrel?.TwistM != null ? "Rifles.TwistOfBarrel" : "Rifles.TwistOfLoad", Len(t))
            : Loc.T("Rifles.NoTwist");
        var v = _units.Result(Quantity.Velocity);
        double? simMv = s.Latest is { } sim && RangeRun.Valid(sim) ? sim.Result.MuzzleVelocity : null;
        // The model velocity the check uses when the box is empty, as text beside it (not a faint placeholder)
        VelocityHint = simMv is { } sm ? Loc.F("Rifles.ModelVelocity", Format.In(sm, v, 0), VelocityUnit) : "";
        double? mv = VelocityText.Trim().Length > 0
            ? (Format.TryParseShown(VelocityText, Loc.Culture, out double typed) && v.ToBase(typed) is var ms && ms > 0 && double.IsFinite(ms) ? ms : null)
            : simMv;
        var air = ReadAir();
        if (bullet == null || twist == null) { StabilityNote = ""; return; }
        if (mv == null) { StabilityNote = Loc.T(VelocityText.Trim().Length > 0 ? "Rifles.VelocityNotRead" : "Rifles.NoVelocity"); return; }
        if (air == null) { StabilityNote = Loc.T("Rifles.AirNotRead"); return; }
        var input = new TwistInput(bullet.Value.MassKg, bullet.Value.DiameterM, bullet.Value.LengthM, twist.Value, mv.Value, air.Value.TempC, air.Value.Pa, air.Value.Pct);
        if (TwistCheck.Sg(input) is not { } sg) { StabilityNote = Loc.T("Rifles.CheckNotWorked"); return; }
        HasSg = true;
        StabilityNote = Loc.T("Rifles.StabilityModel");
        SgText = Loc.F("Rifles.Sg", Format.Number(sg, 2));
        var band = TwistCheck.BandOf(sg);
        SgLow = band != TwistBand.Stable;
        BandText = Loc.T("Rifles.Band." + band);
        TwistForText = TwistCheck.TwistFor(sg, twist.Value, TwistCheck.MarginalBelow) is { } tf
            ? Loc.F("Rifles.TwistFor", Format.Number(TwistCheck.MarginalBelow, 1), Len(tf)) : "";
    }

    // ── commands ────────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    void Select(RifleRow row)
    {
        if (row.Id == _rifle) return;
        Commit();
        _rifle = row.Id;
        _barrel = "";
        Reload();
    }

    [RelayCommand]
    void ChooseBarrel(BarrelChoice choice)
    {
        if (choice.Id == _barrel) return;
        Commit();
        _barrel = choice.Id;
        Reload();
    }

    /// <summary>A barrel as the open load has it: its length and twist (GMP's gun/xe and gun/twistlen).</summary>
    Barrel BarrelFromLoad(string name)
    {
        var s = CurrentLoad();
        return new Barrel
        {
            Id = Core.Store.Rifles.NewId(), Name = name,
            LengthM = s != null ? TwistCheck.BarrelLengthOf(s.Doc) is { } x && Core.Store.Rifles.LengthOk(x) ? x : null : null,
            TwistM = s != null ? TwistCheck.TwistOf(s.Doc) is { } t && Core.Store.Rifles.LengthOk(t) ? t : null : null,
            Fitted = EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)),
        };
    }

    /// <summary>A new rifle with one barrel, named and measured as the open load has it (its rifle name, barrel length and
    /// twist) when one is open.</summary>
    [RelayCommand]
    public void NewRifle()
    {
        Commit();
        string id = Core.Store.Rifles.NewId();
        string gun = CurrentLoad()?.Text("gun", "GunName").Trim() ?? "";
        var barrel = BarrelFromLoad("");
        if (Change(f => f.Rifles.Add(new Rifle { Id = id, Name = gun.Length > 0 ? gun : Loc.T("Rifles.NewRifleName"), Barrels = [barrel] })))
        {
            (_rifle, _barrel) = (id, barrel.Id);
            Reload();
        }
    }

    [RelayCommand]
    public void DeleteRifle()
    {
        if (!HasSelected) return;
        string id = _rifle;
        if (Change(f => Core.Store.Rifles.Delete(f, id))) Say?.Invoke(Loc.T("Rifles.Deleted"));
    }

    /// <summary>A new barrel for the chosen rifle (a rebarrel), measured as the open load has it.</summary>
    [RelayCommand]
    public void NewBarrel()
    {
        if (!HasSelected) return;
        Commit();
        string id = _rifle;
        var barrel = BarrelFromLoad("");
        if (Change(f => Core.Store.Rifles.Find(f, id)?.Barrels.Add(barrel)))
        {
            _barrel = barrel.Id;
            Reload();
        }
    }

    [RelayCommand]
    public void DeleteBarrel()
    {
        if (!HasBarrel) return;
        string id = _barrel;
        if (Change(f => Core.Store.Rifles.DeleteBarrel(f, id))) Say?.Invoke(Loc.T("Rifles.BarrelDeleted"));
    }

    public void PickKind(string kind)
    {
        NewKind = BarrelEvent.Kinds.Contains(kind) ? kind : BarrelEvent.Fired;
        foreach (var k in Kinds) k.On = k.Kind == NewKind;
    }

    [RelayCommand] void ChooseKind(BarrelKindChoice choice) => PickKind(choice.Kind);

    double? ParseAmount() => ShowsRounds ? ParseRounds(NewAmount, 1) : ShowsLength ? ParseLength(NewAmount, FineUnitDef) : null;

    /// <summary>Adds the entry typed in the new-entry row to the barrel's log. A firing needs its rounds and a lands check
    /// its distance; a date that is not one is not taken.</summary>
    [RelayCommand]
    public void AddEvent()
    {
        if (!HasBarrel || ReadOnly) return;
        Commit();
        string? date = EntryDates.Store(NewDate, Loc.Culture);
        double? amount = ParseAmount();
        if (date == null) { Say?.Invoke(Loc.F("Rifles.DateNotRead", EntryDates.Example(Loc.Culture))); return; }
        if ((ShowsRounds || ShowsLength) && amount == null)
        {
            Say?.Invoke(ShowsLength ? Loc.F("Rifles.LengthNeeded", FineUnit) : Loc.T("Rifles.RoundsNeeded"));
            return;
        }
        string id = _barrel, kind = NewKind, note = NewNote.Trim();
        var e = new BarrelEvent { Id = Core.Store.Rifles.NewId(), Kind = kind, Date = date, Note = note };
        if (kind == BarrelEvent.Fired) e.Rounds = (int)amount!.Value;
        if (kind == BarrelEvent.Lands) e.LengthM = amount;
        if (Change(f => Core.Store.Rifles.FindBarrel(f, id)?.Events.Add(e))) (NewAmount, NewNote) = ("", "");
    }

    [RelayCommand]
    public void DeleteEvent(BarrelEventRow row)
    {
        string id = _barrel;
        Change(f => Core.Store.Rifles.FindBarrel(f, id)?.Events.RemoveAll(e => e.Id == row.Id));
    }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Rifles.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Rifles.NotWritten"), problem);
        Reload();
    }

    /// <summary>The open load is shot in the chosen barrel (one barrel per load; an earlier choice is replaced).</summary>
    [RelayCommand]
    public void UseForOpenLoad()
    {
        if (CurrentLoad() is not { } s || LoadLinks.For(s) is not { } link || !HasBarrel) return;
        Commit();
        string id = _barrel;
        if (Change(f => Core.Store.Rifles.Use(f, id, link))) Say?.Invoke(Loc.F("Rifles.NowUses", s.Title));
    }

    [RelayCommand]
    public void StopUsing(BarrelLoadRow row)
    {
        Commit();
        Change(f => Core.Store.Rifles.StopUsing(f, row.Path));
    }

    /// <summary>The load is at its path but no longer the one linked: keep the link to it as it is now.</summary>
    [RelayCommand]
    public void KeepLink(BarrelLoadRow row)
    {
        if (LoadLinks.Read(row.Path) is not { } id) { Reload(); return; }
        Change(f => Core.Store.Rifles.Relink(f, row.Path, row.Path, id));
    }

    /// <summary>Looks for a moved load by its identity, as the Brass sheet does.</summary>
    [RelayCommand]
    public async Task FindAgain(BarrelLoadRow row)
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
            if (found == null && PickFolder != null && await PickFolder(Loc.T("Rifles.FindInFolder")) is { } picked)
                found = await Task.Run(() => LoadLinks.FindAgain(link, [picked]));
        }
        finally { Searching = false; }
        if (!IsOpen) return;   // a search that ends after the sheet closed leaves it alone
        if (found == null || LoadLinks.Read(found) is not { } id) { Say?.Invoke(Loc.F("Rifles.NotFound", link.FileName)); return; }
        if (Change(f => Core.Store.Rifles.Relink(f, row.Path, found, id))) Say?.Invoke(Loc.F("Rifles.FoundAt", found));
    }

    /// <summary>Shows the folder the side files are in.</summary>
    [RelayCommand]
    void ShowFile()
    {
        if (_book != null) Reveal.InFolder(System.IO.File.Exists(_book.File) ? _book.File : Path.GetDirectoryName(_book.File)!);
    }
}
