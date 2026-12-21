using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Calib;

/// <summary>One powder value in the calibration sheet: its label, the value in the unit shown (G6, as GMP's window
/// shows it), the fit's range as a tip, and its lock box. A typed value is clamped to the fit's range, as GMP does.</summary>
public sealed partial class CalibParam : ObservableObject
{
    readonly Action<CalibParam, double> _typed;
    readonly Action _lockChanged;
    bool _showing;

    internal CalibParam(string name, string label, Action<CalibParam, double> typed, Action lockChanged) =>
        (Name, Label, _typed, _lockChanged) = (name, label, typed, lockChanged);

    /// <summary>GMP's name of the value (Ba, a0, z1, z2, k, Qex, pc, pcd, pn).</summary>
    public string Name { get; }
    public string Label { get; }
    [ObservableProperty] string _unit = "";
    [ObservableProperty] string _tip = "";
    /// <summary>The value differs from where the sheet started (the fit or a typed value moved it).</summary>
    [ObservableProperty] bool _moved;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LockTip))] bool _locked;
    [ObservableProperty] bool _canEdit = true;
    public string LockTip => Locked ? Loc.T("Calib.LockedTheFitLeavesIt") : Loc.T("Calib.FreeTheFitMayMove");
    string _text = "";

    public string Text
    {
        get => _text;
        set
        {
            if (!SetProperty(ref _text, value) || _showing) return;
            if (Format.TryParse(value, out var v)) _typed(this, v);
        }
    }

    internal void Show(string text, string tip, bool moved)
    {
        _showing = true;
        Text = text;
        _showing = false;
        (Tip, Moved) = (tip, moved);
    }

    [RelayCommand] void ToggleLock() => Locked = !Locked;
    partial void OnLockedChanged(bool value) => _lockChanged();
}

/// <summary>A pressure-weight step (0 velocity only … 1 equal).</summary>
public sealed partial class WeightChoice(string label, double value, Action<double> pick) : ObservableObject
{
    public string Label { get; } = label;
    public double Value { get; } = value;
    [ObservableProperty] bool _on;
    [RelayCommand] void Pick() => pick(Value);
}

/// <summary>A measured charge against the model, in the units shown. Deviation is GMP's 1 − measured ÷ predicted.
/// <see cref="On"/> is GMP's tick per charge: an unticked charge is still run and shown, but left out of the
/// stats and the fit.</summary>
public sealed record CalibRow(string Load, string Charge, string Measured, string Predicted, string Deviation, string Tone,
    string Pressure, string PressureDeviation, string Warnings)
{
    public bool HasWarnings => Warnings.Length > 0;
    internal Action<bool>? Toggle { get; init; }
    public bool CanToggle => Toggle != null;
    readonly bool _on = true;
    public bool On
    {
        get => _on;
        init => _on = value;
    }
    /// <summary>The tick box's setter: tells the sheet, which shows the rows again.</summary>
    public bool Ticked
    {
        get => _on;
        set { if (value != _on) Toggle?.Invoke(value); }
    }
    public double Shade => On ? 1 : 0.45;
}

/// <summary>A load file in the fit: an open load with the powder, or a file added from disk (GMP's Add files…, read
/// by GMP's <see cref="PowderCalibration.Read"/>). Unticked (GMP's file tick), it is left out of the offsets and the fit
/// but stays listed. <see cref="Off"/> holds the charges unticked in the offsets list.</summary>
public sealed partial class CalibLoad : ObservableObject
{
    readonly Action _changed;

    internal CalibLoad(CalibrationFile file, string name, string? fullPath, bool added, Action changed) =>
        (File, Name, FullPath, Added, _changed) = (file, name, fullPath, added, changed);

    internal CalibrationFile File { get; }
    /// <summary>The file on disk (null for a load never saved): the same file is never listed twice.</summary>
    internal string? FullPath { get; }
    public string Name { get; }
    /// <summary>Added from disk, not an open load.</summary>
    public bool Added { get; }
    internal HashSet<int> Off { get; } = [];
    [ObservableProperty] bool _included = true;
    [ObservableProperty] bool _canTick = true;
    public string Detail => Loc.F(Added ? "Calib.FileCharges" : "Calib.OpenLoadCharges", File.Charges.Count);
    internal void Relocalize() => OnPropertyChanged(nameof(Detail));
    partial void OnIncludedChanged(bool value) => _changed();

    /// <summary>The file as the fit gets it: its charges with GMP's Off set from the ticks.</summary>
    internal CalibrationFile Active() =>
        File with { Charges = File.Charges.Select((c, i) => c with { Off = Off.Contains(i) }).ToList() };
}

/// <summary>Powder Calibration (GMP's Extras ▸ Powder Calibration, its PowderCalibrationViewModel) as an Ogive sheet:
/// the load's powder model run at every measured charge of the open loads that use the same powder, the offsets, and
/// GMP's own fit (<see cref="Calibration"/>). Fit fits Gordon's model, Kolbe's or both, as
/// ticked, and a switch picks which one the table, chart and warnings show. Nothing is written until Save (Gordon's to
/// the user database, Kolbe's Ba to the Kolbe powders list) or Use in this load (Gordon's only). A running fit can be
/// stopped; an unsaved fit is asked about on close.</summary>
public sealed partial class CalibViewModel : ObservableObject
{
    static readonly double[] WeightSteps = [0, 0.25, 0.5, 0.75, 1];

    /// <summary>Asks a question (title, text, primary, secondary) → "primary", "secondary" or "cancel".</summary>
    public Func<string, string, string, string, Task<string>> Ask { get; set; } = (_, _, _, _) => Task.FromResult("primary");
    public Action<string> Say { get; set; } = _ => { };
    /// <summary>The user database or the BNP1 store was written.</summary>
    public Action Wrote { get; set; } = () => { };
    public Action<Action> Post { get; set; } = UiJobs.Post;
    public Func<DateTime> Today { get; set; } = () => DateTime.Today;
    /// <summary>Asks for load files to add (GMP's Add files…); an empty list when cancelled.</summary>
    public Func<Task<IReadOnlyList<string>>>? PickFiles { get; set; }

