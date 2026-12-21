using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Card;

namespace Ogive.Features.Explorer;

/// <summary>One line chosen for the chart: the powder, its colour and marker by its place, and what its remove button says.</summary>
public sealed partial class TradeLineItem(TradeLine line, TradeoffViewModel owner) : ObservableObject
{
    public TradeLine Line { get; } = line;
    [ObservableProperty] int _ink;
    public string Name => Line.Own ? Loc.F("Explorer.Trade.OwnLine", Line.Text) : Line.Text;
    public string RemoveName => Loc.F("Explorer.Trade.RemoveName", Name);
    [RelayCommand] void Remove() => owner.RemoveLine(this);
    public void Relocalize() { OnPropertyChanged(nameof(Name)); OnPropertyChanged(nameof(RemoveName)); }
}

/// <summary>A row of the powder finder to add as a line.</summary>
public sealed record TradeFinderPick(PowderRow Powder, string Title)
{
    public override string ToString() => Title;
}

/// <summary>An axis to choose (null: no second axis).</summary>
public sealed partial class TradeAxisChoice(TradeAxis? axis) : ObservableObject
{
    public TradeAxis? Axis { get; } = axis;
    public string Title => Axis is { } a ? Loc.T("Explorer.Trade.Axis." + a) : Loc.T("Explorer.Trade.NoSecond");
    public void Relocalize() => OnPropertyChanged(nameof(Title));
    public override string ToString() => Title;
}

/// <summary>One line of the chart's legend: its ink, its name, and a plain note (runs refused, past the ceiling).</summary>
public sealed record TradeLegend(int Ink, string Name, string Note)
{
    public bool HasNote => Note.Length > 0;
}

/// <summary>The Explorer sheet's Trade-off region. Up to six powders (the load's own, rows of the
/// powder finder, or typed) over a charge range (typed, or the load's saved ladder), each point one plain run of GMP's
/// engine on a changed copy of the load (<see cref="Tradeoff"/>, on the batch runner's threads). The y axis is chosen
/// (velocity, peak pressure, fill, burnout, barrel time), with an optional second one; the sheet's pressure ceiling is drawn
/// on the pressure axis and a point past it is drawn hollow, never hidden. Every number is labelled a model estimate. A
/// one-page PDF (A4 or Letter) and a CSV. Nothing here changes the load; a late result never writes into a closed sheet or
/// a changed load (<see cref="RunGate"/>).</summary>
public sealed partial class TradeoffViewModel : ObservableObject
{
    readonly ExplorerViewModel _owner;
    readonly RunGate _gate = new();
    TradeRun? _run;
    string _runStamp = "";
    object? _loadFor;
    IReadOnlyList<double>? _ladder;

    public TradeoffViewModel(ExplorerViewModel owner)
    {
        _owner = owner;
        AxisChoices = [.. Enum.GetValues<TradeAxis>().Select(a => new TradeAxisChoice(a))];
        Axis2Choices = [new TradeAxisChoice(null), .. Enum.GetValues<TradeAxis>().Select(a => new TradeAxisChoice(a))];
        _axisPick = AxisChoices[0];
        _axis2Pick = Axis2Choices[0];
        owner.Reloaded += OwnerReloaded;
        owner.PropertyChanged += OwnerChanged;
        if (owner.IsOpen) Reset();
    }

    /// <summary>Runs the work (tests run it on their own thread or hold it).</summary>
    public Func<Func<TradeRun>, Task<TradeRun>> RunWork { get; set; } = work => Task.Run(work);
    /// <summary>Asks where to save (title, file name, "pdf" or "csv"); null: not saved.</summary>
    public Func<string, string, string, Task<string?>>? PickSave { get; set; }
    /// <summary>The paper was chosen (the shell keeps it with the card's).</summary>
    public Action<CardPaper>? PaperChosen { get; set; }
    /// <summary>The PDF or CSV being written (one at a time; the quit waits for it).</summary>
    public Task Writing { get; private set; } = Task.CompletedTask;

