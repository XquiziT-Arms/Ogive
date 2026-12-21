using System.Collections.ObjectModel;
using System.Globalization;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Conditions;

namespace Ogive.Features.Weather;

/// <summary>A row of the sheet's lists (a measured string, or a weather log), kept and updated in place.</summary>
public sealed partial class WeatherRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty] bool _on;
    public string Spoken => Detail.Length > 0 ? $"{Title}, {Detail}" : Title;
    public override string ToString() => Spoken;
}

/// <summary>One line of a string's conditions as they are used: the value, and where it came from.</summary>
public sealed record WeatherLine(string Label, string Value, string Source);

/// <summary>The Conditions sheet. Two lists: the open load's measured strings, each with
/// conditions of its own (a date and a time span, and typed air temperature, pressure, humidity, wind and ammunition
/// temperature), kept in string-conditions.json; and the weather logs imported from a handheld meter's CSV file, kept in
/// weather-logs.json. A string's conditions are what was typed for it, else the logs' readings over its time, else its
/// range day; the density altitude is GMP's. Every change is one step of the sheet's undo (per list) and is written at
/// once, a box when it is left. Nothing is fetched: there are no internet weather lookups.</summary>
public sealed partial class WeatherViewModel : ObservableObject
{
    public const string StringsTab = "strings", LogsTab = "logs";

    SideBook<StringConditionsFile>? _conds;
    SideBook<WeatherLogFile>? _logs;
    UnitSet _units = UnitSet.Metric;
    string _selected = "";       // the string's key (see KeyOf)
    string _selectedLog = "";
    int _gen;                    // a new opening; a late pick or read for an older one is dropped
    Boxes _stored = Boxes.Empty;
    List<MeasuredString> _strings = [];
    LoadLink? _link;

    record struct Boxes(string Date, string From, string To, string Air, string Pressure, string Humidity, string Wind, string Direction, string Ammo)
    {
        public static readonly Boxes Empty = new("", "", "", "", "", "", "", "", "");
    }

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>Today, for an imported log's date (tests set it).</summary>
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    /// <summary>Asks for a CSV file to import (title); null: none chosen.</summary>
    public Func<string, Task<string?>>? PickOpen { get; set; }
    /// <summary>Reads a picked file off the window's thread (tests run it on their own).</summary>
    public Func<Func<CsvTable>, Task<CsvTable>> ReadWork { get; set; } = work => Task.Run(work);