    LoadSession? _session;
    UserDb? _user;
    Bnp1PowderStore? _store;
    Settings? _settings;
    UnitSet _units = Format.Units(false);
    /// <summary>The loads the last offsets were worked out for, one entry per row, in the rows' order.</summary>
    IReadOnlyList<(CalibLoad Load, int Charge)> _rowsFor = [];
    PowderModel? _start, _model;
    CalibrationResult? _offsets;
    Bnp1Base _bnpStartBase, _bnpBase;
    double? _bnpStartBa, _bnpBa;
    bool _bnpSeeded;
    /// <summary>Each model's own: unsaved work; its last fit did not help (Save leaves it out and says
    /// so); fitted on this sheet.</summary>
    bool _gordonsUnsaved, _kolbeUnsaved, _gordonsNoHelp, _kolbeNoHelp, _gordonsFitted, _kolbeFitted;
    /// <summary>BNP1: the entry the sheet started from (the store's, or the seed as an entry), and whether the Ba shown
    /// is a fit's: GMP's _bnp1Loaded and _bnp1FromFit, which decide what Save writes.</summary>
    Bnp1Entry? _bnpLoaded;
    bool _bnpFromFit;
    /// <summary>What Undo takes back: this sheet's Saves, the newest last (GMP's _writes).</summary>
    readonly List<Action> _writes = [];
    CancellationTokenSource? _fitCts, _computeCts;
    int _run;
    /// <summary>Done once the newest offsets run has landed (rows and stats set) or was let go: tests wait on it.</summary>
    TaskCompletionSource _computed = Done();
    static TaskCompletionSource Done() { var t = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); t.SetResult(); return t; }
    void Landed() => _computed.TrySetResult();
    /// <summary>Bumped by Open and Close: a fit that ends after either belongs to a sheet that is gone, and is dropped
    /// (GMP's FitDropped).</summary>
    int _sheet;

    public CalibViewModel()
    {
        foreach (var name in Calibration.Lockable)
            Params.Add(new CalibParam(name, Loc.T(LabelKey(name)), Typed, LocksChanged) { Locked = Calibration.DefaultLocked.Contains(name) });
        foreach (var w in WeightSteps) Weights.Add(new WeightChoice(WeightLabel(w), w, v => PressureWeight = v) { On = w == Calibration.DefaultPressureWeight });
    }

    public ObservableCollection<CalibParam> Params { get; } = [];
    public ObservableCollection<WeightChoice> Weights { get; } = [];
    /// <summary>GMP's Load files list: the open loads with the powder and the files added from disk, each with its tick.</summary>
    public ObservableCollection<CalibLoad> Loads { get; } = [];
    [ObservableProperty] bool _isOpen;
    [ObservableProperty] string _powderName = "";
    [ObservableProperty] string _loadsText = "";
    /// <summary>The model the table, chart and warnings show (starts as the app's model): Kolbe's shows its Ba card,
    /// Gordon's its values with the lock boxes. Fit fits every ticked model whichever is shown.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowGordons))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(UseCommand))]
    bool _showKolbe;
    public bool ShowGordons { get => !ShowKolbe; set => ShowKolbe = !value; }
    /// <summary>Fit fits Gordon's model (its values, as the lock boxes allow); ticked at first.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanShowBoth), nameof(ModelWarning), nameof(HasModelWarning))]
    [NotifyCanExecuteChangedFor(nameof(FitCommand))]
    bool _fitGordons = true;
    /// <summary>Fit fits Kolbe's model (Ba only); ticked at first. It counts only while the powder has a Ba.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(KolbeTicked), nameof(CanShowBoth), nameof(ModelWarning), nameof(HasModelWarning))]
    [NotifyCanExecuteChangedFor(nameof(FitCommand))]
    bool _fitKolbe = true;
    /// <summary>The powder has a Kolbe Ba to start a fit from.</summary>
    public bool KolbeAvailable => _bnpBa != null;
    /// <summary>The Kolbe tick box: unticked and greyed while there is no Ba; the user's choice comes back with one.</summary>
    public bool KolbeTicked { get => FitKolbe && KolbeAvailable; set => FitKolbe = value; }
    /// <summary>Kolbe's box can be ticked: the powder has a Ba, and no fit runs.</summary>
    public bool CanTickKolbe => KolbeAvailable && Idle;
    /// <summary>Why the Kolbe box is greyed ("" when it is not).</summary>
    public string KolbeNote => IsOpen && _bnpBa == null ? Loc.T("AutoFit.KolbeHasNoBa") : "";
    public bool HasKolbeNote => KolbeNote.Length > 0;
    /// <summary>Nothing would be fitted: no box ticked (or only Kolbe's, greyed). Fit is off.</summary>
    public string ModelWarning => !FitGordons && !KolbeTicked ? Loc.T("AutoFit.TickAModel") : "";
    public bool HasModelWarning => ModelWarning.Length > 0;
    /// <summary>The switch shows while both models are ticked, or both were fitted on this sheet.</summary>
    public bool CanShowBoth => FitGordons && FitKolbe || _gordonsFitted && _kolbeFitted;

    void KolbeStateChanged()
    {
        foreach (var n in new[] { nameof(KolbeAvailable), nameof(KolbeTicked), nameof(CanTickKolbe), nameof(KolbeNote), nameof(HasKolbeNote), nameof(ModelWarning), nameof(HasModelWarning), nameof(CanShowBoth) })
            OnPropertyChanged(n);
        FitCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
    }

    partial void OnFitGordonsChanged(bool value)
    {
        if (!value && FitKolbe && !CanShowBoth) ShowKolbe = true;   // the one ticked is the one shown
    }

    partial void OnFitKolbeChanged(bool value)
    {
        if (!value && FitGordons && !CanShowBoth) ShowKolbe = false;
    }

    partial void OnShowKolbeChanged(bool value)
    {
        if (!IsOpen) return;
        Warnings = [];   // the other model's; the new offsets fill them again
        Compute();
    }

    [RelayCommand(CanExecute = nameof(Idle))] void ShowGordonsModel() => ShowKolbe = false;
    [RelayCommand(CanExecute = nameof(Idle))] void ShowKolbesModel() => ShowKolbe = true;
    [ObservableProperty] double _pressureWeight = Calibration.DefaultPressureWeight;
    [ObservableProperty] IReadOnlyList<CalibRow> _rows = [];
    [ObservableProperty] string _velocityStats = "";
    [ObservableProperty] string _pressureStats = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasWarnings))] IReadOnlyList<string> _warnings = [];
    public bool HasWarnings => Warnings.Count > 0;
    [ObservableProperty] bool _computing;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Idle))]
    [NotifyCanExecuteChangedFor(nameof(FitCommand), nameof(StopCommand), nameof(ResetCommand), nameof(SaveCommand), nameof(UseCommand), nameof(AddFilesCommand), nameof(UndoCommand))]
    [NotifyCanExecuteChangedFor(nameof(ShowGordonsModelCommand), nameof(ShowKolbesModelCommand))]
    bool _busy;
    public bool Idle => !Busy;
    /// <summary>A Save of this sheet can be taken back (GMP's CanUndoWrite).</summary>
    public bool CanUndo => Idle && _writes.Count > 0;
    [ObservableProperty] double _progress;
    [ObservableProperty] string _status = "";
    /// <summary>How the status line is said, kept so a language change says it again (the notes from reading files, a
    /// fit's end); null for a line that is not kept (a fit's progress).</summary>
    Func<string>? _statusOf;
    bool _showingStatus;

    void ShowStatus(Func<string>? of)
    {
        _statusOf = of;
        _showingStatus = true;
        Status = of?.Invoke() ?? "";
        _showingStatus = false;
    }

    partial void OnStatusChanged(string value) { if (!_showingStatus) _statusOf = null; }

    static Func<string> Notes(List<Func<string>> notes) => () => string.Join("\n", notes.Select(n => n()).Where(t => t.Length > 0));

    /// <summary>The "counted once" note is about a ticked file only: it goes when its file is unticked and comes
    /// back with it (<see cref="LoadsChanged"/> says the status line again).</summary>
    static Func<string> CountedOnce(CalibLoad load) => () => load.Included ? Loc.F("Calib.Duplicates", load.Name, load.File.Duplicates) : "";
    /// <summary>BNP1: the Ba shown (the store's, a seed or the fit's) and its base.</summary>
    [ObservableProperty] string _bnpText = "";
    /// <summary>Kolbe: how far the chronograph stood from the muzzle, shared with OBT Auto Fit (GMP reads OBT's); each
    /// measured speed is worked back to the muzzle with the load's bullet BC (GMP's AtMuzzle). Empty or 0: at the muzzle.</summary>
    public Func<double?> ChronoDistance { get; set; } = () => null;
    public Action<double?> KeepChronoDistance { get; set; } = _ => { };
    double? _chrono;
    bool _showingDistance;
    [ObservableProperty] string _distanceText = "";
    [ObservableProperty] bool _distanceBad;
    public string DistanceUnit => RangeDays.Imperial(_units) ? "ft" : "m";
    /// <summary>A distance is set, but no ticked load has a bullet BC to work its speeds back with.</summary>
    [ObservableProperty] bool _noBc;

    void ShowDistance()
    {
        _showingDistance = true;
        DistanceText = _chrono is { } d ? (RangeDays.Imperial(_units) ? d / Grt.Engine.Units.Foot : d).ToString("0.##", Loc.Culture) : "";
        _showingDistance = false;
        DistanceBad = false;
    }

    partial void OnDistanceTextChanged(string value)
    {
        if (_showingDistance) return;
        if (Busy) { ShowDistance(); return; }   // a running fit keeps the distance it started with, and the box shows it
        double typed = 0;
        DistanceBad = value.Trim().Length > 0 && !(Format.TryParse(value, out typed) && typed >= 0
            && (RangeDays.Imperial(_units) ? typed * Grt.Engine.Units.Foot : typed) <= Prefs.MaxChronoDistanceM);
        if (DistanceBad) return;
        double? metres = typed > 0 ? RangeDays.Imperial(_units) ? typed * Grt.Engine.Units.Foot : typed : null;
        if (metres == _chrono) return;
        _chrono = metres;
        KeepChronoDistance(metres);
        Compute();
    }

    /// <summary>Asks for the name of the User line a Kolbe Save writes, over the sheet.</summary>
    public Ogive.Features.TextAsk.TextAskModel TextAsk { get; } = new();
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasProblem))] string _problem = "";
    public bool HasProblem => Problem.Length > 0;
    public string VelocityHeader => Loc.F("Calib.MeasuredIn", Format.Whole(_units.Result(Quantity.Velocity)));
    public string PredictedHeader => Loc.F("Calib.SimIn", Format.Whole(_units.Result(Quantity.Velocity)));
    public string PressureHeader => Loc.F("Calib.PressureIn", Format.Whole(_units.Result(Quantity.Pressure)));

    /// <summary>A fit or a typed value (either model) not yet saved, or a fit still running.</summary>
    public bool HasUnsavedFit => _gordonsUnsaved || _kolbeUnsaved || Busy;

    static string LabelKey(string name) => name switch
    {
        "Ba" => Fields.Ba.Label, "a0" => Fields.A0.Label, "z1" => Fields.Z1.Label, "z2" => Fields.Z2.Label, "k" => Fields.K.Label,
        "Qex" => Fields.Qex.Label, "pc" => Fields.SolidDensity.Label, "pcd" => Fields.BulkDensity.Label, _ => Fields.PressureExponent.Label,
    };

    static string WeightLabel(double w) => w.ToString("0.##", Loc.Culture);

    /// <summary>Opens the sheet on the active load's powder, with every open load (name, session) that has the same powder
    /// and measured charges. False (and nothing opens) when none has a usable measured charge.</summary>
    public bool Open(LoadSession active, IEnumerable<(string Name, LoadSession Session)> loads, Settings settings, UnitSet units,
        UserDb user, Bnp1PowderStore? store)
    {
        if (Found(active, loads, out var start, out var why) is not { } found) { Say(Loc.T(why)); return false; }
        ShowSheet(active, start, found, settings, units, user, store, active.Doc);
        return true;
    }

    /// <summary>Whether <see cref="Open"/> would open on these loads (one has the active load's powder and a measured
    /// charge); nothing is said or shown.</summary>
    public bool CanOpen(LoadSession active, IEnumerable<(string Name, LoadSession Session)> loads) => Found(active, loads, out _, out _) != null;

    List<CalibLoad>? Found(LoadSession active, IEnumerable<(string Name, LoadSession Session)> loads, out PowderModel start, out string why)
    {
        start = null!;
        try { start = PowderModel.From(active.Doc.Snapshot()); }
        catch (Exception e) when (e is InvalidDataException or FormatException) { why = "Calib.TheLoadHasNoPowder"; return null; }
        var found = new List<CalibLoad>();
        foreach (var (name, session) in loads)
            if (Calibration.Files([(name, session.Doc.Snapshot())], start.Key) is [var f])
                found.Add(new CalibLoad(f, name, session.Path is { Length: > 0 } path ? System.IO.Path.GetFullPath(path) : null, false, LoadsChanged));
        why = "Calib.NoMeasuredCharge";
        return found.Count == 0 || found.All(f => f.File.Charges.Count == 0) ? null : found;
    }

    /// <summary>The sheet on a powder and its loads; <paramref name="powderLoad"/> is the load the BNP1 value is read for
    /// (the active load, or the first file when the sheet starts from files).</summary>
    void ShowSheet(LoadSession active, PowderModel start, IReadOnlyList<CalibLoad> found, Settings settings, UnitSet units, UserDb user,
        Bnp1PowderStore? store, LoadDocument powderLoad)
    {
        Detach();
        (_session, _settings, _units, _user, _store) = (active, settings, units, user, store);
        Loads.Clear();
        foreach (var l in found) Loads.Add(l);
        _rowsFor = [];
        _offsets = null;
        _start = _model = start;
        _gordonsUnsaved = _kolbeUnsaved = _gordonsNoHelp = _kolbeNoHelp = _gordonsFitted = _kolbeFitted = false;
        ClearWrites();
        // Both models ticked at first; the table and chart start on the app's model
        (FitGordons, FitKolbe) = (true, true);
        ShowKolbe = settings.Model == InteriorModel.Bnp1;
        // the fitted values go into the active load only when it has this powder (a sheet started from files may not)
        ActiveHasPowder = Core.BurnRate.Powder(active.Doc) is { } key && key.Equals(start.Key);
        PowderName = start.Key.ToString();
        ShowLoadsText();
        ShowStatus(null);
        Problem = "";
        InitBnp1(powderLoad);   // both models: whether Kolbe's can be fitted shows at once
        _chrono = ChronoDistance();
        NoBc = false;
        SetUnits(units);
        IsOpen = true;
        Compute();
    }

    /// <summary>When no open load has measured charges (or the load has no powder): asks whether to start from load files
    /// (<paramref name="ask"/>), lets the user pick them and opens on them (<see cref="OpenOn"/>). False when nothing
    /// opened.</summary>
    public async Task<bool> OpenFromFiles(LoadSession active, Settings settings, UnitSet units, UserDb user, Bnp1PowderStore? store,
        Func<bool> stillWanted, bool ask)
    {
        if (IsOpen || PickFiles is null) return false;
        int sheet = ++_sheet;
        if (ask && await Ask(Loc.T("Calib.PowderCalibration"), Loc.T("Calib.StartFromFilesText"), Loc.T("Calib.AddFilesButton"), "") != "primary")
            return false;
        if (sheet != _sheet || !stillWanted()) return false;
        var paths = await PickFiles();
        if (sheet != _sheet || paths.Count == 0 || !stillWanted()) return false;
        return await OpenOn(active, paths, settings, units, user, store, stillWanted);
    }

    /// <summary>GMP's window started from files alone: the files are read by GMP's reader off the UI thread; the first
    /// one with measured charges sets the powder and the start model (GMP's StartModel from the first file), the others
    /// of that powder join it, and the rest are noted as Add files notes them. A sheet opened, or a start asked again,
    /// while the files are read, or a load that is no longer the one shown (<paramref name="stillWanted"/>), gets
    /// nothing.</summary>
    internal async Task<bool> OpenOn(LoadSession active, IEnumerable<string> paths, Settings settings, UnitSet units, UserDb user,
        Bnp1PowderStore? store, Func<bool> stillWanted)
    {
        if (IsOpen) return false;
        int sheet = ++_sheet;
        var notes = new List<Func<string>>();
        var found = new List<CalibLoad>();
        PowderModel? start = null;
        string? firstPath = null;
        foreach (var path in paths)
        {
            string full = Full(path), name = System.IO.Path.GetFileName(full);
            if (found.Any(l => SamePath(l.FullPath!, full))) { notes.Add(() => Loc.F("Calib.AlreadyListed", name)); continue; }
            CalibrationFile file;
            PowderModel? model = null;
            try
            {
                file = await Task.Run(() => PowderCalibration.Read(full));
                if (start is null) model = PowderModel.From(file.Load);
            }
            catch (InvalidDataException e)
            {
                if (sheet != _sheet) return false;
                string key = e.InnerException != null ? "Calib.CannotRead" : "Calib.NothingToFit";
                notes.Add(() => Loc.F(key, name));
                continue;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                if (sheet != _sheet) return false;
                notes.Add(() => Loc.F("Calib.CannotRead", name));
                continue;
            }
            if (sheet != _sheet) return false;
            if (start is null) (start, firstPath) = (model, full);
            else if (!file.Powder.Equals(start.Key)) { string other = file.Powder.ToString(); notes.Add(() => Loc.F("Calib.OtherPowder", name, other)); continue; }
            var load = new CalibLoad(file, name, full, true, LoadsChanged);
            if (file.Duplicates > 0) notes.Add(CountedOnce(load));
            found.Add(load);
        }
        if (sheet != _sheet || IsOpen || !stillWanted()) return false;
        if (start is null || found.Count == 0)
        {
            Say(notes.Count > 0 ? Notes(notes)() : Loc.T("Calib.NoMeasuredCharge"));
            return false;
        }
        ShowSheet(active, start, found, settings, units, user, store, new LoadDocument(found[0].File.Load, firstPath));
        if (notes.Count > 0) ShowStatus(Notes(notes));
        return true;
    }

    /// <summary>The active load has the sheet's powder, so Use in this load can put the fitted values into it.</summary>
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(UseCommand))] bool _activeHasPowder = true;
    bool CanUse => Idle && ActiveHasPowder && !ShowKolbe;

    void InitBnp1(LoadDocument load)
    {
        _bnpBa = _bnpStartBa = null;
        _bnpSeeded = _bnpFromFit = false;
        _bnpLoaded = null;
        if (_store is null) return;   // Kolbe's box is greyed, with its note
        // GMP's calibration window: the Ba the load keeps, as the User line it is when the powder still has it;
        // else the Kolbe default; else the seed, or the newest User line (store.For)
        var state = Core.BurnRate.Read(_store, load);
        var snapshot = load.Snapshot();
        Bnp1Entry? start = state.Powder is { } key ? LoadsOwn(_store, key, snapshot) ?? _store.For(snapshot)
            ?? (_store.SeededFor(snapshot) is { } seed ? new Bnp1Entry(seed.Base, seed.Ba, Bnp1Entry.SeededSource, null, DateTime.UtcNow) : null) : null;
        if (start is not { } e) { _bnpBase = _bnpStartBase = state.DefaultBase; return; }
        (_bnpBase, _bnpStartBase, _bnpBa, _bnpStartBa, _bnpLoaded) = (e.Base, e.Base, e.Ba, e.Ba, e);
        _bnpSeeded = e.Source == Bnp1Entry.SeededSource;
    }

    /// <summary>The load's own Ba (not a starting value): the User line it was taken from when the powder has one with the
    /// same Ba, base and name, else as the load has it.</summary>
    static Bnp1Entry? LoadsOwn(Bnp1PowderStore store, PowderName powder, System.Xml.Linq.XDocument load) =>
        Bnp1LoadBa.Read(load) is { Source: not Bnp1Entry.SeededSource } own
            ? store.Lines(powder).FirstOrDefault(l => l.Ba == own.Ba && l.Base == own.Base && l.Name == own.Name) ?? own : null;

    public void SetUnits(UnitSet units)
    {
        _units = units;
        OnPropertyChanged(nameof(VelocityHeader));
        OnPropertyChanged(nameof(PredictedHeader));
        OnPropertyChanged(nameof(PressureHeader));
        OnPropertyChanged(nameof(DistanceUnit));
        ShowDistance();
        ShowModel();
        ShowOffsets();
    }

    public void Relocalize()
    {
        Weights.Clear();
        foreach (var w in WeightSteps) Weights.Add(new WeightChoice(WeightLabel(w), w, v => PressureWeight = v) { On = w == PressureWeight });
        SetUnits(_units);
        foreach (var l in Loads) l.Relocalize();
        if (IsOpen) ShowLoadsText();
        if (IsOpen && _statusOf is { } status) ShowStatus(status);
    }

    UnitDef? UnitOf(string name) => name switch
    {
        "pc" => Format.UnitOf(Fields.SolidDensity, _units),
        "pcd" => Format.UnitOf(Fields.BulkDensity, _units),
        _ => null,
    };

    string Show(string name, double v) => (UnitOf(name)?.FromBase(v) ?? v).ToString("G6", Loc.Culture);

    void ShowModel()
    {
        foreach (var p in Params)
        {
            p.Unit = UnitOf(p.Name) is { } u ? Format.Label(u) : p.Name == "Qex" ? Fields.Qex.PlainUnit : "";
            if (_model is not { } m) { p.Show("", "", false); continue; }
            var tip = PowderCalibrationFit.Range(p.Name, m) is var (min, max)
                ? Loc.F("Calib.Range", Show(p.Name, min), Show(p.Name, max)) : Loc.T("Calib.NoRangeLimit");
            p.Show(Show(p.Name, m.Get(p.Name)), tip, _start is { } s && s.Get(p.Name) != m.Get(p.Name));
        }
        BnpText = _bnpBa is { } ba
            ? Loc.F("Calib.BnpBa", Core.BurnRate.Show(ba), Core.BurnRate.Unit, Loc.T(_bnpBase == Bnp1Base.Double ? "BurnRate.DoubleBase" : "BurnRate.SingleBase"))
            : "";
        KolbeStateChanged();
    }

    void Typed(CalibParam p, double v)
    {
        if (_model is not { } m || Busy) return;
        if (UnitOf(p.Name) is { } u) v = u.ToBase(v);
        if (!(v > 0) || !double.IsFinite(v)) { ShowModel(); return; }
        _model = PowderCalibrationFit.Clamp(m.With(p.Name, v));
        (_gordonsUnsaved, _gordonsNoHelp) = (true, false);
        ShowModel();
        Compute();
    }

    void LocksChanged() => ShowWarnings();

    partial void OnBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanTickKolbe));
        foreach (var l in Loads) l.CanTick = !value;
        OnPropertyChanged(nameof(CanUndo));
        ShowOffsets();
    }

    partial void OnPressureWeightChanged(double value)
    {
        foreach (var w in Weights) w.On = w.Value == value;
    }

    IReadOnlySet<string> Locked => Params.Where(p => p.Locked).Select(p => p.Name).ToHashSet();

    [RelayCommand]
    void BaOnly()
    {
        foreach (var p in Params) p.Locked = p.Name != "Ba";
    }

    /// <summary>The offsets of the model shown, worked out off the UI thread; a newer run wins.</summary>
    void Compute()
    {
        if (_model is not { } m || _settings is not { } settings) return;
        _computeCts?.Cancel();
        var cts = _computeCts = new CancellationTokenSource();
        int run = ++_run;
        var (files, rowsFor) = Active();
        double? chrono = _chrono;
        NoBc = ShowKolbe && chrono > 0 && files.Count > 0 && !files.Any(f => PowderCalibration.HasBc(f.Load));
        Bnp1Powder? bnp = ShowKolbe ? _bnpBa is { } ba ? new Bnp1Powder(_bnpBase, ba, _bnpSeeded) : null : null;
        if (ShowKolbe && bnp is null) { _offsets = null; ShowOffsets(); Landed(); return; }
        // Kolbe's runs the loads as they are (as its fit does), not Gordon's values shown or fitted on this sheet
        var kolbeModel = _start ?? m;
        if (_computed.Task.IsCompleted) _computed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Computing = true;
        Task.Run(() =>
        {
            CalibrationResult? r = null;
            string? failed = null;
            try { r = bnp is null ? Calibration.Offsets(m, files, settings, cts.Token) : Calibration.Offsets(kolbeModel, Calibration.AtMuzzle(files, chrono), settings, bnp, cts.Token); }
            catch (OperationCanceledException) { return; }
            catch (Exception e) { Trouble.Log("Calibration", e); failed = Trouble.Reason(e, calculation: true); }
            Post(() =>
            {
                if (run != _run) return;
                Computing = false;
                if (failed != null) { _offsets = null; Status = Loc.F("Calib.ComputeFailed", failed); }
                else (_offsets, _rowsFor) = (Ticked(r!, rowsFor), rowsFor);
                ShowOffsets();
                Landed();
            });
        });
    }

    /// <summary>A run's rows marked from the ticks as they are now: a charge unticked (or ticked) while the run was
    /// working stays as the user left it, as GMP's MarkOff does ("a run started before a tick shows it too").</summary>
    static CalibrationResult Ticked(CalibrationResult r, IReadOnlyList<(CalibLoad Load, int Charge)> rowsFor) =>
        rowsFor.Count != r.Rows.Count || r.Rows.Select((x, i) => x.Off == rowsFor[i].Load.Off.Contains(rowsFor[i].Charge)).All(same => same) ? r
        : CalibrationResult.Of(r.Rows.Select((x, i) => x with { Off = rowsFor[i].Load.Off.Contains(rowsFor[i].Charge) }).ToList());

    void ShowOffsets()
    {
        if (_offsets is not { } r) { Rows = []; VelocityStats = PressureStats = ""; ShowWarnings(); return; }
        UnitDef vu = _units.Result(Quantity.Velocity), pu = _units.Result(Quantity.Pressure);
        double tol = ObtAutoFit.TolerancePercent / 100;
        var rowsFor = _rowsFor.Count == r.Rows.Count ? _rowsFor : null;
        Rows = r.Rows.Select((x, i) => new CalibRow(
            x.Charge.Length > 0 ? $"{x.File} · {x.Charge}" : x.File, Format.Charge(x.ChargeKg, _units),
            Format.In(x.MeasuredMs, vu, 1),
            x.PredictedMs is { } p ? Format.In(p, vu, 1) : Loc.T("Calib.Failed"),
            x.VmaxDev is { } d ? Signed(d) : "",
            x.VmaxDev is { } dv ? Math.Abs(dv) <= tol ? "ok" : "warn" : "faint",
            x.MeasuredBar is { } mb ? $"{Format.In(mb, pu, 0)} / {(x.PredictedBar is { } pb ? Format.In(pb, pu, 0) : "–")}" : Loc.T("Calib.NoPressure"),
            x.PmaxDev is { } pd ? Signed(pd) : "",
            string.Join("; ", Calibration.Warnings(x).Select(k => Loc.T("Calib." + k.Replace('_', '.')))))
        {
            On = !x.Off,
            Toggle = rowsFor is null || Busy ? null : on => Tick(rowsFor[i].Load, rowsFor[i].Charge, on),
        }).ToList();
        VelocityStats = r.Vmax is { } v ? Loc.F("Calib.VelocityStats", Signed(v.Average), Percent(v.Sd), Percent(v.Es), v.Count) : "";
        PressureStats = r.Pmax is { } q ? Loc.F("Calib.PressureStats", Signed(q.Average), Percent(q.Sd), Percent(q.Es), q.Count) : "";
        ShowWarnings();
    }

    static string Percent(double fraction) => Loc.F("Common.Percent", Format.Percent(fraction, 2));
    static string Signed(double fraction) => Loc.F("Common.Percent", Format.Signed((fraction > 0 ? "+" : "") + Format.Percent(fraction, 2)));

    void ShowWarnings()
    {
        var w = new List<string>();
        if (!ShowKolbe && _offsets is { } r)
        {
            var free = PowderCalibrationFit.OptIn.Where(n => !Locked.Contains(n)).ToList();
            if (free.Count > 0 && !PowderCalibration.HasPressure(r))
                w.Add($"{string.Join(", ", free)}: {Loc.T("Calib.NoMeasuredPressureSpeedsAlone")}");
            if (_model is { } m && PowderCalibration.PcOutsideSmokeless(m))
            {
                var u = Format.UnitOf(Fields.SolidDensity, _units);
                string D(double kg) => u.FromBase(kg).ToString("G4", Loc.Culture);
                w.Add("pc: " + Loc.F("Calib.OutsideTheUsualOfSmokeless", D(PowderCalibration.SmokelessPcLow), D(PowderCalibration.SmokelessPcHigh), Format.Label(u)));
            }
        }
        Warnings = w;
    }

    bool CanFit => Idle && (FitGordons || KolbeTicked);

    /// <summary>Fit: every ticked model, Gordon's then Kolbe's, under one progress bar and one
    /// Stop, as OBT Auto Fit. A stop in Gordon's skips Kolbe's. A fit no better on the loads than the powder as it
    /// started (Reset's values) leaves the values as they were and is not saved.</summary>
    [RelayCommand(CanExecute = nameof(CanFit))]
    async Task Fit()
    {
        if (_model is not { } start || _settings is not { } settings || _start is not { } anchor) return;
        bool gordons = FitGordons, kolbe = KolbeTicked;
        int parts = (gordons ? 1 : 0) + (kolbe ? 1 : 0);
        if (parts == 0) return;
        if (kolbe && DistanceBad) { ShowStatus(() => Format.TryParse(DistanceText, out double _) ? Loc.T("Manual.OutOfRange") : Format.NotANumberHint(DistanceText)); return; }   // never with the distance before it
        if (!Active().Files.Any(f => f.Charges.Any(c => !c.Off))) { ShowStatus(() => Loc.T("Calib.NoChargeTicked")); return; }
        _computeCts?.Cancel();
        _run++;
        int sheet = _sheet;
        var cts = _fitCts = new CancellationTokenSource();
        Busy = true;
        Computing = false;
        Landed();
        Progress = 0;
        Status = "";
        bool both = parts == 2, shownSet = false;
        var lines = new List<Func<string>>();
        double weight = PressureWeight;
        var (files, rowsFor) = Active();
        try
        {
            if (gordons)
            {
                var locked = Locked;
                var progress = PartProgress(sheet, cts, 0, parts, both ? "W79Model.Gordons" : null);
                var (r, was) = await Task.Run(() =>
                {
                    var fit = Calibration.Fit(start, anchor, files, settings, weight, locked, progress, cts.Token);
                    // the loads' score with the powder as it started, to tell whether the fit helped
                    double? before = fit.Aborted || fit.Runs == 0 ? null
                        : Calibration.Score(Calibration.Offsets(anchor, files, settings, CancellationToken.None), anchor, weight);
                    return (fit, before);
                });
                if (sheet != _sheet) return;
                bool helped = true;
                if (r.Runs > 0)
                {
                    _gordonsFitted = true;
                    helped = was is not { } b || Calibration.Score(r.Offsets, r.Model, weight) < b;
                    if (helped)
                    {
                        (_gordonsUnsaved, _gordonsNoHelp) = (true, false);
                        _model = r.Model;
                        if (!ShowKolbe) { (_offsets, _rowsFor) = (r.Offsets, rowsFor); shownSet = true; }
                    }
                    else _gordonsNoHelp = true;   // the values stay as they were
                }
                var (aborted, runs, score) = (r.Aborted, r.Runs, r.Score);
                lines.Add(Line(both ? "W79Model.Gordons" : null, () => Done(aborted, runs, score)));
                if (!helped) lines.Add(() => Loc.T("AutoFit.GordonsNotSaved"));
                if (aborted) kolbe = false;
            }
            if (kolbe && _bnpBa is { } ba)
            {
                var kind = _bnpBase;
                var (store, chrono) = (_store, _chrono);
                // the fit is judged against the powder's Ba as it started (Reset's), else the one shown
                double startBa = _bnpStartBa is { } sb && _bnpStartBase == kind ? sb : ba;
                var progress = PartProgress(sheet, cts, parts - 1, parts, both ? "W79Model.Kolbes" : null);
                var (r, original, was) = await Task.Run(() =>
                {
                    double? from = Calibration.OriginalBa(store, files, kind, cts.Token);
                    var atMuzzle = Calibration.AtMuzzle(files, chrono);
                    var fit = Calibration.FitBnp1(kind, from ?? ba, atMuzzle, settings, weight, progress, cts.Token);
                    double? before = fit.Aborted || fit.Runs == 0 ? null
                        : Calibration.ScoreBnp1(Calibration.Offsets(anchor, atMuzzle, settings, new Bnp1Powder(kind, startBa), CancellationToken.None), startBa, weight);
                    return (fit, from, before);
                });
                if (sheet != _sheet) return;
                bool helped = true;
                if (r.Runs > 0)
                {
                    _kolbeFitted = true;
                    helped = was is not { } b || Calibration.ScoreBnp1(r.Offsets, r.Ba, weight) < b;
                    if (helped)
                    {
                        (_kolbeUnsaved, _kolbeNoHelp) = (true, false);
                        _bnpBa = r.Ba; _bnpSeeded = false; _bnpFromFit = true;
                        if (ShowKolbe) { (_offsets, _rowsFor) = (r.Offsets, rowsFor); shownSet = true; }
                    }
                    else _kolbeNoHelp = true;   // the Ba stays as it was
                }
                var (aborted, runs, score) = (r.Aborted, r.Runs, r.Score);
                // GMP says it when the fit did not start from the Ba on screen
                bool say = original is { } o && runs > 0 && Core.BurnRate.Show(o) != Core.BurnRate.Show(ba);
                lines.Add(Line(both ? "W79Model.Kolbes" : null, () => Done(aborted, runs, score)));
                if (say) lines.Add(() => Loc.F("Calib.Bnp1FitStart", Core.BurnRate.Show(original!.Value)));
                if (!helped) lines.Add(() => Loc.T("AutoFit.KolbesNotSaved"));
            }
            ShowStatus(Notes(lines));
        }
        catch (OperationCanceledException)
        {
            if (sheet == _sheet) { lines.Add(() => Loc.F("Calib.StoppedAfterRuns", 0)); ShowStatus(Notes(lines)); }
        }
        catch (Exception e) { Trouble.Log("Calibration", e); if (sheet == _sheet) Status = Loc.F("Calib.ComputeFailed", Trouble.Reason(e, calculation: true)); }
        finally
        {
            // a fit dropped by Close or a new Open leaves that sheet's Busy and token alone
            if (sheet == _sheet) { Busy = false; Progress = 0; _fitCts = null; }
        }
        if (sheet != _sheet) return;
        ShowModel();
        if (shownSet) ShowOffsets();
        else Compute();   // the model shown was not fitted, or stopped before its first run: its offsets are worked out again
    }

    /// <summary>One model's part of the progress bar, and the status line while it runs (named when both are fitted).</summary>
    Progress<FitProgress> PartProgress(int sheet, CancellationTokenSource cts, int part, int parts, string? model) => new(p =>
    {
        // a late tick never writes into a closed or reopened sheet, nor over the finished fit's status
        if (sheet != _sheet || !ReferenceEquals(_fitCts, cts) || cts.IsCancellationRequested) return;
        Progress = (part + (p.MaxRuns > 0 ? (double)p.Runs / p.MaxRuns : 0)) / parts;
        Status = Line(model, () => Loc.F("Calib.FitRunOfBestScore", p.Runs, p.MaxRuns, p.BestScore.ToString("G4", Loc.Culture)))();
    });

    /// <summary>A model's line, named (GMP's Calibration_ModelLog) when both models were fitted.</summary>
    static Func<string> Line(string? model, Func<string> line) => model is null ? line : () => Loc.F("Calib.ModelLog", Loc.T(model), line());

    static string Done(bool aborted, int runs, double score) => aborted
        ? Loc.F("Calib.StoppedAfterRuns", runs)
        : Loc.F("Calib.FittedInRunsScore", runs, score.ToString("G4", Loc.Culture));

    [RelayCommand(CanExecute = nameof(Busy))]
    void Stop() => _fitCts?.Cancel();

    /// <summary>Reset: the model shown goes back to the powder as it started; the other keeps its values.</summary>
    [RelayCommand(CanExecute = nameof(Idle))]
    void Reset()
    {
        if (ShowKolbe)
        {
            (_kolbeUnsaved, _kolbeNoHelp, _bnpFromFit) = (false, false, false);
            (_bnpBa, _bnpBase) = (_bnpStartBa, _bnpStartBase);
        }
        else
        {
            (_gordonsUnsaved, _gordonsNoHelp) = (false, false);
            _model = _start;
        }
        Status = "";
        ShowModel();
        Compute();
    }

    bool CanSave => Idle && (!ShowKolbe || _bnpBa != null || _gordonsUnsaved || _gordonsNoHelp);

    /// <summary>Save: each model with unsaved work, Gordon's then Kolbe's; with none, the model shown. A
    /// model whose last fit did not help is left out, and the status line says so. Gordon's goes to the user database
    /// as GMP saves it (Update over the user's own entry, or a dated copy); Kolbe's Ba is a named User line of the Kolbe
    /// powders list by GMP's rule (<see cref="Calibration.Bnp1ToSave"/>; the line on screen keeps its name to be
    /// updated, any other name is a new line). Each write can be taken back with <see cref="Undo"/>.</summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    async Task Save()
    {
        if (_model is null) return;
        bool gordons = _gordonsUnsaved || _gordonsNoHelp, kolbe = _kolbeUnsaved || _kolbeNoHelp;
        if (!gordons && !kolbe) (gordons, kolbe) = (!ShowKolbe, ShowKolbe);
        var notSaved = new List<Func<string>>();
        int sheet = _sheet;
        if (gordons)
        {
            if (_gordonsNoHelp) notSaved.Add(() => Loc.T("AutoFit.GordonsNotSaved"));
            else await SaveGordons();
        }
        if (sheet != _sheet || !IsOpen) return;
        if (kolbe)
        {
            if (_kolbeNoHelp) notSaved.Add(() => Loc.T("AutoFit.KolbesNotSaved"));
            else await SaveKolbe();
        }
        if (notSaved.Count > 0 && sheet == _sheet) ShowStatus(Notes(notSaved));
        if (sheet == _sheet) SaveCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Kolbe's Save: the Ba as a named User line of the Kolbe powders list.</summary>
    async Task SaveKolbe()
    {
        if (_model is not { } m) return;
        try
        {
            if (_store is not { } store || _bnpBa is not { } ba || _settings is not { } settings) return;
            // GMP's guard (SaveBnp1): a Ba that is not a positive number is never written (the store refuses it)
            if (!(ba > 0) || !double.IsFinite(ba)) { Problem = Loc.T("Calib.BaMustBePositive"); return; }
            var files = Loads.Where(l => l.Included && l.FullPath != null).Select(l => l.FullPath!).ToList();
            var (startBa, startBase, loaded, wasUnsaved) = (_bnpStartBa, _bnpStartBase, _bnpLoaded, _kolbeUnsaved);
            // an unchanged starting value or seed stays where it is: GMP writes nothing
            if (Calibration.Bnp1ToSave(_bnpLoaded, _bnpFromFit, _bnpBase, ba, Calibration.Bnp1Names(files), DateTime.UtcNow,
                    settings.Bnp1Covolume, settings.Bnp1HeatLoss) is not { } values) return;
            var key = m.Key;
            var line = Calibration.Bnp1Line(store, key, _bnpLoaded);
            string suggested = Calibration.Bnp1Suggested(store, key, line, files.FirstOrDefault());
            string? lineName = await TextAsk.Ask(Loc.F("KolbeList.AddLineTitle", key.ToString()), Loc.T("KolbeList.AskLineName"), suggested, Loc.T("Calib.Save"));
            // the sheet is closed or on another powder or store by now: nothing is written
            if (string.IsNullOrWhiteSpace(lineName) || !ReferenceEquals(m, _model) || !ReferenceEquals(store, _store) || !IsOpen) return;
            Ogive.Core.Editing.OutsideCopies.BeforeBnp1Write(store);   // Never a silent overwrite
            var entry = Calibration.Bnp1Save(store, key, values, line, suggested, lineName, out var before);
            _bnpLoaded = entry;
            // GMP's SaveBnp1 writes only the store: the load files are not touched (no Bnp1LoadBa.Set here; GMP writes
            // a load's own Ba only from the burn-rate box and its "Use", Bnp1PowderViewModel)
            AddWrite(() => UndoBnp1(store, key, before, entry, startBa, startBase, loaded, wasUnsaved));
            (_bnpStartBa, _bnpStartBase) = (ba, _bnpBase);
            _kolbeUnsaved = false;
            Wrote();
            Say(Loc.F("Calib.Bnp1BurnRateSavedFor", key + ": " + Bnp1Powders.LineName(entry)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentOutOfRangeException)
        {
            Trouble.Log("Calibration save", e);
            Problem = Loc.F("Calib.CouldNotSave", Trouble.Reason(e));
        }
    }

    /// <summary>Gordon's Save: to the user database, an update of the user's own entry or a dated copy.</summary>
    async Task SaveGordons()
    {
        if (_model is not { } m || _user is not { } user) return;
        try
        {
            bool unsaved = _gordonsUnsaved;
            var own = Calibration.Own(user, m);
            bool update = false;
            if (own != null)
            {
                var answer = await Ask(Loc.T("Calib.SaveToYourEntries"), Loc.F("Calib.YouHaveAnEntryUpdate", own.Get("pname")),
                    Loc.T("Calib.UpdateIt"), Loc.T("Calib.SaveACopy"));
                if (answer == "cancel") return;
                update = answer == "primary";
            }
            // what Undo puts back is the entry Save replaced, looked up as it wrote (the database may have changed
            // while the question was up): none when it added a copy
            var saved = Calibration.Save(user, m, update, Today(), out var was);
            string name = saved.Get("pname");
            AddWrite(() => UndoSave(user, saved, was, name, unsaved));
            _gordonsUnsaved = false;
            Wrote();
            Say(Loc.F("Calib.SavedToYourEntriesAs", name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentOutOfRangeException)
        {
            Trouble.Log("Calibration save", e);
            Problem = Loc.F("Calib.CouldNotSave", Trouble.Reason(e));
        }
    }

    internal void AddWrite(Action undo)
    {
        _writes.Add(undo);
        WritesChanged();
    }

    void ClearWrites()
    {
        _writes.Clear();
        WritesChanged();
    }

    void WritesChanged()
    {
        OnPropertyChanged(nameof(CanUndo));
        UndoCommand.NotifyCanExecuteChanged();
    }

    /// <summary>GMP's Undo (UndoWrite): takes back this sheet's last Save. The user database entry or the BNP1 value
    /// goes back to what it was; one changed since is left as it is, and the line says so. The values on screen stay,
    /// so the fit can be saved again.</summary>
    [RelayCommand(CanExecute = nameof(CanUndo))]
    void Undo()
    {
        if (_writes.Count == 0) return;
        var undo = _writes[^1];
        _writes.RemoveAt(_writes.Count - 1);
        WritesChanged();
        undo();
    }

    void UndoSave(UserDb user, UserEntry written, UserEntry? before, string name, bool unsaved)
    {
        try
        {
            if (!Calibration.UndoSave(user, written, before)) { Say(Loc.F("Calib.UndoChanged", name)); return; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Trouble.Log("Calibration undo", e);
            Problem = Loc.F("Calib.UndoFailed", name, Trouble.Reason(e));
            return;
        }
        _gordonsUnsaved = unsaved;
        Wrote();
        Say(Loc.F(before is null ? "Calib.UndoneCopy" : "Calib.UndoneEntry", name));
    }

    void UndoBnp1(Bnp1PowderStore store, PowderName key, Bnp1Entry? before, Bnp1Entry written, double? startBa, Bnp1Base startBase,
        Bnp1Entry? loaded, bool unsaved)
    {
        try
        {
            if (!Calibration.UndoBnp1(store, key, before, written)) { Say(Loc.F("Calib.UndoChanged", key.ToString())); return; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            Trouble.Log("Calibration undo", e);
            Problem = Loc.F("Calib.UndoFailed", key.ToString(), Trouble.Reason(e));
            return;
        }
        (_bnpStartBa, _bnpStartBase, _bnpLoaded, _kolbeUnsaved) = (startBa, startBase, loaded, unsaved);
        Wrote();
        Say(Loc.F("Calib.UndoneBnp1", key.ToString()));
    }

    /// <summary>Puts the fitted values into the active load (one undo step); Kolbe values never go into a load from this
    /// sheet (GMP: its calibration window writes only the powder store).</summary>
    [RelayCommand(CanExecute = nameof(CanUse))]
    void Use()
    {
        if (_model is not { } m || _session is not { } s || ShowKolbe || !ActiveHasPowder) return;
        Calibration.UseInLoad(s, m);
        _gordonsUnsaved = false;   // GMP: the fit is kept, in the load
        Say(Loc.T("Calib.TheFittedValuesAreIn"));
    }

    // ---- the loads in the fit ----

    /// <summary>The ticked loads as the fit gets them, and which load and charge each row of their offsets is.</summary>
    (IReadOnlyList<CalibrationFile> Files, IReadOnlyList<(CalibLoad, int)> RowsFor) Active()
    {
        var on = Loads.Where(l => l.Included).ToList();
        return (on.Select(l => l.Active()).ToList(), on.SelectMany(l => Enumerable.Range(0, l.File.Charges.Count).Select(i => (l, i))).ToList());
    }

    void ShowLoadsText()
    {
        var on = Loads.Where(l => l.Included).ToList();
        LoadsText = Loc.F("Calib.LoadsInTheFit", on.Count, Loads.Count, on.Sum(l => l.File.Charges.Count - l.Off.Count), Loads.Sum(l => l.File.Charges.Count));
    }

    /// <summary>A load ticked or unticked, or added: the offsets again for the ticked loads.</summary>
    void LoadsChanged()
    {
        if (!IsOpen) return;
        if (_statusOf is { } status) ShowStatus(status);
        ShowLoadsText();
        Compute();
    }

    /// <summary>A charge ticked or unticked in the offsets list. Its row was run already, so only the stats
    /// change: they are worked out again from the rows, without running the charges.</summary>
    void Tick(CalibLoad load, int charge, bool on)
    {
        if (Busy || !Loads.Contains(load)) return;
        if (on) load.Off.Remove(charge); else load.Off.Add(charge);
        if (_offsets is { } r && _rowsFor.Count == r.Rows.Count)
            _offsets = CalibrationResult.Of(r.Rows.Select((x, i) => _rowsFor[i] == (load, charge) ? x with { Off = !on } : x).ToList());
        ShowLoadsText();
        ShowOffsets();
    }

    static bool SamePath(string a, string b) => string.Equals(a, b, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    /// <summary>GMP's Add files…: load files that are not open, read by GMP's reader off the UI thread.</summary>
    [RelayCommand(CanExecute = nameof(Idle))]
    async Task AddFiles()
    {
        if (PickFiles is null || !IsOpen) return;
        int sheet = _sheet;
        var paths = await PickFiles();
        if (sheet != _sheet || paths.Count == 0) return;
        await Add(paths);
    }

    /// <summary>The full path; a path the system refuses stays as written (it is then only unreadable), as GMP's Full.</summary>
    static string Full(string path)
    {
        try { return System.IO.Path.GetFullPath(path); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException) { return path; }
    }

    /// <summary>Adds load files as GMP's AddFilesAsync does: a file already listed (an open load included) is skipped,
    /// an unreadable one or one of another powder is left out with a note, and the charges the file counts twice are
    /// noted (GMP's Duplicates). A sheet closed or opened again while the files are read gets nothing.</summary>
    internal async Task Add(IEnumerable<string> paths)
    {
        if (!IsOpen || _start is not { } start) return;
        int sheet = _sheet;
        var notes = new List<Func<string>>();
        int added = 0;
        foreach (var path in paths)
        {
            string full = Full(path), name = System.IO.Path.GetFileName(full);
            if (Loads.Any(l => l.FullPath is { } f && SamePath(f, full))) { notes.Add(() => Loc.F("Calib.AlreadyListed", name)); continue; }
            CalibrationFile file;
            try { file = await Task.Run(() => PowderCalibration.Read(full)); }
            catch (InvalidDataException e)
            {
                if (sheet != _sheet) return;
                string key = e.InnerException != null ? "Calib.CannotRead" : "Calib.NothingToFit";
                notes.Add(() => Loc.F(key, name));
                continue;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // any other fault is this file's note, as GMP's AddFilesAsync logs it, never a lost task
                if (sheet != _sheet) return;
                notes.Add(() => Loc.F("Calib.CannotRead", name));
                continue;
            }
            if (sheet != _sheet) return;
            if (!file.Powder.Equals(start.Key)) { string other = file.Powder.ToString(); notes.Add(() => Loc.F("Calib.OtherPowder", name, other)); continue; }
            var load = new CalibLoad(file, name, full, true, LoadsChanged) { CanTick = !Busy };
            if (file.Duplicates > 0) notes.Add(CountedOnce(load));
            Loads.Add(load);
            added++;
        }
        ShowStatus(Notes(notes));
        if (added > 0) LoadsChanged();
    }

    /// <summary>Close: asks first when a fit is unsaved or running; a running fit stops.</summary>
    [RelayCommand]
    public async Task<bool> Close()
    {
        // the shell's Cancel is always there; losing the fit is the one other choice, never the default
        if (HasUnsavedFit && await Ask(Loc.T("Calib.PowderCalibration"), Loc.T("Calib.TheFitIsNotSaved"), "", Loc.T("Calib.CloseAnyway")) != "secondary")
            return false;
        Detach();
        TextAsk.Back();
        _gordonsUnsaved = _kolbeUnsaved = false;
        ClearWrites();
        IsOpen = false;
        return true;
    }

    /// <summary>Lets go of the sheet's runs: a running fit or compute is cancelled and, when it ends, dropped.</summary>
    void Detach()
    {
        _sheet++;
        _run++;
        _fitCts?.Cancel();
        _computeCts?.Cancel();
        _fitCts = null;
        Busy = false;
        Computing = false;
        Landed();
        Progress = 0;
    }

    /// <summary>For tests and screenshots: the model shown and the offsets once computed.</summary>
    internal PowderModel? Model => _model;
    /// <summary>For tests: done once the newest offsets run has landed. Read it after the change that starts a run.</summary>
    internal Task Computed => _computed.Task;
    internal CalibrationResult? Offsets => _offsets;
}
