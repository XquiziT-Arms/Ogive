using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;

namespace Ogive.Features.Ladder;

/// <summary>A plain number row for the ladder's range (not a load input).</summary>
public sealed partial class RangeValue(string labelKey, string hintKey, Func<double> get, Action<double> set, Func<double> step, Func<string> unit, Func<int> decimals)
    : ObservableObject, IScrubValue
{
    public string Label => Loc.T(labelKey);
    public string? Hint => Loc.T(hintKey);
    public string Text => get().ToString("F" + decimals(), Loc.Culture);
    public string UnitLabel => unit();
    /// <summary>The largest value a range box takes. A typo of many digits made every ladder step round to the same
    /// number; no real charge, depth or length comes near this in any unit.</summary>
    public const double Largest = 1_000_000;
    public void Nudge(double steps)
    {
        double v = Math.Round((get() + steps * step()) / step()) * step();
        if (!double.IsFinite(v)) return;
        set(Math.Min(v, Largest)); Refresh();
    }
    /// <summary>Told why typed text was not taken (<see cref="Format.NotANumberHint"/>), as the canvas's fields are.</summary>
    public Action<string> Refused { get; set; } = _ => { };
    public bool Commit(string text)
    {
        if (!Format.TryParse(text, out var v)) { if (text.Trim().Length > 0) Refused(Format.NotANumberHint(text)); return false; }
        if (!double.IsFinite(v)) { Refused(Format.NotANumberHint(text)); return false; }
        set(Math.Min(v, Largest)); Refresh(); return true;
    }
    public IDisposable BeginScrub() => Nothing.Instance;
    public void Refresh() => OnPropertyChanged(new PropertyChangedEventArgs(null));
    /// <summary>The input whose unit the box shows, its unit now, and how a click on the unit switches that
    /// input's unit (as in Gordon's). Without them the unit is plain text.</summary>
    public Func<FieldDef>? UnitField { get; set; }
    public Func<UnitDef>? CurrentUnit { get; set; }
    public Action<FieldDef>? SwitchUnitTo { get; set; }
    public bool UnitSwitches => SwitchUnitTo != null && CurrentUnit != null && UnitField?.Invoke() is { Quantity: { } q } && UnitRows.Switchable(q);
    public string NextUnitLabel => CurrentUnit is { } u ? Format.Label(UnitCatalog.Next(u())) : "";
    public void SwitchUnit() { if (UnitSwitches) SwitchUnitTo!(UnitField!()); }
    sealed class Nothing : IDisposable { public static readonly Nothing Instance = new(); public void Dispose() { } }
}

public sealed record LadderRow(int Index, string Charge, string Velocity, string Pressure, string Percent, string Fill,
    string Tone, string Icon, bool IsLoad, bool Valid)
{
    /// <summary>The row in words, with its units and status, for a screen reader.</summary>
    public string Spoken { get; init; } = "";
    /// <summary>The same step in the model of Gordon's Reloading Tool (GMP's ladder compares every step):
    /// velocity, peak pressure and share of the limit, shown under the row; empty when the step was not compared.</summary>
    public string GordonVelocity { get; init; } = "";
    public string GordonPressure { get; init; } = "";
    public string GordonPercent { get; init; } = "";
    public bool HasGordon => GordonVelocity.Length > 0;
    /// <summary>The rest of GMP's ladder row (Grt.App ResultView.Ladder): muzzle energy ("0") and
    /// powder burnt ("0.0 %"), in the table beside the load ratio (<see cref="Fill"/>, "0.0 %").</summary>
    public string Energy { get; init; } = "–";
    public string Burnt { get; init; } = "–";
    /// <summary>A list row with no name of its own is read by its ToString(): the words, never a record dump.</summary>
    public override string ToString() => Spoken;
}

/// <summary>The ladder: the load run at a row of charges (each one GMP's own ladder step), seating depths or barrel
/// lengths. Pick a step to make it the load; copy or export the table.</summary>
/// <summary>A ladder step as it was when the user asked for it: applying it later sets this value and no other.</summary>
public sealed record LadderStep(LadderSweep Sweep, LoadSession Session, int Index, double Value, bool OverLimit);

public sealed partial class LadderViewModel : ObservableObject
{
    LoadSession? _session;
    UnitSet _units = UnitSet.Imperial;
    LadderSweep? _sweep;
    long _run;
    CancellationTokenSource? _running;
    /// <summary>How a finished run gets back to the UI thread, and the run itself (tests wait on it).</summary>
    Action<Action> _post = UiJobs.Post;
    public Action<Action> Post { get => _post; set { _post = value; TwoWay.Post = value; } }

