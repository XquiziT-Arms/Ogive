using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Conditions;

/// <summary>A day in the list, kept and updated in place while the day is there.</summary>
public sealed partial class RangeDayRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty] bool _on;
    public string Spoken => Detail.Length > 0 ? $"{Title}, {Detail}" : Title;
    public override string ToString() => Spoken;
}

/// <summary>One of two choices (the pressure's kind, how the ammunition's temperature was found).</summary>
public sealed partial class RangeChoice(string value, string key) : ObservableObject
{
    public string Value { get; } = value;
    public string Title => Loc.T(key);
    [ObservableProperty] bool _on;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>A test plan the day can be linked to (the plan's file owns it; the day keeps only its id).</summary>
public sealed record RangePlanChoice(string Id, string Title);

/// <summary>The Range days sheet. The conditions of a day at the range (date, place, air temperature, pressure
/// at the station or at sea level, humidity, wind, the ammunition's temperature measured or taken as the air's, notes),
/// kept in range-days.json, a side file (<see cref="SideStore"/>); every change is one step of the sheet's own undo and is
/// written at once, a box when it is left. A day can be linked to a load and to a test plan. "Run at these conditions"
/// runs the open load at the day's powder temperature through GMP's engine (<see cref="RangeRun"/>) and shows its muzzle
/// velocity and peak pressure beside the load's own; the load is never changed.</summary>
public sealed partial class ConditionsViewModel : ObservableObject
{
    SideBook<RangeDayFile>? _book;
    string _selected = "";
    Boxes _stored = new("", "", "", "", "", "", "", "", "");
    UnitSet _units = UnitSet.Metric;
    CancellationTokenSource? _run;
    // what the shown result was run for: the day, its powder temperature, the load and its inputs
    (string Day, double TempC, string Load)? _ranFor;

    record struct Boxes(string Date, string Place, string Air, string Pressure, string Humidity, string Wind, string From, string Ammo, string Notes);

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>Today, for a new day's date (tests set it).</summary>
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    /// <summary>Folders to look in for a moved load besides its own.</summary>
    public Func<IEnumerable<string>> SearchFolders { get; set; } = () => [];
    /// <summary>The test plans there are for a load (the plan file's own list; none until it is there).</summary>
    public Func<LoadLink?, IReadOnlyList<RangePlanChoice>> Plans { get; set; } = _ => [];
    /// <summary>A linked plan's name, from its id (null: not known, the id is shown).</summary>
    public Func<string, string?> PlanTitle { get; set; } = _ => null;
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    public Func<string, Task<string?>>? PickFolder { get; set; }
    /// <summary>Runs the work of "Run at these conditions" (tests run it on their own thread).</summary>
    public Func<Func<RangeRun>, Task<RangeRun>> RunWork { get; set; } = work => Task.Run(work);

    public ObservableCollection<RangeDayRow> Days { get; } = [];
    public IReadOnlyList<RangeChoice> PressureKinds { get; } =
        [new(RangeDay.Station, "RangeDay.Station"), new(RangeDay.SeaLevel, "RangeDay.SeaLevel")];
    public IReadOnlyList<RangeChoice> AmmoTemps { get; } =
        [new(RangeDay.SameAsAir, "RangeDay.SameAsAir"), new(RangeDay.Measured, "RangeDay.Measured")];
    public ObservableCollection<RangePlanChoice> PlanChoices { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoDays))] bool _hasDays;
    [ObservableProperty] bool _hasSelected;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty] bool _searching;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";

    // the boxes' drafts: what is typed, not yet written
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DateBad))] string _dateText = "";
    [ObservableProperty] string _place = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AirBad))] string _airText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PressureBad))] string _pressureText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HumidityBad))] string _humidityText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(WindBad))] string _windText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FromBad))] string _fromText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AmmoBad))] string _ammoText = "";
    [ObservableProperty] string _notesText = "";
    [ObservableProperty] bool _ammoMeasured;
    [ObservableProperty] string _powderTempText = "";

    // the links
    [ObservableProperty] string _loadText = "";
    [ObservableProperty] string _loadStateText = "";
    [ObservableProperty] bool _hasLoad;
    [ObservableProperty] bool _canFindLoad;
    [ObservableProperty] bool _canKeepLoad;
    [ObservableProperty] bool _canLinkOpenLoad;
    [ObservableProperty] string _planText = "";
    [ObservableProperty] bool _hasPlan;
    [ObservableProperty] bool _hasPlanChoices;

    // the run
    [ObservableProperty] bool _running;
    [ObservableProperty] bool _canRun;
    [ObservableProperty] string _runWhat = "";
    [ObservableProperty] string _runNote = "";
    [ObservableProperty] bool _hasResult;
    [ObservableProperty] string _ownHeader = "";
    [ObservableProperty] string _dayHeader = "";
    [ObservableProperty] string _ownSpeed = "";
    [ObservableProperty] string _daySpeed = "";
    [ObservableProperty] string _diffSpeed = "";
    [ObservableProperty] string _ownPressure = "";
    [ObservableProperty] string _dayPressure = "";
    [ObservableProperty] string _diffPressure = "";
    [ObservableProperty] string _ownLimit = "";
    [ObservableProperty] string _dayLimit = "";
    [ObservableProperty] string _modelNote = "";
    [ObservableProperty] string _coefficientNote = "";

    public bool NoDays => !HasDays;
    public bool CanEdit => !ReadOnly;
    public bool HasFileNote => FileNote.Length > 0;
    public bool HasRunNote => RunNote.Length > 0;
    public bool HasModelNote => ModelNote.Length > 0;
    public bool HasCoefficientNote => CoefficientNote.Length > 0;
    partial void OnRunNoteChanged(string value) => OnPropertyChanged(nameof(HasRunNote));
    partial void OnModelNoteChanged(string value) => OnPropertyChanged(nameof(HasModelNote));
    partial void OnCoefficientNoteChanged(string value) => OnPropertyChanged(nameof(HasCoefficientNote));

    public string TemperatureUnit => Format.Label(TempUnit);
    public string PressureUnit => Format.Label(PressUnit);
    public string WindUnit => Format.Label(SpeedUnit);
    public string SpeedResultUnit => Format.Label(_units.Result(Quantity.Velocity));
    public string PressureResultUnit => Format.Label(_units.Result(Quantity.Pressure));
    public string DateHint => Loc.F("RangeDay.DateHint", EntryDates.Example(Loc.Culture));
    public string File => _book?.File ?? "";

    UnitDef TempUnit => RangeDays.TemperatureUnit(_units);
    UnitDef PressUnit => RangeDays.PressureUnit(_units);
    UnitDef SpeedUnit => RangeDays.WindUnit(_units);

    public bool DateBad => DateText.Trim().Length > 0 && EntryDates.Store(DateText, Loc.Culture) == null;
    public bool AirBad => Bad(AirText, t => TempUnit.ToBase(t), RangeDays.AirOk);
    public bool PressureBad => Bad(PressureText, p => PressUnit.ToBase(p), RangeDays.PressureOk);
    public bool HumidityBad => Bad(HumidityText, h => h, RangeDays.HumidityOk);
    public bool WindBad => Bad(WindText, w => SpeedUnit.ToBase(w), RangeDays.WindOk);
    public bool FromBad => Bad(FromText, d => d, RangeDays.DirectionOk);
    public bool AmmoBad => Bad(AmmoText, t => TempUnit.ToBase(t), RangeDays.PowderOk);

    static double? Read(string text, Func<double, double> toBase, Func<double, bool> ok) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && toBase(v) is var b && ok(b) ? b : null;
    static bool Bad(string text, Func<double, double> toBase, Func<double, bool> ok) => text.Trim().Length > 0 && Read(text, toBase, ok) == null;

    /// <summary>The data as it is now (tests).</summary>
    public RangeDayFile? Data => _book?.Data;
    public string SelectedId => _selected;

    public void Open(UnitSet units)
    {
        _units = units;
        UnitsChanged();
        if (_book == null)
        {
            _book = RangeDays.Open(Store());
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
        // a box that does not read keeps the sheet open, marked; a write that failed closes it (the edit is dropped and
        // "could not be written, so nothing was changed" was said): a full disk or a lost folder never traps the sheet
        // or the quit
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        _run?.Cancel();
        IsOpen = false;
    }

    public void Relocalize()
    {
        foreach (var c in PressureKinds.Concat(AmmoTemps)) c.Relocalize();
        OnPropertyChanged(nameof(DateHint));
        if (IsOpen) { Reload(); ShowResult(); }
    }

    public void SetUnits(UnitSet units)
    {
        Commit();
        _units = units;
        UnitsChanged();
        if (IsOpen) { Reload(); ShowResult(); }
    }

    void UnitsChanged()
    {
        foreach (var n in new[] { nameof(TemperatureUnit), nameof(PressureUnit), nameof(WindUnit), nameof(SpeedResultUnit), nameof(PressureResultUnit) })
            OnPropertyChanged(n);
    }

    Boxes Typed => new(DateText, Place, AirText, PressureText, HumidityText, WindText, FromText, AmmoText, Lines(NotesText));

    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && HasSelected && Typed != _stored;

    static string Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>Writes the boxes that were changed as one undo step; the sheet calls it as a box is left. A box that does
    /// not read (not a number, out of GMP's range, not a date) is not written and stays marked; an emptied box clears. True
    /// when the boxes were written or there was nothing to write; false when a box does not read or the write failed (the
    /// sheet stays open on a box that does not read).</summary>
    public bool Commit()
    {
        if (_book == null || !HasDraft || ReadOnly) return true;
        string id = _selected;
        var typed = Typed;
        var was = _stored;
        bool ok = true;
        // each box: unchanged (not touched, so a shown rounding never moves the stored value), cleared, or read
        (bool Set, double? Value) Num(string now, string before, Func<double, double> toBase, Func<double, bool> good)
        {
            if (now == before) return (false, null);
            if (now.Trim().Length == 0) return (true, null);
            var v = Read(now, toBase, good);
            if (v == null) { ok = false; return (false, null); }
            return (true, v);
        }
        var air = Num(typed.Air, was.Air, t => TempUnit.ToBase(t), RangeDays.AirOk);
        var pressure = Num(typed.Pressure, was.Pressure, p => PressUnit.ToBase(p), RangeDays.PressureOk);
        var humidity = Num(typed.Humidity, was.Humidity, h => h, RangeDays.HumidityOk);
        var wind = Num(typed.Wind, was.Wind, w => SpeedUnit.ToBase(w), RangeDays.WindOk);
        var from = Num(typed.From, was.From, d => d, RangeDays.DirectionOk);
        var ammo = Num(typed.Ammo, was.Ammo, t => TempUnit.ToBase(t), RangeDays.PowderOk);
        string? date = typed.Date == was.Date ? null : typed.Date.Trim().Length == 0 ? "" : EntryDates.Store(typed.Date, Loc.Culture);
        if (typed.Date != was.Date && date == null) ok = false;
        bool done = Change(f =>
        {
            if (RangeDays.Find(f, id) is not { } d) return;
            (d.Place, d.Notes) = (typed.Place, typed.Notes);
            if (date != null) d.Date = date;
            if (air.Set) d.AirTempC = air.Value;
            if (pressure.Set) d.PressurePa = pressure.Value;
            if (humidity.Set) d.HumidityPct = humidity.Value;
            if (wind.Set) d.WindSpeedMs = wind.Value;
            if (from.Set) d.WindFromDeg = from.Value;
            if (ammo.Set) d.AmmoTempC = ammo.Value;
        });
        if (done && ok) return true;
        // a refused write, or a box that does not read: what was typed stays
        (DateText, Place, AirText, PressureText, HumidityText, WindText, FromText, AmmoText, NotesText) = typed;
        return false;
    }

    /// <summary>The last write was refused (Close then closes rather than trapping the sheet: R1).</summary>
    bool _writeFailed;

    bool Change(Action<RangeDayFile> edit)
    {
        if (_book == null || ReadOnly) return false;
        bool done = _book.Change(edit, out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("RangeDay.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload();
        return done;
    }

    string ShowTemp(double? c) => c is { } v ? Format.In(v, TempUnit, 1) : "";
    string ShowPressure(double? pa) => pa is { } v ? Format.In(v, PressUnit) : "";
    string ShowWind(double? ms) => ms is { } v ? Format.In(v, SpeedUnit, 1) : "";
    static string ShowPlain(double? v, int decimals) => v is { } x ? Format.Number(x, decimals) : "";

    void Reload()
    {
        if (_book is not { } book) return;
        var f = book.Data;
        var ordered = RangeDays.Ordered(f);
        if (f.Days.All(d => d.Id != _selected)) _selected = ordered.Count > 0 ? ordered[0].Id : "";
        for (int i = Days.Count - 1; i >= 0; i--)
            if (f.Days.All(d => d.Id != Days[i].Id)) Days.RemoveAt(i);
        for (int i = 0; i < ordered.Count; i++)
        {
            var day = ordered[i];
            int at = -1;
            for (int j = 0; j < Days.Count; j++) if (Days[j].Id == day.Id) { at = j; break; }
            RangeDayRow row;
            if (at < 0) Days.Insert(i, row = new RangeDayRow(day.Id));
            else { row = Days[at]; if (at != i) Days.Move(at, i); }
            string date = EntryDates.Show(day.Date, Loc.Culture);
            row.Title = date.Trim().Length > 0 ? date : Loc.T("RangeDay.NoDate");
            row.Detail = string.Join(" · ", new[] { day.Place.Trim(), day.AirTempC is { } a ? $"{ShowTemp(a)} {TemperatureUnit}" : "" }.Where(x => x.Length > 0));
            row.On = day.Id == _selected;
        }
        HasDays = f.Days.Count > 0;
        var sel = RangeDays.Find(f, _selected);
        HasSelected = sel != null;
        if (sel != null)
        {
            _stored = new(EntryDates.Show(sel.Date, Loc.Culture), sel.Place, ShowTemp(sel.AirTempC), ShowPressure(sel.PressurePa),
                ShowPlain(sel.HumidityPct, 0), ShowWind(sel.WindSpeedMs), ShowPlain(sel.WindFromDeg, 0), ShowTemp(sel.AmmoTempC), sel.Notes);
            foreach (var c in PressureKinds) c.On = c.Value == sel.PressureKind;
            foreach (var c in AmmoTemps) c.On = c.Value == sel.AmmoTemp;
            AmmoMeasured = sel.AmmoTemp == RangeDay.Measured;
        }
        else
        {
            _stored = new("", "", "", "", "", "", "", "", "");
            AmmoMeasured = false;
        }
        (DateText, Place, AirText, PressureText, HumidityText, WindText, FromText, AmmoText, NotesText) = _stored;
        CanUndo = book.CanUndo;
        CanRedo = book.CanRedo;
        ShowLinks(sel);
        ShowRunState(sel);
        Reloaded?.Invoke();
    }

    /// <summary>Raised after the sheet was filled again (the view puts the focus back when its control went away).</summary>
    public event Action? Reloaded;

    /// <summary>The loads' link checks, remembered by file so a reload does not open an unchanged load again.</summary>
    public LinkChecks Links { get; } = new();

    void ShowLinks(RangeDay? sel)
    {
        var s = CurrentLoad();
        var open = s != null ? LoadLinks.For(s) : null;
        HasLoad = sel?.Load != null;
        CanLinkOpenLoad = sel != null && open != null && !ReadOnly
            && !(sel.Load != null && BrassLots.PathComparer.Equals(sel.Load.Path, open.Path) && sel.Load.Fingerprint == open.Fingerprint);
        if (sel?.Load is { } link)
        {
            var state = Links.Check(link);
            string title = string.Join(" · ", new[] { link.FileName, link.Caliber, link.Powder }.Where(x => x.Trim().Length > 0));
            LoadText = title.Length > 0 ? title : link.Path;
            LoadStateText = state switch
            {
                LinkState.Found => Loc.T("RangeDay.LoadFound"),
                LinkState.Changed => Loc.T("RangeDay.LoadChanged"),
                _ => Loc.T("RangeDay.LoadMoved"),
            };
            CanFindLoad = state == LinkState.Moved;
            CanKeepLoad = state == LinkState.Changed;
        }
        else
        {
            LoadText = Loc.T("RangeDay.NoLoadLinked");
            LoadStateText = "";
            CanFindLoad = CanKeepLoad = false;
        }
        PlanChoices.Clear();
        if (sel is { Plan.Length: > 0 })
        {
            HasPlan = true;
            // a plan that was deleted keeps its link (Undo on Test plan brings it back) and is said, not shown by its id
            PlanText = PlanTitle(sel.Plan) is { Length: > 0 } t ? Loc.F("RangeDay.PlanLinked", t) : Loc.T("RangeDay.PlanGone");
        }
        else
        {
            HasPlan = false;
            if (sel != null && !ReadOnly)
                foreach (var p in Plans(sel.Load ?? open)) PlanChoices.Add(p);
            PlanText = PlanChoices.Count > 0 ? Loc.T("RangeDay.PlanPick") : Loc.T("RangeDay.NoPlan");
        }
        HasPlanChoices = PlanChoices.Count > 0;
    }

    /// <summary>What a run would do now, and whether it can; a shown result that no longer fits the day is taken away.</summary>
    void ShowRunState(RangeDay? sel)
    {
        var s = CurrentLoad();
        double? t = sel != null ? RangeDays.PowderTempC(sel) : null;
        PowderTempText = sel == null ? ""
            : t is { } c ? Loc.F(sel.AmmoTemp == RangeDay.Measured ? "RangeDay.PowderAtMeasured" : "RangeDay.PowderAtAir", ShowTemp(c), TemperatureUnit)
            : Loc.T(sel.AmmoTemp == RangeDay.Measured ? "RangeDay.TypeAmmoTemp" : "RangeDay.TypeAirTemp");
        string? why = s == null ? Loc.T("RangeDay.OpenALoad")
            : sel == null ? ""
            : t == null ? Loc.T(sel.AmmoTemp == RangeDay.Measured ? "RangeDay.TypeAmmoTemp" : "RangeDay.TypeAirTemp")
            : !RangeDays.PowderOk(t.Value) ? Loc.F("RangeDay.OutOfRange", ShowTemp(RangeDays.PowderMinC), ShowTemp(RangeDays.PowderMaxC), TemperatureUnit)
            : null;
        CanRun = why == null && !Running && sel != null;
        RunWhat = s == null ? "" : Loc.F("RangeDay.RunsTheOpenLoad", s.Title)
            + (sel?.Load is { } link && LoadLinks.For(s) is { } open && !BrassLots.PathComparer.Equals(link.Path, open.Path) ? " " + Loc.T("RangeDay.NotTheLinkedLoad") : "");
        if (_ranFor is { } k && (sel == null || k.Day != sel.Id || t != k.TempC || s == null || KeyOf(s) != k.Load)) ClearResult();
        if (_shownRun == null) RunNote = why ?? "";
    }

    static string KeyOf(LoadSession s) => (s.Path ?? "") + "\n" + s.Doc.Snapshot().ToString(System.Xml.Linq.SaveOptions.DisableFormatting);

    void ClearResult()
    {
        _ranFor = null;
        _shownRun = null;
        HasResult = false;
        (OwnSpeed, DaySpeed, DiffSpeed, OwnPressure, DayPressure, DiffPressure, OwnLimit, DayLimit, OwnHeader, DayHeader) = ("", "", "", "", "", "", "", "", "", "");
        (ModelNote, CoefficientNote, RunNote) = ("", "", "");
    }

    RangeRun? _shownRun;

    /// <summary>The last result (tests).</summary>
    public RangeRun? Result => _shownRun;

    /// <summary>Runs the open load at the day's powder temperature through GMP's engine, beside the load as it is. The load
    /// is not changed: the run is made on a copy.</summary>
    [RelayCommand]
    public async Task Run()
    {
        if (_book == null || Running) return;
        Commit();
        var sel = RangeDays.Find(_book.Data, _selected);
        if (CurrentLoad() is not { } s || sel == null || RangeDays.PowderTempC(sel) is not { } t || !RangeDays.PowderOk(t)) { ShowRunState(sel); return; }
        var snapshot = s.Doc.Snapshot();
        var settings = s.Settings;
        string key = KeyOf(s);
        _run?.Cancel();
        var cancel = _run = new CancellationTokenSource();
        Running = true;
        CanRun = false;
        RangeRun? result = null;
        try { result = await RunWork(() => RangeRun.At(snapshot, settings, t)); }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("running at a range day's temperature", e); }
        finally { Running = false; }
        if (cancel.IsCancellationRequested) { ShowRunState(RangeDays.Find(_book.Data, _selected)); return; }
        if (result == null) { ClearResult(); ShowRunState(RangeDays.Find(_book.Data, _selected)); RunNote = Loc.T("RangeDay.NoResult"); return; }
        _shownRun = result;
        _ranFor = (sel.Id, t, key);
        ShowResult();
        ShowRunState(RangeDays.Find(_book.Data, _selected));
        if (_shownRun == null) return;   // the day, its temperature or the load changed under the run: dropped, nothing said
        Say?.Invoke(HasResult ? Loc.F("RangeDay.RanSpoken", DayHeader, DaySpeed, SpeedResultUnit, DayPressure, PressureResultUnit) : RunNote);
    }

    void ShowResult()
    {
        if (_shownRun is not { } r) return;
        string own = $"{ShowTemp(r.OwnTempC)} {TemperatureUnit}", day = $"{ShowTemp(r.DayTempC)} {TemperatureUnit}";
        OwnHeader = Loc.F("RangeDay.LoadAt", own);
        DayHeader = Loc.F("RangeDay.DayAt", day);
        ModelNote = r.Own.ModelText;
        CoefficientNote = r.OwnCold && r.OwnHot ? ""
            : !r.OwnCold && !r.OwnHot ? Loc.F("RangeDay.StandardBoth", Format.Number(Grt.Engine.Solver.DefaultTcc, 4), Format.Number(Grt.Engine.Solver.DefaultTch, 4))
            : !r.OwnCold ? Loc.F("RangeDay.StandardCold", Format.Number(Grt.Engine.Solver.DefaultTcc, 4))
            : Loc.F("RangeDay.StandardHot", Format.Number(Grt.Engine.Solver.DefaultTch, 4));
        if (r.Shown is not { } shown)
        {
            HasResult = false;
            (OwnSpeed, DaySpeed, DiffSpeed, OwnPressure, DayPressure, DiffPressure, OwnLimit, DayLimit) = ("", "", "", "", "", "", "", "");
            RunNote = r.Outcome == RangeOutcome.NoChange ? Loc.T("RangeDay.NoChange") : Loc.T("RangeDay.NoResult");
            if (r.Outcome == RangeOutcome.NoChange) CoefficientNote = "";
            return;
        }
        HasResult = true;
        OwnSpeed = Format.Velocity(r.Own.Result.MuzzleVelocity, _units);
        DaySpeed = Format.Velocity(shown.Result.MuzzleVelocity, _units);
        OwnPressure = Format.Pressure(r.Own.Result.MaxPressure, _units);
        DayPressure = Format.Pressure(shown.Result.MaxPressure, _units);
        DiffSpeed = Difference(DaySpeed, OwnSpeed);
        DiffPressure = Difference(DayPressure, OwnPressure);
        OwnLimit = Status.Of(r.Own).Text;
        DayLimit = Status.Of(shown).Text;
        RunNote = r.Outcome == RangeOutcome.SameTemperature ? Loc.T("RangeDay.SameTemperature") : "";
    }

    /// <summary>The difference of two numbers as they are shown (so the three always agree on screen), signed.</summary>
    public static string Difference(string shownDay, string shownOwn)
    {
        if (!Format.TryParseShown(shownDay, Loc.Culture, out double a) || !Format.TryParseShown(shownOwn, Loc.Culture, out double b)) return "";
        double d = a - b;
        string n = Format.Number(Math.Abs(d), 0);
        return d > 0 ? "+" + n : d < 0 ? Format.Signed("-" + n) : n;
    }

    // ── commands ─────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    void Select(RangeDayRow row)
    {
        if (row.Id == _selected) return;
        Commit();
        _selected = row.Id;
        Reload();
    }

    /// <summary>A new day, dated today, linked to the open load when it is saved.</summary>
    [RelayCommand]
    public void NewDay()
    {
        Commit();
        string id = RangeDays.NewId();
        var s = CurrentLoad();
        var link = s != null ? LoadLinks.For(s) : null;
        var day = new RangeDay { Id = id, Date = EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)), Load = link };
        if (Change(f => f.Days.Add(day)))
        {
            _selected = id;
            Reload();
        }
    }

    [RelayCommand]
    public void DeleteDay()
    {
        if (!HasSelected) return;
        string id = _selected;
        if (Change(f => RangeDays.Delete(f, id))) Say?.Invoke(Loc.T("RangeDay.Deleted"));
    }

    [RelayCommand]
    public void ChoosePressureKind(RangeChoice c) => Set(d => d.PressureKind = c.Value);

    [RelayCommand]
    public void ChooseAmmoTemp(RangeChoice c) => Set(d => d.AmmoTemp = c.Value);

    void Set(Action<RangeDay> edit)
    {
        if (!HasSelected || ReadOnly) return;
        Commit();
        string id = _selected;
        Change(f => { if (RangeDays.Find(f, id) is { } d) edit(d); });
    }

    [RelayCommand]
    public void LinkOpenLoad()
    {
        if (CurrentLoad() is not { } s || LoadLinks.For(s) is not { } link) return;
        Set(d => d.Load = link);
    }

    [RelayCommand]
    public void UnlinkLoad() => Set(d => d.Load = null);

    [RelayCommand]
    public void KeepLoad()
    {
        if (_book == null || RangeDays.Find(_book.Data, _selected)?.Load is not { } link || LoadLinks.Read(link.Path) is not { } id) { Reload(); return; }
        string day = _selected;
        Change(f => RangeDays.Relink(f, day, link.Path, id));
    }

    [RelayCommand]
    public async Task FindLoad()
    {
        if (_book == null || Searching || RangeDays.Find(_book.Data, _selected)?.Load is not { } link) return;
        string day = _selected;
        Searching = true;
        string? found;
        try
        {
            var folders = LoadLinks.NearFolders(link).Concat(SearchFolders()).ToList();
            found = await Task.Run(() => LoadLinks.FindAgain(link, folders));
            if (found == null && PickFolder != null && await PickFolder(Loc.T("RangeDay.FindInFolder")) is { } picked)
                found = await Task.Run(() => LoadLinks.FindAgain(link, [picked]));
        }
        finally { Searching = false; }
        if (found == null || LoadLinks.Read(found) is not { } id) { Say?.Invoke(Loc.F("RangeDay.NotFound", link.FileName)); return; }
        if (Change(f => RangeDays.Relink(f, day, found, id))) Say?.Invoke(Loc.F("RangeDay.FoundAt", found));
    }

    [RelayCommand]
    public void LinkPlan(RangePlanChoice plan) => Set(d => d.Plan = plan.Id);

    [RelayCommand]
    public void UnlinkPlan() => Set(d => d.Plan = "");

    [RelayCommand]
    public void Undo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("RangeDay.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("RangeDay.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    void ShowFile()
    {
        if (_book != null) Reveal.InFolder(System.IO.File.Exists(_book.File) ? _book.File : Path.GetDirectoryName(_book.File)!);
    }
}
