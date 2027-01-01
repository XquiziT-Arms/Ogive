using System.ComponentModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Controls;
using Ogive.Core;

namespace Ogive.Features.Ladder;

/// <summary>A cell of the two-input ladder as it was when the user asked for it: applying it later sets these two
/// values (base units: the column's value across, the row's value down) and no others, and only on the grid and load
/// it came from.</summary>
public sealed record GridStep(LadderGrid Grid, LoadSession Session, int Row, int Column, double AcrossValue, double DownValue, bool OverLimit);

/// <summary>The two-input ladder: the charge or the seating depth across, the seating depth, overall length, powder
/// temperature or barrel length down, every cell one run of GMP's engine (<see cref="LadderGrid"/>). It runs in the
/// background row by row; a change of the load, the ranges or the pair cancels the run, and a row that finishes late
/// for a grid that is no longer on screen is dropped. A cell is applied as one undo step (both values together); one
/// at or over the limit asks first, as the one-input ladder does.</summary>
public sealed partial class LadderGridViewModel : ObservableObject
{
    LoadSession? _session;
    UnitSet _units = UnitSet.Imperial;
    LadderGrid? _grid;
    long _run;
    CancellationTokenSource? _running;
    double _aFrom, _aTo, _aStep, _dFrom, _dTo, _dStep;   // display units
    bool _rangeIsMine;
    // the load's inputs changed since the grid on screen was planned: its cells are for the load as it was
    bool _stale;
    Settings? _gridSettings;
    (int Columns, int Rows) _shownSize;
    // the grid whose run failed partway: its unrun cells show no result rather than "still running"
    LadderGrid? _failed;

    /// <summary>How a finished row gets back to the UI thread, and the run itself (tests wait on it).</summary>
    public Action<Action> Post { get; set; } = UiJobs.Post;
    public Task Running { get; private set; } = Task.CompletedTask;
    /// <summary>The shell shows a short message.</summary>
    public Action<string> Say { get; set; } = _ => { };

    public LadderGridViewModel()
    {
        AcrossFrom = new("Ladder.From", "Ladder.WhereTheLadderStarts", () => _aFrom, v => { _aFrom = Math.Max(0, v); Changed(); }, () => AcrossGrid, () => AcrossLabel, () => AcrossDecimals);
        AcrossTo = new("Ladder.To", "Ladder.WhereTheLadderEnds", () => _aTo, v => { _aTo = Math.Max(0, v); Changed(); }, () => AcrossGrid, () => AcrossLabel, () => AcrossDecimals);
        AcrossStep = new("Ladder.Step", "Ladder.TheGapFromOneStep", () => _aStep, v => { _aStep = Math.Max(AcrossGrid, v); Changed(); }, () => AcrossGrid, () => AcrossLabel, () => AcrossDecimals);
        DownFrom = new("Ladder.From", "Ladder.WhereTheLadderStarts", () => _dFrom, v => { _dFrom = DownBounded(v); Changed(); }, () => DownGrid, () => DownLabel, () => DownDecimals);
        DownTo = new("Ladder.To", "Ladder.WhereTheLadderEnds", () => _dTo, v => { _dTo = DownBounded(v); Changed(); }, () => DownGrid, () => DownLabel, () => DownDecimals);
        DownStep = new("Ladder.Step", "Ladder.TheGapFromOneStep", () => _dStep, v => { _dStep = Math.Max(DownGrid, v); Changed(); }, () => DownGrid, () => DownLabel, () => DownDecimals);
        foreach (var range in Ranges) range.Refused = t => Say(t);
        foreach (var range in new[] { AcrossFrom, AcrossTo, AcrossStep }) { range.UnitField = () => LadderGrid.Field(Across); range.CurrentUnit = () => AcrossUnit; }
        foreach (var range in new[] { DownFrom, DownTo, DownStep }) { range.UnitField = () => LadderGrid.Field(Down); range.CurrentUnit = () => DownUnit; }
    }

    /// <summary>A click on a range box's unit switches that input's unit (<see cref="LadderViewModel.SwitchUnit"/>).</summary>
    public Action<FieldDef>? SwitchUnit { set { foreach (var r in Ranges) r.SwitchUnitTo = value; } }

    public RangeValue AcrossFrom { get; }
    public RangeValue AcrossTo { get; }
    public RangeValue AcrossStep { get; }
    public RangeValue DownFrom { get; }
    public RangeValue DownTo { get; }
    public RangeValue DownStep { get; }
    IEnumerable<RangeValue> Ranges => [AcrossFrom, AcrossTo, AcrossStep, DownFrom, DownTo, DownStep];