    /// <summary>The ladder over two inputs at once (charge across, seating depth or overall length down).</summary>
    public LadderGridViewModel TwoWay { get; } = new() { Shown = false };
    /// <summary>True: the page shows the two-input ladder in place of the one-input one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OneInput), nameof(Title))]
    bool _twoInputs;
    public bool OneInput => !TwoInputs;
    [RelayCommand] void OneInputMode() => TwoInputs = false;
    [RelayCommand] void TwoInputsMode() => TwoInputs = true;
    partial void OnTwoInputsChanged(bool value)
    {
        TwoWay.Shown = value;
        if (!value) TwoWay.Stop();
        Refresh();
    }
    public Task Running { get; private set; } = Task.CompletedTask;

    /// <summary>Stops the run that is going: its sweep is abandoned at the next step and never shown.</summary>
    void Abandon()
    {
        _running?.Cancel();
        _running = null;
        ++_run;
        Busy = false;
    }
    double _from, _to, _step;   // display unit of what the ladder steps through
    bool _rangeIsMine;
    // the load's inputs changed since the ladder on screen was run: its steps are for the load as it was
    bool _stale;
    Grt.Engine.Settings? _sweepSettings;

    void OnInputsChanged(string section, string name) => _stale = true;
    /// <summary>The ladder on screen is still the one for the load as it is now, with the model it is run with.</summary>
    bool Current(LoadSession s) => !_stale && ReferenceEquals(_sweepSettings, s.Settings);

    /// <summary>A range with no steps: the old ladder goes, with any run still working on it, and the reason shows.</summary>
    void ClearForNoSteps()
    {
        Abandon();
        _sweep = null;
        Rows.Clear();
        HasRows = false;
        Chart = LadderChartModel.Empty;
        HasNodes = false;
        Select(-1);
        CountText = Loc.T("Ladder.NoSteps");
    }
    readonly Dictionary<LadderAxis, (double From, double To, double Step, string Unit)> _kept = [];

    public LadderViewModel()
    {
        From = new("Ladder.From", "Ladder.WhereTheLadderStarts", () => _from, v => { _from = Math.Max(0, v); Changed(); }, () => Grid, () => UnitLabel, () => Decimals);
        To = new("Ladder.To", "Ladder.WhereTheLadderEnds", () => _to, v => { _to = Math.Max(0, v); Changed(); }, () => Grid, () => UnitLabel, () => Decimals);
        Step = new("Ladder.Step", "Ladder.TheGapFromOneStep", () => _step, v => { _step = Math.Max(Grid, v); Changed(); }, () => Grid, () => UnitLabel, () => Decimals);
        foreach (var range in new[] { From, To, Step })
        {
            range.Refused = t => Say(t);
            range.UnitField = () => Field;
            range.CurrentUnit = () => Unit;
        }
    }

    /// <summary>A click on a range box's unit switches the unit of the input the ladder steps (the shell keeps
    /// it as that field's own unit), for the two-input grid too.</summary>
    public Action<FieldDef>? SwitchUnit
    {
        get => _switchUnit;
        set { _switchUnit = value; foreach (var r in new[] { From, To, Step }) r.SwitchUnitTo = value; TwoWay.SwitchUnit = value; }
    }
    Action<FieldDef>? _switchUnit;

    public RangeValue From { get; }
    public RangeValue To { get; }
    public RangeValue Step { get; }
    public ObservableCollection<LadderRow> Rows { get; } = [];

    /// <summary>What the ladder steps through. Each keeps its own range while the load stays open.</summary>
    [ObservableProperty] LadderAxis _axis = LadderAxis.Charge;
    [ObservableProperty] string _footText = BaseFoot;
    [ObservableProperty] LadderChartModel _chart = LadderChartModel.Empty;
    [ObservableProperty] int _selected = -1;
    [ObservableProperty] bool _hasSelection;
    [ObservableProperty] bool _hasRows;
    [ObservableProperty] bool _busy;
    [ObservableProperty] bool _hasLoad;
    [ObservableProperty] string _selectedTitle = Loc.T("Ladder.PickAStep");
    [ObservableProperty] string _selectedDetail = Loc.T("Ladder.PointAtTheChartOr");
    /// <summary>How many steps stay under the limit, and between which two the simulation crosses it: said as
    /// information about the ladder, never as a step to go to.</summary>
    [ObservableProperty] string _underTitle = "–";
    [ObservableProperty] string _underDetail = "";
    /// <summary>The selected step against the limit, as an icon and words.</summary>
    [ObservableProperty] string _selectedStatus = "";
    [ObservableProperty] string _selectedIcon = "info";
    [ObservableProperty] string _selectedTone = "muted";
    /// <summary>True when the selected step is at or over the limit: applying it asks first.</summary>
    [ObservableProperty] bool _selectedOverLimit;
    [ObservableProperty] string _gainTitle = "–";
    [ObservableProperty] string _gainDetail = "";
    [ObservableProperty] string _countText = "";
    /// <summary>GMP's note on a saved ladder it marks as wrong (Err_laddermc); its steps still run, as in GMP.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSavedNote))] string _savedNote = "";
    public bool HasSavedNote => SavedNote.Length > 0;
    [ObservableProperty] string _velocityLegend = "";
    [ObservableProperty] string _pressureLegend = "";

