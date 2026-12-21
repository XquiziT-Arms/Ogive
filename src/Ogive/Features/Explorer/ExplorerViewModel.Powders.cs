using System.Collections.ObjectModel;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using SpreadStore = Ogive.Core.Store.Spreads;

namespace Ogive.Features.Explorer;

/// <summary>A column header of the finder: pressed, the rows sort by it (pressed again, the other way).</summary>
public sealed partial class FinderHeader(FinderColumn column, ExplorerViewModel owner) : ObservableObject
{
    public FinderColumn Column { get; } = column;
    public string Title => Loc.T("Explorer.Col." + Column);
    [ObservableProperty] string _arrow = "";
    [ObservableProperty] bool _shown = column != FinderColumn.Spread;
    /// <summary>What a screen reader says: the column, and how the rows are sorted by it.</summary>
    [ObservableProperty] string _name = "";
    [RelayCommand] void Sort() => owner.SortBy(Column);
    public void Relocalize() { OnPropertyChanged(nameof(Title)); owner.ShowHeaders(); }
}

/// <summary>A maker to filter by ("" for all).</summary>
public sealed record MakerChoice(string Key, string Title)
{
    public override string ToString() => Title;
}

/// <summary>One row of the finder as shown: every number is a model estimate in the user's units; a row without numbers
/// says why and shows none.</summary>
public sealed class FinderLine(FinderRow row)
{
    public FinderRow Row { get; } = row;
    public string Powder { get; init; } = "";
    public string Maker { get; init; } = "";
    public string Charge { get; init; } = "";
    public string Velocity { get; init; } = "";
    public string Pressure { get; init; } = "";
    public string Fill { get; init; } = "";
    public string Burnout { get; init; } = "";
    public string PerDegree { get; init; } = "";
    public string Spread { get; init; } = "";
    public string Note { get; init; } = "";
    public bool ShowSpread { get; init; }
    public bool HasCharge => Row.Hit.HasCharge;
    public bool Quiet => !HasCharge;
    /// <summary>What a screen reader says for the row.</summary>
    public string Spoken { get; init; } = "";
    public string OpenName { get; init; } = "";
}

/// <summary>The Powders region. Every powder of GMP's database (and the user's own) at the charge
/// where the model reaches the ceiling (<see cref="PowderFinder"/>, on the batch runner's threads).</summary>
public sealed partial class ExplorerViewModel
{
    readonly RunGate _gate = new();
    FinderRun? _finder;
    bool _quietPick;

    /// <summary>The powders to run: GMP's database and the user's own (the shell sets it; tests give a few).</summary>
    public Func<IReadOnlyList<PowderRow>> PowderRows { get; set; } = () => [];
    /// <summary>Runs the finder's work (tests run it on their own thread or hold it).</summary>
    public Func<Func<FinderRun>, Task<FinderRun>> RunWork { get; set; } = work => Task.Run(work);
    /// <summary>Opens a new unsaved load (the shell adds it as a tab): the document and the powder's name.</summary>
    public Action<LoadDocument, string>? OpenLoad { get; set; }
    /// <summary>Asks where to save (title, file name, extension); null: not saved.</summary>
    public Func<string, string, string, Task<string?>>? PickSave { get; set; }
    /// <summary>The file being written (tests wait for it).</summary>
    public Task Writing { get; private set; } = Task.CompletedTask;