    /// <summary>The pairs the grid can step, in the order the search box lists them.</summary>
    public static readonly IReadOnlyList<(GridAcross Across, GridDown Down)> Pairs =
    [
        (GridAcross.Charge, GridDown.SeatingDepth), (GridAcross.Charge, GridDown.Oal), (GridAcross.Charge, GridDown.Temperature),
        (GridAcross.Charge, GridDown.BarrelLength), (GridAcross.SeatingDepth, GridDown.Temperature), (GridAcross.SeatingDepth, GridDown.BarrelLength),
    ];

    GridAcross _across = GridAcross.Charge;
    GridDown _down = GridDown.SeatingDepth;

    /// <summary>What runs across the columns. The seating depth across takes the powder temperature down when the
    /// seating depth or COAL was down (one input cannot go both ways).</summary>
    public GridAcross Across
    {
        get => _across;
        set => SetPair(value, LadderGrid.Allowed(value, _down) ? _down : GridDown.Temperature);
    }

    /// <summary>What runs down the rows. The seating depth or COAL down puts the charge back across.</summary>
    public GridDown Down
    {
        get => _down;
        set => SetPair(LadderGrid.Allowed(_across, value) ? _across : GridAcross.Charge, value);
    }

    /// <summary>Both inputs at once: the moved one gets its default range, and the grid runs again when it is on
    /// screen (when it is not, showing it runs it).</summary>
    public void SetPair(GridAcross across, GridDown down)
    {
        if (!LadderGrid.Allowed(across, down) || (across == _across && down == _down)) return;
        bool acrossMoved = across != _across, downMoved = down != _down;
        (_across, _down) = (across, down);
        OnPropertyChanged(string.Empty);
        if (acrossMoved) DefaultAcrossRange();
        if (downMoved) DefaultDownRange();
        if (Shown) Refresh();
    }

    /// <summary>False while the ladder page shows the one-input ladder: a change of the pair or the units then waits
    /// for the grid to be shown, which runs it.</summary>
    public bool Shown { get; set; } = true;

    /// <summary>What the cells show.</summary>
    [ObservableProperty] GridShow _show = GridShow.Pressure;
    [ObservableProperty] HeatGridModel _chart = HeatGridModel.Empty;
    [ObservableProperty] int _selected = -1;
    [ObservableProperty] bool _hasSelection;
    [ObservableProperty] bool _hasCells;
    [ObservableProperty] bool _busy;
    [ObservableProperty] string _selectedTitle = Loc.T("Ladder.PickACell");
    [ObservableProperty] string _selectedDetail = Loc.T("Ladder.PointAtACell");
    [ObservableProperty] string _selectedStatus = "";
    [ObservableProperty] string _selectedIcon = "info";
    [ObservableProperty] string _selectedTone = "muted";
    [ObservableProperty] bool _selectedOverLimit;
    [ObservableProperty] string _underTitle = "–";
    [ObservableProperty] string _underDetail = "";
    [ObservableProperty] string _countText = "";
    [ObservableProperty] string _footText = "";

    public bool AcrossCharge => Across == GridAcross.Charge;
    public bool AcrossSeating => Across == GridAcross.SeatingDepth;
    public bool BySeating => Down == GridDown.SeatingDepth;
    public bool ByOal => Down == GridDown.Oal;
    public bool ByTemperature => Down == GridDown.Temperature;
    public bool ByBarrel => Down == GridDown.BarrelLength;
    public bool ShowsVelocity => Show == GridShow.Velocity;
    public bool ShowsPressure => Show == GridShow.Pressure;
    public bool ShowsBarrelTime => Show == GridShow.BarrelTime;
    public bool ShowsFill => Show == GridShow.Fill;
    public string Title => LadderExport.GridTitle(Across, Down);
    public string DownName => LadderExport.GridDownName(Down);
    public string AcrossName => LadderExport.GridAcrossName(Across);
    /// <summary>The grid as it stands (rows still running are null); null before the first run.</summary>
    public LadderGrid? Grid => _grid;

    [RelayCommand] void ByChargeAcross() => Across = GridAcross.Charge;
    [RelayCommand] void BySeatingAcross() => Across = GridAcross.SeatingDepth;
    [RelayCommand] void BySeatingDown() => Down = GridDown.SeatingDepth;
    [RelayCommand] void ByOalDown() => Down = GridDown.Oal;
    [RelayCommand] void ByTemperatureDown() => Down = GridDown.Temperature;
    [RelayCommand] void ByBarrelDown() => Down = GridDown.BarrelLength;
    [RelayCommand] void ShowVelocity() => Show = GridShow.Velocity;
    [RelayCommand] void ShowPressure() => Show = GridShow.Pressure;
    [RelayCommand] void ShowBarrelTime() => Show = GridShow.BarrelTime;
    [RelayCommand] void ShowFill() => Show = GridShow.Fill;