    /// <summary>The shell shows a short message.</summary>
    Action<string> _say = _ => { };
    public Action<string> Say { get => _say; set { _say = value; TwoWay.Say = value; } }

    static string BaseFoot => Loc.T("Ladder.EachStepIsASimulation");

    public bool ByCharge => Axis == LadderAxis.Charge;
    public bool BySeating => Axis == LadderAxis.SeatingDepth;
    public bool ByBarrel => Axis == LadderAxis.BarrelLength;
    public string Title => TwoInputs ? TwoWay.Title : LadderExport.Title(Axis);
    /// <summary>The question in front of applying a step that is at or over the limit.</summary>
    public (string Title, string Text) OverLimitQuestion(LadderStep step) =>
        (Loc.T("Ladder.OverLimitTitle"), Loc.F("Ladder.OverLimitText", Shown(step.Value), UnitLabel, Format.OfLimit(step.Sweep.Points[step.Index].Sim.PressureRatio)));
    public (string Title, string Text) OverLimitQuestion() => Picked() is { } step ? OverLimitQuestion(step) : ("", "");
    public string AxisHeader => Axis switch { LadderAxis.SeatingDepth => Loc.T("Ladder.DepthCaps"), LadderAxis.BarrelLength => Loc.T("Ladder.BarrelCaps"), _ => Loc.T("Ladder.ChargeCaps") };
    public string LoadDotTip => Axis switch { LadderAxis.SeatingDepth => Loc.T("Ladder.TheLoadsSeatingDepth"), LadderAxis.BarrelLength => Loc.T("Ladder.TheLoadsBarrelLength"), _ => Loc.T("Ladder.TheLoadsCharge") };
    /// <summary>The ladder as it stands, for the table's copy and export; null before the first run.</summary>
    public LadderSweep? Sweep => _sweep;
    /// <summary>True when the range stepped through was set by the user, not Ogive's default one (the Test plan sheet
    /// starts a new plan from a chosen ladder only).</summary>
    public bool RangeIsMine => _rangeIsMine;
    public UnitSet Units => _units;

    [RelayCommand] void ByChargeAxis() => Axis = LadderAxis.Charge;
    [RelayCommand] void BySeatingAxis() => Axis = LadderAxis.SeatingDepth;
    [RelayCommand] void ByBarrelAxis() => Axis = LadderAxis.BarrelLength;

    partial void OnAxisChanging(LadderAxis value)
    {
        if (_rangeIsMine) _kept[Axis] = (_from, _to, _step, Unit.Symbol);
    }

    partial void OnAxisChanged(LadderAxis value)
    {
        OnPropertyChanged(string.Empty);
        _sweep = null;
        Rows.Clear();
        HasRows = false;
        Chart = LadderChartModel.Empty;
        Selected = -1;
        Select(-1);
        // a kept range stands only while its axis is still in the units it was set in
        _rangeIsMine = _kept.TryGetValue(value, out var kept) && Unit.Symbol == kept.Unit;
        if (_rangeIsMine) { (_from, _to, _step) = (kept.From, kept.To, kept.Step); RefreshRange(); }
        else { _kept.Remove(value); DefaultRange(); }
        Refresh();
    }

    FieldDef Field => LadderSweep.Field(Axis);
    UnitDef Unit => LadderExport.AxisUnit(Axis, _units);
    string UnitLabel => Format.Label(Unit);
    bool Grains => Unit.Symbol == "grain";
    bool Inches => Unit.Symbol == "in";
    /// <summary>The smallest step of a range value, and the decimals it is shown with.</summary>
    double Grid => Axis switch
    {
        LadderAxis.SeatingDepth => Inches ? 0.005 : 0.05,
        LadderAxis.BarrelLength => Inches ? 0.5 : 5,
        _ => Grains ? 0.1 : 0.01,
    };
    int Decimals => Axis switch
    {
        LadderAxis.SeatingDepth => Inches ? 3 : 2,
        LadderAxis.BarrelLength => Inches ? 1 : 0,
        _ => Grains ? 1 : 2,
    };
    string Shown(double value) => Axis == LadderAxis.Charge ? Format.Charge(value, _units) : Format.In(value, Unit, Decimals);
    double LoadValue => _session is { } s ? Unit.FromBase(s.GetBase(Field)) : 0;

