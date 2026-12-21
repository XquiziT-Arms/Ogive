using System.Collections.ObjectModel;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Traces;

/// <summary>A trace in the load's library, as listed: its name, its date, charge and points, whether it is the one drawn.</summary>
public sealed partial class TraceItem : ObservableObject
{
    internal TraceItem(string id, Action<TraceItem> select, Action<TraceItem> delete)
    {
        Id = id;
        SelectCommand = new RelayCommand(() => select(this));
        DeleteCommand = new RelayCommand(() => delete(this));
    }

    public string Id { get; }
    [ObservableProperty] string _title = "";
    [ObservableProperty] string _detail = "";
    [ObservableProperty] bool _on;
    public string DeleteName => Loc.F("Traces.DeleteOne", Title);
    public IRelayCommand SelectCommand { get; }
    public IRelayCommand DeleteCommand { get; }
    partial void OnTitleChanged(string value) => OnPropertyChanged(nameof(DeleteName));
}

/// <summary>A row of the comparison: what is compared, the trace's value and the model's.</summary>
public sealed record TraceCompareLine(string Label, string Measured, string Model, string Spoken);

/// <summary>A row of the trend: the trace, its charge, the change of its peak reading and of the model's peak pressure against
/// the reference trace, and both times to peak.</summary>
public sealed record TraceTrendLine(string Name, string Charge, string Measured, string Model, string MeasuredTime, string ModelTime,
    bool Reference, string Spoken);

/// <summary>The Pressure traces sheet. Strain-gauge traces brought in from a recorder's CSV export (a
/// column-mapping step; the file is untrusted, see <see cref="TraceCsv"/>), kept per load in pressure-traces.json (the side
/// store, each change one step of the sheet's own undo), and drawn over GMP's own simulated pressure–time curve, aligned at
/// shot start (<see cref="PressureTrace"/>): time to peak, rise, width and how far the shapes differ, and across the traces of
/// several charges the trend of the peak reading beside the model's. A strain gauge reads relative: the trace is never shown
/// as a pressure and never converted; nothing is fitted, the load is never changed and nothing here is load advice.</summary>
public sealed partial class TracesViewModel : ObservableObject
{
    SideBook<PressureTraceFile>? _book;
    LoadTraces? _loose;   // the traces of a load not yet saved, or of a file another program holds: kept in memory only
    UnitSet _units = UnitSet.Metric;
    string _selected = "";

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    /// <summary>Asks for a trace file to bring in (null: none chosen).</summary>
    public Func<Task<string?>> PickOpen { get; set; } = () => Task.FromResult<string?>(null);
    /// <summary>Runs GMP's engine off the UI thread (tests run it in place).</summary>
    public Func<Func<TracesRun>, Task<TracesRun>> RunWork { get; set; } = work => Task.Run(work);
    /// <summary>Reads a trace file off the UI thread (tests run it in place).</summary>
    public Func<Func<TraceTable>, Task<TraceTable>> ReadWork { get; set; } = work => Task.Run(work);

    public TracesViewModel()
    {
        UnitChoices = [new(TraceTimeUnit.Seconds), new(TraceTimeUnit.Milliseconds), new(TraceTimeUnit.Microseconds)];
    }