    partial void OnShowChanged(GridShow value)
    {
        OnPropertyChanged(string.Empty);
        ShowGrid();
    }

    UnitDef AcrossUnit => LadderExport.GridAcrossUnit(Across, _units);
    UnitDef DownUnit => Format.UnitOf(LadderGrid.Field(Down), _units);
    string AcrossLabel => Format.Label(AcrossUnit);
    string DownLabel => Format.Label(DownUnit);
    bool Grains => Format.ChargeUnit(_units).Symbol == "grain";
    // Each length by its own unit, as a field can have its own (before, every length was the seating depth's)
    bool AcrossInches => AcrossUnit.Symbol == "in";
    bool DownInches => DownUnit.Symbol == "in";
    bool Fahrenheit => DownUnit.FromBase(100) - DownUnit.FromBase(0) > 150;
    /// <summary>The steps a range keeps to: a tenth of a grain (a hundredth of a gram), 0.005 in (0.05 mm) for a
    /// cartridge length, half an inch (5 mm) for a barrel, a degree for a temperature.</summary>
    double AcrossGrid => Across == GridAcross.Charge ? (Grains ? 0.1 : 0.01) : AcrossInches ? 0.005 : 0.05;
    int AcrossDecimals => Across == GridAcross.Charge ? (Grains ? 1 : 2) : AcrossInches ? 3 : 2;
    double DownGrid => Down switch { GridDown.Temperature => 1, GridDown.BarrelLength => DownInches ? 0.5 : 5, _ => DownInches ? 0.005 : 0.05 };
    int DownDecimals => DownDecimalsOf(Down);
    /// <summary>The lowest value down: 0 for a length, GMP's lowest powder temperature (−60 °C) for a temperature.</summary>
    double DownLowest => Down == GridDown.Temperature ? Math.Ceiling(DownUnit.FromBase(Fields.Temperature.Min)) : 0;
    /// <summary>The highest value down: GMP's highest powder temperature for a temperature (its powder-temperature
    /// box takes −60 to 80 °C, <c>BallisticViewModel</c>), no limit for a length.</summary>
    double DownHighest => Down == GridDown.Temperature ? Math.Floor(DownUnit.FromBase(HighestPowderC) + 1e-9) : double.PositiveInfinity;
    const double HighestPowderC = 80;
    double DownBounded(double v) => Math.Min(DownHighest, Math.Max(DownLowest, v));
    string ShownAcross(double v) => Across == GridAcross.Charge ? Format.Charge(v, _units) : Format.In(v, AcrossUnit, AcrossDecimals);
    string ShownDown(double v) => Format.In(v, DownUnit, DownDecimals);

    void Abandon()
    {
        _running?.Cancel();
        _running = null;
        ++_run;
        Busy = false;
    }

    /// <summary>The page went back to the one-input ladder: a grid still running stops.</summary>
    public void Stop() => Abandon();

    /// <summary>Another load (another tab) takes the ladder: a grid still running for the load before is cancelled
    /// and can never land here.</summary>
    public void Attach(LoadSession? session, UnitSet units)
    {
        Abandon();
        if (_session != null) _session.InputsChanged -= OnInputsChanged;
        _session = session;
        if (session != null) session.InputsChanged += OnInputsChanged;
        _stale = false;
        _units = units;
        _grid = null;
        _rangeIsMine = false;
        Chart = HeatGridModel.Empty;
        HasCells = false;
        Select(-1);
        DefaultAcrossRange();
        DefaultDownRange();
    }