    /// <summary>Another load (another tab) takes the ladder. A sweep still running for the load before is cancelled
    /// and can never land here: its result belongs to that load, and applying a step of it would write this one.</summary>
    public void Attach(LoadSession? session, UnitSet units)
    {
        Abandon();
        if (_session != null) _session.InputsChanged -= OnInputsChanged;
        _session = session;
        if (session != null) session.InputsChanged += OnInputsChanged;
        _stale = false;
        _units = units;
        _sweep = null;
        _rangeIsMine = false;
        _kept.Clear();
        HasLoad = session != null;
        Rows.Clear();
        HasRows = false;
        Chart = LadderChartModel.Empty;
        Selected = -1;
        DefaultRange();
        TwoWay.Attach(session, units);
    }

    /// <summary>The barrel-time choice of half nodes (the canvas's, kept in the prefs), as GMP's barrel-time window
    /// passes its own to <c>Obt.Nodes</c> alone: the node marks and the picked step's nearest node follow it; the
    /// engine never sees it, so the steps are not run again.</summary>
    public bool HalfNodes
    {
        get => _halfNodes;
        set
        {
            if (_halfNodes == value) return;
            _halfNodes = value;
            if (_sweep != null) Show(_sweep);
        }
    }
    bool _halfNodes = true;

    /// <summary>The language changed: the table and its notes are made again in it.</summary>
    public void Relocalize()
    {
        RefreshRange();
        if (_sweep != null) Show(_sweep);
        TwoWay.Relocalize();
        OnPropertyChanged(new PropertyChangedEventArgs(string.Empty));
    }

    public void SetUnits(UnitSet units)
    {
        var old = Unit;
        _units = units;
        double Convert(double v) => Math.Round(Unit.FromBase(old.ToBase(v)) / Grid) * Grid;
        // a unit of something else (pressure, say) leaves the range as typed
        if (Unit.Symbol != old.Symbol)
            (_from, _to, _step) = (Convert(_from), Convert(_to), Math.Max(Grid, Convert(_step)));
        RefreshRange();
        if (_sweep != null) Show(_sweep);
        TwoWay.SetUnits(units);
    }

    /// <summary>A range around the load's own value. Charge: the load's own saved ladder when it has one (GMP's
    /// steps, <see cref="LadderSweep.SavedCharges"/>), else about 8 % under to 5 % over, in steps of 0.3 gr
    /// (0.02 g). Seating depth: 0.050 in (1.25 mm) either side in steps of 0.010 in (0.25 mm). Barrel length: 4 in
    /// (100 mm) either side in steps of 1 in (25 mm).</summary>
    void DefaultRange()
    {
        double c = LoadValue;
        if (!(c > 0)) return;
        if (Axis == LadderAxis.Charge && _session is { } s && ShowSaved(LadderSweep.SavedCharges(s.Doc.Snapshot()))) return;
        switch (Axis)
        {
            case LadderAxis.SeatingDepth:
                _step = Inches ? 0.01 : 0.25;
                _from = Math.Max(_step, Math.Round((c - 5 * _step) / _step) * _step);
                _to = Math.Round((c + 5 * _step) / _step) * _step;
                break;
            case LadderAxis.BarrelLength:
                _step = Inches ? 1 : 25;
                _from = Math.Max(_step, Math.Round((c - 4 * _step) / _step) * _step);
                _to = Math.Round((c + 4 * _step) / _step) * _step;
                break;
            default:
                _step = Grains ? (c < 15 ? 0.1 : c < 30 ? 0.2 : 0.3) : (c < 1 ? 0.01 : 0.02);
                _from = Math.Round(c * 0.92 / _step) * _step;
                _to = Math.Round(c * 1.05 / _step) * _step;
                break;
        }
        RefreshRange();
    }

    void RefreshRange() { From.Refresh(); To.Refresh(); Step.Refresh(); }

    /// <summary>The range boxes show the load's saved ladder: from its lowest step to the load's charge, the step the
    /// gap between the top two. False when there is none. The boxes hold the values on their grid, as they show them, so
    /// a nudge after the saved ladder starts from what the user sees; the saved steps themselves
    /// run as GMP saved them.</summary>
    bool ShowSaved(IReadOnlyList<double>? saved)
    {
        if (saved is not { Count: >= 2 }) return false;
        // outward, so the range still holds every saved step and the load's own charge at its top
        double from = Math.Floor(Unit.FromBase(saved[0]) / Grid + 1e-9) * Grid, to = Math.Ceiling(Unit.FromBase(saved[^1]) / Grid - 1e-9) * Grid;
        (_from, _to, _step) = (from, to, Math.Max(Grid, Math.Round(Unit.FromBase(saved[^1] - saved[^2]) / Grid) * Grid));
        RefreshRange();
        return true;
    }