    public ObservableCollection<TraceItem> Items { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty] string _loadTitle = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLoadNote))] string _loadNote = "";
    [ObservableProperty] bool _hasLoad;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNoTraces))] bool _hasTraces;
    [ObservableProperty] string _libraryNote = "";
    [ObservableProperty] bool _hasSelection;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NameBad))] string _nameText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ChargeBad))] string _chargeText = "";
    [ObservableProperty] string _noteText = "";
    [ObservableProperty] string _sourceText = "";
    [ObservableProperty] TraceChartModel _chart = TraceChartModel.Empty;
    [ObservableProperty] bool _running;
    [ObservableProperty] bool _hasCompare;
    [ObservableProperty] string _runText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCompareNote))] string _compareNote = "";
    [ObservableProperty] IReadOnlyList<TraceCompareLine> _compareLines = [];
    [ObservableProperty] string _compareSummary = "";
    [ObservableProperty] bool _hasTrend;
    [ObservableProperty] string _trendNote = "";
    [ObservableProperty] IReadOnlyList<TraceTrendLine> _trendLines = [];
    [ObservableProperty] string _chargeUnit = "";

    public bool CanEdit => !ReadOnly;
    public bool HasNoTraces => !HasTraces;
    public bool HasFileNote => FileNote.Length > 0;
    public bool HasLoadNote => LoadNote.Length > 0;
    public bool HasCompareNote => CompareNote.Length > 0;
    public bool NameBad => NameText != _storedName && NameText.Trim().Length == 0;
    public bool ChargeBad => ChargeText != _storedCharge && ReadCharge(ChargeText) == null;
    /// <summary>A box is typed and not yet written, or a trace is being brought in (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && (NameText != _storedName || ChargeText != _storedCharge || NoteText != _storedNote || IsImporting);
    public string File => _book?.File ?? "";
    /// <summary>The data as it is now (tests).</summary>
    public PressureTraceFile? Data => _book?.Data;
    /// <summary>The comparison shown (tests; null: none).</summary>
    public TraceComparison? Comparison { get; private set; }
    /// <summary>The trend shown (tests).</summary>
    public IReadOnlyList<TraceTrendRow> Trend { get; private set; } = [];
    /// <summary>The trace drawn (tests; "" none).</summary>
    public string Selected => _selected;
    /// <summary>The background run going on (tests wait for it).</summary>
    public Task Computing { get; private set; } = Task.CompletedTask;

    // ── opening and closing ──────────────────────────────────────────────────────────────────────────────────────

    public void Open(UnitSet units)
    {
        _units = units;
        if (_book == null)
        {
            _book = Store is { } st ? PressureTraces.Open(st()) : null;
            ReadOnly = _book?.ReadOnly ?? false;
            FileNote = _book?.Notice ?? "";
            if (_book?.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        _loose = null;
        _selected = "";
        IsImporting = false;
        ClearImport();
        Relabel();
        IsOpen = true;   // first: a run that comes back at once (tests) is shown
        Reload(force: true);
    }

    /// <summary>Closes the sheet; a box that does not read keeps it open, marked, unless the write itself failed. A trace
    /// being brought in is let go; a run going on is dropped when it comes.</summary>
    [RelayCommand]
    public void Close()
    {
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        IsImporting = false;
        ClearImport();
        _generation++;
        Running = false;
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
        ChargeUnit = Format.Label(Format.ChargeUnit(_units));
        UnitChoices[0].Title = Loc.T("Traces.Seconds");
        UnitChoices[1].Title = Loc.T("Traces.Milliseconds");
        UnitChoices[2].Title = Loc.T("Traces.Microseconds");
        RelabelImport();
    }

    // ── the load's traces ────────────────────────────────────────────────────────────────────────────────────────

    LoadLink? Link => CurrentLoad() is { } s ? LoadLinks.For(s) : null;

    /// <summary>The open load's traces (not changed here): the loose ones, from the file, or none yet.</summary>
    LoadTraces? Current
    {
        get
        {
            if (CurrentLoad() == null) return null;
            if (_loose != null) return _loose;
            return Link is { } link && _book != null ? PressureTraces.LoadOf(_book.Data, link) : null;
        }
    }

    IReadOnlyList<TraceRecord> Traces => Current?.Traces ?? [];
    TraceRecord? SelectedTrace => Traces.FirstOrDefault(t => t.Id == _selected);

    bool _writeFailed;

    /// <summary>Changes the open load's traces: one undo step in pressure-traces.json, or the loose list of an unsaved load (or
    /// of a file held by another program). False when the write failed.</summary>
    bool Edit(Action<LoadTraces> edit)
    {
        if (CurrentLoad() == null) return false;
        if (ReadOnly || Link is not { } link || _book == null)
        {
            _loose ??= Current is { } stored ? new LoadTraces { Load = stored.Load, Traces = stored.Traces.Select(t => PressureTraces.Copy(t)).ToList() } : new LoadTraces();
            edit(_loose);
            Reload(force: true);
            return true;
        }
        bool done = _book.Change(f => edit(PressureTraces.For(f, link)), out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Traces.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload(force: done);
        return done;
    }

    void Reload(bool force = false)
    {
        var s = CurrentLoad();
        HasLoad = s != null;
        LoadTitle = s == null ? "" : LoadLinks.IdentityOf(s) is var id && id.FileName.Length > 0 ? id.FileName : Loc.T("Traces.Unsaved");
        LoadNote = s == null ? Loc.T("Traces.NoLoad") : LoadLinks.For(s) == null ? Loc.T("Traces.NotSaved") : "";
        var traces = Traces;
        if (traces.All(t => t.Id != _selected)) _selected = traces.Count > 0 ? traces[^1].Id : "";
        Items.Clear();
        foreach (var t in traces)
            Items.Add(new TraceItem(t.Id, Select, Delete) { Title = t.Name.Length > 0 ? t.Name : Loc.T("Traces.Untitled"), Detail = DetailOf(t), On = t.Id == _selected });
        HasTraces = Items.Count > 0;
        LibraryNote = FullText;
        FillBoxes(force);
        CanUndo = _book?.CanUndo == true && Link != null && _loose == null;
        CanRedo = _book?.CanRedo == true && Link != null && _loose == null;
        OnPropertyChanged(nameof(HasDraft));
        Compute();
    }

    string DetailOf(TraceRecord t)
    {
        var parts = new List<string>();
        if (t.Imported.Length > 0) parts.Add(EntryDates.Show(t.Imported, Loc.Culture).Trim());
        parts.Add(t.ChargeKg > 0 ? $"{Format.Charge(t.ChargeKg, _units)} {ChargeUnit}" : Loc.T("Traces.NoCharge"));
        parts.Add(Loc.F("Traces.Points", Format.Number(t.TimeMs.Count, 0)));
        return string.Join(" · ", parts.Where(p => p.Length > 0));
    }

    // ── the trace drawn: its boxes ───────────────────────────────────────────────────────────────────────────────

    string _storedName = "", _storedCharge = "", _storedNote = "";

    void FillBoxes(bool force)
    {
        var t = SelectedTrace;
        HasSelection = t != null;
        string name = t?.Name ?? "", charge = t is { ChargeKg: > 0 } ? Format.Editable(Format.Charge(t.ChargeKg, _units)) : "", note = t?.Note ?? "";
        if (force || NameText == _storedName || name != _storedName) NameText = name;
        if (force || ChargeText == _storedCharge || charge != _storedCharge) ChargeText = charge;
        if (force || NoteText == _storedNote || note != _storedNote) NoteText = note;
        (_storedName, _storedCharge, _storedNote) = (name, charge, note);
        SourceText = t == null ? "" : Loc.F("Traces.SourceLine", t.Source.Length > 0 ? t.Source : "—", t.ReadingLabel.Length > 0 ? t.ReadingLabel : "—");
        OnPropertyChanged(nameof(NameBad));
        OnPropertyChanged(nameof(ChargeBad));
    }

    /// <summary>A typed charge in kg (empty: none, 0); null when it does not read or is out of range.</summary>
    double? ReadCharge(string text)
    {
        if (text.Trim().Length == 0) return 0;
        if (!Format.TryParseShown(text, Loc.Culture, out double v)) return null;
        double kg = Format.ChargeUnit(_units).ToBase(v);
        return double.IsFinite(kg) && kg > 0 && kg <= PressureTraces.MaxChargeKg ? kg : null;
    }

    /// <summary>Writes the boxes of the trace drawn that were changed, together (one undo step). False when one does not read
    /// (it stays as typed and marked) or the write failed.</summary>
    public bool Commit()
    {
        bool name = NameText != _storedName, charge = ChargeText != _storedCharge, note = NoteText != _storedNote;
        if (!name && !charge && !note) return true;
        if (SelectedTrace is not { } t) { NameText = _storedName; ChargeText = _storedCharge; NoteText = _storedNote; return true; }
        if (name && NameText.Trim().Length == 0) return false;
        double? kg = charge ? ReadCharge(ChargeText) : t.ChargeKg;
        if (kg == null) return false;
        string id = t.Id, newName = NameText.Trim(), newNote = NoteText;
        return Edit(l =>
        {
            if (l.Traces.FirstOrDefault(x => x.Id == id) is not { } r) return;
            if (name) r.Name = newName;
            if (charge) r.ChargeKg = kg.Value;
            if (note) r.Note = newNote;
        });
    }

    void Select(TraceItem item)
    {
        if (!Commit()) return;
        _selected = item.Id;
        Reload(force: true);
        Say?.Invoke(Loc.F("Traces.Showing", item.Title));
    }

    void Delete(TraceItem item)
    {
        Commit();
        string id = item.Id;
        if (Edit(l => l.Traces.RemoveAll(t => t.Id == id)))
            Say?.Invoke(Loc.F("Traces.Deleted", item.Title));
    }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null || Link == null || _loose != null) return;
        Commit();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Traces.NotWritten"), problem);
        Reload(force: true);
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null || Link == null || _loose != null) return;
        Commit();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Traces.NotWritten"), problem);
        Reload(force: true);
    }

    [RelayCommand]
    public void ShowFile() { if (_book != null) Reveal.InFolder(_book.File); }

    // ── the overlay and the trend: GMP's runs, off the UI thread ────────────────────────────────────────────────

    int _generation;

    /// <summary>Runs GMP's engine for the trace drawn (at its charge, or the load as it is) and for the trend (each charge),
    /// then shows them; a result that comes after the sheet closed or the traces changed is dropped.</summary>
    void Compute()
    {
        int gen = ++_generation;
        var s = CurrentLoad();
        var trace = SelectedTrace;
        var all = Traces.Select(t => (t.Id, t.Name, t.ChargeKg, TimeMs: t.TimeMs.ToArray(), Reading: t.Reading.ToArray())).ToList();
        if (s == null || trace == null)
        {
            Comparison = null;
            Trend = [];
            ShowCompare(null, null);
            ShowTrend([], all.Count(t => t.ChargeKg > 0));
            return;
        }
        var snapshot = s.Doc.Snapshot();
        var settings = s.Settings;
        var time = trace.TimeMs.ToArray();
        var reading = trace.Reading.ToArray();
        double charge = trace.ChargeKg;
        Running = true;
        Computing = Run();

        async Task Run()
        {
            TracesRun? run = null;
            try { run = await RunWork(() => TracesRun.Of(snapshot, settings, time, reading, charge, all)); }
            catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("running the trace comparison", e); }
            if (gen != _generation || !IsOpen) return;
            Running = false;
            Comparison = run?.Comparison;
            Trend = run?.Trend ?? [];
            ShowCompare(run, trace);
            ShowTrend(Trend, all.Count(t => t.ChargeKg > 0));
        }
    }

    void ShowCompare(TracesRun? run, TraceRecord? trace)
    {
        var start = Loc.T("Traces.ShotStart");
        if (run == null || trace == null)
        {
            HasCompare = false;
            CompareLines = [];
            CompareSummary = "";
            RunText = "";
            CompareNote = trace == null ? "" : Loc.T("Traces.NoRun");
            Chart = TraceChartModel.Empty;
            return;
        }
        var sim = run.Simulation;
        var pu = _units.Result(Quantity.Pressure);
        RunText = trace.ChargeKg > 0
            ? Loc.F("Traces.RunAtCharge", $"{Format.Charge(trace.ChargeKg, _units)} {ChargeUnit}")
            : Loc.T("Traces.RunAsIs");
        if (run.Comparison is not { } c)
        {
            HasCompare = false;
            CompareLines = [];
            CompareSummary = "";
            CompareNote = !sim.HasNumbers ? Loc.T("Traces.NoRun") : Loc.T("Traces.Flat");
            var aligned = PressureTrace.Align(trace.TimeMs.ToArray(), trace.Reading.ToArray(), PressureTrace.StartShare(sim));
            Chart = Words(new TraceChartModel(aligned?.Line, PressureTrace.ModelLine(sim)));
            return;
        }
        string Ms(double v) => double.IsFinite(v) ? $"{Format.Milliseconds(v)} ms" : Loc.T("Traces.NotShown");
        string peak = $"{Format.Pressure(c.ModelPeakBar, _units)} {Format.Label(pu)}";
        var lines = new List<TraceCompareLine>
        {
            Line(Loc.T("Traces.Peak"), Loc.T("Traces.PeakRelative"), Loc.F("Traces.ModelEstimate", peak)),
            Line(Loc.T("Traces.TimeToPeak"), Ms(c.MeasuredShape.PeakTimeMs), Ms(c.ModelShape.PeakTimeMs)),
            Line(Loc.T("Traces.Rise"), Ms(c.MeasuredShape.RiseMs), Ms(c.ModelShape.RiseMs)),
            Line(Loc.T("Traces.HalfWidth"), Ms(c.MeasuredShape.HalfWidthMs), Ms(c.ModelShape.HalfWidthMs)),
        };
        CompareLines = lines;
        HasCompare = true;
        string diff = double.IsFinite(c.ShapeDifferencePct) ? Format.Number(c.ShapeDifferencePct, 1) : "";
        string dt = double.IsFinite(c.PeakTimeDifferenceMs) ? Format.Signed(Format.Milliseconds(c.PeakTimeDifferenceMs)) : "";
        CompareSummary = diff.Length > 0 && dt.Length > 0 ? Loc.F("Traces.Summary", diff, dt)
            : dt.Length > 0 ? Loc.F("Traces.SummaryNoShape", dt) : "";
        var notes = new List<string>();
        if (c.StartedRisen) notes.Add(Loc.T("Traces.StartedRisen"));
        if (!double.IsFinite(c.ShapeDifferencePct)) notes.Add(Loc.T("Traces.ShortTrace"));
        CompareNote = string.Join(" ", notes);
        Chart = Words(new TraceChartModel(c.Measured, c.Model));

        TraceChartModel Words(TraceChartModel m) => m with
        {
            TimeAxis = Loc.T("Traces.TimeAxis"), ShareAxis = Loc.T("Traces.ShareAxis"), StartName = start,
            MeasuredName = Loc.T("Traces.Measured"), ModelName = Loc.T("Traces.Model"),
        };
    }

    static TraceCompareLine Line(string label, string measured, string model) =>
        new(label, measured, model, Loc.F("Traces.CompareSpoken", label, measured, model));

    void ShowTrend(IReadOnlyList<TraceTrendRow> rows, int withCharge)
    {
        HasTrend = rows.Count > 1;
        TrendNote = HasTrend ? "" : withCharge < 2 ? Loc.T("Traces.TrendNeedsTwo") : Loc.T("Traces.TrendNoRun");
        string Pct(double f) => double.IsFinite(f) ? Format.Signed(Format.Percent(f, 1) + "%") : Loc.T("Traces.NotShown");
        string Ms(double v) => double.IsFinite(v) ? Format.Milliseconds(v) : Loc.T("Traces.NotShown");
        TrendLines = rows.Select(r =>
        {
            string name = r.Name.Length > 0 ? r.Name : Loc.T("Traces.Untitled");
            string charge = $"{Format.Charge(r.ChargeKg, _units)} {ChargeUnit}";
            string m = r.Reference ? Loc.T("Traces.Reference") : Pct(r.MeasuredChange), g = r.Reference ? Loc.T("Traces.Reference") : Pct(r.ModelChange);
            return new TraceTrendLine(name, charge, m, g, Ms(r.MeasuredPeakTimeMs), Ms(r.ModelPeakTimeMs), r.Reference,
                Loc.F("Traces.TrendSpoken", name, charge, m, g, Ms(r.MeasuredPeakTimeMs), Ms(r.ModelPeakTimeMs)));
        }).ToList();
    }
}

/// <summary>What one background run gives: GMP's run for the trace drawn, the comparison (null when the trace does not rise
/// or the run has no numbers), and the trend.</summary>
public sealed record TracesRun(Simulation Simulation, TraceComparison? Comparison, IReadOnlyList<TraceTrendRow> Trend)
{
    /// <summary>The trace drawn against GMP's run: <c>LadderDriver.RunAt</c> at the trace's charge, or <c>Interior.Run</c> of
    /// the load as it is when the trace has none; and the trend over every trace with a charge (GMP's run at each).</summary>
    public static TracesRun Of(XDocument load, Settings settings, double[] time, double[] reading, double chargeKg,
        IReadOnlyList<(string Id, string Name, double ChargeKg, double[] TimeMs, double[] Reading)> all)
    {
        var runs = new Dictionary<double, Simulation>();
        Simulation At(double kg) => runs.TryGetValue(kg, out var s) ? s : runs[kg] = Simulation.RunAt(load, settings, kg);
        var sim = chargeKg > 0 ? At(chargeKg) : Simulation.Run(load, settings);
        var cmp = PressureTrace.Compare(time, reading, sim);
        var trend = PressureTrace.Trend(all, At);
        return new(sim, cmp, trend);
    }
}