    public void SetUnits(UnitSet units)
    {
        var (oldA, oldD) = (AcrossUnit, DownUnit);
        _units = units;
        // a unit of neither input (pressure, say): the boxes and the grid's rows stand, only what is shown changes
        if (AcrossUnit.Symbol == oldA.Symbol && DownUnit.Symbol == oldD.Symbol)
        {
            RefreshRanges();
            ShowGrid();
            return;
        }
        double A(double v) => Math.Round(AcrossUnit.FromBase(oldA.ToBase(v)) / AcrossGrid) * AcrossGrid;
        double D(double v) => Math.Round(DownUnit.FromBase(oldD.ToBase(v)) / DownGrid) * DownGrid;
        // a step is a difference: a temperature step is scaled, never shifted (10 °F is not −12 °C)
        double DStep(double v) => Math.Round((DownUnit.FromBase(oldD.ToBase(v)) - DownUnit.FromBase(oldD.ToBase(0))) / DownGrid) * DownGrid;
        (_aFrom, _aTo, _aStep) = (A(_aFrom), A(_aTo), Math.Max(AcrossGrid, A(_aStep)));
        (_dFrom, _dTo, _dStep) = (DownBounded(D(_dFrom)), DownBounded(D(_dTo)), Math.Max(DownGrid, DStep(_dStep)));
        RefreshRanges();
        ShowGrid();
        // the boxes were rounded to the new units' steps: the grid runs again so its rows are the boxes' values
        if (Shown && _grid != null) Refresh();
    }

    public void Relocalize()
    {
        RefreshRanges();
        ShowGrid();
        OnPropertyChanged(new PropertyChangedEventArgs(string.Empty));
    }

    void RefreshRanges() { foreach (var r in Ranges) r.Refresh(); }

    /// <summary>An input of the load changed: until the grid runs again, none of its cells can be picked or applied
    /// (the shell runs it again a moment later), and Apply is off at once rather than doing nothing.</summary>
    void OnInputsChanged(string section, string name)
    {
        _stale = true;
        HasSelection = false;
    }

    /// <summary>The grid on screen is still the one for the load as it is now, with the model it is run with.</summary>
    bool Current(LoadSession s) => !_stale && ReferenceEquals(_gridSettings, s.Settings);

    void Changed() { _rangeIsMine = true; Refresh(); }

    /// <summary>The values across. Charge: about 6 % under to 3 % over the load's, in the one-input ladder's steps.
    /// Seating depth: 0.030 in (0.75 mm) either side of the load's own, in steps of 0.010 in (0.25 mm).</summary>
    void DefaultAcrossRange()
    {
        double c = _session is { } s ? AcrossUnit.FromBase(s.GetBase(LadderGrid.Field(Across))) : 0;
        if (!(c > 0)) { (_aFrom, _aTo) = (0, 0); RefreshRanges(); return; }
        if (Across == GridAcross.Charge)
        {
            _aStep = Grains ? (c < 15 ? 0.1 : c < 30 ? 0.2 : 0.3) : (c < 1 ? 0.01 : 0.02);
            _aFrom = Math.Round(c * 0.94 / _aStep) * _aStep;
            _aTo = Math.Round(c * 1.03 / _aStep) * _aStep;
            // a big charge has more steps than the grid has columns: wider steps, the range kept
            Fit(ref _aFrom, ref _aTo, ref _aStep, LadderGrid.MaxColumns, 0, double.PositiveInfinity);
        }
        else
        {
            _aStep = AcrossInches ? 0.01 : 0.25;
            _aFrom = Math.Max(_aStep, Math.Round((c - 3 * _aStep) / _aStep) * _aStep);
            _aTo = Math.Round((c + 3 * _aStep) / _aStep) * _aStep;
        }
        RefreshRanges();
    }

    /// <summary>The rows down. Seating depth or COAL: 0.030 in (0.75 mm) either side of the load's own, in steps of
    /// 0.010 in (0.25 mm). Barrel length: 3 in (75 mm) either side in steps of 1 in (25 mm). Powder temperature: 0 to
    /// 120 °F in steps of 10 °F, or −20 to 50 °C in steps of 5 °C (the sensitivity's sweep), widened to hold the
    /// load's own; when that is more rows than the grid has, the step doubles (or more) and the range is kept.</summary>
    void DefaultDownRange()
    {
        if (_session is not { } s) return;
        double d = DownUnit.FromBase(s.GetBase(LadderGrid.Field(Down)));
        switch (Down)
        {
            case GridDown.Temperature:
                bool f = Fahrenheit;
                _dStep = f ? 10 : 5;
                _dFrom = Math.Max(DownLowest, Math.Min(f ? 0 : -20, Math.Floor(d / _dStep) * _dStep));
                _dTo = Math.Min(DownHighest, Math.Max(f ? 120 : 50, Math.Ceiling(d / _dStep) * _dStep));
                Fit(ref _dFrom, ref _dTo, ref _dStep, LadderGrid.MaxRows, DownLowest, DownHighest);
                break;
            case GridDown.BarrelLength:
                if (!(d > 0)) { (_dFrom, _dTo) = (0, 0); break; }
                _dStep = DownInches ? 1 : 25;
                _dFrom = Math.Max(_dStep, Math.Round((d - 3 * _dStep) / _dStep) * _dStep);
                _dTo = Math.Round((d + 3 * _dStep) / _dStep) * _dStep;
                break;
            default:
                if (!(d > 0)) { (_dFrom, _dTo) = (0, 0); break; }
                _dStep = DownInches ? 0.01 : 0.25;
                _dFrom = Math.Max(_dStep, Math.Round((d - 3 * _dStep) / _dStep) * _dStep);
                _dTo = Math.Round((d + 3 * _dStep) / _dStep) * _dStep;
                break;
        }
        RefreshRanges();
    }