    public ObservableCollection<TradeLineItem> Lines { get; } = [];
    public ObservableCollection<TradeFinderPick> FinderPicks { get; } = [];
    public IReadOnlyList<TradeAxisChoice> AxisChoices { get; }
    public IReadOnlyList<TradeAxisChoice> Axis2Choices { get; }
    public ObservableCollection<TradeLegend> Legend { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLineNote))] string _lineNote = "";
    [ObservableProperty] TradeFinderPick? _finderPick;
    [ObservableProperty] bool _hasFinderPicks;
    [ObservableProperty] string _typedPowder = "";
    [ObservableProperty] bool _canAdd = true;
    [ObservableProperty] bool _canAddOwn;
    [ObservableProperty] string _fromText = "";
    [ObservableProperty] string _toText = "";
    [ObservableProperty] string _stepsText = Tradeoff.DefaultSteps.ToString(System.Globalization.CultureInfo.InvariantCulture);
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanType))] bool _useLadder;
    [ObservableProperty] bool _hasLadder;
    [ObservableProperty] string _ladderText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRangeNote))] string _rangeNote = "";
    [ObservableProperty] TradeAxisChoice _axisPick;
    [ObservableProperty] TradeAxisChoice _axis2Pick;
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
    [ObservableProperty] string _ceilingText = "";
    [ObservableProperty] string _axisKey = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsA4))] bool _isLetter;

    public bool HasLineNote => LineNote.Length > 0;
    public bool HasRangeNote => RangeNote.Length > 0;
    public bool HasRunNote => RunNote.Length > 0;
    public bool CanType => !UseLadder && !Running;
    public bool IsA4 => !IsLetter;
    public CardPaper Paper => IsLetter ? CardPaper.Letter : CardPaper.A4;
    public string ChargeUnit => Format.Label(Format.ChargeUnit(_owner.Units));
    /// <summary>The run shown (tests; null: none).</summary>
    public TradeRun? Run => _run;

    static string AxisTitle(TradeAxis a) => Loc.T("Explorer.Trade.Axis." + a);

    public void SetPaper(CardPaper paper) => IsLetter = paper == CardPaper.Letter;
    [RelayCommand] void UseA4() { IsLetter = false; PaperChosen?.Invoke(CardPaper.A4); }
    [RelayCommand] void UseLetter() { IsLetter = true; PaperChosen?.Invoke(CardPaper.Letter); }

    bool _quietAxes;
    partial void OnAxisPickChanged(TradeAxisChoice value) { if (!_quietAxes) Show(); }
    partial void OnAxis2PickChanged(TradeAxisChoice value) { if (!_quietAxes) Show(); }
    partial void OnRunningChanged(bool value) => RunStateChanged();

    // ── the sheet ────────────────────────────────────────────────────────────────────────────────────────────

    void OwnerChanged(object? sender, PropertyChangedEventArgs e)
    {
        // the finder's rows as they are when the region is shown (its run, filter and sort may have changed)
        if (e.PropertyName == nameof(ExplorerViewModel.IsTradeoffTab) && _owner.IsTradeoffTab) { FillFinderPicks(); return; }
        if (e.PropertyName != nameof(ExplorerViewModel.IsOpen)) return;
        if (_owner.IsOpen) Reset();
        else Stop();
    }

    /// <summary>The sheet filled again (opened, another language or units, the ceiling changed, undo): the words and the
    /// chart again; a result of another load, or of the load as it was before an edit, is cleared.</summary>
    void OwnerReloaded()
    {
        if (!_owner.IsOpen) return;
        Relocalize();
        if (_run != null && (_owner.CurrentLoad() is not { } s || !ReferenceEquals(s, _loadFor) || RunGate.StampOf(s.Doc.Snapshot()) != _runStamp))
            ClearResult();
        RunStateChanged();
        Show();
    }

    void Relocalize()
    {
        foreach (var c in AxisChoices.Concat(Axis2Choices)) c.Relocalize();
        OnPropertyChanged(nameof(ChargeUnit));
        foreach (var l in Lines) l.Relocalize();
        FillFinderPicks();
        ShowLadder();
    }

    /// <summary>The sheet opened on a load: the load's own powder as the one line, its saved ladder as the range when it has
    /// one (else the ladder page's default range), velocity on the first axis and no second, nothing shown.</summary>
    void Reset()
    {
        Stop();
        ClearResult();
        Lines.Clear();
        RunNote = LineNote = RangeNote = "";
        TypedPowder = "";
        var s = _owner.CurrentLoad();
        _loadFor = s;
        _ladder = null;
        FromText = ToText = "";
        StepsText = Tradeoff.DefaultSteps.ToString(Loc.Culture);
        if (s != null)
        {
            var snapshot = s.Doc.Snapshot();
            AddLine(TradeLine.OfLoad(snapshot), quiet: true);
            try { _ladder = LadderSweep.SavedCharges(snapshot); }
            catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("reading the saved ladder", e); }
            if (Tradeoff.DefaultRange(snapshot) is { } range)
            {
                var cu = Format.ChargeUnit(_owner.Units);
                int d = FinderCsv.ChargeDecimals(cu);
                FromText = Format.In(range.FromKg, cu, d).Replace(Loc.Culture.NumberFormat.NumberGroupSeparator, "");
                ToText = Format.In(range.ToKg, cu, d).Replace(Loc.Culture.NumberFormat.NumberGroupSeparator, "");
            }
        }
        HasLadder = _ladder is { Count: >= 2 };
        UseLadder = HasLadder;
        OnPropertyChanged(nameof(ChargeUnit));   // the sheet may have opened in other units than last time
        _quietAxes = true;
        AxisPick = AxisChoices[0];
        Axis2Pick = Axis2Choices[0];
        _quietAxes = false;
        FillFinderPicks();
        ShowLadder();
        RunStateChanged();
    }

    void ShowLadder()
    {
        if (_ladder is not { Count: >= 2 } l) { LadderText = Loc.T("Explorer.Trade.NoLadder"); return; }
        var cu = Format.ChargeUnit(_owner.Units);
        int d = FinderCsv.ChargeDecimals(cu);
        LadderText = Loc.F("Explorer.Trade.LadderRange", Format.Number(l.Count, 0),
            $"{Format.In(l[0], cu, d)} {Format.Label(cu)}", $"{Format.In(l[^1], cu, d)} {Format.Label(cu)}");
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
        CanRun = _owner.IsOpen && _owner.CurrentLoad() != null && !Running && Lines.Count > 0;
        CanAdd = Lines.Count < Tradeoff.MaxLines && !Running;
        CanAddOwn = CanAdd && _owner.CurrentLoad() != null && Lines.All(l => !l.Line.Own);
    }

    // ── the lines ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The finder's rows as they are shown (its filter and sort), to pick from.</summary>
    public void FillFinderPicks()
    {
        string keep = FinderPick is { } p ? TradeLine.KeyOf(p.Powder) : "";
        FinderPicks.Clear();
        foreach (var r in _owner.ShownRows()) FinderPicks.Add(new TradeFinderPick(r.Powder, r.Text));
        HasFinderPicks = FinderPicks.Count > 0;
        FinderPick = FinderPicks.FirstOrDefault(x => TradeLine.KeyOf(x.Powder) == keep) ?? FinderPicks.FirstOrDefault();
    }

    /// <summary>Adds a line; false (and says why) at the limit of six or when it is already there.</summary>
    public bool AddLine(TradeLine line, bool quiet = false)
    {
        if (Lines.Any(l => l.Line.Key == line.Key))
        {
            LineNote = Loc.F("Explorer.Trade.Already", line.Text);
            if (!quiet) _owner.Say?.Invoke(LineNote);
            return false;
        }
        if (Lines.Count >= Tradeoff.MaxLines)
        {
            LineNote = Loc.F("Explorer.Trade.AtLimit", Format.Number(Tradeoff.MaxLines, 0));
            if (!quiet) _owner.Say?.Invoke(LineNote);
            return false;
        }
        Lines.Add(new TradeLineItem(line, this) { Ink = NextInk() });
        LineNote = "";
        if (!quiet) _owner.Say?.Invoke(Loc.F("Explorer.Trade.Added", Lines[^1].Name));
        RunStateChanged();
        return true;
    }

    /// <summary>The first colour no line has (a line keeps its colour when another is removed).</summary>
    int NextInk()
    {
        for (int i = 0; i < Tradeoff.MaxLines; i++)
            if (Lines.All(l => l.Ink != i)) return i;
        return Lines.Count;
    }

    internal void RemoveLine(TradeLineItem item)
    {
        if (Running) return;
        if (!Lines.Remove(item)) return;
        LineNote = "";
        _owner.Say?.Invoke(Loc.F("Explorer.Trade.Removed", item.Name));
        RunStateChanged();
        Show();
    }

    [RelayCommand]
    void AddOwn()
    {
        if (_owner.CurrentLoad() is not { } s) return;
        AddLine(TradeLine.OfLoad(s.Doc.Snapshot()));
        Show();
    }

    [RelayCommand]
    void AddFromFinder()
    {
        if (FinderPick is not { } pick) { LineNote = Loc.T("Explorer.Trade.RunFinderFirst"); _owner.Say?.Invoke(LineNote); return; }
        AddLine(TradeLine.Of(pick.Powder));
        Show();
    }

    /// <summary>Adds the powder typed: the one whose name (maker, name and lot) is the text, else the one only match of all
    /// its words. Says so when none or several match.</summary>
    [RelayCommand]
    void AddTyped()
    {
        string text = TypedPowder.Trim();
        if (text.Length == 0) return;
        IReadOnlyList<PowderRow> rows;
        try { rows = _owner.PowderRows(); }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("listing the powders", e); rows = []; }
        var found = Match(rows, text);
        if (found.Count == 1)
        {
            if (AddLine(TradeLine.Of(found[0]))) TypedPowder = "";
            Show();
            return;
        }
        LineNote = found.Count == 0 ? Loc.F("Explorer.Trade.NoMatch", text) : Loc.F("Explorer.Trade.ManyMatch", Format.Number(found.Count, 0), text);
        _owner.Say?.Invoke(LineNote);
    }

    /// <summary>The rows the typed text names: an exact name (with or without the maker) first, else every row that has all
    /// the words.</summary>
    internal static IReadOnlyList<PowderRow> Match(IReadOnlyList<PowderRow> rows, string text)
    {
        var cmp = StringComparison.CurrentCultureIgnoreCase;
        var exact = rows.Where(r => string.Equals(PowderSynth.Text(r), text, cmp) || string.Equals(r.Info.Name, text, cmp)).ToList();
        if (exact.Count > 0) return exact;
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return rows.Where(r => words.All(w => PowderSynth.Text(r).Contains(w, cmp))).ToList();
    }

    // ── running ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The charges to run (kg), or null with a note when the range does not read.</summary>
    internal IReadOnlyList<double>? Charges()
    {
        RangeNote = "";
        if (UseLadder && _ladder is { Count: >= 2 } l) return l;
        var cu = Format.ChargeUnit(_owner.Units);
        if (!Format.TryParseShown(FromText, Loc.Culture, out double from) || !Format.TryParseShown(ToText, Loc.Culture, out double to))
        { RangeNote = Loc.T("Explorer.Trade.RangeBad"); return null; }
        if (!int.TryParse(StepsText.Trim(), System.Globalization.NumberStyles.Integer, Loc.Culture, out int steps) || steps < Tradeoff.MinSteps || steps > Tradeoff.MaxSteps)
        { RangeNote = Loc.F("Explorer.Trade.StepsBad", Tradeoff.MinSteps, Tradeoff.MaxSteps); return null; }
        var charges = Tradeoff.Range(cu.ToBase(from), cu.ToBase(to), steps);
        if (charges == null) RangeNote = Loc.T("Explorer.Trade.RangeBad");
        return charges;
    }

    /// <summary>Stops the run going on (nothing is shown from it).</summary>
    [RelayCommand]
    public void Cancel() => _gate.Cancel();

    /// <summary>Runs every line over the range, through GMP's engine on background threads. The load is not changed. The
    /// result is dropped when the sheet was closed, the run cancelled or replaced, or the load changed before it came.</summary>
    [RelayCommand]
    public async Task RunTradeoff()
    {
        if (Running || !_owner.IsOpen) return;
        if (!_owner.Commit()) return;
        if (_owner.CurrentLoad() is not { } s) return;
        if (Lines.Count == 0) { RunNote = Loc.T("Explorer.Trade.NoLines"); _owner.Say?.Invoke(RunNote); return; }
        var snapshot = s.Doc.Snapshot();
        if (Lines.Any(l => !l.Line.Own) && PowderSynth.IsShotshell(snapshot)) { RunNote = Loc.T("Explorer.Trade.Shotshell"); _owner.Say?.Invoke(RunNote); return; }
        if (Charges() is not { } charges) { _owner.Say?.Invoke(RangeNote); return; }
        var lines = Lines.Select(l => l.Line).ToList();
        var settings = s.Settings;
        string stamp = RunGate.StampOf(snapshot);
        var ticket = _gate.Start(s, stamp);
        var token = ticket.Token;
        Running = true;
        RunNote = "";
        Progress = 0;
        int n = lines.Count * charges.Count;
        ProgressText = Loc.F("Explorer.Trade.Progress", Format.Number(0, 0), Format.Number(n, 0));
        TradeRun? result = null;
        try
        {
            result = await RunWork(() => Tradeoff.Run(snapshot, settings, lines, charges, 0, 0, done => UiJobs.Post(() =>
            {
                if (!_gate.Owns(ticket) || !_owner.IsOpen) return;
                Progress = (double)done / n;
                ProgressText = Loc.F("Explorer.Trade.Progress", Format.Number(done, 0), Format.Number(n, 0));
            }), token));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("running the trade-off", e); }
        bool owned = _gate.Owns(ticket);
        bool current = _gate.Current(ticket, _owner.IsOpen, _owner.CurrentLoad(), () => _owner.CurrentLoad() is { } now ? RunGate.StampOf(now.Doc.Snapshot()) : "");
        _gate.Done(ticket);
        if (owned) { Running = false; ProgressText = ""; Progress = 0; }
        if (!current)
        {
            if (_owner.IsOpen && owned)
            {
                if (!ticket.Cancelled) ClearResult();
                RunNote = Loc.T(ticket.Cancelled ? "Explorer.Cancelled" : "Explorer.Trade.Changed");
                _owner.Say?.Invoke(RunNote);
            }
            return;
        }
        if (result == null) { ClearResult(); RunNote = Loc.T("Explorer.NoResult"); _owner.Say?.Invoke(RunNote); return; }
        _run = result;
        _runBnp1 = settings.Model == Grt.Engine.InteriorModel.Bnp1;
        _runStamp = stamp;
        _loadFor = s;
        Show();
        _owner.Say?.Invoke(Loc.F("Explorer.Trade.RanSpoken", Format.Number(result.Ran, 0), Format.Number(n, 0), Format.Number(result.Refused + result.OutOfRange, 0)));
    }

    bool _runBnp1;

    /// <summary>The line under the chart in BNP1 mode: every point uses the load's own burn rate (empty in Gordon's model).</summary>
    [ObservableProperty] string _footText = "";

    void ClearResult()
    {
        _run = null;
        _runBnp1 = false;
        FootText = "";
        _runStamp = "";
        HasResult = false;
        Chart = TradeChartModel.Empty;
        ChartName = ResultHeader = CountsText = CeilingText = AxisKey = "";
        Legend.Clear();
    }

    // ── showing ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The run as it shows now: with the sheet's ceiling now (a run does not depend on it, so a new ceiling only
    /// redraws), the axes chosen and the units shown. A line removed since the run is left out.</summary>
    void Show()
    {
        if (_run is not { } raw) return;
        var units = _owner.Units;
        double ceiling = _owner.Ceiling(out _);
        var keep = Enumerable.Range(0, raw.Lines.Count).Where(i => Lines.Any(l => l.Line.Key == raw.Lines[i].Key)).ToList();
        if (keep.Count == 0) { ClearResult(); return; }
        var axis = AxisPick?.Axis ?? TradeAxis.Velocity;
        var axis2 = Axis2Pick?.Axis is { } a2 && a2 != axis ? a2 : (TradeAxis?)null;
        var cu = Format.ChargeUnit(units);
        int cd = FinderCsv.ChargeDecimals(cu);
        var pu = units.Result(Quantity.Pressure);
        string Value(double shownValue, TradeAxis ax) => $"{Format.Number(shownValue, Tradeoff.ShownDecimals(ax, units))} {Tradeoff.Unit(ax, units)}";

        var series = new List<TradeSeries>();
        Legend.Clear();
        int past = 0, noNumbers = 0, ran = 0;
        foreach (int i in keep)
        {
            var line = raw.Lines[i];
            var chip = Lines.First(l => l.Line.Key == line.Key);
            int ink = chip.Ink;
            string name = chip.Name;
            var points = new List<TradePoint>();
            int linePast = 0, lineNone = 0;
            foreach (var r in raw.Rows[i])
            {
                bool isPast = Tradeoff.IsPast(r, ceiling);
                if (isPast) linePast++;
                if (!r.Ran) lineNone++;
                points.Add(new TradePoint(cu.FromBase(r.ChargeKg), Tradeoff.Shown(r, axis, units),
                    axis2 is { } z ? Tradeoff.Shown(r, z, units) : double.NaN, isPast, Readout(name, r, isPast, units)));
            }
            past += linePast;
            noNumbers += lineNone;
            ran += raw.Rows[i].Count - lineNone;
            var shown = points.Where(p => p.HasY).Select(p => p.Y).ToList();
            string spoken = shown.Count == 0
                ? Loc.F("Explorer.Trade.LineNoNumbers", name)
                : Loc.F("Explorer.Trade.LineSpoken", name, AxisTitle(axis), Value(shown.Min(), axis), Value(shown.Max(), axis),
                    Format.Number(linePast, 0), Format.Number(lineNone, 0), Format.Number(points.Count, 0));
            series.Add(new TradeSeries(ink, name, spoken, points));
            var notes = new List<string>();
            if (lineNone == points.Count) notes.Add(Loc.T("Explorer.Trade.AllRefused"));
            else if (lineNone > 0) notes.Add(Loc.F("Explorer.Trade.SomeRefused", Format.Number(lineNone, 0), Format.Number(points.Count, 0)));
            if (linePast > 0) notes.Add(Loc.F("Explorer.Trade.SomePast", Format.Number(linePast, 0)));
            if (shown.Count < points.Count - lineNone && axis == TradeAxis.Burnout) notes.Add(Loc.T("Explorer.StillBurning"));
            Legend.Add(new TradeLegend(ink, name, string.Join(" ", notes)));
        }
        // a line added after the run is not on the chart: its chip colour is listed with "not run yet"
        foreach (var chip in Lines)
            if (!raw.Lines.Any(l => l.Key == chip.Line.Key))
                Legend.Add(new TradeLegend(chip.Ink, chip.Name, Loc.T("Explorer.Trade.NotRunYet")));
        FootText = _runBnp1 ? Loc.T("Explorer.Trade.Bnp1Foot") : "";
        int ceilingAxis = ceiling > 0 ? axis == TradeAxis.Pressure ? 1 : axis2 == TradeAxis.Pressure ? 2 : 0 : 0;
        string ceilingShown = ceiling > 0 ? $"{Format.In(ceiling, pu, 0)} {Format.Label(pu)}" : "";
        Chart = new TradeChartModel(series)
        {
            XName = Loc.T("Explorer.Col.Charge"), XUnit = Format.Label(cu),
            YName = AxisTitle(axis), YUnit = Tradeoff.Unit(axis, units),
            Y2Name = axis2 is { } y2 ? AxisTitle(y2) : "", Y2Unit = axis2 is { } y2u ? Tradeoff.Unit(y2u, units) : "",
            Ceiling = ceilingAxis > 0 ? pu.FromBase(ceiling) : double.NaN, CeilingAxis = ceilingAxis,
            CeilingLabel = ceiling > 0 ? Loc.F("Explorer.Trade.CeilingAt", ceilingShown) : "",
        };
        HasResult = true;
        var charges = raw.ChargesKg;
        string range = $"{Format.In(charges.Min(), cu, cd)}–{Format.In(charges.Max(), cu, cd)} {Format.Label(cu)}";
        ResultHeader = Loc.F("Explorer.Trade.Header", Format.Number(series.Count, 0), Format.Number(charges.Count, 0), range);
        CountsText = Loc.F("Explorer.Trade.Counts", Format.Number(ran, 0), Format.Number(past, 0), Format.Number(noNumbers, 0));
        CeilingText = ceiling > 0
            ? Loc.F("Explorer.Trade.CeilingFrom", ceilingShown, _owner.CeilingSourcePlain)
              + (ceilingAxis == 0 ? " " + Loc.T("Explorer.Trade.CeilingNotDrawn") : "")
            : Loc.T("Explorer.Trade.NoCeiling");
        AxisKey = axis2 is { } k ? Loc.F("Explorer.Trade.AxisKey", AxisTitle(axis), AxisTitle(k)) : "";
        ChartName = Loc.F("Explorer.Trade.ChartName", AxisTitle(axis), Format.Number(series.Count, 0));
    }

    /// <summary>The words a point's readout shows: the powder, the charge, every number of the run, and "model estimate".</summary>
    internal static string Readout(string name, BatchRow r, bool past, UnitSet units)
    {
        var cu = Format.ChargeUnit(units);
        var lines = new List<string> { name, $"{Loc.T("Explorer.Col.Charge")} {Format.In(r.ChargeKg, cu, FinderCsv.ChargeDecimals(cu))} {Format.Label(cu)}" };
        if (!r.Ran) lines.Add(TradeoffCsv.Note(r));
        else
        {
            foreach (var a in Enum.GetValues<TradeAxis>())
            {
                double v = Tradeoff.Shown(r, a, units);
                if (a == TradeAxis.Burnout && !double.IsFinite(v)) { lines.Add(Loc.T("Explorer.StillBurning")); continue; }
                if (a == TradeAxis.BarrelTime && !double.IsFinite(v)) { lines.Add(Loc.T("Explorer.Trade.NoLeadTime")); continue; }
                string text = $"{AxisTitle(a)} {Format.Number(v, Tradeoff.ShownDecimals(a, units))} {Tradeoff.Unit(a, units)}";
                if (a == TradeAxis.Pressure && past) text += " · " + Loc.T("Explorer.Trade.PastCeiling");
                lines.Add(text);
            }
            if (r.ChargeTooHigh) lines.Add(Loc.T("Explorer.Trade.TooMuch"));
        }
        lines.Add(Loc.T("Explorer.ModelEstimate"));
        return string.Join("\n", lines);
    }

    // ── the PDF and the CSV ──────────────────────────────────────────────────────────────────────────────────

    string BaseName => _owner.LoadTitle.Length > 0 ? _owner.LoadTitle : Loc.T("Explorer.Title");

    /// <summary>What the printed page holds, every text in the user's language and units; null with no result.</summary>
    public TradeoffSheet? Sheet()
    {
        if (!HasResult || _run == null) return null;
        var notes = new List<string> { Loc.T("Explorer.Trade.ModelNote"), Loc.T("Explorer.Trade.NotALoad"), Loc.T("Explorer.Trade.NotAdvice") };
        if (FootText.Length > 0) notes.Insert(2, FootText);
        string footer = string.Join(" · ", new[] { BaseName, Loc.T("Explorer.ModelEstimate"), DateTime.Now.ToString("d", Loc.Culture) });
        return new TradeoffSheet(Loc.T("Explorer.Trade.PdfHeading"), BaseName, ResultHeader, CountsText, Chart,
            Legend.ToList(), AxisKey, CeilingText, notes, footer);
    }

    string PdfName => Format.FileName(Loc.F("Explorer.Trade.FileName", BaseName), "Trade-off") + ".pdf";
    string CsvName => Format.FileName(Loc.F("Explorer.Trade.FileName", BaseName), "Trade-off") + ".csv";

    /// <summary>The shown run as CSV text (null with no result), with the sheet's ceiling now.</summary>
    public string? Csv()
    {
        if (!HasResult || _run is not { } raw) return null;
        var keep = Enumerable.Range(0, raw.Lines.Count).Where(i => Lines.Any(l => l.Line.Key == raw.Lines[i].Key)).ToList();
        var run = raw.Only(keep, _owner.Ceiling(out _));
        return TradeoffCsv.Csv(run, _owner.Units, BaseName, _owner.CeilingSourcePlain);
    }

    [RelayCommand]
    public async Task SavePdf()
    {
        if (!Writing.IsCompleted) { _owner.Say?.Invoke(Loc.T("Explorer.StillWriting")); return; }
        if (Sheet() is not { } sheet) { _owner.Say?.Invoke(Loc.T("Explorer.Trade.NothingToSave")); return; }
        if (PickSave == null || await PickSave(Loc.T("Explorer.Trade.PdfTitle"), PdfName, "pdf") is not { } path) return;
        var paper = Paper;
        try
        {
            Writing = Task.Run(() => TradeoffPdf.Write(sheet, path, paper));
            await Writing;
            _owner.Say?.Invoke(Loc.F("Shell.Saved0", Path.GetFileName(path)));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { _owner.SayProblem?.Invoke(Loc.F("Shell.CouldntSave0", Trouble.Reason(e)), e); }
    }

    [RelayCommand]
    public async Task Print()
    {
        if (!Writing.IsCompleted) { _owner.Say?.Invoke(Loc.T("Explorer.StillWriting")); return; }
        if (Sheet() is not { } sheet) { _owner.Say?.Invoke(Loc.T("Explorer.Trade.NothingToSave")); return; }
        var paper = Paper;
        try
        {
            string path = CardPdf.PrintPath(PdfName);
            Writing = Task.Run(() => TradeoffPdf.Write(sheet, path, paper));
            await Writing;
            switch (CardPrinter.Print(path))
            {
                case PrintResult.Printed: _owner.Say?.Invoke(Loc.T("Explorer.Trade.SentToPrinter")); break;
                case PrintResult.Opened: _owner.Say?.Invoke(Loc.T("Explorer.Trade.OpenedToPrint")); break;
                default: _owner.SayProblem?.Invoke(Loc.T("Explorer.Trade.CouldNotPrint"), null); break;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { _owner.SayProblem?.Invoke(Loc.F("Explorer.Trade.CouldNotPrint0", Trouble.Reason(e)), e); }
    }

    [RelayCommand]
    public async Task ExportCsv()
    {
        if (!Writing.IsCompleted) { _owner.Say?.Invoke(Loc.T("Explorer.StillWriting")); return; }
        if (Csv() is not { } text) { _owner.Say?.Invoke(Loc.T("Explorer.Trade.NothingToSave")); return; }
        if (PickSave == null || await PickSave(Loc.T("Explorer.Trade.CsvTitle"), CsvName, "csv") is not { } path) return;
        try
        {
            Writing = Task.Run(() => AtomicFile.WriteAllText(path, text, new System.Text.UTF8Encoding(true)));
            await Writing;
            _owner.Say?.Invoke(Loc.F("Shell.Saved0", Path.GetFileName(path)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _owner.SayProblem?.Invoke(Loc.F("Shell.CouldntSave0", Trouble.Reason(e)), e); }
    }
}
