using System.Collections.ObjectModel;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Explorer;

namespace Ogive.Features.BarrelPlanner;

/// <summary>What a barrel plan's chart shows on an axis. Every one is a number GMP's engine gives for a run.</summary>
public enum BarrelAxis { Velocity, MuzzlePressure, Energy, Burnt, Burnout, Pressure }

/// <summary>One powder chosen for the chart: its colour and marker by its place, and the charge it runs at (the load's own for
/// the load's powder, as typed for another; Ogive never fills in a charge of its own choosing, so another powder's box starts
/// empty).</summary>
public sealed partial class BarrelLineItem : ObservableObject
{
    readonly BarrelViewModel _owner;

    internal BarrelLineItem(TradeLine line, BarrelViewModel owner, string chargeText)
    {
        Line = line;
        _owner = owner;
        _chargeText = chargeText;
        Stored = chargeText;
    }

    public TradeLine Line { get; }
    public bool Own => Line.Own;
    public bool CanType => !Own;
    [ObservableProperty] int _ink;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Bad))] string _chargeText;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Bad))] bool _tried;
    internal string Stored { get; set; }
    public string Name => Own ? Loc.F("BarrelPlan.OwnLine", Line.Text) : Line.Text;
    public string RemoveName => Loc.F("BarrelPlan.RemoveName", Name);
    public string ChargeName => Loc.F("BarrelPlan.ChargeOf", Name);
    public string ChargeUnit => _owner.ChargeUnit;
    /// <summary>The typed charge does not read; an empty box is marked only once Run was refused for it.</summary>
    public bool Bad => !Own && (Tried || ChargeText.Trim().Length > 0) && _owner.ReadCharge(ChargeText) == null;
    [RelayCommand] void Remove() => _owner.RemoveLine(this);

    public void Relocalize()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(RemoveName));
        OnPropertyChanged(nameof(ChargeName));
        OnPropertyChanged(nameof(ChargeUnit));
        OnPropertyChanged(nameof(Bad));
    }
}

/// <summary>An axis to choose (null: no second axis).</summary>
public sealed partial class BarrelAxisChoice(BarrelAxis? axis) : ObservableObject
{
    public BarrelAxis? Axis { get; } = axis;
    public string Title => Axis is { } a ? BarrelViewModel.AxisTitle(a) : Loc.T("BarrelPlan.NoSecond");
    public void Relocalize() => OnPropertyChanged(nameof(Title));
    public override string ToString() => Title;
}

/// <summary>One line of the chart's legend.</summary>
public sealed record BarrelLegend(int Ink, string Name, string Note)
{
    public bool HasNote => Note.Length > 0;
}

/// <summary>One row of the table, as shown: the cells in the user's units and language, whether it is the load's own barrel,
/// and what a screen reader says for it.</summary>
public sealed record BarrelRow(IReadOnlyList<string> Cells, bool IsLoad, string Spoken);

/// <summary>The words of one powder's "what a shorter barrel costs": the change from the load's own barrel, and where the
/// powder burns out in the model.</summary>
public sealed record BarrelSummary(int Ink, string Text);

/// <summary>The barrel length planner sheet. The open load run at many barrel lengths through GMP's
/// engine (<see cref="BarrelPlan"/>): muzzle velocity, peak and muzzle pressure, energy, the powder burnt at the muzzle and
/// the burnout point, as a chart and a table, for up to three powders (the load's own, and others put in through GMP's
/// database code at a charge the user types). "What a shorter barrel costs": velocity and energy lost per inch (or per 10 mm)
/// going shorter, from the load's own barrel, for a cut or a short or suppressed build; handgun lengths run as well. Every
/// number is labelled a model estimate; the sheet never suggests a barrel length, a charge or a seating depth. Nothing here
/// changes the load; a late result never writes into a closed sheet or a changed load (<see cref="RunGate"/>).</summary>
public sealed partial class BarrelViewModel : ObservableObject
{
    readonly RunGate _gate = new();
    UnitSet _units = UnitSet.Metric;
    BarrelRun? _run;

    public BarrelViewModel()
    {
        AxisChoices = [.. Enum.GetValues<BarrelAxis>().Select(a => new BarrelAxisChoice(a))];
        Axis2Choices = [new BarrelAxisChoice(null), .. Enum.GetValues<BarrelAxis>().Select(a => new BarrelAxisChoice(a))];
        _axisPick = AxisChoices[0];
        _axis2Pick = Axis2Choices[0];
    }

    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    /// <summary>GMP's powders and the user's own, to add a line from by name.</summary>
    public Func<IReadOnlyList<PowderRow>> PowderRows { get; set; } = () => [];
    public Action<string>? Say { get; set; }
    /// <summary>Runs the work (tests run it on their own thread or hold it).</summary>
    public Func<Func<BarrelRun>, Task<BarrelRun>> RunWork { get; set; } = work => Task.Run(work);