    /// <summary>The step a range keeps to when it would give more values than the grid holds: the smallest whole
    /// multiple of the step that fits, so From and To stay and every value stays on the step's grid.</summary>
    static double Fitting(double from, double to, double step, int max)
    {
        if (!(to > from) || !(step > 0)) return step;
        double gaps = Math.Floor((to - from) / step + 1e-6);
        return gaps < max ? step : step * Math.Ceiling(gaps / (max - 1) - 1e-9);
    }

    /// <summary>A default range made to fit the grid: the step widened as needed, and To moved to the last value so
    /// the range's end is a row or column (past the highest value, From moves down in its place).</summary>
    static void Fit(ref double from, ref double to, ref double step, int max, double lowest, double highest)
    {
        if (!(to > from) || !(step > 0)) return;
        step = Fitting(from, to, step, max);
        double gaps = Math.Ceiling((to - from) / step - 1e-6);
        to = from + gaps * step;
        if (to > highest + 1e-9) { to = highest; from = Math.Max(lowest, to - gaps * step); }
    }

    static List<double> Steps(double from, double to, double step, int max)
    {
        var list = new List<double>();
        if (!(to > from) || !(step > 0)) return list;
        int count = Math.Clamp((int)Math.Floor((to - from) / step + 1e-6) + 1, 2, max);
        for (int i = 0; i < count; i++) list.Add(Math.Min(from + i * step, to));   // two at least, the last never past To
        return list;
    }