    // the ladder on screen came from the load's saved ladder
    bool _planSaved;

    /// <summary>The values (base unit) the next run steps through, the load's own value among them; null when the
    /// range has no steps. A charge ladder whose range the user has not changed runs the load's own saved ladder when
    /// it has one, GMP's steps exactly (U5); every other range gets the load's own value as a step of its own (U4).</summary>
    IReadOnlyList<double>? Plan(System.Xml.Linq.XDocument snapshot, out bool saved)
    {
        saved = false;
        if (Axis == LadderAxis.Charge && !_rangeIsMine && LadderSweep.SavedCharges(snapshot) is { } kept && ShowSaved(kept))
        {
            saved = _planSaved = true;
            return kept;
        }
        double c = LoadValue;
        if (!_rangeIsMine && c > 0 && (_planSaved || c < _from || c > _to || _to <= _from)) DefaultRange();
        _planSaved = false;
        if (!(_to > _from) || !(_step > 0)) return null;
        int count = Math.Clamp((int)Math.Floor((_to - _from) / _step + 1e-6) + 1, 2, 61);
        var grid = LadderSweep.Charges(Unit.ToBase(_from), Unit.ToBase(_from + (count - 1) * _step), count);
        return LadderSweep.WithLoad(grid, LadderSweep.OwnValue(snapshot, Axis), Unit.ToBase(_from), Unit.ToBase(_to));
    }

    void Changed() { _rangeIsMine = true; Refresh(); }