    public ObservableCollection<FinderHeader> Headers { get; } = [];
    public RowList<FinderLine> Lines { get; } = [];
    public ObservableCollection<MakerChoice> MakerChoices { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _running;
    [ObservableProperty] bool _canRun;
    [ObservableProperty] double _progress;
    [ObservableProperty] string _progressText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRunNote))] string _runNote = "";
    /// <summary>"With spread": each powder's velocity spread from the Monte Carlo core at the load's saved spreads (slow; off
    /// by default).</summary>
    [ObservableProperty] bool _withSpread;
    [ObservableProperty] string _spreadNote = "";
    [ObservableProperty] bool _hasFinder;
    [ObservableProperty] string _finderHeader = "";
    [ObservableProperty] string _countsText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCountsNote))] string _countsNote = "";
    [ObservableProperty] string _ownText = "";
    [ObservableProperty] string _shownText = "";
    [ObservableProperty] string _searchText = "";
    [ObservableProperty] MakerChoice? _makerPick;
    [ObservableProperty] FinderColumn _sortColumn = FinderColumn.Powder;
    [ObservableProperty] bool _sortDescending;
    [ObservableProperty] bool _showSpreadColumn;

    public string ChargeUnit => Format.Label(Format.ChargeUnit(_units));
    public string SpeedUnit => Format.Label(_units.Result(Quantity.Velocity));
    public string LengthUnit => Format.Label(_units.Result(Quantity.Length));
    /// <summary>The velocity-per-degree unit, e.g. "fps/°F".</summary>
    public string PerDegreeUnit => $"{SpeedUnit}/{Format.Label(RangeDays.TemperatureUnit(_units))}";
    /// <summary>The run's tolerance: GMP's charge search grid (0.01 gr), in the user's mass unit.</summary>
    public string ToleranceText => Loc.F("Explorer.Tolerance",
        $"{Format.In(ChargeAtLimit.StepKg, Format.ChargeUnit(_units), FinderCsv.ChargeDecimals(Format.ChargeUnit(_units)) == 2 ? 2 : 4)} {ChargeUnit}");

    void UnitLabelsChanged()
    {
        foreach (var n in new[] { nameof(PressureUnit), nameof(ChargeUnit), nameof(SpeedUnit), nameof(LengthUnit), nameof(PerDegreeUnit), nameof(ToleranceText) })
            OnPropertyChanged(n);
    }

    public bool HasRunNote => RunNote.Length > 0;
    public bool HasCountsNote => CountsNote.Length > 0;
    /// <summary>A run goes on: the ceiling, Undo and Redo wait.</summary>
    bool Busy => Running || Seeking;
    /// <summary>The finder's last run (tests; null: none shown).</summary>
    public FinderRun? Finder => _finder;

    partial void OnRunningChanged(bool value) => BusyChanged();
    partial void OnSearchTextChanged(string value) => ShowLines();
    partial void OnMakerPickChanged(MakerChoice? value) { if (!_quietPick) ShowLines(); }
    partial void OnWithSpreadChanged(bool value) => FinderStateChanged();

    void BusyChanged()
    {
        OnPropertyChanged(nameof(CanEdit));
        CanUndo = _book?.CanUndo == true && Link != null && !Busy;
        CanRedo = _book?.CanRedo == true && Link != null && !Busy;
        CanRun = IsOpen && CurrentLoad() != null && !Busy;
    }

    /// <summary>The load or the ceiling changed (or the sheet filled again): a result of another ceiling is cleared, and Run
    /// is enabled when there is something to run.</summary>
    void FinderStateChanged()
    {
        CanRun = CurrentLoad() != null && !Busy;
        if (_finder != null && (Ceiling(out _) != _finder.CeilingBar || CurrentLoad() == null)) ClearFinder();
        SpreadNote = SavedSpreads() is { } sp
            ? Loc.F("Explorer.SpreadFrom", Format.Number(sp.Options.Samples, 0))
            : Loc.T("Explorer.NoSpreads");
    }

    void ClearFinder()
    {
        _finder = null;
        HasFinder = false;
        Lines.Clear();
        (FinderHeader, CountsText, CountsNote, OwnText, ShownText) = ("", "", "", "", "");
        ShowSpreadColumn = false;
        ShowHeaders();
    }

    void StopFinder()
    {
        _gate.Stop();
        Running = false;
        Progress = 0;
        ProgressText = "";
    }

    /// <summary>The open load's saved spreads (spreads.json), read as they are on disk; null when there are none,
    /// none is on, or the load is not saved.</summary>
    (McSpreads Spreads, McOptions Options)? SavedSpreads()
    {
        if (Link is not { } link) return null;
        try
        {
            var store = Store();
            if (SideStore.ReadOne(SpreadStore.Kind, store.PathOf(SpreadStore.Name)) is not { } f) return null;
            if (SpreadStore.LoadOf(f, link) is not { } s) return null;
            var spreads = SpreadStore.ToCore(s);
            return spreads.AnyVaries ? (spreads, new McOptions(s.Samples, s.Seed)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    string Stamp(LoadSession s, double ceiling) =>
        RunGate.StampOf(s.Doc.Snapshot()) + "\n" + ceiling.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Stops the run going on (nothing is shown from it).</summary>
    [RelayCommand]
    public void Cancel() => _gate.Cancel();

    /// <summary>Runs every powder at the charge where the model reaches the ceiling, through GMP's engine on background
    /// threads. The load is not changed. The result is dropped when the sheet was closed, the run cancelled or replaced, or
    /// the load or the ceiling changed before it came.</summary>
    [RelayCommand]
    public async Task Run()
    {
        if (Busy || !IsOpen) return;
        if (!Commit()) return;
        if (CurrentLoad() is not { } s) return;
        double ceiling = Ceiling(out _);
        if (!(ceiling > 0)) { RunNote = Loc.T("Explorer.NeedCeiling"); Say?.Invoke(RunNote); return; }
        IReadOnlyList<PowderRow> powders;
        try { powders = PowderRows(); }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("listing the powders", e); powders = []; }
        if (PowderSynth.IsShotshell(s.Doc.Snapshot())) { RunNote = Loc.T("Explorer.Shotshell"); Say?.Invoke(RunNote); return; }
        if (powders.Count == 0) { RunNote = Loc.T("Explorer.NoPowders"); Say?.Invoke(RunNote); return; }
        var snapshot = s.Doc.Snapshot();
        var settings = s.Settings;
        var spread = WithSpread ? SavedSpreads() : null;
        if (WithSpread && spread == null) { RunNote = Loc.T("Explorer.NoSpreads"); Say?.Invoke(RunNote); return; }
        var options = new FinderOptions(ceiling, spread?.Spreads, spread?.Options);
        var ticket = _gate.Start(s, Stamp(s, ceiling));
        var token = ticket.Token;
        Running = true;
        RunNote = "";
        Progress = 0;
        int n = powders.Count;
        ProgressText = Loc.F("Explorer.Progress", Format.Number(0, 0), Format.Number(n, 0));
        FinderRun? result = null;
        try
        {
            result = await RunWork(() => PowderFinder.Run(snapshot, settings, powders, options, done => UiJobs.Post(() =>
            {
                if (!_gate.Owns(ticket) || !IsOpen) return;
                Progress = (double)done / n;
                ProgressText = Loc.F("Explorer.Progress", Format.Number(done, 0), Format.Number(n, 0));
            }), token));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("running the powder finder", e); }
        bool owned = _gate.Owns(ticket);
        // closed, cancelled, replaced, or the load or the ceiling changed while it ran: nothing is written into the sheet
        bool current = _gate.Current(ticket, IsOpen, CurrentLoad(), () => CurrentLoad() is { } now ? Stamp(now, Ceiling(out _)) : "");
        _gate.Done(ticket);
        if (owned) { Running = false; ProgressText = ""; Progress = 0; }
        if (!current)
        {
            if (IsOpen && owned)
            {
                // a load or ceiling changed under it: what is shown is for the old one too
                if (!ticket.Cancelled) ClearFinder();
                RunNote = Loc.T(ticket.Cancelled ? "Explorer.Cancelled" : "Explorer.Changed");
                Say?.Invoke(RunNote);
            }
            return;
        }
        if (result == null) { ClearFinder(); RunNote = Loc.T("Explorer.NoResult"); Say?.Invoke(RunNote); return; }
        _finder = result;
        ShowFinder();
        Say?.Invoke(Loc.F("Explorer.RanSpoken", Format.Number(result.Rows.Count, 0), Format.Number(result.Reached, 0), Format.Number(result.Refused, 0)));
    }

    /// <summary>Sorts the rows by a column; the same column again turns the order round. The default is the powder name.</summary>
    public void SortBy(FinderColumn column)
    {
        if (SortColumn == column) SortDescending = !SortDescending;
        else { SortColumn = column; SortDescending = false; }
        ShowHeaders();
        ShowLines();
        if (Headers.FirstOrDefault(h => h.Column == SortColumn) is { } sorted) Say?.Invoke(sorted.Name);
    }

    internal void ShowHeaders()
    {
        foreach (var h in Headers)
        {
            bool on = h.Column == SortColumn;
            h.Arrow = on ? SortDescending ? "▾" : "▴" : "";
            h.Shown = h.Column != FinderColumn.Spread || ShowSpreadColumn;
            h.Name = on ? Loc.F(SortDescending ? "Explorer.SortedDown" : "Explorer.SortedUp", Format.Plain(h.Title)) : Loc.F("Explorer.SortBy", Format.Plain(h.Title));
        }
    }

    void ShowFinder()
    {
        if (_finder is not { } run) return;
        HasFinder = true;
        ShowSpreadColumn = run.WithSpread;
        var pu = PressureDef;
        FinderHeader = Loc.F("Explorer.FinderHeader", Format.Number(run.Rows.Count, 0), $"{Format.In(run.CeilingBar, pu, 0)} {Format.Label(pu)}");
        CountsText = Loc.F("Explorer.Counts", Format.Number(run.Reached, 0), Format.Number(run.FullCase, 0),
            Format.Number(run.AtSmallest, 0), Format.Number(run.Refused, 0));
        var notes = new List<string>();
        if (run.Refused > 0) notes.Add(Loc.F("Explorer.RefusedNote", Format.Number(run.Refused, 0)));
        if (run.FullCase > 0) notes.Add(Loc.F("Explorer.FullCaseNote", Format.Number(run.FullCase, 0)));
        if (run.AtSmallest > 0) notes.Add(Loc.F("Explorer.AtSmallestNote", Format.Number(run.AtSmallest, 0)));
        CountsNote = string.Join(" ", notes);
        var cu = Format.ChargeUnit(_units);
        OwnText = run.Own.Ran
            ? Loc.F("Explorer.Own", $"{Format.In(run.OwnChargeKg, cu, FinderCsv.ChargeDecimals(cu))} {Format.Label(cu)}",
                $"{Format.Velocity(run.Own.VelocityMs, _units)} {Format.Label(_units.Result(Quantity.Velocity))}",
                $"{Format.Pressure(run.Own.PressureBar, _units)} {Format.Label(pu)}")
            : Loc.T("Explorer.OwnRefused");
        // makers: keep the pick when it is still there
        string pick = MakerPick?.Key ?? "";
        _quietPick = true;
        try
        {
            MakerChoices.Clear();
            MakerChoices.Add(new MakerChoice("", Loc.T("Explorer.AllMakers")));
            foreach (var m in PowderFinder.Makers(run.Rows)) MakerChoices.Add(new MakerChoice(m, m));
            MakerPick = MakerChoices.FirstOrDefault(c => c.Key == pick) ?? MakerChoices[0];
        }
        finally { _quietPick = false; }
        ShowHeaders();
        ShowLines();
    }

    /// <summary>The rows the filters keep, in the sort picked (the default: the powder name).</summary>
    public IReadOnlyList<FinderRow> ShownRows() => _finder is { } run
        ? PowderFinder.Sort(PowderFinder.Filter(run.Rows, MakerPick?.Key ?? "", SearchText), SortColumn, SortDescending, Loc.Culture)
        : [];

    void ShowLines()
    {
        if (_finder is not { } run) { Lines.Clear(); return; }
        var rows = ShownRows();
        Lines.ReplaceAll(rows.Select(r => LineOf(r, run.WithSpread)));   // one change for the list
        ShownText = Loc.F("Explorer.Shown", Format.Number(rows.Count, 0), Format.Number(run.Rows.Count, 0));
    }

    FinderLine LineOf(FinderRow r, bool withSpread)
    {
        var cu = Format.ChargeUnit(_units);
        var vu = _units.Result(Quantity.Velocity);
        var pu = PressureDef;
        var lu = _units.Result(Quantity.Length);
        var tu = RangeDays.TemperatureUnit(_units);
        bool has = r.Hit.HasCharge;
        var b = r.Hit.Row;
        string none = Loc.T("Explorer.None");
        string charge = has ? Format.In(r.Hit.ChargeKg, cu, FinderCsv.ChargeDecimals(cu)) : none;
        string velocity = has ? Format.Velocity(b.VelocityMs, _units) : none;
        string pressure = has ? Format.Pressure(b.PressureBar, _units) : none;
        string fill = has ? Format.Percent(b.LoadRatio, 1) : none;
        string burnout = !has ? none : b.BurnoutInBarrel ? Format.In(b.BurnoutM, lu, FinderCsv.BurnoutDecimals(lu)) : Loc.T("Explorer.NotInBarrel");
        double perDegree = FinderCsv.PerDegreeShown(r.VelocityPerDegree, _units);
        string perDegreeText = !has ? none : double.IsFinite(perDegree) ? Format.Signed(perDegree.ToString("0.00", Loc.Culture)) : Loc.T("Explorer.NoData");
        string spread = !withSpread ? "" : has && double.IsFinite(r.VelocitySd) ? Format.Number(vu.FromBase(r.VelocitySd) - vu.FromBase(0), 1) : none;
        string note = FinderCsv.Note(r);
        string shownNote = FinderCsv.Note(r, withTempData: false);   // U13: the Per degree cell already says "no data"
        string units(string text, UnitDef u) => has && text != none ? $"{text} {Format.Label(u)}" : text;
        return new FinderLine(r)
        {
            Powder = r.Text, Maker = r.Maker, Charge = charge, Velocity = velocity, Pressure = pressure, Fill = fill, Burnout = burnout,
            PerDegree = perDegreeText, Spread = spread, Note = shownNote, ShowSpread = withSpread,
            Spoken = Loc.F("Explorer.RowSpoken", r.Text, units(charge, cu), units(velocity, vu), units(pressure, pu), has ? $"{fill} %" : none, note),
            OpenName = Loc.F("Explorer.OpenRowName", r.Text),
        };
    }

    /// <summary>Opens a row as a new unsaved load: the original with that powder at its charge, through GMP's database code.
    /// The open load is not changed.</summary>
    [RelayCommand]
    public void OpenRow(FinderLine line)
    {
        if (!line.HasCharge || CurrentLoad() is not { } s) return;
        LoadDocument doc;
        try { doc = PowderFinder.LoadWith(s.Doc.Snapshot(), line.Row); }
        catch (Exception e) when (e is not OutOfMemoryException) { SayProblem?.Invoke(Loc.T("Explorer.CouldntOpen"), e); return; }
        OpenLoad?.Invoke(doc, line.Powder);
    }

    /// <summary>The shown rows as a .csv (null: nothing to save).</summary>
    public string? Csv() => _finder is { } run
        ? FinderCsv.Csv(run, ShownRows(), _units, LoadTitle, CeilingSourcePlain)
        : null;

    string CsvName => Format.FileName(Loc.F("Explorer.CsvFileName", LoadTitle), "Powders") + ".csv";

    /// <summary>Exports the shown rows as a .csv where the user picks (GMP's whole-or-nothing write, with a BOM as the ladder's).</summary>
    [RelayCommand]
    public async Task ExportCsv()
    {
        if (!Writing.IsCompleted) { Say?.Invoke(Loc.T("Explorer.StillWriting")); return; }
        if (Csv() is not { } text) { Say?.Invoke(Loc.T("Explorer.NothingToSave")); return; }
        if (PickSave == null || await PickSave(Loc.T("Explorer.CsvTitle"), CsvName, "csv") is not { } path) return;
        try
        {
            Writing = Task.Run(() => AtomicFile.WriteAllText(path, text, new System.Text.UTF8Encoding(true)));
            await Writing;
            Say?.Invoke(Loc.F("Shell.Saved0", Path.GetFileName(path)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SayProblem?.Invoke(Loc.F("Shell.CouldntSave0", Trouble.Reason(e)), e); }
    }
}