    public ObservableCollection<BarrelLineItem> Lines { get; } = [];
    public IReadOnlyList<BarrelAxisChoice> AxisChoices { get; }
    public IReadOnlyList<BarrelAxisChoice> Axis2Choices { get; }
    public ObservableCollection<BarrelLegend> Legend { get; } = [];
    public ObservableCollection<BarrelSummary> Summaries { get; } = [];
    public ObservableCollection<BarrelRow> Rows { get; } = [];
    public ObservableCollection<string> Headers { get; } = [];
    public ObservableCollection<BarrelLineItem> TableChoices { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] string _loadTitle = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLineNote))] string _lineNote = "";
    [ObservableProperty] string _typedPowder = "";
    [ObservableProperty] bool _canAdd = true;
    [ObservableProperty] bool _canAddOwn;
    [ObservableProperty] string _fromText = "";
    [ObservableProperty] string _toText = "";
    [ObservableProperty] string _stepsText = BarrelPlan.DefaultSteps.ToString(System.Globalization.CultureInfo.InvariantCulture);
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRangeNote))] string _rangeNote = "";
    [ObservableProperty] BarrelAxisChoice _axisPick;
    [ObservableProperty] BarrelAxisChoice _axis2Pick;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanType))] bool _running;
    [ObservableProperty] bool _canRun;
    [ObservableProperty] double _progress;
    [ObservableProperty] string _progressText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRunNote))] string _runNote = "";
    [ObservableProperty] bool _hasResult;
    [ObservableProperty] TradeChartModel _chart = TradeChartModel.Empty;
    [ObservableProperty] string _chartName = "";
    [ObservableProperty] string _resultHeader = "";
    [ObservableProperty] string _countsText = "";
    [ObservableProperty] string _axisKey = "";
    [ObservableProperty] string _footText = "";
    [ObservableProperty] BarrelLineItem? _tablePick;
    [ObservableProperty] int _columns = 10;

    public bool HasLineNote => LineNote.Length > 0;
    public bool HasRangeNote => RangeNote.Length > 0;
    public bool HasRunNote => RunNote.Length > 0;
    public bool HasFootText => FootText.Length > 0;
    public bool CanType => !Running;
    public UnitSet Units => _units;
    public string LengthUnit => Format.Label(LengthDef);
    public string ChargeUnit => Format.Label(Format.ChargeUnit(_units));
    /// <summary>The run shown (tests; null: none).</summary>
    public BarrelRun? Run => _run;

    UnitDef LengthDef => Format.UnitOf(Fields.BarrelLength, _units);
    bool Inches => LengthDef.Symbol == "in";
    int LengthDecimals => Inches ? 2 : 0;

    internal static string AxisTitle(BarrelAxis a) => Loc.T("BarrelPlan.Axis." + a);

    bool _quietAxes;
    partial void OnAxisPickChanged(BarrelAxisChoice value) { if (!_quietAxes) Show(); }
    partial void OnAxis2PickChanged(BarrelAxisChoice value) { if (!_quietAxes) Show(); }
    partial void OnTablePickChanged(BarrelLineItem? value) { if (!_quietAxes) ShowTable(); }
    partial void OnRunningChanged(bool value) => RunStateChanged();
    partial void OnFootTextChanged(string value) => OnPropertyChanged(nameof(HasFootText));

    // ── the sheet ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Opens the sheet on the load open now: its own powder as the one line, a range from half its barrel to a quarter
    /// longer, nothing run.</summary>
    public void Open(UnitSet units)
    {
        _units = units;
        OnPropertyChanged(nameof(LengthUnit));
        OnPropertyChanged(nameof(ChargeUnit));
        Reset();
        IsOpen = true;
        RunStateChanged();
    }

    /// <summary>Closes the sheet. A run going on is cancelled and its result, should it come, dropped.</summary>
    [RelayCommand]
    public void Close()
    {
        Stop();
        IsOpen = false;
        RunStateChanged();
    }

    public void Relocalize()
    {
        foreach (var c in AxisChoices.Concat(Axis2Choices)) c.Relocalize();
        foreach (var l in Lines) l.Relocalize();
        OnPropertyChanged(nameof(LengthUnit));
        OnPropertyChanged(nameof(ChargeUnit));
        if (IsOpen) Show();
    }

    /// <summary>Other units: the typed range and charges are shown again in them (a range that does not read is reset), and
    /// the result redrawn.</summary>
    public void SetUnits(UnitSet units)
    {
        var old = _units;
        var oldLength = LengthDef;
        var oldCharge = Format.ChargeUnit(old);
        _units = units;
        if (IsOpen)
        {
            FromText = Again(FromText, oldLength, LengthDef, LengthDecimals);
            ToText = Again(ToText, oldLength, LengthDef, LengthDecimals);
            var cu = Format.ChargeUnit(units);
            foreach (var l in Lines.Where(l => !l.Own))
            {
                l.ChargeText = Again(l.ChargeText, oldCharge, cu, FinderCsv.ChargeDecimals(cu));
                l.Stored = l.ChargeText;
            }
            ShowOwnCharge();
        }
        Relocalize();
    }

    static string Again(string text, UnitDef from, UnitDef to, int decimals) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && double.IsFinite(v) ? Shown(from.ToBase(v), to, decimals) : text;

    static string Shown(double baseValue, UnitDef unit, int decimals) =>
        Format.In(baseValue, unit, decimals).Replace(Loc.Culture.NumberFormat.NumberGroupSeparator, "");

    void Reset()
    {
        Stop();
        ClearResult();
        Lines.Clear();
        ForgetLineSteps();   // A new history for the load opened
        RunNote = LineNote = RangeNote = "";
        TypedPowder = "";
        FromText = ToText = "";
        var s = CurrentLoad();
        LoadTitle = s?.Title ?? "";
        if (s != null)
        {
            var snapshot = s.Doc.Snapshot();
            AddLine(TradeLine.OfLoad(snapshot), quiet: true);
            DefaultRange(snapshot);
        }
        _quietAxes = true;
        AxisPick = AxisChoices[0];
        Axis2Pick = Axis2Choices[0];
        _quietAxes = false;
    }

    /// <summary>The range the sheet opens with (<see cref="BarrelPlan.DefaultRange"/>), on whole inches (or 25 mm), one length
    /// a step while that is 61 lengths or fewer. Only a span to start the chart on: no length is pointed at.</summary>
    void DefaultRange(XDocument load)
    {
        if (BarrelPlan.DefaultRange(load) is not { } range) { StepsText = BarrelPlan.DefaultSteps.ToString(Loc.Culture); return; }
        var u = LengthDef;
        double step = Inches ? 1 : 25;
        double from = Math.Max(step, Math.Floor(u.FromBase(range.FromM) / step) * step);
        double to = Math.Ceiling(u.FromBase(range.ToM) / step) * step;
        int steps = (int)Math.Round((to - from) / step) + 1;
        FromText = Format.Editable(Format.Number(from, 0));
        ToText = Format.Editable(Format.Number(to, 0));
        StepsText = Math.Clamp(steps, BarrelPlan.MinSteps, BarrelPlan.MaxSteps).ToString(Loc.Culture);
    }

    void Stop()
    {
        _gate.Stop();
        Running = false;
        Progress = 0;
        ProgressText = "";
    }

    void RunStateChanged()
    {
        CanRun = IsOpen && CurrentLoad() != null && !Running && Lines.Count > 0;
        CanAdd = Lines.Count < BarrelPlan.MaxLines && !Running && CurrentLoad() != null;
        CanAddOwn = CanAdd && Lines.All(l => !l.Own);
        ShowLineSteps();
    }

    // ── the lines ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The charge typed (kg), or null when it does not read or is not above 0.</summary>
    internal double? ReadCharge(string text)
    {
        if (!Format.TryParseShown(text, Loc.Culture, out double v)) return null;
        double kg = Format.ChargeUnit(_units).ToBase(v);
        return double.IsFinite(kg) && kg > 0 ? kg : null;
    }

    double OwnChargeKg => CurrentLoad() is { } s ? LadderSweep.OwnValue(s.Doc.Snapshot(), LadderAxis.Charge) : double.NaN;

    string OwnChargeText()
    {
        double kg = OwnChargeKg;
        if (!(kg > 0)) return "";
        var cu = Format.ChargeUnit(_units);
        return Shown(kg, cu, FinderCsv.ChargeDecimals(cu));
    }

    void ShowOwnCharge()
    {
        foreach (var l in Lines.Where(l => l.Own)) { l.ChargeText = OwnChargeText(); l.Stored = l.ChargeText; }
    }

    /// <summary>Adds a line; false (and says why) at the limit of three or when it is already there. The load's own powder
    /// shows the load's charge; another powder starts with an empty box, for the user to type its charge (Run refuses the
    /// line until then).</summary>
    public bool AddLine(TradeLine line, bool quiet = false)
    {
        if (Lines.Any(l => l.Line.Key == line.Key))
        {
            LineNote = Loc.F("BarrelPlan.Already", line.Text);
            if (!quiet) Say?.Invoke(LineNote);
            return false;
        }
        if (Lines.Count >= BarrelPlan.MaxLines)
        {
            LineNote = Loc.F("BarrelPlan.AtLimit", Format.Number(BarrelPlan.MaxLines, 0));
            if (!quiet) Say?.Invoke(LineNote);
            return false;
        }
        var item = new BarrelLineItem(line, this, line.Own ? OwnChargeText() : "") { Ink = NextInk() };   // Another powder starts empty
        if (!quiet) RememberLines(Loc.F("BarrelPlan.Added", item.Name));   // One step to take back
        Lines.Add(item);
        LineNote = "";
        RunStateChanged();
        if (quiet) return true;
        Say?.Invoke(Loc.F("BarrelPlan.Added", item.Name));
        Show();
        return true;
    }

    int NextInk()
    {
        for (int i = 0; i < BarrelPlan.MaxLines; i++)
            if (Lines.All(l => l.Ink != i)) return i;
        return Lines.Count;
    }

    internal void RemoveLine(BarrelLineItem item)
    {
        if (Running || !Lines.Contains(item)) return;
        RememberLines(Loc.F("BarrelPlan.Removed", item.Name));   // One step to take back
        Lines.Remove(item);
        LineNote = "";
        Say?.Invoke(Loc.F("BarrelPlan.Removed", item.Name));
        RunStateChanged();
        Show();
    }

    [RelayCommand]
    void AddOwn()
    {
        if (CurrentLoad() is not { } s) return;
        AddLine(TradeLine.OfLoad(s.Doc.Snapshot()));
    }

    /// <summary>Adds the powder typed: the one whose name is the text, else the one only match of all its words.</summary>
    [RelayCommand]
    void AddTyped()
    {
        string text = TypedPowder.Trim();
        if (text.Length == 0) return;
        IReadOnlyList<PowderRow> rows;
        try { rows = PowderRows(); }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("listing the powders", e); rows = []; }
        var found = TradeoffViewModel.Match(rows, text);
        if (found.Count == 1)
        {
            if (AddLine(TradeLine.Of(found[0]))) TypedPowder = "";
            return;
        }
        LineNote = found.Count == 0 ? Loc.F("BarrelPlan.NoMatch", text) : Loc.F("BarrelPlan.ManyMatch", Format.Number(found.Count, 0), text);
        Say?.Invoke(LineNote);
    }

    // ── running ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The lengths to run (m), or null with a note when the range does not read.</summary>
    internal IReadOnlyList<double>? Lengths(XDocument load)
    {
        RangeNote = "";
        var u = LengthDef;
        if (!Format.TryParseShown(FromText, Loc.Culture, out double from) || !Format.TryParseShown(ToText, Loc.Culture, out double to))
        { RangeNote = Loc.T("BarrelPlan.RangeBad"); return null; }
        if (!int.TryParse(StepsText.Trim(), System.Globalization.NumberStyles.Integer, Loc.Culture, out int steps) || steps < BarrelPlan.MinSteps || steps > BarrelPlan.MaxSteps)
        { RangeNote = Loc.F("BarrelPlan.StepsBad", BarrelPlan.MinSteps, BarrelPlan.MaxSteps); return null; }
        var lengths = BarrelPlan.Lengths(u.ToBase(from), u.ToBase(to), steps, BarrelPlan.OwnLength(load));
        if (lengths == null) RangeNote = Loc.T("BarrelPlan.RangeBad");
        return lengths;
    }

    /// <summary>Stops the run going on (nothing is shown from it).</summary>
    [RelayCommand]
    public void Cancel() => _gate.Cancel();

    /// <summary>Runs every line at every length, through GMP's engine on background threads. The load is not changed. The
    /// result is dropped when the sheet was closed, the run cancelled or replaced, or the load changed before it came.</summary>
    [RelayCommand]
    public async Task RunPlan()
    {
        if (Running || !IsOpen) return;
        if (CurrentLoad() is not { } s) return;
        if (Lines.Count == 0) { RunNote = Loc.T("BarrelPlan.NoLines"); Say?.Invoke(RunNote); return; }
        var snapshot = s.Doc.Snapshot();
        if (Lines.Any(l => !l.Own) && PowderSynth.IsShotshell(snapshot)) { RunNote = Loc.T("BarrelPlan.Shotshell"); Say?.Invoke(RunNote); return; }
        var lines = new List<BarrelLine>();
        foreach (var l in Lines)
        {
            if (l.Own) { lines.Add(new BarrelLine(l.Line, LadderSweep.OwnValue(snapshot, LadderAxis.Charge))); continue; }
            if (ReadCharge(l.ChargeText) is not { } kg) { l.Tried = true; RunNote = Loc.F("BarrelPlan.ChargeBad", l.Name); Say?.Invoke(RunNote); return; }
            l.Stored = l.ChargeText;
            lines.Add(new BarrelLine(l.Line, kg));
        }
        if (Lengths(snapshot) is not { } lengths) { Say?.Invoke(RangeNote); return; }
        var settings = s.Settings;
        string stamp = RunGate.StampOf(snapshot);
        var ticket = _gate.Start(s, stamp);
        var token = ticket.Token;
        Running = true;
        RunNote = "";
        Progress = 0;
        int n = lines.Count * lengths.Count;
        ProgressText = Loc.F("BarrelPlan.Progress", Format.Number(0, 0), Format.Number(n, 0));
        BarrelRun? result = null;
        try
        {
            result = await RunWork(() => BarrelPlan.Run(snapshot, settings, lines, lengths, 0, done => UiJobs.Post(() =>
            {
                if (!_gate.Owns(ticket) || !IsOpen) return;
                Progress = (double)done / n;
                ProgressText = Loc.F("BarrelPlan.Progress", Format.Number(done, 0), Format.Number(n, 0));
            }), token));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("running the barrel length planner", e); }
        bool owned = _gate.Owns(ticket);
        bool current = _gate.Current(ticket, IsOpen, CurrentLoad(), () => CurrentLoad() is { } now ? RunGate.StampOf(now.Doc.Snapshot()) : "");
        _gate.Done(ticket);
        if (owned) { Running = false; ProgressText = ""; Progress = 0; }
        if (!current)
        {
            if (IsOpen && owned)
            {
                if (!ticket.Cancelled) ClearResult();
                RunNote = Loc.T(ticket.Cancelled ? "BarrelPlan.Cancelled" : "BarrelPlan.Changed");
                Say?.Invoke(RunNote);
            }
            return;
        }
        if (result == null) { ClearResult(); RunNote = Loc.T("BarrelPlan.NoResult"); Say?.Invoke(RunNote); return; }
        _run = result;
        Show();
        Say?.Invoke(Loc.F("BarrelPlan.RanSpoken", Format.Number(result.Ran, 0), Format.Number(n, 0), Format.Number(result.Refused, 0)));
    }

    void ClearResult()
    {
        _run = null;
        HasResult = false;
        Chart = TradeChartModel.Empty;
        ChartName = ResultHeader = CountsText = AxisKey = FootText = "";
        Legend.Clear();
        Summaries.Clear();
        Rows.Clear();
        Headers.Clear();
        TableChoices.Clear();
    }

    // ── showing ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>An axis's value of a point in the shown units; NaN where there is none (a refused run; the burnout of a powder
    /// still burning at the muzzle).</summary>
    public static double ShownValue(BarrelPoint p, BarrelAxis axis, UnitSet units)
    {
        if (!p.Ran) return double.NaN;
        return axis switch
        {
            BarrelAxis.Velocity => units.Result(Quantity.Velocity).FromBase(p.VelocityMs),
            BarrelAxis.MuzzlePressure => units.Result(Quantity.Pressure).FromBase(p.MuzzlePressureBar),
            BarrelAxis.Energy => units.Result(Quantity.Energy).FromBase(p.EnergyJ),
            BarrelAxis.Burnt => p.Burnt * 100,
            BarrelAxis.Burnout => p.BurnoutInBarrel ? units.Result(Quantity.Length).FromBase(p.BurnoutM) : double.NaN,
            BarrelAxis.Pressure => units.Result(Quantity.Pressure).FromBase(p.PressureBar),
            _ => double.NaN,
        };
    }

    /// <summary>An axis's unit as shown: GMP's result units (pressure in GMP's units, never CUP), "%" for the powder burnt.</summary>
    public static string AxisUnit(BarrelAxis axis, UnitSet units) => axis switch
    {
        BarrelAxis.Velocity => Format.Label(units.Result(Quantity.Velocity)),
        BarrelAxis.MuzzlePressure or BarrelAxis.Pressure => Format.Label(units.Result(Quantity.Pressure)),
        BarrelAxis.Energy => Format.Label(units.Result(Quantity.Energy)),
        BarrelAxis.Burnt => "%",
        _ => Format.Label(units.Result(Quantity.Length)),
    };

    static int Decimals(BarrelAxis axis, UnitSet units) => axis switch
    {
        BarrelAxis.Velocity => FinderCsv.VelocityDecimals,
        BarrelAxis.MuzzlePressure or BarrelAxis.Pressure => FinderCsv.PressureDecimals,
        BarrelAxis.Energy => 0,
        BarrelAxis.Burnt => 1,
        _ => FinderCsv.BurnoutDecimals(units.Result(Quantity.Length)),
    };

    static string Value(double shown, BarrelAxis axis, UnitSet units) => $"{Format.Number(shown, Decimals(axis, units))} {AxisUnit(axis, units)}";

    string Length(double m) => $"{Format.In(m, LengthDef, LengthDecimals)} {LengthUnit}";

    /// <summary>The run as it shows now: the axes chosen, the units shown, a line removed since the run left out.</summary>
    void Show()
    {
        if (_run is not { } raw) return;
        var units = _units;
        var keep = Enumerable.Range(0, raw.Lines.Count).Where(i => Lines.Any(l => l.Line.Key == raw.Lines[i].Powder.Key)).ToList();
        if (keep.Count == 0) { ClearResult(); return; }
        var axis = AxisPick?.Axis ?? BarrelAxis.Velocity;
        var axis2 = Axis2Pick?.Axis is { } a2 && a2 != axis ? a2 : (BarrelAxis?)null;
        var pu = units.Result(Quantity.Pressure);
        double limit = raw.LimitBar;

        var series = new List<TradeSeries>();
        Legend.Clear();
        Summaries.Clear();
        int ran = 0, none = 0;
        foreach (int i in keep)
        {
            var line = raw.Lines[i];
            var chip = Lines.First(l => l.Line.Key == line.Powder.Key);
            string name = chip.Name;
            var points = new List<TradePoint>();
            int lineNone = 0, linePast = 0, burning = 0;
            foreach (var p in raw.Points[i])
            {
                bool past = p.Ran && limit > 0 && p.PressureBar >= limit;
                if (past) linePast++;
                if (!p.Ran) lineNone++;
                else if (!p.BurnoutInBarrel) burning++;
                points.Add(new TradePoint(LengthDef.FromBase(p.LengthM), ShownValue(p, axis, units),
                    axis2 is { } z ? ShownValue(p, z, units) : double.NaN, past, Readout(name, p, past, line, units)));
            }
            none += lineNone;
            ran += points.Count - lineNone;
            var shown = points.Where(p => p.HasY).Select(p => p.Y).ToList();
            string spoken = shown.Count == 0
                ? Loc.F("BarrelPlan.LineNoNumbers", name)
                : Loc.F("BarrelPlan.LineSpoken", name, AxisTitle(axis), Value(shown.Min(), axis, units), Value(shown.Max(), axis, units),
                    Format.Number(lineNone, 0), Format.Number(points.Count, 0));
            series.Add(new TradeSeries(chip.Ink, name, spoken, points));
            var notes = new List<string>();
            if (lineNone == points.Count) notes.Add(Loc.T("BarrelPlan.AllRefused"));
            else if (lineNone > 0) notes.Add(Loc.F("BarrelPlan.SomeRefused", Format.Number(lineNone, 0), Format.Number(points.Count, 0)));
            if (linePast > 0) notes.Add(Loc.F("BarrelPlan.SomePast", Format.Number(linePast, 0)));
            if (!line.Own) notes.Add(Loc.F("BarrelPlan.AtCharge", $"{Format.In(line.ChargeKg, Format.ChargeUnit(units), FinderCsv.ChargeDecimals(Format.ChargeUnit(units)))} {ChargeUnit}"));
            Legend.Add(new BarrelLegend(chip.Ink, name, string.Join(" · ", notes)));
            Summaries.Add(new BarrelSummary(chip.Ink, Summary(name, raw, raw.Points[i], units)));
        }
        foreach (var chip in Lines)
            if (!raw.Lines.Any(l => l.Powder.Key == chip.Line.Key))
                Legend.Add(new BarrelLegend(chip.Ink, chip.Name, Loc.T("BarrelPlan.NotRunYet")));
        FootText = raw.Bnp1 ? Loc.T("BarrelPlan.Bnp1Foot") : "";
        int ceilingAxis = limit > 0 ? axis == BarrelAxis.Pressure ? 1 : axis2 == BarrelAxis.Pressure ? 2 : 0 : 0;
        string limitShown = limit > 0 ? $"{Format.In(limit, pu, 0)} {Format.Label(pu)}" : "";
        Chart = new TradeChartModel(series)
        {
            XName = Loc.T("BarrelPlan.BarrelLength"), XUnit = LengthUnit,
            YName = AxisTitle(axis), YUnit = AxisUnit(axis, units),
            Y2Name = axis2 is { } y2 ? AxisTitle(y2) : "", Y2Unit = axis2 is { } y2u ? AxisUnit(y2u, units) : "",
            Ceiling = ceilingAxis > 0 ? pu.FromBase(limit) : double.NaN, CeilingAxis = ceilingAxis,
            CeilingLabel = limit > 0 ? Loc.F("BarrelPlan.LimitAt", limitShown) : "",
        };
        HasResult = true;
        var lengths = raw.LengthsM;
        string range = $"{Format.In(lengths.Min(), LengthDef, LengthDecimals)}–{Format.In(lengths.Max(), LengthDef, LengthDecimals)} {LengthUnit}";
        ResultHeader = raw.OwnIndex >= 0
            ? Loc.F("BarrelPlan.Header", Format.Number(lengths.Count, 0), range, Length(raw.OwnLengthM))
            : Loc.F("BarrelPlan.HeaderOutside", Format.Number(lengths.Count, 0), range, Length(raw.OwnLengthM));
        CountsText = Loc.F("BarrelPlan.Counts", Format.Number(ran, 0), Format.Number(ran + none, 0), Format.Number(none, 0));
        AxisKey = axis2 is { } k ? Loc.F("BarrelPlan.AxisKey", AxisTitle(axis), AxisTitle(k)) : "";
        ChartName = Loc.F("BarrelPlan.ChartName", AxisTitle(axis));
        // the table: one powder at a time, the one picked kept when it is still on the chart
        _quietAxes = true;
        string pick = TablePick?.Line.Key ?? "";
        TableChoices.Clear();
        foreach (int i in keep) TableChoices.Add(Lines.First(l => l.Line.Key == raw.Lines[i].Powder.Key));
        TablePick = TableChoices.FirstOrDefault(c => c.Line.Key == pick) ?? TableChoices.FirstOrDefault();
        _quietAxes = false;
        ShowTable();
    }

    /// <summary>How far a stretch of barrel is quoted for: an inch, or 10 mm.</summary>
    (double SpanM, string Text) Span => Inches ? (0.0254, Format.Number(1, 0)) : (0.010, Format.Number(10, 0));

    /// <summary>What a shorter barrel costs one powder, from the load's own barrel to the shortest length that ran, and where its
    /// powder burns out. Plain facts of the model: no length is pointed at.</summary>
    string Summary(string name, BarrelRun raw, IReadOnlyList<BarrelPoint> points, UnitSet units)
    {
        var vu = units.Result(Quantity.Velocity);
        var eu = units.Result(Quantity.Energy);
        var parts = new List<string>();
        int own = raw.OwnIndex;
        var shortest = points.Where(p => p.Ran).OrderBy(p => p.LengthM).FirstOrDefault();
        if (own < 0 || !points[own].Ran) parts.Add(Loc.F("BarrelPlan.LossNoOwn", name));
        else if (!shortest.Ran || shortest.LengthM >= points[own].LengthM) parts.Add(Loc.F("BarrelPlan.LossNone", name));
        else
        {
            var loss = BarrelPlan.Between(points[own], shortest);
            var (span, spanText) = Span;
            parts.Add(Loc.F("BarrelPlan.LossLine", name, Length(points[own].LengthM), Length(shortest.LengthM),
                Signed(loss.VelocityMs, vu, 0), Signed(loss.EnergyJ, eu, 0),
                Signed(-loss.VelocityPerM * span, vu, 1), Signed(-loss.EnergyPerM * span, eu, 1),
                $"{spanText} {LengthUnit}"));
        }
        if (points.Any(p => p.Ran))
            parts.Add(BarrelPlan.BurntOutFrom(points) is { } from
                ? Loc.F("BarrelPlan.BurnoutFrom", Length(from))
                : Loc.T("BarrelPlan.BurnoutNever"));
        parts.Add(Loc.T("BarrelPlan.ModelEstimate") + ".");
        return string.Join(" ", parts);
    }

    /// <summary>The table of the powder picked: one row per length, longest first, with the change against the load's own barrel
    /// and the velocity lost per inch (or 10 mm) going down to the next shorter length that ran.</summary>
    void ShowTable()
    {
        Rows.Clear();
        Headers.Clear();
        if (_run is not { } raw || TablePick is not { } pick) return;
        int li = -1;
        for (int i = 0; i < raw.Lines.Count; i++) if (raw.Lines[i].Powder.Key == pick.Line.Key) li = i;
        if (li < 0) return;
        var units = _units;
        var vu = units.Result(Quantity.Velocity);
        var pu = units.Result(Quantity.Pressure);
        var eu = units.Result(Quantity.Energy);
        var bu = units.Result(Quantity.Length);
        var (span, spanText) = Span;
        string[] headers =
        [
            Loc.F("BarrelPlan.Col.Length", Format.Whole(LengthUnit)), Loc.F("BarrelPlan.Col.Velocity", Format.Whole(vu)),
            Loc.F("BarrelPlan.Col.VsLoad", Format.Whole(vu)), Loc.F("BarrelPlan.Col.PerSpan", $"{spanText} {Format.Whole(LengthUnit)}", Format.Whole(vu)),
            Loc.F("BarrelPlan.Col.Pressure", Format.Whole(pu)), Loc.F("BarrelPlan.Col.MuzzlePressure", Format.Whole(pu)),
            Loc.F("BarrelPlan.Col.Energy", Format.Whole(eu)), Loc.F("BarrelPlan.Col.EnergyVsLoad", Format.Whole(eu)),
            Loc.T("BarrelPlan.Col.Burnt"), Loc.F("BarrelPlan.Col.Burnout", Format.Whole(bu)),
        ];
        foreach (var h in headers) Headers.Add(h);
        Columns = headers.Length;
        var points = raw.Points[li];
        int own = raw.OwnIndex;
        BarrelPoint? ownPoint = own >= 0 && points[own].Ran ? points[own] : null;
        var ranAsc = points.Where(p => p.Ran).OrderBy(p => p.LengthM).ToList();
        foreach (var p in points.Select((p, j) => (p, j)).OrderByDescending(x => x.p.LengthM))
        {
            var pt = p.p;
            bool isLoad = p.j == own;
            string lengthCell = Format.In(pt.LengthM, LengthDef, LengthDecimals);
            string[] cells;
            if (!pt.Ran)
                cells = [lengthCell, Loc.T("BarrelPlan.NoNumbers"), "", "", "", "", "", "", "", ""];
            else
            {
                int at = ranAsc.FindIndex(x => x.LengthM == pt.LengthM);
                string perSpan = at > 0 ? Signed(-BarrelPlan.Between(ranAsc[at - 1], pt).VelocityPerM * span, vu, 1) : "–";
                cells =
                [
                    lengthCell,
                    Format.In(pt.VelocityMs, vu, FinderCsv.VelocityDecimals),
                    ownPoint is { } o ? Signed(pt.VelocityMs - o.VelocityMs, vu, 0) : "–",
                    perSpan,
                    Format.In(pt.PressureBar, pu, FinderCsv.PressureDecimals),
                    Format.In(pt.MuzzlePressureBar, pu, FinderCsv.PressureDecimals),
                    Format.In(pt.EnergyJ, eu, 0),
                    ownPoint is { } o2 ? Signed(pt.EnergyJ - o2.EnergyJ, eu, 0) : "–",
                    Format.Number(pt.Burnt * 100, 1),
                    pt.BurnoutInBarrel ? Format.In(pt.BurnoutM, bu, FinderCsv.BurnoutDecimals(bu)) : Loc.T("BarrelPlan.Burning"),
                ];
            }
            var said = new List<string>();
            if (isLoad) said.Add(Loc.T("BarrelPlan.LoadsBarrel"));
            for (int c = 0; c < cells.Length; c++)
                if (cells[c].Length > 0) said.Add($"{headers[c]} {cells[c]}");
            said.Add(Loc.T("BarrelPlan.ModelEstimate"));
            Rows.Add(new BarrelRow(cells, isLoad, string.Join(", ", said)));
        }
    }

    /// <summary>A change in the shown unit with its sign (a true minus sign); "–" when there is none.</summary>
    static string Signed(double v, UnitDef u, int decimals)
    {
        if (!double.IsFinite(v)) return "–";
        string text = Format.Number(u.FromBase(v), decimals);
        return Format.Signed(v > 0 && text.Any(c => c is >= '1' and <= '9') ? "+" + text : text);
    }

    /// <summary>The words a point's readout shows: the powder, the length, every number of the run, and "model estimate".</summary>
    internal string Readout(string name, BarrelPoint p, bool past, BarrelLine line, UnitSet units)
    {
        var lines = new List<string> { name, $"{Loc.T("BarrelPlan.BarrelLength")} {Length(p.LengthM)}" };
        if (!line.Own)
        {
            var cu = Format.ChargeUnit(units);
            lines.Add(Loc.F("BarrelPlan.AtCharge", $"{Format.In(line.ChargeKg, cu, FinderCsv.ChargeDecimals(cu))} {Format.Label(cu)}"));
        }
        if (!p.Ran) lines.Add(Loc.T("BarrelPlan.NoNumbers"));
        else
            foreach (var a in Enum.GetValues<BarrelAxis>())
            {
                double v = ShownValue(p, a, units);
                if (a == BarrelAxis.Burnout && !double.IsFinite(v)) { lines.Add(Loc.T("BarrelPlan.StillBurning")); continue; }
                string text = $"{AxisTitle(a)} {Value(v, a, units)}";
                if (a == BarrelAxis.Pressure && past) text += " · " + Loc.T("BarrelPlan.PastLimit");
                lines.Add(text);
            }
        lines.Add(Loc.T("BarrelPlan.ModelEstimate"));
        return string.Join("\n", lines);
    }
}