    /// <summary>Runs the ladder again for the load as it is (off the UI thread; the newest run wins).</summary>
    public void Refresh()
    {
        if (TwoInputs) { TwoWay.Refresh(); return; }
        if (_session is not { } s) return;
        var snapshot = s.Doc.Snapshot();
        if (Plan(snapshot, out bool saved) is not { } values) { ClearForNoSteps(); return; }
        var settings = s.Settings;
        (_stale, _sweepSettings) = (false, settings);
        var axis = Axis;
        Abandon();
        var cancel = _running = new CancellationTokenSource();
        var token = cancel.Token;
        long run = _run;
        Busy = true;
        Running = Task.Run(() =>
        {
            LadderSweep? sweep = null;
            try { sweep = LadderSweep.Run(axis, snapshot, settings, values, token, compare: true) with { Saved = saved }; }
            catch (OperationCanceledException) { return; }
            catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Trace.TraceError($"Ogive ladder failed: {e}"); }
            Post(() =>
            {
                if (run != _run || token.IsCancellationRequested || !ReferenceEquals(s, _session)) return;
                _running = null;
                Busy = false;
                if (sweep != null) Show(sweep);
            });
        });
    }

    /// <summary>Runs the ladder now, on this thread (first paint, screenshots).</summary>
    public void RefreshNow()
    {
        if (TwoInputs) { TwoWay.RefreshNow(); return; }
        if (_session is not { } s) return;
        var snapshot = s.Doc.Snapshot();
        if (Plan(snapshot, out bool saved) is not { } values) { ClearForNoSteps(); return; }
        Abandon();
        (_stale, _sweepSettings) = (false, s.Settings);
        Show(LadderSweep.Run(Axis, snapshot, s.Settings, values, compare: true) with { Saved = saved });
    }

    /// <summary>The load's measured charges (every measurement tab), for the chart over the velocity line.</summary>
    [ObservableProperty] bool _hasMeasured;
    public string MeasuredLegend => Loc.T("ChronoSim.Measured");
    /// <summary>The ladder passes at least one barrel-time node (marked on the chart).</summary>
    [ObservableProperty] bool _hasNodes;
    /// <summary>The selected step's nearest barrel-time node and how far it is from it, GMP's way.</summary>
    [ObservableProperty] string _selectedNode = "";
    /// <summary>The selected step in the model of Gordon's Reloading Tool, when the ladder was compared.</summary>
    [ObservableProperty] string _selectedGordon = "";

    static IReadOnlyList<MeasuredPoint> MeasuredPoints(LoadSession s, UnitDef charge, UnitDef velocity) =>
        Measurements.Sheets(s.Doc).SelectMany(t => t.Charges)
            .Select(c => (c, m: Measurements.Summary(c)))
            .Where(x => x.c.MassKg > 0 && x.m.VelocityMs != null)
            .Select(x => new MeasuredPoint(charge.FromBase(x.c.MassKg), velocity.FromBase(x.m.VelocityMs!.Value), x.m.SdMs is { } sd ? sd / velocity.Factor : null))
            .ToList();

    void Show(LadderSweep sweep)
    {
        // the step picked before is found again by its value: the rows move when the load's own step comes or goes
        double? keepValue = _sweep is { } before && before.Axis == sweep.Axis && Selected >= 0 && Selected < before.Points.Count
            ? before.Points[Selected].Value : null;
        _sweep = sweep;
        var vu = _units.Result(Quantity.Velocity);
        var pu = _units.Result(Quantity.Pressure);
        var eu = _units.Result(Quantity.Energy);
        if (sweep.Axis != Axis) return;
        double loadKg = _session?.GetBase(Field) ?? sweep.LoadValue;
        bool pinned = sweep.Axis != LadderAxis.Charge && sweep.Points.Any(p => p.Sim.Bnp1);
        bool compared = sweep.Points.Any(p => p.Gordon != null);
        FootText = string.Join(" ", new[] { BaseFoot, pinned ? Loc.T("Ladder.Bnp1Foot") : "", compared ? Loc.T("Ladder.GordonFoot") : "" }.Where(t => t.Length > 0));
        Chart = new(sweep.Points.Select(p => new LadderChartPoint(Unit.FromBase(p.Value), vu.FromBase(p.VelocityMs), pu.FromBase(p.PressureBar), p.Valid)).ToList(),
            UnitLabel, Format.Label(vu), Format.Label(pu))
        {
            PressureLimit = sweep.MaxAllowedBar > 0 ? pu.FromBase(sweep.MaxAllowedBar) : null,
            ShotStart = sweep.Points.FirstOrDefault(p => p.Valid)?.Sim.ShotStartBar is > 0 and var ip ? pu.FromBase(ip) : null,
            LimitCharge = sweep.LimitChargeKg is { } l ? Unit.FromBase(l) : sweep.StartsAbove(1) ? Unit.FromBase(sweep.Points[0].Value) : null,
            LoadCharge = Unit.FromBase(loadKg), ChargeDecimals = Decimals, AxisName = LadderExport.AxisName(Axis),
            Measured = sweep.Axis == LadderAxis.Charge && _session is { } s ? MeasuredPoints(s, Unit, vu) : [],
            Nodes = LadderNodes.Of(sweep, HalfNodes).Select(n => new LadderChartNode(Unit.FromBase(n.Value), n.Name, n.Level)).ToList(),
        };
        HasMeasured = Chart.Measured.Count > 0;
        HasNodes = Chart.Nodes.Count > 0;
        VelocityLegend = Loc.F("Ladder.MuzzleVelocityChart", Format.Label(vu));
        PressureLegend = Loc.F("Ladder.PeakPressureChart", Format.Label(pu));
        Rows.Clear();
        int loadIndex = sweep.LoadIndex;
        for (int i = 0; i < sweep.Points.Count; i++)
        {
            var p = sweep.Points[i];
            var (status, icon, tone) = Status.Of(p.Sim);
            bool isLoad = i == loadIndex;
            var spoken = new List<string> { Shown(p.Value) + " " + UnitLabel };
            if (p.Valid)
            {
                spoken.Add(Format.MuzzleVelocity(p.VelocityMs, _units) + " " + Format.Label(vu));
                spoken.Add(Format.Pressure(p.PressureBar, _units) + " " + Format.Label(pu));
                if (sweep.MaxAllowedBar > 0) spoken.Add(Loc.F("Canvas.PercentOfLimit", Format.OfLimit(p.Sim.PressureRatio)));
                spoken.Add(Loc.F("Canvas.Spoken.Fill", Format.Percent(p.Sim.Result.LoadRatio, 1)));
                spoken.Add(Format.Energy(p.Sim.Result.MuzzleEnergy, _units) + " " + Format.Label(eu));
                spoken.Add(Loc.F("Canvas.Spoken.Burnt", Format.Percent(p.Sim.Result.z, 1)));
            }
            spoken.Add(status);
            if (isLoad) spoken.Add(Loc.T("Ladder.TheLoadAsItIs"));
            var g = p.Valid ? p.Gordon : null;
            if (g != null)
                spoken.Add(Loc.F("Ladder.GordonRowSpoken", Format.MuzzleVelocity(g.Result.MuzzleVelocity, _units), Format.Label(vu),
                    Format.Pressure(g.Result.MaxPressure, _units), Format.Label(pu)));
            Rows.Add(new(i, Shown(p.Value), p.Valid ? Format.MuzzleVelocity(p.VelocityMs, _units) : "–",
                p.Valid ? Format.Pressure(p.PressureBar, _units) : "–",
                p.Valid && sweep.MaxAllowedBar > 0 ? Loc.F("Common.Percent", Format.OfLimit(p.Sim.PressureRatio)) : "–",
                p.Valid ? Loc.F("Common.Percent", Format.Percent(p.Sim.Result.LoadRatio, 1)) : "–", p.Valid ? tone : "muted", p.Valid ? icon : "info",
                isLoad, p.Valid)
            {
                Spoken = string.Join(", ", spoken),
                Energy = p.Valid ? Format.Energy(p.Sim.Result.MuzzleEnergy, _units) : "–",
                Burnt = p.Valid ? Loc.F("Common.Percent", Format.Percent(p.Sim.Result.z, 1)) : "–",
                GordonVelocity = g != null ? Format.MuzzleVelocity(g.Result.MuzzleVelocity, _units) : "",
                GordonPressure = g != null ? Format.Pressure(g.Result.MaxPressure, _units) : "",
                GordonPercent = g != null && sweep.MaxAllowedBar > 0 ? Loc.F("Common.Percent", Format.OfLimit(g.PressureRatio)) : g != null ? "–" : "",
            });
        }
        CountText = Loc.F(sweep.Saved ? "Ladder.SavedStepCount" : "Ladder.StepCount", sweep.Points.Count);
        SavedNote = sweep.Saved && _session is { } ls && LadderSweep.SavedLadderWrong(ls.Doc.Snapshot()) ? Loc.T("Ladder.SavedLadderWrong") : "";
        HasRows = Rows.Count > 0;

        // how much of the ladder is under the limit, and where the simulation crosses it
        var ran = sweep.Points.Where(p => p.Valid).ToList();
        int under = ran.Count(p => p.PressureBar < sweep.MaxAllowedBar);
        if (sweep.MaxAllowedBar <= 0) (UnderTitle, UnderDetail) = (Loc.T("Ladder.NoLimit"), Loc.T("Ladder.ThisCartridgeHasNoPressure"));
        else
        {
            UnderTitle = Loc.F("Ladder.CountOf", under, ran.Count);
            // a step that did not run is neither under nor over: it is stepped over when the crossing is looked for,
            // and "no step reaches the limit" is only said when every step that ran is under it
            UnderDetail = under == 0 ? Loc.T("Ladder.EveryStepOfThisLadder")
                : under == ran.Count ? Loc.T("Ladder.NoStepReachesTheLimit")
                : Loc.F("Ladder.StepsOverTheLimit", ran.Count - under);
            for (int i = 1; i < sweep.Points.Count && under > 0 && under < ran.Count; i++)
            {
                var (a, b) = (sweep.Points[i - 1], sweep.Points[i]);
                if (!a.Valid || !b.Valid || a.PressureBar < sweep.MaxAllowedBar == b.PressureBar < sweep.MaxAllowedBar) continue;
                UnderDetail = Loc.F("Ladder.CrossesBetween", Shown(a.Value), Shown(b.Value), UnitLabel);
                break;
            }
        }
        var valid = sweep.Points.Where(p => p.Valid).ToList();
        if (valid.Count >= 2)
        {
            double perUnit = (vu.FromBase(valid[^1].VelocityMs) - vu.FromBase(valid[0].VelocityMs))
                / (Unit.FromBase(valid[^1].Value) - Unit.FromBase(valid[0].Value));
            // the stretch the gain is quoted for: a tenth of a grain, ten thousandths of seating, an inch of barrel
            (double span, string spanText) = Axis switch
            {
                LadderAxis.SeatingDepth => Inches ? (0.01, "0.000") : (0.1, "0.0"),
                LadderAxis.BarrelLength => Inches ? (1.0, "0") : (10.0, "0"),
                _ => Grains ? (0.1, "0.0") : (0.01, "0.00"),
            };
            spanText = span.ToString(spanText, Loc.Culture);
            double per = perUnit * span;
            GainTitle = $"{per.ToString("+0.0;−0.0;0.0", Loc.Culture)} {Format.Label(vu)}";
            GainDetail = Axis switch
            {
                LadderAxis.SeatingDepth => Loc.F("Ladder.PerDeeper", spanText, UnitLabel),
                LadderAxis.BarrelLength => Loc.F("Ladder.PerBarrel", spanText, UnitLabel),
                _ => Loc.F("Ladder.PerCharge", spanText, UnitLabel),
            };
        }
        else (GainTitle, GainDetail) = ("–", "");
        // nothing is picked for the user but the load's own step: the ladder never points at a step to go to
        int keep = keepValue is { } kv ? sweep.Points.ToList().FindIndex(p => p.Value == kv) : -1;
        Select(keep >= 0 ? keep : Rows.FirstOrDefault(r => r.IsLoad && r.Valid)?.Index ?? -1);
    }

    public void Select(int index)
    {
        Selected = index;
        HasSelection = _sweep != null && index >= 0 && index < _sweep.Points.Count && _sweep.Points[index].Valid;
        if (!HasSelection)
        {
            SelectedTitle = Loc.T("Ladder.PickAStep");
            SelectedDetail = Loc.T("Ladder.PointAtTheChartOr");
            (SelectedStatus, SelectedIcon, SelectedTone, SelectedOverLimit) = ("", "info", "muted", false);
            SelectedNode = "";
            SelectedGordon = "";
            return;
        }
        var level = _sweep!.Points[index].Sim.Level;
        SelectedOverLimit = level == PressureLevel.Over;
        (SelectedStatus, SelectedIcon, SelectedTone) = Status.Of(_sweep.Points[index].Sim);
        var row = Rows[index];
        var vu = Format.Label(_units.Result(Quantity.Velocity));
        var pu = Format.Label(_units.Result(Quantity.Pressure));
        SelectedTitle = $"{row.Charge} {UnitLabel}";
        SelectedDetail = Loc.F("Ladder.StepSpoken", row.Velocity, vu, row.Pressure, pu, row.Percent, row.Fill);
        var sim = _sweep.Points[index].Sim;
        // GMP's compare rows for the step: the other model's peak pressure, muzzle velocity and powder burnt
        SelectedGordon = sim.Gordon is { } g
            ? Loc.F("Ladder.GordonDetail", Format.Pressure(g.Result.MaxPressure, _units), pu, Format.MuzzleVelocity(g.Result.MuzzleVelocity, _units), vu,
                Loc.F("Common.Percent", Format.Percent(g.Result.z, 1)))
            : "";
        SelectedNode = BarrelTiming.Of(sim, HalfNodes) is { Nearest: { } near, ShotStartTooHigh: false } ? Loc.F("Ladder.NearestNode", near.Name, Loc.F("Common.Percent", Format.Signed((near.Node.Deviation * 100).ToString("+0.00;-0.00;+0.00", Loc.Culture)))) : "";
    }

    /// <summary>Makes the selected step the load's charge, seating depth or barrel length.
    /// A step at or over the limit is only applied when the user was asked and said so.</summary>
    public bool ApplySelected(bool overLimitConfirmed = false) => Picked() is { } step && Apply(step, overLimitConfirmed);

    /// <summary>The selected step as it stands now: its value, and the ladder and load it belongs to.</summary>
    public LadderStep? Picked() =>
        HasSelection && _session is { } s && Current(s) && _sweep is { } sweep && sweep.Axis == Axis && Selected >= 0 && Selected < sweep.Points.Count
            ? new(sweep, s, Selected, sweep.Points[Selected].Value, sweep.Points[Selected].Sim.Level == PressureLevel.Over) : null;

    /// <summary>Applies a step taken down earlier (before a question was asked). When the ladder was run again or
    /// another load came to the front since, nothing is applied and the user is told to look again.</summary>
    public bool Apply(LadderStep step, bool overLimitConfirmed = false)
    {
        bool over = step.OverLimit || !step.Sweep.Points[step.Index].Valid || step.Sweep.Points[step.Index].Sim.Level == PressureLevel.Over;
        if (over && !overLimitConfirmed) return false;
        if (_session is not { } s || !ReferenceEquals(s, step.Session) || !ReferenceEquals(_sweep, step.Sweep) || step.Sweep.Axis != Axis || !Current(s))
        {
            Say(Loc.T("Ladder.TheLadderChanged"));
            return false;
        }
        // a step of a saved GMP ladder goes in as GMP's own step charge; Ogive's own steps lose their float noise
        s.SetBase(Field, step.Sweep.Saved ? step.Value : Unit.ToBase(Math.Round(Unit.FromBase(step.Value), 4)));
        Say(Loc.F("Ladder.SetTo", LadderExport.AxisName(Axis), Shown(step.Value), UnitLabel));
        return true;
    }

    /// <summary>What the table is of: the load's name and what it is made of.</summary>
    public string TableTitle()
    {
        if (_session is not { } s) return Loc.T("Canvas.Ladder");
        string Join(params string[] parts) => string.Join(" ", parts.Where(p => p.Length > 0));
        var parts = new[] { s.Title, s.Text("caliber", "CaliberName"), Join(s.Text("projectile", "mname"), s.Text("projectile", "pname")),
            Join(s.Text("propellant", "mname"), s.Text("propellant", "pname")) }.Where(p => p.Length > 0).Distinct();
        string title = string.Join(", ", parts);
        return Axis == LadderAxis.Charge || TwoInputs ? title : $"{title}, {Format.Charge(s.GetBase(Fields.Charge), _units)} {Format.Label(Format.ChargeUnit(_units))}";
    }

    public string? Csv() => TwoInputs ? TwoWay.Csv(TableTitle()) : _sweep is { } sweep ? LadderExport.Csv(sweep, _units, TableTitle()) : null;
    public string? Tabbed() => TwoInputs ? TwoWay.Tabbed(TableTitle()) : _sweep is { } sweep ? LadderExport.Tabbed(sweep, _units, TableTitle()) : null;
}
