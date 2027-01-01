using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ext = Grt.Engine.Exterior;

namespace Ogive.Features.Downrange;

/// <summary>One input box of the sheet: its text as typed, the text of the stored value, whether it reads. A value is kept
/// in its base unit (m, °C, Pa, %, m/s, degrees) and shown in the sheet's units.</summary>
public sealed partial class DownrangeBox : ObservableObject
{
    readonly Func<UnitDef?> _unit;
    readonly Func<double, bool> _ok;
    readonly Func<UnitDef?, int> _decimals;

    internal DownrangeBox(string key, Func<UnitDef?> unit, Func<double, bool> ok, Func<UnitDef?, int> decimals,
        Func<LoadDownrange, double> get, Action<LoadDownrange, double> set, bool optional = false)
    {
        Key = key;
        _unit = unit;
        _ok = ok;
        _decimals = decimals;
        Get = get;
        Set = set;
        Optional = optional;
    }

    public string Key { get; }
    internal Func<LoadDownrange, double> Get { get; }
    internal Action<LoadDownrange, double> Set { get; }
    /// <summary>Emptied, the box means "none" (0): the load's own BC.</summary>
    public bool Optional { get; }
    public string Label => Loc.T("Downrange." + Key);
    public string Unit => _unit() is { } u ? Format.Label(u) : Key == "Humidity" ? "%" : Key == "Direction" ? (IsClock ? Loc.T("Downrange.ClockUnit") : "°") : "";

    /// <summary>The wind direction box reads and shows GMP's clock (12 = head wind, 3 = from the right) when
    /// this says so; what is kept stays in degrees (an hour is 30°), so no number of the trajectory changes.</summary>
    internal Func<bool>? Clock { get; init; }
    bool IsClock => Clock?.Invoke() == true;
    /// <summary>The box's hint, saying how it reads (the wind direction only; null: none).</summary>
    public string? Hint => Key != "Direction" ? null : Loc.T(IsClock ? "Downrange.ClockTip" : "RangeDay.FromTip");

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Bad))] string _text = "";
    [ObservableProperty] string _placeholder = "";
    internal string Stored { get; set; } = "";

    public bool Bad => Text != Stored && Read(Text) == null;

    /// <summary>The typed text in the base unit; null when it does not read or is out of GMP's range. Emptied: 0 for an
    /// optional box, else null.</summary>
    internal double? Read(string text)
    {
        if (text.Trim().Length == 0) return Optional ? 0 : null;
        if (!Format.TryParseShown(text, Loc.Culture, out double v)) return null;
        double b = IsClock ? v * 30 : _unit() is { } u ? u.ToBase(v) : v;   // GMP: DirectionDeg = hour × 30
        return double.IsFinite(b) && _ok(b) ? b : null;
    }

    internal string Show(double baseValue)
    {
        if (Optional && !(baseValue > 0)) return "";
        if (IsClock) return ClockText(baseValue);
        var u = _unit();
        double v = u != null ? u.FromBase(baseValue) : baseValue;
        return Format.Editable(Format.Number(v, _decimals(u)));
    }

    /// <summary>Shows the stored value; a draft typed over an unchanged stored value is kept unless <paramref name="force"/>.</summary>
    internal void Fill(double baseValue, bool force)
    {
        string text = Show(baseValue);
        if (force || Text == Stored || text != Stored) Text = text;
        Stored = text;
        OnPropertyChanged(nameof(Bad));
    }

    /// <summary>Degrees as GMP's clock shows them: the hour 1 to 12 (0° is 12), to a tenth when it is not whole.</summary>
    internal static string ClockText(double deg)
    {
        double h = (deg / 30 % 12 + 12) % 12;
        h = Math.Round(h, 1);
        if (h == 0 || h == 12) h = 12;
        return Format.Editable(Format.Number(h, h == Math.Round(h) ? 0 : 1));
    }

    internal void Relabel() { OnPropertyChanged(nameof(Label)); OnPropertyChanged(nameof(Unit)); OnPropertyChanged(nameof(Hint)); }
}

/// <summary>A choice of segments: a drag table, or the range day whose powder temperature gives the muzzle velocity.</summary>
public sealed partial class DownrangeChoice(string id, double? tempC = null) : ObservableObject
{
    public string Id { get; } = id;
    public double? TempC { get; } = tempC;
    [ObservableProperty] string _title = "";
    [ObservableProperty] bool _on;
}

/// <summary>One row of the trajectory table, as shown (the user's units and language). <see cref="Jump"/> is the
/// aerodynamic jump's share of the drop when it is on (+ high), its column after the drop's; null when off.</summary>
public sealed record DownrangeLine(string Range, string Drop, string ElevMil, string ElevMoa, string Wind, string WindMil, string WindMoa,
    string Velocity, string Energy, string Time, string Mach, bool Subsonic, string Spoken, string? Jump = null)
{
    public string[] Cells => Jump is { } j
        ? [Range, Drop, j, ElevMil, ElevMoa, Wind, WindMil, WindMoa, Velocity, Energy, Time, Mach]
        : [Range, Drop, ElevMil, ElevMoa, Wind, WindMil, WindMoa, Velocity, Energy, Time, Mach];
}