    /// <summary>Runs the grid again for the load as it is (off the UI thread, row by row; the newest run wins).</summary>
    public void Refresh()
    {
        if (Start() is not { } job) return;
        var (s, grid, snapshot, settings) = job;
        var cancel = _running = new CancellationTokenSource();
        var token = cancel.Token;
        long run = _run;
        Busy = true;
        Running = Task.Run(() =>
        {
            using var tracked = LongRuns.Begin(grid.Downs.Count, "Win.Run.Grid");   // The taskbar's progress
            try
            {
                for (int i = 0; i < grid.Downs.Count; i++)
                {
                    grid.RunRow(snapshot, settings, i, token);
                    tracked?.Report(i + 1);
                    if (i == grid.Downs.Count - 1) tracked?.Done();
                    bool last = i == grid.Downs.Count - 1;
                    Post(() =>
                    {
                        // a row of a grid that is no longer the one on screen never lands
                        if (run != _run || token.IsCancellationRequested || !ReferenceEquals(s, _session) || !ReferenceEquals(grid, _grid)) return;
                        if (last) { _running = null; Busy = false; }
                        ShowGrid();
                    });
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                System.Diagnostics.Trace.TraceError($"Ogive grid ladder failed: {e}");
                Post(() =>
                {
                    if (run != _run || !ReferenceEquals(cancel, _running)) return;
                    (_running, Busy, _failed) = (null, false, grid);
                    if (ReferenceEquals(grid, _grid)) ShowGrid();
                    Say(Loc.T("Ladder.GridRunFailed"));
                });
            }
        });
    }

    /// <summary>Runs the grid now, on this thread (screenshots, tests).</summary>
    public void RefreshNow()
    {
        if (Start() is not { } job) return;
        var (_, grid, snapshot, settings) = job;
        for (int i = 0; i < grid.Downs.Count; i++) grid.RunRow(snapshot, settings, i);
        ShowGrid();
    }

    (LoadSession, LadderGrid, System.Xml.Linq.XDocument, Settings)? Start()
    {
        if (_session is not { } s) return null;
        double a = AcrossUnit.FromBase(s.GetBase(LadderGrid.Field(Across))), d = DownUnit.FromBase(s.GetBase(LadderGrid.Field(Down)));
        if (!_rangeIsMine && a > 0 && (a < _aFrom || a > _aTo || _aTo <= _aFrom)) DefaultAcrossRange();
        if (!_rangeIsMine && (d > 0 || Down == GridDown.Temperature) && (d < _dFrom || d > _dTo || _dTo <= _dFrom)) DefaultDownRange();
        // a range with more values than the grid holds keeps From and To: the step widens, and a typed range says so
        double aStep = Fitting(_aFrom, _aTo, _aStep, LadderGrid.MaxColumns), dStep = Fitting(_dFrom, _dTo, _dStep, LadderGrid.MaxRows);
        if (aStep != _aStep)
        {
            _aStep = aStep;
            AcrossStep.Refresh();
            if (_rangeIsMine) Say(Loc.F("Ladder.GridColumnsWidened", LadderGrid.MaxColumns, AcrossStep.Text, AcrossLabel));
        }
        if (dStep != _dStep)
        {
            _dStep = dStep;
            DownStep.Refresh();
            if (_rangeIsMine) Say(Loc.F("Ladder.GridRowsWidened", LadderGrid.MaxRows, DownStep.Text, DownLabel));
        }
        var across = Steps(_aFrom, _aTo, _aStep, LadderGrid.MaxColumns).Select(AcrossUnit.ToBase).ToList();
        var downs = Steps(_dFrom, _dTo, _dStep, LadderGrid.MaxRows).Select(DownUnit.ToBase).ToList();
        if (across.Count < 2 || downs.Count < 1)
        {
            // a range with no steps: the old grid goes, with any run still working on it, and the reason shows
            Abandon();
            _grid = null;
            ShowGrid();
            Select(Selected);
            CountText = Loc.T("Ladder.NoSteps");
            return null;
        }
        Abandon();
        var snapshot = s.Doc.Snapshot();
        var grid = _grid = LadderGrid.Plan(snapshot, Across, Down, across, downs);
        (_stale, _gridSettings) = (false, s.Settings);
        ShowGrid();
        return (s, grid, snapshot, s.Settings);
    }

    string CellText(LadderPoint p) => !p.Valid ? "–" : Show switch
    {
        GridShow.Velocity => Format.Velocity(p.VelocityMs, _units),
        GridShow.BarrelTime => Format.Milliseconds(p.Sim.Result.MuzzleTime),
        GridShow.Fill => Loc.F("Common.Percent", Format.Percent(p.Sim.Result.LoadRatio)),
        _ => Format.Pressure(p.PressureBar, _units),
    };

    /// <summary>What a screen reader says for a cell: the row's value, the column's value, the result and where it
    /// stands against the pressure limit ("Powder temperature 20 °C, Charge 41.5 gr: 2,710 ft/s · … Within the limit").</summary>
    string Spoken(LadderPoint p, double down)
    {
        string where = $"{DownName} {ShownDown(down)} {DownLabel}, {AcrossName} {ShownAcross(p.Value)} {AcrossLabel}";
        if (!p.Valid) return $"{where}: {Loc.T("Ladder.NoResult")}";
        var (status, _, _) = Status.Of(p.Sim);
        return $"{where}: " + Loc.F("Ladder.StepSpoken", Format.Velocity(p.VelocityMs, _units), Format.Label(_units.Result(Quantity.Velocity)),
            Format.Pressure(p.PressureBar, _units), Format.Label(_units.Result(Quantity.Pressure)),
            p.Sim.MaxAllowedBar > 0 ? Loc.F("Common.Percent", Format.OfLimit(p.Sim.PressureRatio)) : "–", Loc.F("Common.Percent", Format.Percent(p.Sim.Result.LoadRatio))) + (status.Length > 0 ? ". " + status : "");
    }

    void ShowGrid()
    {
        if (_grid is not { } g)
        {
            Chart = HeatGridModel.Empty;
            HasCells = false;
            CountText = "";
            return;
        }
        int cols = g.Across.Count;
        var cells = new List<HeatCell>(g.Downs.Count * cols);
        for (int r = 0; r < g.Downs.Count; r++)
            for (int c = 0; c < cols; c++)
            {
                if (g.Cell(r, c) is not { } p)
                {
                    cells.Add(ReferenceEquals(g, _failed) ? new(null, "–", false, false, Loc.T("Ladder.NoResult")) : new(null, "…", false, false, Loc.T("Ladder.StillRunning")));
                    continue;
                }
                var level = p.Valid ? p.Sim.Level : PressureLevel.Unknown;
                cells.Add(new(LadderGrid.Value(p, Show), CellText(p), level == PressureLevel.Over, level == PressureLevel.Near, Spoken(p, g.Downs[r])));
            }
        int Nearest(IReadOnlyList<double> values, double own)
        {
            if (values.Count == 0) return -1;
            double half = values.Count > 1 ? Math.Abs(values[1] - values[0]) / 2 : double.MaxValue;
            int best = 0;
            for (int i = 1; i < values.Count; i++) if (Math.Abs(values[i] - own) < Math.Abs(values[best] - own)) best = i;
            return Math.Abs(values[best] - own) <= half * 1.001 + 1e-12 ? best : -1;
        }
        double loadA = _session?.GetBase(LadderGrid.Field(g.AcrossBy)) ?? g.LoadAcross, loadD = _session?.GetBase(LadderGrid.Field(g.Down)) ?? g.LoadDown;
        int lr = Nearest(g.Downs, loadD), lc = Nearest(g.Across, loadA);
        Chart = new(g.Across.Select(ShownAcross).ToList(), g.Downs.Select(ShownDown).ToList(), cells,
            $"{LadderExport.GridDownName(g.Down)} · {DownLabel}", $"{LadderExport.GridAcrossName(g.AcrossBy)} · {AcrossLabel}")
        {
            Diverging = false,
            Tone = Show switch { GridShow.Velocity => HeatTone.Velocity, GridShow.Fill => HeatTone.Burn, GridShow.BarrelTime => HeatTone.Neutral, _ => HeatTone.Pressure },
            LoadCell = lr >= 0 && lc >= 0 ? lr * cols + lc : -1,
        };
        HasCells = g.Complete;
        CountText = Loc.F("Ladder.CellCount", cols, g.Downs.Count);
        bool pinned = g.Rows.Any(r => r != null && r.Any(p => p.Sim.Bnp1));
        FootText = Loc.T("Ladder.EachCellIsASimulation") + (pinned ? " " + Loc.T("Ladder.Bnp1Foot") : "");

        // how much of the grid is under the limit
        var ran = g.Rows.Where(r => r != null).SelectMany(r => r!).Where(p => p.Valid).ToList();
        if (g.MaxAllowedBar <= 0) (UnderTitle, UnderDetail) = (Loc.T("Ladder.NoLimit"), Loc.T("Ladder.ThisCartridgeHasNoPressure"));
        else
        {
            int under = ran.Count(p => p.PressureBar < g.MaxAllowedBar);
            UnderTitle = Loc.F("Ladder.CountOf", under, ran.Count);
            UnderDetail = ran.Count == 0 ? "" : under == 0 ? Loc.T("Ladder.EveryCellOver")
                : under == ran.Count ? Loc.T("Ladder.NoCellReachesTheLimit") : Loc.F("Ladder.CellsOverTheLimit", ran.Count - under);
        }
        // a flat index means another cell once the grid's size changes: the load's own cell is chosen then
        bool resized = (cols, g.Downs.Count) != _shownSize;
        _shownSize = (cols, g.Downs.Count);
        Select(!resized && Selected >= 0 && Selected < cells.Count ? Selected : Chart.LoadCell);
    }

    public void Select(int index)
    {
        Selected = index;
        var cell = _grid is { } g && index >= 0 && g.Across.Count > 0 ? g.Cell(index / g.Across.Count, index % g.Across.Count) : null;
        // a cell of a grid the load has moved on from can be looked at but not applied until the grid runs again
        HasSelection = cell is { Valid: true } && !_stale;
        if (cell is not { Valid: true })
        {
            SelectedTitle = Loc.T("Ladder.PickACell");
            SelectedDetail = Loc.T("Ladder.PointAtACell");
            (SelectedStatus, SelectedIcon, SelectedTone, SelectedOverLimit) = ("", "info", "muted", false);
            return;
        }
        var p = cell!;
        int row = index / _grid!.Across.Count;
        SelectedOverLimit = p.Sim.Level == PressureLevel.Over;
        (SelectedStatus, SelectedIcon, SelectedTone) = Status.Of(p.Sim);
        SelectedTitle = $"{ShownAcross(p.Value)} {AcrossLabel} · {ShownDown(_grid.Downs[row])} {DownLabel}";
        SelectedDetail = Loc.F("Ladder.StepSpoken", Format.Velocity(p.VelocityMs, _units), Format.Label(_units.Result(Quantity.Velocity)),
            Format.Pressure(p.PressureBar, _units), Format.Label(_units.Result(Quantity.Pressure)),
            p.Sim.MaxAllowedBar > 0 ? Loc.F("Common.Percent", Format.OfLimit(p.Sim.PressureRatio)) : "–", Loc.F("Common.Percent", Format.Percent(p.Sim.Result.LoadRatio)));
    }

    /// <summary>The selected cell as it stands now: its two values, and the grid and load it belongs to.</summary>
    public GridStep? Picked()
    {
        if (!HasSelection || _session is not { } s || _grid is not { } g || g.Across.Count == 0 || !Current(s)) return null;
        int row = Selected / g.Across.Count, col = Selected % g.Across.Count;
        if (g.Cell(row, col) is not { Valid: true } p) return null;
        return new(g, s, row, col, p.Value, g.Downs[row], OverLimit(p));
    }

    /// <summary>The cell's own result against its own limit: what the question and the check on apply both read.</summary>
    static bool OverLimit(LadderPoint p) => p.Sim.Level == PressureLevel.Over;

    /// <summary>The question before a cell at or over the limit is applied, in the step's own pair and units.</summary>
    public (string Title, string Text) OverLimitQuestion(GridStep step)
    {
        var g = step.Grid;
        var (au, du) = (LadderExport.GridAcrossUnit(g.AcrossBy, _units), Format.UnitOf(LadderGrid.Field(g.Down), _units));
        string across = g.AcrossBy == GridAcross.Charge ? Format.Charge(step.AcrossValue, _units) : Format.In(step.AcrossValue, au, au.Symbol == "in" ? 3 : 2);
        return (Loc.T("Ladder.OverLimitTitle"), Loc.F("Ladder.GridOverLimitPair",
            LadderExport.GridAcrossName(g.AcrossBy), across, Format.Label(au),
            LadderExport.GridDownName(g.Down), Format.In(step.DownValue, du, DownDecimalsOf(g.Down)), Format.Label(du),
            Format.OfLimit(g.Cell(step.Row, step.Column)!.Sim.PressureRatio)));
    }

    int DownDecimalsOf(GridDown down)
    {
        bool inches = Format.UnitOf(LadderGrid.Field(down), _units).Symbol == "in";
        return down switch { GridDown.Temperature => 0, GridDown.BarrelLength => inches ? 1 : 0, _ => inches ? 3 : 2 };
    }

    /// <summary>Makes the cell's two values (the charge or seating depth across, the value down) the load's, as one
    /// undo step. A cell at or over the limit is only applied when the user was asked and said so; when the grid ran
    /// again or another load came to the front since, nothing is applied.</summary>
    public bool Apply(GridStep step, bool overLimitConfirmed = false)
    {
        // over the limit is read from the cell itself, never only from what the step says
        bool over = step.OverLimit || step.Grid.Cell(step.Row, step.Column) is not { Valid: true } cell || OverLimit(cell);
        if (over && !overLimitConfirmed) return false;
        if (_session is not { } s || !ReferenceEquals(s, step.Session) || !ReferenceEquals(_grid, step.Grid) || !Current(s))
        {
            Say(Loc.T("Ladder.TheLadderChanged"));
            return false;
        }
        var g = step.Grid;
        var (af, df) = (LadderGrid.Field(g.AcrossBy), LadderGrid.Field(g.Down));
        var (au, du) = (LadderExport.GridAcrossUnit(g.AcrossBy, _units), Format.UnitOf(df, _units));
        using (s.UndoStep())
        {
            s.SetBase(af, au.ToBase(Math.Round(au.FromBase(step.AcrossValue), g.AcrossBy == GridAcross.Charge ? 4 : 5)));
            s.SetBase(df, du.ToBase(Math.Round(du.FromBase(step.DownValue), 5)));
        }
        string across = g.AcrossBy == GridAcross.Charge ? Format.Charge(step.AcrossValue, _units) : Format.In(step.AcrossValue, au, au.Symbol == "in" ? 3 : 2);
        // the powder temperature is the powder's own pt (GMP's PowderTempDelta writes it too), and a powder saved to Your
        // entries carries it
        Say(Loc.F("Ladder.GridSetPair", LadderExport.GridAcrossName(g.AcrossBy), across, Format.Label(au),
            LadderExport.GridDownName(g.Down), Format.In(step.DownValue, du, DownDecimalsOf(g.Down)), Format.Label(du))
            + (g.Down == GridDown.Temperature ? " " + Loc.T("Ladder.GridPowderTemperature") : ""));
        return true;
    }

    public string? Csv(string title) => _grid is { Complete: true } g ? LadderExport.GridCsv(g, _units, title) : null;
    public string? Tabbed(string title) => _grid is { Complete: true } g ? LadderExport.GridTabbed(g, _units, title) : null;
}