    public IReadOnlyList<RangeChoice> Tabs { get; } = [new(StringsTab, "Weather.TabStrings"), new(LogsTab, "Weather.TabLogs")];
    public IReadOnlyList<RangeChoice> PressureKinds { get; } =
        [new(RangeDay.Station, "RangeDay.Station"), new(RangeDay.SeaLevel, "RangeDay.SeaLevel")];
    public ObservableCollection<WeatherRow> Strings { get; } = [];
    public ObservableCollection<WeatherRow> Logs { get; } = [];
    public ObservableCollection<WeatherLine> Lines { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(OnLogs))] bool _onStrings = true;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEditLogs))] bool _logsReadOnly;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasStringsNote))] string _stringsNote = "";
    [ObservableProperty] bool _hasSelected;
    [ObservableProperty] bool _hasLogs;
    [ObservableProperty] bool _hasLogSelected;
    [ObservableProperty] bool _picking;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasImport))] WeatherImport? _import;

    // the boxes' drafts: what is typed, not yet written
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DateBad))] string _dateText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FromBad))] string _fromText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ToBad))] string _toText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AirBad))] string _airText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PressureBad))] string _pressureText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HumidityBad))] string _humidityText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(WindBad))] string _windText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DirectionBad))] string _directionText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AmmoBad))] string _ammoText = "";

    // what is used
    [ObservableProperty] string _stringTitle = "";
    [ObservableProperty] string _logText = "";
    [ObservableProperty] string _densityText = "";
    [ObservableProperty] string _powderText = "";

    public bool OnLogs => !OnStrings;
    public bool CanEdit => !ReadOnly;
    public bool CanEditLogs => !LogsReadOnly;
    public bool HasFileNote => FileNote.Length > 0;
    public bool HasStringsNote => StringsNote.Length > 0;
    public bool HasImport => Import != null;
    public bool NoLogs => !HasLogs;
    partial void OnHasLogsChanged(bool value) => OnPropertyChanged(nameof(NoLogs));

    public string TemperatureUnit => Format.Label(TempUnit);
    public string PressureUnit => Format.Label(PressUnit);
    public string WindUnit => Format.Label(SpeedUnit);
    public string DateHint => Loc.F("RangeDay.DateHint", EntryDates.Example(Loc.Culture));

    UnitDef TempUnit => RangeDays.TemperatureUnit(_units);
    UnitDef PressUnit => RangeDays.PressureUnit(_units);
    UnitDef SpeedUnit => RangeDays.WindUnit(_units);

    public bool DateBad => DateText.Trim().Length > 0 && EntryDates.Store(DateText, Loc.Culture) == null;
    public bool FromBad => FromText.Trim().Length > 0 && ReadClock(FromText) == null;
    public bool ToBad => ToText.Trim().Length > 0 && ReadClock(ToText) == null;
    public bool AirBad => Bad(AirText, t => TempUnit.ToBase(t), RangeDays.AirOk);
    public bool PressureBad => Bad(PressureText, p => PressUnit.ToBase(p), RangeDays.PressureOk);
    public bool HumidityBad => Bad(HumidityText, h => h, RangeDays.HumidityOk);
    public bool WindBad => Bad(WindText, w => SpeedUnit.ToBase(w), RangeDays.WindOk);
    public bool DirectionBad => Bad(DirectionText, d => d, RangeDays.DirectionOk);
    public bool AmmoBad => Bad(AmmoText, t => TempUnit.ToBase(t), RangeDays.PowderOk);

    static double? Read(string text, Func<double, double> toBase, Func<double, bool> ok) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && toBase(v) is var b && ok(b) ? b : null;
    static bool Bad(string text, Func<double, double> toBase, Func<double, bool> ok) => text.Trim().Length > 0 && Read(text, toBase, ok) == null;

    /// <summary>A typed clock time as stored ("HH:mm"), read in the user's language or plainly; null when it does not read.</summary>
    public static string? ReadClock(string text)
    {
        string t = text.Trim();
        if (t.Length == 0 || t.Length > 16) return null;
        if (TimeOnly.TryParse(t, Loc.Culture, DateTimeStyles.None, out var c) || TimeOnly.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.None, out c))
            return c.ToString(StringConditions.ClockFormat, CultureInfo.InvariantCulture);
        return null;
    }

    /// <summary>The data as it is now (tests).</summary>
    public StringConditionsFile? Data => _conds?.Data;
    public WeatherLogFile? LogData => _logs?.Data;
    public string SelectedString => _selected;
    public string SelectedLog => _selectedLog;

    public void Open(UnitSet units)
    {
        _units = units;
        UnitsChanged();
        _gen++;
        if (_conds == null)
        {
            _conds = StringConditions.Open(Store());
            ReadOnly = _conds.ReadOnly;
            Notice(_conds.Notice);
        }
        if (_logs == null)
        {
            _logs = WeatherLogs.Open(Store());
            LogsReadOnly = _logs.ReadOnly;
            Notice(_logs.Notice);
        }
        Import = null;
        Reload();
        IsOpen = true;
    }

    void Notice(string? n)
    {
        if (n == null) return;
        FileNote = FileNote.Length == 0 ? n : FileNote.Contains(n, StringComparison.Ordinal) ? FileNote : FileNote + "\n" + n;
        SayProblem?.Invoke(n, null);
    }

    [RelayCommand]
    public void Close()
    {
        // as Range days: a box that does not read keeps the sheet open, marked; a refused write closes it
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        _gen++;
        Import = null;
        Picking = false;   // a file picked after this is dropped (the generation moved on)
        IsOpen = false;
    }

    public void Relocalize()
    {
        foreach (var c in Tabs.Concat(PressureKinds)) c.Relocalize();
        OnPropertyChanged(nameof(DateHint));
        Import?.Relocalize();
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
        foreach (var n in new[] { nameof(TemperatureUnit), nameof(PressureUnit), nameof(WindUnit) }) OnPropertyChanged(n);
    }

    [RelayCommand]
    public void ChooseTab(RangeChoice tab)
    {
        if (!Commit()) return;
        OnStrings = tab.Value == StringsTab;
        Reload();
    }

    // ── the strings ──────────────────────────────────────────────────────────────────────────────────────────────

    static string KeyOf(MeasuredString s) => FormattableString.Invariant($"{s.SheetPosition}|{s.Sheet}|{s.TitleIndex}|{s.Charge}|{s.MassKg:R}");

    MeasuredString? Chosen => _strings.FirstOrDefault(s => KeyOf(s) == _selected);

    Boxes Typed => new(DateText, FromText, ToText, AirText, PressureText, HumidityText, WindText, DirectionText, AmmoText);

    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && HasSelected && Typed != _stored;

    [RelayCommand]
    public void ChooseString(WeatherRow row)
    {
        if (row.Id == _selected) return;
        if (!Commit()) return;
        _selected = row.Id;
        Reload();
    }

    /// <summary>Writes the boxes that were changed as one undo step (as a box is left). A box that does not read is not
    /// written and stays marked; an emptied box clears. False when a box does not read or the write failed.</summary>
    public bool Commit()
    {
        if (_conds == null || !HasDraft || ReadOnly || _link is not { } link || Chosen is not { } s) return true;
        var typed = Typed;
        var was = _stored;
        bool ok = true;
        (bool Set, double? Value) Num(string now, string before, Func<double, double> toBase, Func<double, bool> good)
        {
            if (now == before) return (false, null);
            if (now.Trim().Length == 0) return (true, null);
            var v = Read(now, toBase, good);
            if (v == null) { ok = false; return (false, null); }
            return (true, v);
        }
        (bool Set, string Value) Text(string now, string before, Func<string, string?> read)
        {
            if (now == before) return (false, "");
            if (now.Trim().Length == 0) return (true, "");
            if (read(now) is not { } v) { ok = false; return (false, ""); }
            return (true, v);
        }
        var date = Text(typed.Date, was.Date, t => EntryDates.Store(t, Loc.Culture));
        var from = Text(typed.From, was.From, ReadClock);
        var to = Text(typed.To, was.To, ReadClock);
        var air = Num(typed.Air, was.Air, t => TempUnit.ToBase(t), RangeDays.AirOk);
        var pressure = Num(typed.Pressure, was.Pressure, p => PressUnit.ToBase(p), RangeDays.PressureOk);
        var humidity = Num(typed.Humidity, was.Humidity, h => h, RangeDays.HumidityOk);
        var wind = Num(typed.Wind, was.Wind, w => SpeedUnit.ToBase(w), RangeDays.WindOk);
        var dir = Num(typed.Direction, was.Direction, d => d, RangeDays.DirectionOk);
        var ammo = Num(typed.Ammo, was.Ammo, t => TempUnit.ToBase(t), RangeDays.PowderOk);
        bool any = date.Set || from.Set || to.Set || air.Set || pressure.Set || humidity.Set || wind.Set || dir.Set || ammo.Set;
        bool done = !any || ChangeConds(f => StringConditions.Set(f, link, s.Sheet, s.TitleIndex, s.Charge, s.MassKg, c =>
        {
            if (date.Set) c.Date = date.Value;
            if (from.Set) c.From = from.Value;
            if (to.Set) c.To = to.Value;
            if (air.Set) c.AirTempC = air.Value;
            if (pressure.Set) c.PressurePa = pressure.Value;
            if (humidity.Set) c.HumidityPct = humidity.Value;
            if (wind.Set) c.WindSpeedMs = wind.Value;
            if (dir.Set) c.WindFromDeg = dir.Value;
            if (ammo.Set) c.AmmoTempC = ammo.Value;
        }));
        if (done && ok) return true;
        (DateText, FromText, ToText, AirText, PressureText, HumidityText, WindText, DirectionText, AmmoText) = typed;
        return false;
    }

    bool _writeFailed;

    bool ChangeConds(Action<StringConditionsFile> edit)
    {
        if (_conds == null || ReadOnly) return false;
        bool done = _conds.Change(edit, out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Weather.NotWritten"), problem);
        if (_conds.Notice is { } n) Notice(n);
        Reload();
        return done;
    }

    bool ChangeLogs(Action<WeatherLogFile> edit)
    {
        if (_logs == null || LogsReadOnly) return false;
        bool done = _logs.Change(edit, out var problem);
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Weather.NotWritten"), problem);
        if (_logs.Notice is { } n) Notice(n);
        Reload();
        return done;
    }

    [RelayCommand]
    public void ChoosePressureKind(RangeChoice c)
    {
        if (!HasSelected || ReadOnly || _link is not { } link || Chosen is not { } s) return;
        if (!Commit()) return;
        ChangeConds(f => StringConditions.Set(f, link, s.Sheet, s.TitleIndex, s.Charge, s.MassKg, x => x.PressureKind = c.Value));
    }

    /// <summary>Clears the string's own conditions (one undo step).</summary>
    [RelayCommand]
    public void ClearString()
    {
        if (!HasSelected || ReadOnly || _link is not { } link || Chosen is not { } s) return;
        (DateText, FromText, ToText, AirText, PressureText, HumidityText, WindText, DirectionText, AmmoText) = _stored;
        ChangeConds(f => StringConditions.Set(f, link, s.Sheet, s.TitleIndex, s.Charge, s.MassKg, x =>
        {
            (x.Date, x.From, x.To) = ("", "", "");
            (x.AirTempC, x.PressurePa, x.HumidityPct, x.WindSpeedMs, x.WindFromDeg, x.AmmoTempC) = (null, null, null, null, null, null);
            x.PressureKind = RangeDay.Station;
        }));
    }

    string ShowTemp(double? c) => c is { } v ? Format.In(v, TempUnit, 1) : "";
    string ShowPressure(double? pa) => pa is { } v ? Format.In(v, PressUnit) : "";
    string ShowWind(double? ms) => ms is { } v ? Format.In(v, SpeedUnit, 1) : "";
    static string ShowPlain(double? v, int decimals) => v is { } x ? Format.Number(x, decimals) : "";

    void Reload()
    {
        if (_conds == null || _logs == null) return;
        foreach (var t in Tabs) t.On = t.Value == (OnStrings ? StringsTab : LogsTab);
        CanUndo = OnStrings ? _conds.CanUndo : _logs.CanUndo;
        CanRedo = OnStrings ? _conds.CanRedo : _logs.CanRedo;
        ReloadLogs();
        ReloadStrings();
        Reloaded?.Invoke();
    }

    /// <summary>Raised after the sheet was filled again (the view puts the focus back when its control went away).</summary>
    public event Action? Reloaded;

    void ReloadStrings()
    {
        var s = CurrentLoad();
        _link = s != null ? LoadLinks.For(s) : null;
        _strings = s != null ? MeasuredSpread.Strings(new LoadDocument(new XDocument(s.Doc.Snapshot()))).ToList() : [];
        StringsNote = s == null ? Loc.T("Weather.OpenALoad")
            : _strings.Count == 0 ? Loc.T("Weather.NoStrings")
            : _link == null ? Loc.T("Weather.SaveLoadFirst") : "";
        if (_link == null) _strings = [];
        if (_strings.All(x => KeyOf(x) != _selected)) _selected = _strings.Count > 0 ? KeyOf(_strings[0]) : "";
        var f = _conds!.Data;
        // rows are kept in place while the strings are the same (the keys stay on the row that has them)
        if (!Strings.Select(r => r.Id).SequenceEqual(_strings.Select(KeyOf)))
        {
            Strings.Clear();
            foreach (var str in _strings) Strings.Add(new WeatherRow(KeyOf(str)));
        }
        for (int i = 0; i < _strings.Count; i++)
        {
            var str = _strings[i];
            var own = StringConditions.Of(f, _link!, str);
            string mass = str.MassKg > 0 ? $"{Format.Charge(str.MassKg, _units)} {Format.Label(Format.ChargeUnit(_units))}" : "";
            string when = own != null ? string.Join(" ", new[] { EntryDates.Show(own.Date, Loc.Culture), own.From }.Where(x => x.Trim().Length > 0)) : "";
            var row = Strings[i];
            row.Title = Loc.F("Spreads.Measured.String", str.Sheet.Trim().Length > 0 ? str.Sheet : Loc.F("Measure.SheetN", str.SheetPosition + 1), str.Name);
            row.Detail = string.Join(" · ", new[] { mass, own != null ? Loc.T("Weather.HasConditions") : "", when }.Where(x => x.Length > 0));
            row.On = row.Id == _selected;
        }
        var sel = Chosen;
        HasSelected = sel != null;
        var c = sel != null ? StringConditions.Of(f, _link!, sel) : null;
        _stored = c == null ? Boxes.Empty : new(EntryDates.Show(c.Date, Loc.Culture), c.From, c.To, ShowTemp(c.AirTempC), ShowPressure(c.PressurePa),
            ShowPlain(c.HumidityPct, 0), ShowWind(c.WindSpeedMs), ShowPlain(c.WindFromDeg, 0), ShowTemp(c.AmmoTempC));
        (DateText, FromText, ToText, AirText, PressureText, HumidityText, WindText, DirectionText, AmmoText) = _stored;
        foreach (var k in PressureKinds) k.On = k.Value == (c?.PressureKind ?? RangeDay.Station);
        StringTitle = sel != null ? Strings.First(r => r.Id == _selected).Title : "";
        ShowUsed(sel, c);
    }

    /// <summary>The string's conditions as they are used (typed, logs, range day), its density altitude and powder
    /// temperature. The range days, picks and plans are read as they are on disk (nothing renamed or written).</summary>
    void ShowUsed(MeasuredString? sel, StringCondition? c)
    {
        Lines.Clear();
        (LogText, DensityText, PowderText) = ("", "", "");
        if (sel == null || _link is not { } link) return;
        var days = MeasuredSpread.DaysOf(ReadSide(RangeDays.Kind, RangeDays.Name), link);
        var picks = ReadSide(StringDays.Kind, StringDays.Name);
        string pick = picks != null ? StringDays.PickOf(picks, link, sel.Sheet, sel.TitleIndex, sel.Charge, sel.MassKg) : "";
        var day = MeasuredSpread.DayOf(sel, pick, days, ReadSide(RangePlans.Kind, RangePlans.Name)).Day;
        var r = RangeConditions.Resolve(c, _logs!.Data, day);
        string Src(ConditionValue v) => v.Source switch
        {
            ConditionSource.Typed => Loc.T("Weather.SourceTyped"),
            ConditionSource.Log => Loc.T("Weather.SourceLog"),
            ConditionSource.Day => Loc.T("Weather.SourceDay"),
            _ => Loc.T("Weather.SourceNone"),
        };
        void Line(string key, ConditionValue v, Func<double, string> show) =>
            Lines.Add(new WeatherLine(Loc.T(key), v.Value is { } x ? show(x) : "–", Src(v)));
        Line("Weather.Air", r.AirTempC, x => $"{ShowTemp(x)} {TemperatureUnit}");
        Line("Weather.Pressure", r.PressurePa, x => $"{ShowPressure(x)} {PressureUnit} ({Loc.T(r.PressureKind == RangeDay.SeaLevel ? "RangeDay.SeaLevel" : "RangeDay.Station")})");
        Line("Weather.Humidity", r.HumidityPct, x => $"{ShowPlain(x, 0)} %");
        Line("Weather.Wind", r.WindSpeedMs, x => $"{ShowWind(x)} {WindUnit}");
        Line("Weather.Direction", r.WindFromDeg, x => $"{ShowPlain(x, 0)}°");
        Line("Weather.Ammo", r.AmmoTempC, x => $"{ShowTemp(x)} {TemperatureUnit}");
        LogText = RangeConditions.Window(c) == null ? Loc.T("Weather.LogNeedsTime")
            : r.Log is not { } log ? Loc.T("Weather.LogNone")
            : log.Nearest ? Loc.T("Weather.LogNearest") : Loc.F("Weather.LogReadings", Format.Number(log.Readings, 0));
        DensityText = RangeConditions.DensityAltitudeM(r) is { } da
            ? Loc.F("Weather.DensityAltitude", $"{Format.In(da, AltUnit, 0)} {Format.Label(AltUnit)}")
            : r.PressurePa.Value != null && r.PressureKind == RangeDay.SeaLevel ? Loc.T("Weather.DensityNeedsStation")
            : Loc.T("Weather.DensityNeedsAir");
        PowderText = r.PowderTempC.Value is { } t
            ? RangeDays.PowderOk(t) ? Loc.F("Weather.PowderAt", $"{ShowTemp(t)} {TemperatureUnit}")
                : Loc.F("RangeDay.OutOfRange", ShowTemp(RangeDays.PowderMinC), ShowTemp(RangeDays.PowderMaxC), TemperatureUnit)
            : Loc.T("Weather.PowderNone");
    }

    static readonly UnitDef MetreDef = new(Quantity.Length, "m", 1, 0), FootDef = new(Quantity.Length, "ft", Grt.Engine.Units.Foot, 0);
    UnitDef AltUnit => RangeDays.Imperial(_units) ? FootDef : MetreDef;

    T? ReadSide<T>(SideKind<T> kind, string name) where T : SideDoc, new()
    {
        try { return SideStore.ReadOne(kind, Store().PathOf(name)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // ── the weather logs ─────────────────────────────────────────────────────────────────────────────────────────

    void ReloadLogs()
    {
        var f = _logs!.Data;
        var ordered = f.Logs.OrderByDescending(l => l.Imported, StringComparer.Ordinal).ThenBy(l => l.Name, StringComparer.CurrentCulture).ToList();
        if (ordered.All(l => l.Id != _selectedLog)) _selectedLog = ordered.Count > 0 ? ordered[0].Id : "";
        if (!Logs.Select(r => r.Id).SequenceEqual(ordered.Select(l => l.Id)))
        {
            Logs.Clear();
            foreach (var log in ordered) Logs.Add(new WeatherRow(log.Id));
        }
        for (int i = 0; i < ordered.Count; i++)
        {
            var log = ordered[i];
            string span = WeatherLogs.SpanOf(log) is { } sp
                ? $"{sp.From.ToString("g", Loc.Culture)} – {sp.To.ToString(sp.From.Date == sp.To.Date ? "t" : "g", Loc.Culture)}" : "";
            var row = Logs[i];
            row.Title = log.Name.Trim().Length > 0 ? log.Name : Loc.T("Weather.UntitledLog");
            row.Detail = string.Join(" · ", new[] { span, Loc.F("Weather.ReadingsCount", Format.Number(log.Readings.Count, 0)) }.Where(x => x.Length > 0));
            row.On = log.Id == _selectedLog;
        }
        HasLogs = Logs.Count > 0;
        HasLogSelected = _selectedLog.Length > 0;
    }

    [RelayCommand]
    public void ChooseLog(WeatherRow row)
    {
        _selectedLog = row.Id;
        foreach (var r in Logs) r.On = r.Id == _selectedLog;
        HasLogSelected = true;
    }

    [RelayCommand]
    public void DeleteLog()
    {
        if (_selectedLog.Length == 0 || LogsReadOnly) return;
        string id = _selectedLog;
        if (ChangeLogs(f => WeatherLogs.Delete(f, id))) Say?.Invoke(Loc.T("Weather.LogDeleted"));
    }

    /// <summary>Asks for a meter's CSV file, reads it off the window's thread (capped, never run: see
    /// <see cref="WeatherCsv"/>) and shows the column mapping. A result for a sheet closed meanwhile is dropped.</summary>
    [RelayCommand]
    public async Task ImportCsv()
    {
        if (LogsReadOnly || Picking || PickOpen == null) return;
        if (!Commit()) return;
        int gen = _gen;
        Picking = true;
        try
        {
            var path = await PickOpen(Loc.T("Weather.PickTitle"));
            if (path == null || gen != _gen || !IsOpen) return;
            var table = await ReadWork(() => WeatherCsv.Read(path));
            if (gen != _gen || !IsOpen) return;
            if (table.Problem.Length > 0) { Say?.Invoke(Loc.T(table.Problem)); return; }
            OnStrings = false;
            Import = new WeatherImport(table, Path.GetFileNameWithoutExtension(path), WeatherCsv.Guess(table, RangeDays.Imperial(_units), Loc.Culture));
            Reload();
        }
        finally { if (gen == _gen) Picking = false; }
    }

    /// <summary>Imports the mapped readings as one log (one undo step).</summary>
    [RelayCommand]
    public void ImportNow()
    {
        if (Import is not { CanImport: true } im || LogsReadOnly) return;
        var result = im.Result;
        string name = im.Name.Trim();
        if (name.Length == 0) name = Loc.T("Weather.UntitledLog");
        string id = "";
        if (ChangeLogs(f => id = WeatherLogs.Add(f, name, result.Readings, Today().ToDateTime(TimeOnly.MinValue))))
        {
            Import = null;
            _selectedLog = id;
            Say?.Invoke(Loc.F("Weather.Imported", Format.Number(result.Readings.Count, 0)));
            Reload();
        }
    }

    [RelayCommand]
    public void CancelImport() => Import = null;

    [RelayCommand]
    public void ChooseImportKind(RangeChoice c) => Import?.ChoosePressureKind(c);

    [RelayCommand]
    public void Undo()
    {
        if (!Commit()) return;
        Exception? problem = null;
        bool done = OnStrings ? _conds?.Undo(out problem) == true : _logs?.Undo(out problem) == true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Weather.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void Redo()
    {
        if (!Commit()) return;
        Exception? problem = null;
        bool done = OnStrings ? _conds?.Redo(out problem) == true : _logs?.Redo(out problem) == true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Weather.NotWritten"), problem);
        Reload();
    }
}