/// <summary>The Downrange sheet. A point-mass trajectory flown by GMP's own exterior ballistics
/// (Grt.Engine.Exterior: its solver, zeroing, integrator, G1/G7 tables and atmosphere) from the muzzle velocity GMP's
/// engine gives for the open load, at the load's own powder temperature or at a linked range day's, and the bullet's
/// BC from the load. Drop, wind drift, time of flight, energy, Mach and the transonic point, as a table and a printable dope
/// card; the vertical spread at each range from the Monte Carlo of the muzzle velocity. The inputs are kept per load in
/// downrange.json (a side file; each change one step of the sheet's own undo, a box written when it is left). The load is
/// never changed. Every number is a model estimate: no hold advice and no load advice.</summary>
public sealed partial class DownrangeViewModel : ObservableObject
{
    public const string Auto = "", G1 = DownrangeStore.G1, G7 = DownrangeStore.G7, Shape = DownrangeStore.Shape;

    static readonly UnitDef Metre = new(Quantity.Length, "m", 1, 0);
    static readonly UnitDef Yard = new(Quantity.Length, "yd", Grt.Engine.Units.Yard, 0);
    static readonly UnitDef Foot = new(Quantity.Length, "ft", Grt.Engine.Units.Foot, 0);

    SideBook<DownrangeFile>? _book;
    LoadDownrange? _loose;   // the inputs of a load not yet saved, or of a file another program holds: kept in memory only
    UnitSet _units = UnitSet.Metric;

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }

    public DownrangeViewModel()
    {
        UnitDef? Range() => Imperial ? Yard : Metre;
        UnitDef? Drop() => SmallImperial ? UnitCatalog.Inch : UnitCatalog.Millimetre;
        static int Whole(UnitDef? _) => 0;
        static int One(UnitDef? _) => 1;
        Sight = new("Sight", Drop, v => v >= 0 && v <= 1, u => Math.Max(0, (u?.Decimals ?? 1) - 1), r => r.SightHeightM, (r, v) => r.SightHeightM = v);
        Zero = new("Zero", Range, v => v > 0, Whole, r => r.ZeroRangeM, (r, v) => r.ZeroRangeM = v);
        Start = new("Start", Range, v => v >= 0, Whole, r => r.RangeStartM, (r, v) => r.RangeStartM = v);
        Step = new("Step", Range, v => v > 0, Whole, r => r.RangeStepM, (r, v) => r.RangeStepM = v);
        Max = new("Max", Range, v => v >= 0, Whole, r => r.RangeMaxM, (r, v) => r.RangeMaxM = v);
        Temperature = new("Temperature", () => RangeDays.TemperatureUnit(_units), RangeDays.AirOk, One, r => r.TemperatureC, (r, v) => r.TemperatureC = v);
        Pressure = new("Pressure", () => RangeDays.PressureUnit(_units), RangeDays.PressureOk, u => u?.Decimals ?? 1, r => r.PressurePa, (r, v) => r.PressurePa = v);
        Altitude = new("Altitude", () => Imperial ? Foot : Metre, v => v >= -1000 && v <= 20000, Whole, r => r.AltitudeM, (r, v) => r.AltitudeM = v);
        Humidity = new("Humidity", () => null, RangeDays.HumidityOk, Whole, r => r.HumidityPct, (r, v) => r.HumidityPct = v);
        Wind = new("Wind", () => RangeDays.WindUnit(_units), RangeDays.WindOk, One, r => r.WindSpeedMs, (r, v) => r.WindSpeedMs = v);
        Direction = new("Direction", () => null, RangeDays.DirectionOk, Whole, r => r.WindFromDeg, (r, v) => r.WindFromDeg = v) { Clock = () => _boxClock };
        Bc = new("Bc", () => null, v => v > 0 && v <= DownrangeStore.MaxBc, _ => 3, r => r.Bc, (r, v) => r.Bc = v, optional: true);
        Boxes = [Sight, Zero, Start, Step, Max, Temperature, Pressure, Altitude, Humidity, Wind, Direction, Bc];
        foreach (var b in Boxes) b.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DownrangeBox.Text)) OnPropertyChanged(nameof(HasDraft)); };
        DragChoices = [new(Auto), new(G1), new(G7), new(Shape)];
        SpreadInit();
    }

    public DownrangeBox Sight { get; }
    public DownrangeBox Zero { get; }
    public DownrangeBox Start { get; }
    public DownrangeBox Step { get; }
    public DownrangeBox Max { get; }
    public DownrangeBox Temperature { get; }
    public DownrangeBox Pressure { get; }
    public DownrangeBox Altitude { get; }
    public DownrangeBox Humidity { get; }
    public DownrangeBox Wind { get; }
    public DownrangeBox Direction { get; }
    public DownrangeBox Bc { get; }
    public IReadOnlyList<DownrangeBox> Boxes { get; }
    /// <summary>Auto, G1, G7, Shape, and Trued while the load has a trued drag.</summary>
    public System.Collections.ObjectModel.ObservableCollection<DownrangeChoice> DragChoices { get; }
    public System.Collections.ObjectModel.ObservableCollection<DownrangeChoice> DayChoices { get; } = [];

    /// <summary>Ranges and altitude (and air pressure and wind, through RangeDays): the range row.</summary>
    bool Imperial => RangeDays.Imperial(_units);
    /// <summary>Sight height and drop: the length row.</summary>
    bool SmallImperial => UnitRows.LengthImperial(_units);
    public UnitSet Units => _units;

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty] string _loadTitle = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLoadNote))] string _loadNote = "";
    [ObservableProperty] bool _useAltitude;
    [ObservableProperty] bool _hasDays;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDayNote))] string _dayNote = "";
    [ObservableProperty] bool _canTakeDay;
    [ObservableProperty] string _bcNote = "";
    /// <summary>The BC box is read (not with the shape curve chosen: it has no BC).</summary>
    [ObservableProperty] bool _bcUsed = true;
    [ObservableProperty] string _velocityText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasVelocityNote))] string _velocityNote = "";
    [ObservableProperty] bool _hasResult;
    [ObservableProperty] string _summary = "";
    [ObservableProperty] string _transonicText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasResultNote))] string _resultNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSubsonic))] IReadOnlyList<DownrangeLine> _lines = [];
    [ObservableProperty] IReadOnlyList<string> _headers = [];
    /// <summary>The trajectory carries GMP's aerodynamic jump (its own column, after the drop's).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Columns), nameof(ModelNote))] bool _hasJump;
    /// <summary>The trajectory table's columns: 11, and 12 with the aerodynamic jump's.</summary>
    public int Columns => HasJump ? 12 : 11;
    /// <summary>The note under the sheet saying what the trajectory leaves out (the aerodynamic jump is in it when on).</summary>
    public string ModelNote => Loc.T(HasJump ? "Downrange.ModelNoteJump" : "Downrange.ModelNote");

    public bool CanEdit => !ReadOnly;
    /// <summary>A row of the table is below the speed of sound (shaded, with a note saying so).</summary>
    public bool HasSubsonic => Lines.Any(l => l.Subsonic);
    public bool HasFileNote => FileNote.Length > 0;
    public bool HasLoadNote => LoadNote.Length > 0;
    public bool HasDayNote => DayNote.Length > 0;
    public bool HasVelocityNote => VelocityNote.Length > 0;
    public bool HasResultNote => ResultNote.Length > 0;
    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && Boxes.Any(b => b.Text != b.Stored);
    public string File => _book?.File ?? "";
    /// <summary>The data as it is now (tests).</summary>
    public DownrangeFile? Data => _book?.Data;
    /// <summary>The trajectory shown (tests; null: none).</summary>
    public DownrangeResult? Result { get; private set; }
    /// <summary>The muzzle velocity it flies from (tests; null: none).</summary>
    public DownrangeMv? Velocity { get; private set; }

    // ── opening and closing ──────────────────────────────────────────────────────────────────────────────────────

    public void Open(UnitSet units)
    {
        _units = units;
        if (_book == null)
        {
            _book = Store is { } st ? DownrangeStore.Open(st()) : null;
            ReadOnly = _book?.ReadOnly ?? false;
            FileNote = _book?.Notice ?? "";
            if (_book?.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        _loose = null;
        _mvFor = null;
        ClearSpread();
        Relabel();
        Reload(force: true);
        IsOpen = true;
    }

    /// <summary>Closes the sheet; a box that does not read keeps it open, marked (as the other side sheets), unless the write
    /// itself failed. A vertical-spread run going on is cancelled, and its result, should it come, is dropped.</summary>
    [RelayCommand]
    public void Close()
    {
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        _spreadRun?.Cancel();
        IsOpen = false;
    }

    public void Relocalize()
    {
        Relabel();
        if (IsOpen) Reload();
    }

    public void SetUnits(UnitSet units)
    {
        Commit();
        _units = units;
        Relabel();
        if (IsOpen) Reload(force: true);
    }

    void Relabel()
    {
        foreach (var b in Boxes) b.Relabel();
        DragChoices[0].Title = Loc.T("Downrange.DragAuto");
        DragChoices[1].Title = "G1";
        DragChoices[2].Title = "G7";
        DragChoices[3].Title = Loc.T("Downrange.DragShape");
        RelabelTruing();
        SetHeaders();
        OnPropertyChanged(nameof(ModelNote));
        RelabelSpread();
    }

    void SetHeaders()
    {
        Headers =
        [
            Loc.F("Downrange.ColRange", RangeUnit), Loc.F("Downrange.ColDrop", DropUnit), .. HasJump ? [Loc.F("Downrange.ColJump", DropUnit)] : Array.Empty<string>(),
            Loc.T("Downrange.ColElevMil"), Loc.T("Downrange.ColElevMoa"),
            Loc.F("Downrange.ColWind", DropUnit), Loc.T("Downrange.ColWindMil"), Loc.T("Downrange.ColWindMoa"), Loc.F("Downrange.ColVelocity", Whole(SpeedUnit)),
            Loc.F("Downrange.ColEnergy", Whole(EnergyUnit)), Loc.T("Downrange.ColTime"), Loc.T("Downrange.ColMach"),
        ];
    }

    /// <summary>A unit kept on one line in a narrow header: a word joiner (U+2060, not drawn) after its hyphen, so "ft-lb"
    /// wraps whole, never as "ft-" over "lb" (2.0 access, U12, seen in Japanese); and after its slash (<see
    /// cref="Format.Whole(string)"/>).</summary>
    internal static string Whole(string unit) => Format.Whole(unit);

    UnitDef RangeDef => Imperial ? Yard : Metre;
    UnitDef DropDef => SmallImperial ? UnitCatalog.Inch : UnitCatalog.Millimetre;
    int DropDecimals => SmallImperial ? 1 : 0;
    public string RangeUnit => Format.Label(RangeDef);
    public string DropUnit => Format.Label(DropDef);
    public string SpeedUnit => Format.Label(_units.Result(Quantity.Velocity));
    public string EnergyUnit => Format.Label(_units.Result(Quantity.Energy));

    // ── the load's record ────────────────────────────────────────────────────────────────────────────────────────

    LoadLink? Link => CurrentLoad() is { } s ? LoadLinks.For(s) : null;

    /// <summary>The open load's record (not changed here): the loose one, from the file, or none yet.</summary>
    LoadDownrange? Current
    {
        get
        {
            if (CurrentLoad() == null) return null;
            if (_loose != null) return _loose;
            return Link is { } link && _book != null ? DownrangeStore.LoadOf(_book.Data, link) : null;
        }
    }

    /// <summary>What the sheet shows for the open load: its record, or GMP's calculator's defaults in the sheet's units.</summary>
    LoadDownrange Shown => Current ?? DownrangeStore.FromState(DownrangeStore.Defaults(Imperial));

    /// <summary>Writes the boxes that were changed, together (one undo step). False when one does not read (it stays as typed
    /// and marked) or the write failed.</summary>
    public bool Commit()
    {
        var changed = Boxes.Where(b => b.Text != b.Stored).ToList();
        if (changed.Count == 0) return true;
        if (CurrentLoad() == null) { foreach (var b in changed) b.Text = b.Stored; return true; }
        var values = new List<(DownrangeBox Box, double Value)>();
        foreach (var b in changed)
        {
            if (b.Read(b.Text) is not { } v) return false;
            values.Add((b, v));
        }
        return Edit(r => { foreach (var (box, v) in values) box.Set(r, v); });
    }

    bool _writeFailed;

    /// <summary>Changes the open load's record: one undo step in downrange.json, or the loose record of an unsaved load (or
    /// of a file held by another program).</summary>
    bool Edit(Action<LoadDownrange> edit)
    {
        if (CurrentLoad() == null) return false;
        if (ReadOnly || Link is not { } link || _book == null)
        {
            _loose ??= Current is { } stored ? DownrangeStore.Copy(stored) : Shown;
            edit(_loose);
            Reload(force: true);
            return true;
        }
        bool done = _book.Change(f => edit(DownrangeStore.For(f, link, () => DownrangeStore.FromState(DownrangeStore.Defaults(Imperial)))), out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Downrange.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload(force: done);
        return done;
    }

    void Reload(bool force = false)
    {
        var s = CurrentLoad();
        LoadTitle = s == null ? "" : LoadLinks.IdentityOf(s) is var id && id.FileName.Length > 0 ? id.FileName : Loc.T("Downrange.Unsaved");
        LoadNote = s == null ? Loc.T("Downrange.NoLoad") : LoadLinks.For(s) == null ? Loc.T("Downrange.NotSaved") : "";
        var r = Shown;
        var state = DownrangeStore.ToState(r, Imperial);
        Sight.Fill(state.SightHeightM, force);
        Zero.Fill(state.ZeroRangeM, force);
        Start.Fill(state.RangeStartM, force);
        Step.Fill(state.RangeStepM, force);
        Max.Fill(state.RangeMaxM, force);
        Temperature.Fill(state.TemperatureC, force);
        Pressure.Fill(state.PressurePa, force);
        Altitude.Fill(state.AltitudeM, force);
        Humidity.Fill(state.HumidityPct, force);
        Wind.Fill(state.WindSpeedMs, force);
        Direction.Fill(state.WindDirectionDeg, force);
        Bc.Fill(r.Bc, force);
        _quiet = true;
        try { UseAltitude = state.UseAltitude; AeroJump = state.AeroJump; RightHand = state.TwistRightHand; } finally { _quiet = false; }
        foreach (var c in DragChoices) c.On = c.Id == r.Drag;
        ShowDays(s, r);
        CanUndo = _book?.CanUndo == true && Link != null && _loose == null;
        CanRedo = _book?.CanRedo == true && Link != null && _loose == null;
        OnPropertyChanged(nameof(HasDraft));
        Fly(s, r, state);
        ShowScope();
        ShowTruing(s, r);
    }

    // ── GMP's wind clock ──────────────────────────────────────────────────────────────────────────

    /// <summary>The wind direction is typed and shown as a clock (12 = head wind, 3 = from the right) rather than degrees,
    /// as GMP's ballistics window's tick box; app-wide, as GMP keeps it (the shell saves it in the preferences).</summary>
    [ObservableProperty] bool _windClock;
    bool _boxClock;
    /// <summary>The user switched the clock on or off (the shell keeps it).</summary>
    public Action<bool>? ClockChosen { get; set; }

    /// <summary>Sets the clock from the preferences, without writing anything.</summary>
    public void ShowClock(bool clock)
    {
        _quiet = true;
        try { WindClock = clock; } finally { _quiet = false; }
    }

    // switching converts the box, as GMP's: a draft typed in the old way is read that way first and stays a draft (nothing
    // is written, so the switch adds no undo step); the kept degrees never change
    partial void OnWindClockChanged(bool value)
    {
        string typed = Direction.Text;
        bool drafted = typed != Direction.Stored;
        double? draft = drafted ? Direction.Read(typed) : null;
        _boxClock = value;
        Direction.Relabel();
        Direction.Fill(DownrangeStore.ToState(Shown, Imperial).WindDirectionDeg, force: true);
        if (draft is { } d) Direction.Text = Direction.Show(d);
        else if (drafted) Direction.Text = typed;   // what does not read stays as typed, for the user to put right
        OnPropertyChanged(nameof(HasDraft));
        if (!_quiet) ClockChosen?.Invoke(value);
    }

    bool _quiet;
    partial void OnUseAltitudeChanged(bool value)
    {
        if (_quiet || !IsOpen) return;
        Commit();
        Edit(r => r.UseAltitude = value);
    }

    // ── GMP's aerodynamic jump ─────────────────────────────────────────────────────────────

    /// <summary>GMP's calculator's "Aerodynamic jump": the crosswind's vertical shift goes into the drop and elevation. Kept
    /// with the load's record (one undo step); off by default.</summary>
    [ObservableProperty] bool _aeroJump;
    /// <summary>GMP's calculator's "Right-hand twist" (its default); unticked, the rifling turns to the left and the jump
    /// goes the other way.</summary>
    [ObservableProperty] bool _rightHand = true;
    /// <summary>What the jump is worked out from (the load's twist and bullet), or why it is not in the rows.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasJumpNote))] string _jumpNote = "";
    public bool HasJumpNote => JumpNote.Length > 0;

    partial void OnAeroJumpChanged(bool value)
    {
        if (_quiet || !IsOpen) return;
        Commit();
        Edit(r => r.AeroJump = value);
    }

    partial void OnRightHandChanged(bool value)
    {
        if (_quiet || !IsOpen) return;
        Commit();
        Edit(r => r.LeftTwist = !value);
    }

    /// <summary>The note under the switch: the load's twist, bullet diameter and length the jump comes from (the length marked
    /// when it is GMP's estimate), or that the load lacks them; nothing while the jump is off.</summary>
    void ShowJump(BallisticCalcState state, DownrangeSpin? spin)
    {
        if (!state.AeroJump || CurrentLoad() == null) { JumpNote = ""; return; }
        if (spin is not { } p) { JumpNote = Loc.T("Downrange.AeroJumpNeeds"); return; }
        string L(string field, double m) { var u = _units[field, Quantity.Length]; return $"{Format.In(m, u, u.Decimals)} {Format.Label(u)}"; }
        JumpNote = Loc.F(p.LengthEstimated ? "Downrange.AeroJumpFromEstimate" : "Downrange.AeroJumpFrom",
            L("twistlen", p.TwistM), L("Dbul", p.DiameterM), L("glen", p.LengthM));
    }

    // ── the range days linked to the load ────────────────────────────────────────────────────────────────────────

    void ShowDays(LoadSession? s, LoadDownrange r)
    {
        DayChoices.Clear();
        DayChoices.Add(new DownrangeChoice("") { Title = Loc.T("Downrange.OwnTemperature") });
        _days = s != null && LoadLinks.For(s) is { } link ? ReadDays() : null;
        if (_days != null && s != null && LoadLinks.For(s) is { } l0)
        {
            var unit = RangeDays.TemperatureUnit(_units);
            foreach (var d in RangeDays.Ordered(_days))
            {
                if (d.Load is not { } l || RangeDays.PowderTempC(d) is not { } t || !RangeDays.PowderOk(t)) continue;
                if (!BrassLots.PathComparer.Equals(l.Path, l0.Path) && LoadLinks.FingerprintOf(l) != l0.Fingerprint) continue;
                string date = EntryDates.Show(d.Date, Loc.Culture);
                DayChoices.Add(new DownrangeChoice(d.Id, t)
                {
                    Title = Loc.F("Spreads.DayAt", date.Trim().Length > 0 ? date : Loc.T("RangeDay.NoDate"), $"{Format.In(t, unit, 1)} {Format.Label(unit)}"),
                });
            }
        }
        ShowStringDays(s);
        HasDays = DayChoices.Count > 1;
        string day = DayChoices.Any(c => c.Id == r.Day) ? r.Day : "";
        foreach (var c in DayChoices) c.On = c.Id == day;
        var chosen = ChosenDay(day);
        CanTakeDay = chosen != null && CanEdit && CurrentLoad() != null;
        DayNote = r.Day.Length > 0 && day.Length == 0 ? Loc.T("Downrange.DayGone")
            : chosen is { PressureKind: RangeDay.SeaLevel, PressurePa: { } } ? Loc.T("Downrange.SeaLevel") : "";
    }

    RangeDayFile? _days;

    /// <summary>The range days, read as they are on disk (nothing renamed or written); null when there are none.</summary>
    RangeDayFile? ReadDays()
    {
        try { return SideStore.ReadOne(RangeDays.Kind, Store().PathOf(RangeDays.Name)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The powder temperature the muzzle velocity is run at: the chosen day's, or null for the load's own.</summary>
    double? DayTemp => DayChoices.FirstOrDefault(c => c.On && c.Id.Length > 0)?.TempC;

    // ── the trajectory ───────────────────────────────────────────────────────────────────────────────────────────

    (string Key, DownrangeMv Mv)? _mvFor;
    string _flownKey = "";

    static string KeyOf(LoadSession s) => (s.Path ?? "") + "\n" + s.Doc.Snapshot().ToString(SaveOptions.DisableFormatting);

    /// <summary>The drag table and BC the trajectory flies with: the record's table (else the load's: G7 when it has a G7 BC),
    /// and the typed BC, else the load's for the table.</summary>
    internal static (DragKind Kind, double Bc) DragOf(LoadDownrange r, LoadBc load)
    {
        // The trued drag, when it is chosen and kept (else the load's, as Auto)
        if (r.Drag == Trued && r.Trued is { } t) return t.Drag == Shape ? (DragKind.Shape, 0) : (t.Drag == G7 ? DragKind.G7 : DragKind.G1, t.Value);
        if (r.Drag == Shape) return (DragKind.Shape, 0);   // No BC, the bullet's own curve
        var kind = r.Drag == G1 ? DragKind.G1 : r.Drag == G7 ? DragKind.G7 : load.Auto;
        return (kind, r.Bc > 0 ? r.Bc : load.Of(kind));
    }

    /// <summary>The scale on the shape curve's drag: the trued one when a trued shape drag is chosen, else 1.</summary>
    internal static double ScaleOf(LoadDownrange r) => r.Drag == Trued && r.Trued is { Drag: Shape } t ? t.Value : 1.0;

    /// <summary>The trued drag is chosen and kept.</summary>
    static bool TruedOn(LoadDownrange r) => r.Drag == Trued && r.Trued != null;

    void Fly(LoadSession? s, LoadDownrange r, BallisticCalcState state)
    {
        Result = null;
        if (s == null) { ClearResult(""); BcNote = ""; BcUsed = true; VelocityText = VelocityNote = ""; Velocity = null; JumpNote = ""; return; }
        var snapshot = s.Doc.Snapshot();
        var bcs = LoadBc.Of(snapshot);
        var (kind, bc) = DragOf(r, bcs);
        string none = Loc.T("Downrange.NoBcValue");
        string g1 = bcs.G1 > 0 ? Format.Number(bcs.G1, 3) : none, g7 = bcs.G7 > 0 ? Format.Number(bcs.G7, 3) : none;
        BcUsed = kind != DragKind.Shape && !TruedOn(r);
        BcNote = TruedOn(r) ? TruedLine(r.Trued!) : BcUsed ? Loc.F("Downrange.BcOwn", g1, g7) : Loc.T("Downrange.BcShape");
        Bc.Placeholder = BcUsed && bcs.Of(kind) > 0 ? Format.Editable(Format.Number(bcs.Of(kind), 3)) : "";
        // the muzzle velocity: GMP's engine on the load (run once per load and temperature)
        double? dayT = DayTemp;
        string key = KeyOf(s) + "\n" + (dayT?.ToString("R", System.Globalization.CultureInfo.InvariantCulture) ?? "");
        if (_mvFor is not { } mv || mv.Key != key)
        {
            DownrangeMv m;
            try { m = Core.Downrange.MuzzleVelocity(snapshot, s.Settings, dayT); }
            catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("running the load for the downrange sheet", e); m = new(null, double.NaN, dayT, RangeOutcome.NoResult); }
            _mvFor = mv = (key, m);
        }
        Velocity = mv.Mv;
        ShowVelocity(mv.Mv);
        // integrator 13.2 (c): with the aero jump on, the weight, diameter, length and twist rounded as GMP's calculator's
        // boxes hold them, so the numbers on screen are GMP's for the same load and units; with it off the
        // weight is the load's own, as in 13.1 (the results to the last bit, energy included)
        double mass = state.AeroJump ? Core.Downrange.MassKg(snapshot, _units) : Core.Downrange.MassKg(snapshot);
        var spin = state.AeroJump ? Core.Downrange.Spin(snapshot, _units) : null;
        ShowJump(state, spin);
        if (mv.Mv.Velocity is not { } v) { ClearResult(Loc.T("Downrange.NoVelocity")); return; }
        ShapeDrag? shape = null;
        if (kind == DragKind.Shape)
        {
            // The curve from the shape kept for the load's bullet (Library ▸ Model tools ▸ Bullet drag from
            // shape), built as that sheet builds it, flown for the shot's own mass
            if (!(mass > 0)) { ClearResult(Loc.T("Downrange.NoMass")); return; }
            var (curve, problem) = ShapeOf(s.Doc, mass);
            if (curve == null) { ClearResult(problem); return; }
            shape = curve;
            BcNote += ShapeCautions(s.Doc, curve);
        }
        else if (!(bc > 0)) { ClearResult(Loc.F("Downrange.NoBc", kind.ToString())); return; }
        if (!(mass > 0)) { ClearResult(Loc.T("Downrange.NoMass")); return; }
        if (Core.Downrange.Ranges(state) is not { } ranges) { ClearResult(Loc.F("Downrange.BadRows", Format.Number(Core.Downrange.MaxRows, 0))); return; }
        var shot = new DownrangeShot(state, kind, bc, v, mass, spin, shape, ScaleOf(r));
        var result = Core.Downrange.Solve(shot, ranges);
        if (result == null) { ClearResult(Loc.T("Downrange.NoSolution")); return; }
        Result = result;
        ShowResult(result);
        string flown = $"{key}\n{shot}";
        if (flown != _flownKey) { _flownKey = flown; ClearSpread(); }
        SpreadStateChanged();
    }

    /// <summary>The shape curve for the load's bullet, from the shape kept for it in bullets.json, flown for
    /// <paramref name="massKg"/>; else null and what to do about it (no shape kept, or one this bullet can't take).</summary>
    (ShapeDrag? Curve, string Problem) ShapeOf(LoadDocument doc, double massKg)
    {
        if (DragBullet.Of(doc) is not { } bullet || bullet.NoteIn(ReadSide(BulletLots.Kind, BulletLots.Name)) is not { NoseM: not null } note)
            return (null, Loc.T("Downrange.NoShape"));
        if (bullet.Kept(note) is not { } input || ShapeDrag.From(input, massKg) is not { } curve)
            return (null, Loc.T("Downrange.ShapeRefused"));
        return (curve, "");
    }

    /// <summary>The bullet drag sheet's cautions for the shape flown (outside the method's fit, a guessed length),
    /// each after a space; "" when none.</summary>
    static string ShapeCautions(LoadDocument doc, ShapeDrag curve)
    {
        var parts = new List<string>();
        if (curve.Input is { } i)
        {
            if (McDrag.NoseOutsideFit(i)) parts.Add(Loc.T("BulletDrag.NoseOutside"));
            if (McDrag.TailOutsideFit(i)) parts.Add(Loc.T("BulletDrag.TailOutside"));
        }
        if (DragBullet.Of(doc) is { LengthEstimated: true }) parts.Add(Loc.T("BulletDrag.LengthGuessed"));
        return string.Concat(parts.Select(p => " " + p));
    }

    void ShowVelocity(DownrangeMv m)
    {
        var tu = RangeDays.TemperatureUnit(_units);
        string T(double c) => double.IsFinite(c) ? $"{Format.In(c, tu, 1)} {Format.Label(tu)}" : "";
        if (m.Velocity is not { } v)
        {
            VelocityText = "";
            VelocityNote = m.Outcome == RangeOutcome.NoChange ? Loc.T("RangeDay.NoChange") : Loc.T("RangeDay.NoResult");
            return;
        }
        string speed = $"{Format.Velocity(v, _units)} {SpeedUnit}";
        VelocityText = m.DayTempC is { } d && m.Outcome == RangeOutcome.Ran
            ? Loc.F(StringDayOn ? "Weather.DownrangeVelocity" : "Downrange.VelocityDay", speed, T(d), T(m.OwnTempC))
            : Loc.F("Downrange.VelocityOwn", speed, T(m.OwnTempC));
        VelocityNote = m.Outcome == RangeOutcome.NoChange ? Loc.T("Downrange.VelocitySame") : "";
    }

    void ClearResult(string note)
    {
        HasResult = false;
        if (HasJump) { HasJump = false; SetHeaders(); }
        Lines = [];
        Summary = TransonicText = "";
        ResultNote = note;
        _flownKey = "";
        ClearSpread();
        SpreadStateChanged();
    }

    /// <summary>A number as GMP's calculator rounds it for its table, in the user's language: "-0.0" shows as "0.0", and a
    /// negative one carries a real minus sign, U+2212, as <see cref="Format.Signed"/> writes it (2.0 access, U7; the digits
    /// are untouched).</summary>
    internal static string F(double v, int decimals)
    {
        if (Math.Abs(v) < 0.5 * Math.Pow(10, -decimals)) v = 0;
        return Format.Number(v, decimals).Replace('-', '\u2212');
    }

    /// <summary>A shift shown with its direction, as <see cref="F"/> with a plus sign when it rounds above 0 (+ high,
    /// − low).</summary>
    internal static string Plus(double v, int decimals)
    {
        string t = F(v, decimals);
        return v > 0 && Math.Abs(v) >= 0.5 * Math.Pow(10, -decimals) ? "+" + t : t;
    }

    void ShowResult(DownrangeResult result)
    {
        var vu = _units.Result(Quantity.Velocity);
        var eu = _units.Result(Quantity.Energy);
        int vDec = vu.Decimals == 0 ? 0 : 1;
        bool jumps = Core.Downrange.Jumps(result.Shot);
        if (jumps != HasJump) { HasJump = jumps; SetHeaders(); }
        Lines = result.Solution.Rows.Select(row =>
        {
            string range = F(RangeDef.FromBase(row.RangeM), 0), drop = F(DropDef.FromBase(row.DropM), DropDecimals);
            string em = F(row.ElevationMil, 2), eo = F(row.ElevationMoa, 2), wind = F(DropDef.FromBase(row.WindM), DropDecimals);
            string wm = F(row.WindageMil, 2), wo = F(row.WindageMoa, 2), vel = F(vu.FromBase(row.Velocity), vDec), en = F(eu.FromBase(row.EnergyJ), 0);
            string t = F(row.TimeOfFlight, 3), mach = F(row.Mach, 2);
            string spoken = Loc.F("Downrange.RowSpoken", range + " " + RangeUnit, drop + " " + DropUnit, em, eo, wind + " " + DropUnit,
                vel + " " + SpeedUnit, en + " " + EnergyUnit, t);
            string? jump = jumps ? Plus(DropDef.FromBase(row.AeroJumpM), DropDecimals) : null;
            if (jump != null) spoken += " " + Loc.F("Downrange.JumpSpoken", jump + " " + DropUnit);
            return new DownrangeLine(range, drop, em, eo, wind, wm, wo, vel, en, t, mach, !row.Supersonic, spoken, jump);
        }).ToList();
        HasResult = Lines.Count > 0;
        double theta = result.Solution.ZeroAngleRad;
        Summary = Loc.F("Downrange.ZeroAngle", F(Ext.Units.RadToMil(theta), 2), F(Ext.Units.RadToMoa(theta), 2));
        // GMP's calculator's Sg (Miller) and what the jump column is, when the jump is in the rows
        if (jumps && Core.Downrange.Sg(result.Shot) is { } sg)
            Summary += " " + Loc.F("Downrange.Stability", F(sg, 2)) + " " + Loc.T("Downrange.JumpInDrop");
        string At(double m) => $"{F(RangeDef.FromBase(m), 0)} {RangeUnit}";
        var tp = result.Transonic;
        TransonicText = tp.TransonicM is { } a
            ? tp.SubsonicM is { } b ? Loc.F("Downrange.Transonic", At(a), At(b)) : Loc.F("Downrange.TransonicOnly", At(a))
            : Loc.T("Downrange.NoTransonic");
        ResultNote = result.Solution.Rows.Count == 0 ? Loc.T("Downrange.NoRows")
            : result.Solution.Rows.Count < result.Requested ? Loc.F("Downrange.Short", Format.Number(Core.Downrange.MaxTime, 0)) : "";
    }

    // ── commands ─────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    public void ChooseDrag(DownrangeChoice choice)
    {
        if (CurrentLoad() == null) return;
        if (!Commit()) return;
        Edit(r => r.Drag = choice.Id);
    }

    [RelayCommand]
    public void ChooseDay(DownrangeChoice choice)
    {
        if (CurrentLoad() == null) return;
        if (!Commit()) return;
        Edit(r => r.Day = choice.Id);
    }

    /// <summary>Writes the chosen day's air and wind into the boxes (one undo step), as far as the day has them; a sea-level
    /// pressure is left out (it is not what the bullet flies through, and Ogive does not convert it).</summary>
    [RelayCommand]
    public void TakeDay()
    {
        if (!CanTakeDay) return;
        if (!Commit()) return;
        var id = DayChoices.FirstOrDefault(c => c.On && c.Id.Length > 0)?.Id;
        if (id == null || ChosenDay(id) is not { } day) return;
        bool seaLevel = false;
        if (Edit(r => seaLevel = DownrangeStore.TakeDay(r, day)))
            Say?.Invoke(IsStringDay(id) ? Loc.T(seaLevel ? "Weather.DownrangeTookSeaLevel" : "Weather.DownrangeTook")
                : seaLevel ? Loc.T("Downrange.TookDaySeaLevel") : Loc.T("Downrange.TookDay"));
    }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null || Link == null || _loose != null) return;
        Commit();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Downrange.NotWritten"), problem);
        Reload(force: true);
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null || Link == null || _loose != null) return;
        Commit();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Downrange.NotWritten"), problem);
        Reload(force: true);
    }

    [RelayCommand]
    public void ShowFile() { if (_book != null) Reveal.InFolder(_book.File); }
}
