using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Traces;

/// <summary>A time unit to read the time column in.</summary>
public sealed partial class TraceUnitChoice(TraceTimeUnit unit) : ObservableObject
{
    public TraceTimeUnit Unit { get; } = unit;
    [ObservableProperty] string _title = "";
    [ObservableProperty] bool _on;
}

/// <summary>A column of the file to pick: its place (-1: none) and its name as shown.</summary>
public sealed record TraceColumnChoice(int Index, string Title);

/// <summary>Bringing a trace in. The file is read (off the UI thread, within <see cref="TraceCsv"/>'s limits), Ogive
/// guesses which column is time and which the reading, and the user checks the guess against a preview before the trace is
/// added to the load's library. Nothing is converted: the reading stays the file's own.</summary>
public sealed partial class TracesViewModel
{
    TraceTable? _table;
    TraceSamples? _samples;
    bool _filling;

    public IReadOnlyList<TraceUnitChoice> UnitChoices { get; }
    public ObservableCollection<TraceColumnChoice> TimeColumns { get; } = [];
    public ObservableCollection<TraceColumnChoice> ReadingColumns { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDraft))] bool _isImporting;
    [ObservableProperty] string _importFile = "";
    [ObservableProperty] string _importInfo = "";
    [ObservableProperty] TraceColumnChoice? _timePick;
    [ObservableProperty] TraceColumnChoice? _readingPick;
    [ObservableProperty] bool _hasTimeColumn;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IntervalBad))] string _intervalText = "1";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasImportNote))] string _importNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasImportProblem))] string _importProblem = "";
    [ObservableProperty] TraceChartModel _preview = TraceChartModel.Empty;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanAdd))] string _importName = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanAdd), nameof(ImportChargeBad))] string _importCharge = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanAdd))] bool _hasSamples;

    public bool HasImportNote => ImportNote.Length > 0;
    public bool HasImportProblem => ImportProblem.Length > 0;
    public bool IntervalBad => ReadInterval(IntervalText) == null;
    public bool ImportChargeBad => ReadCharge(ImportCharge) == null;
    public bool CanAdd => HasSamples && ReadCharge(ImportCharge) != null && CanEditLibrary;
    bool CanEditLibrary => CurrentLoad() != null && FullText.Length == 0;
    /// <summary>The whole traces file holds as many as a new trace may join (saved loads only).</summary>
    bool FileFull => _book != null && _loose == null && Link != null && PressureTraces.Count(_book.Data) >= PressureTraces.MaxInFile;
    /// <summary>Why no trace can be added now ("" when one can): this load holds as many as one load keeps, or the traces
    /// file as many as it takes, each said with its own cap.</summary>
    string FullText => Traces.Count >= PressureTraces.MaxPerLoad ? Loc.F("Traces.LibraryFull", PressureTraces.MaxPerLoad)
        : FileFull ? Loc.F("Traces.FileFull", Format.Number(PressureTraces.MaxInFile, 0)) : "";
    /// <summary>The samples the mapping gives now (tests; null: none).</summary>
    public TraceSamples? Samples => _samples;

    static double? ReadInterval(string text) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && double.IsFinite(v) && v > 0 && v <= 1e6 ? v : null;

    void RelabelImport()
    {
        if (_table != null) FillColumns(TimePick?.Index ?? -1, ReadingPick?.Index ?? -1);
        if (IsImporting) ApplyMapping();
    }

    void ClearImport()
    {
        _table = null;
        _samples = null;
        _filling = true;
        try
        {
            TimeColumns.Clear();
            ReadingColumns.Clear();
            TimePick = ReadingPick = null;
        }
        finally { _filling = false; }
        ImportFile = ImportInfo = ImportNote = ImportProblem = ImportName = ImportCharge = "";
        IntervalText = Format.Editable(Format.Number(1, 0));
        HasSamples = false;
        Preview = TraceChartModel.Empty;
    }

    /// <summary>Asks for a trace file and reads it.</summary>
    [RelayCommand]
    public async Task Import()
    {
        if (!IsOpen || CurrentLoad() == null) return;
        if (!Commit()) return;
        if (!CanEditLibrary) { Say?.Invoke(FullText); return; }
        string? path = await PickOpen();
        if (path != null) await ImportFrom(path);
    }

    /// <summary>Reads the trace file at <paramref name="path"/> and starts the mapping step with Ogive's guess.</summary>
    public async Task ImportFrom(string path)
    {
        if (!IsOpen || CurrentLoad() == null) return;
        TraceTable table;
        try { table = await ReadWork(() => TraceCsv.Read(path)); }
        catch (TraceFileException e) { SayProblem?.Invoke(Loc.F("Traces.NotUsable", Path.GetFileName(path), Loc.T(e.Key)), null); return; }
        catch (Exception e) when (Trouble.IsFileProblem(e)) { SayProblem?.Invoke(Loc.F("Traces.NotUsable", Path.GetFileName(path), Trouble.Reason(e)), e); return; }
        if (!IsOpen) return;
        ClearImport();
        _table = table;
        var guess = TraceCsv.Guess(table);
        FillColumns(guess.TimeColumn, guess.ReadingColumn);
        foreach (var c in UnitChoices) c.On = c.Unit == guess.TimeUnit;
        ImportFile = table.FileName;
        ImportName = TrimName(Path.GetFileNameWithoutExtension(table.FileName));
        var info = Loc.F("Traces.ImportInfo", Format.Number(table.Rows, 0), Format.Number(table.Columns.Count, 0));
        if (table.SkippedLines > 0) info += " " + Loc.F("Traces.SkippedLines", Format.Number(table.SkippedLines, 0));
        if (table.Truncated) info += " " + Loc.F("Traces.Truncated", Format.Number(table.Rows, 0));
        ImportInfo = info;
        IsImporting = true;
        ApplyMapping();
    }

    static string TrimName(string s) => s.Length > PressureTraces.MaxName ? s[..PressureTraces.MaxName] : s;

    void FillColumns(int time, int reading)
    {
        if (_table == null) return;
        _filling = true;
        try
        {
            TimeColumns.Clear();
            ReadingColumns.Clear();
            TimeColumns.Add(new(-1, Loc.T("Traces.NoTimeColumn")));
            for (int c = 0; c < _table.Columns.Count; c++)
            {
                string h = _table.Headers[c];
                var choice = new TraceColumnChoice(c, h.Length > 0 ? Loc.F("Traces.Column", c + 1, h) : Loc.F("Traces.ColumnNoName", c + 1));
                TimeColumns.Add(choice);
                ReadingColumns.Add(choice);
            }
            TimePick = TimeColumns.FirstOrDefault(c => c.Index == time) ?? TimeColumns[0];
            ReadingPick = ReadingColumns.FirstOrDefault(c => c.Index == reading) ?? ReadingColumns.FirstOrDefault();
        }
        finally { _filling = false; }
    }

    partial void OnTimePickChanged(TraceColumnChoice? value)
    {
        if (_filling || _table == null) return;
        if (value is { Index: >= 0 } c)
        {
            var unit = TraceCsv.UnitOf(_table.Headers[c.Index], _table.Columns[c.Index]);
            foreach (var u in UnitChoices) u.On = u.Unit == unit;
        }
        ApplyMapping();
    }

    partial void OnReadingPickChanged(TraceColumnChoice? value) { if (!_filling) ApplyMapping(); }
    partial void OnIntervalTextChanged(string value) { if (!_filling && _table != null) ApplyMapping(); }

    /// <summary>Reads the time column in another unit.</summary>
    [RelayCommand]
    public void PickUnit(TraceUnitChoice? choice)
    {
        if (choice == null) return;
        foreach (var u in UnitChoices) u.On = u == choice;
        ApplyMapping();
    }

    /// <summary>The mapping as picked now.</summary>
    public TraceMapping Mapping => new(TimePick?.Index ?? -1, UnitChoices.FirstOrDefault(u => u.On)?.Unit ?? TraceTimeUnit.Microseconds,
        ReadInterval(IntervalText) ?? double.NaN, ReadingPick?.Index ?? -1);

    /// <summary>Picks columns by hand (tests).</summary>
    public void Map(int timeColumn, TraceTimeUnit unit, int readingColumn, double intervalUs = 1)
    {
        _filling = true;
        try
        {
            TimePick = TimeColumns.FirstOrDefault(c => c.Index == timeColumn) ?? TimeColumns.FirstOrDefault();
            ReadingPick = ReadingColumns.FirstOrDefault(c => c.Index == readingColumn);
            IntervalText = Format.Editable(Format.Number(intervalUs, 3));
            foreach (var u in UnitChoices) u.On = u.Unit == unit;
        }
        finally { _filling = false; }
        ApplyMapping();
    }

    void ApplyMapping()
    {
        HasTimeColumn = TimePick is { Index: >= 0 };
        _samples = null;
        ImportProblem = ImportNote = "";
        Preview = TraceChartModel.Empty;
        if (_table == null) { HasSamples = false; return; }
        try { _samples = TraceCsv.Apply(_table, Mapping); }
        catch (TraceFileException e) { ImportProblem = Loc.T(e.Key); }
        HasSamples = _samples != null;
        if (_samples is not { } s) return;
        var notes = new List<string>();
        if (s.Dropped > 0) notes.Add(Loc.F("Traces.Dropped", Format.Number(s.Dropped, 0)));
        if (s.Thinned) notes.Add(Loc.F("Traces.Thinned", Format.Number(s.RawCount, 0), Format.Number(s.TimeMs.Length, 0)));
        double span = s.TimeMs[^1];
        if (span > 100 || span < 0.1) notes.Add(Loc.F("Traces.SpanCheck", Format.Milliseconds(span)));
        if (PressureTrace.Relative(s.Reading) == null) notes.Add(Loc.T("Traces.Flat"));
        ImportNote = string.Join(" ", notes);
        var aligned = PressureTrace.Align(s.TimeMs, s.Reading, 0.05);
        Preview = new TraceChartModel(aligned?.Line, null)
        {
            TimeAxis = Loc.T("Traces.TimeAxis"), ShareAxis = Loc.T("Traces.ShareAxis"), MeasuredName = Loc.T("Traces.Measured"),
            StartName = Loc.T("Traces.RiseStart"),
        };
        OnPropertyChanged(nameof(CanAdd));
    }

    [RelayCommand]
    public void CancelImport()
    {
        IsImporting = false;
        ClearImport();
    }

    /// <summary>Adds the mapped trace to the load's library (one undo step) and draws it.</summary>
    [RelayCommand]
    public void AddTrace()
    {
        if (!IsImporting || _samples is not { } s || _table == null) return;
        if (ReadCharge(ImportCharge) is not { } kg) return;
        if (!CanEditLibrary)
        {
            Say?.Invoke(FullText);
            return;
        }
        string name = ImportName.Trim().Length > 0 ? TrimName(ImportName.Trim()) : TrimName(Path.GetFileNameWithoutExtension(_table.FileName));
        int rc = ReadingPick?.Index ?? -1;
        var rec = new TraceRecord
        {
            Id = PressureTraces.NewId(), Name = name, Source = _table.FileName, Imported = EntryDates.Stored(DateTime.Today), ChargeKg = kg,
            ReadingLabel = rc >= 0 ? _table.Headers[rc] : "", TimeMs = [.. s.TimeMs], Reading = [.. s.Reading],
        };
        string before = _selected;
        _selected = rec.Id;
        IsImporting = false;
        if (Edit(l => l.Traces.Add(rec)))
        {
            ClearImport();
            Say?.Invoke(Loc.F("Traces.Added", name));
        }
        else
        {
            _selected = before;
            IsImporting = true;
        }
    }
}
