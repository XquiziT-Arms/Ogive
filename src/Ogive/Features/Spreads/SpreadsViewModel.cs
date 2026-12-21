using System.Collections.ObjectModel;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using SpreadStore = Ogive.Core.Store.Spreads;

namespace Ogive.Features.Spreads;

/// <summary>One input's spread on the sheet: on or off, and its SD as typed in the user's unit.</summary>
public sealed partial class SpreadRow(McInput input, Action<SpreadRow> toggled) : ObservableObject
{
    internal bool Loading;
    internal string Stored = "";
    /// <summary>The input's unit (its SD is shown and typed in it).</summary>
    internal UnitDef? Unit;

    public McInput Input { get; } = input;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SdName))] string _title = "";
    /// <summary>The SD box's own name, not the tick box's.</summary>
    public string SdName => Loc.F("Spreads.SdName", Title);
    [ObservableProperty] string _unitText = "";
    [ObservableProperty] string _ownText = "";
    [ObservableProperty] bool _on;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Bad), nameof(BadText), nameof(LargeText), nameof(HasBadText), nameof(HasLargeText))]
    string _sdText = "";
    [ObservableProperty] bool _canEdit = true;
    /// <summary>The load's own value in the input's base unit (NaN: none, or the powder temperature, which is centred
    /// elsewhere).</summary>
    internal double Own = double.NaN;

    /// <summary>The SD box does not read: not a number, below 0, or past what Ogive keeps.</summary>
    public bool Bad => SdText.Trim().Length > 0 && SpreadsViewModel.ReadSd(SdText, this) == null;

    /// <summary>(the user typed the bullet's own 180 gr): why the box does not read, said under it.</summary>
    public string BadText
    {
        get
        {
            if (!Bad || Unit is not { } u) return "";
            if (!Format.TryParseShown(SdText, Loc.Culture, out double v) || v < 0 || !double.IsFinite(v)) return Loc.T("Spreads.NotNumber");
            return Loc.F("Spreads.TooBig", $"{(SpreadStore.MaxSd(Input) / u.Factor).ToString("0.##", Loc.Culture)} {Format.Label(u)}");
        }
    }

    /// <summary>An SD of 5 % or more of the load's own value reads, but is most likely the value itself typed in.</summary>
    public string LargeText
    {
        get
        {
            if (Bad || Unit is not { } u || !(Own > 0) || SpreadsViewModel.ReadSd(SdText, this) is not { } sd || sd < Own * LargeShare) return "";
            return Loc.F("Spreads.Large", $"{Format.In(Own, u, u.Decimals + 1)} {Format.Label(u)}");
        }
    }

    /// <summary>The share of the load's own value from which an SD is called large.</summary>
    internal const double LargeShare = 0.05;

    public bool HasBadText => BadText.Length > 0;
    public bool HasLargeText => LargeText.Length > 0;

    partial void OnOnChanged(bool value) { if (!Loading) toggled(this); }

    /// <summary>The lines under the box again (the unit or the load changed with the text the same).</summary>
    internal void Refresh()
    {
        OnPropertyChanged(nameof(Bad)); OnPropertyChanged(nameof(BadText)); OnPropertyChanged(nameof(HasBadText));
        OnPropertyChanged(nameof(LargeText)); OnPropertyChanged(nameof(HasLargeText));
    }
}

/// <summary>Where the powder temperature is centred: the load's own ("" id) or a range day linked to the load.</summary>
public sealed partial class SpreadDay(string id, double? tempC) : ObservableObject
{
    public string Id { get; } = id;
    public double? TempC { get; } = tempC;
    [ObservableProperty] string _title = "";
    [ObservableProperty] bool _on;
}

/// <summary>A tab of the sheet. "result" is this step's; "distribution" and "budget" are the regions the step B
/// fills: each tab shows only once its region has something (<see cref="SpreadsViewModel.HasDistribution"/>,
/// <see cref="SpreadsViewModel.HasBudget"/>).</summary>
public sealed partial class SpreadTab(string id, string key) : ObservableObject
{
    public string Id { get; } = id;
    public string Title => Loc.T(key);
    [ObservableProperty] bool _on;
    [ObservableProperty] bool _shown = true;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>The Spreads sheet. The spread of each input the user varies (charge, case volume, bullet weight,
/// seating depth, powder temperature) with units, the sample count and the seed, kept per load in spreads.json (a side
/// file; each change one step of the sheet's own undo, a box written when it is left). "Run" runs the Monte Carlo through
/// GMP's engine (<see cref="MonteCarlo"/>) on background threads and shows the spread of the muzzle velocity and the peak
/// pressure as a model estimate. The load is never changed. A late result never writes into a closed sheet.</summary>
public sealed partial class SpreadsViewModel : ObservableObject
{
    public const string ResultTab = "result", DistributionTab = "distribution", BudgetTab = "budget";

    SideBook<SpreadsFile>? _book;
    LoadSpreads? _loose;   // the spreads of a load not yet saved: used for runs, not kept
    UnitSet _units = UnitSet.Metric;
    CancellationTokenSource? _run;
    string _storedSamples = "";
    McResult? _result;

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    /// <summary>Runs the Monte Carlo's work (tests run it on their own thread or hold it).</summary>
    public Func<Func<McResult>, Task<McResult>> RunWork { get; set; } = work => Task.Run(work);
    /// <summary>A new seed for "Roll a new seed" (tests set it).</summary>
    public Func<int> NewSeed { get; set; } = RangePlans.NewSeed;

    public ObservableCollection<SpreadRow> Rows { get; } = [];
    public ObservableCollection<SpreadDay> DayChoices { get; } = [];
    public IReadOnlyList<SpreadTab> Tabs { get; } =
        [new(ResultTab, "Spreads.Tab.Result"), new(DistributionTab, "Spreads.Tab.Distribution"), new(BudgetTab, "Spreads.Tab.Budget")];

    /// <summary>Fired after the sheet filled again from its file.</summary>
    public event Action? Reloaded;
    /// <summary>Fired when the shown result changes (a run finished, or it was cleared): step B's regions draw from it.</summary>
    public event Action? ResultChanged;

    public SpreadsViewModel()
    {
        foreach (var input in McSpreads.Inputs) Rows.Add(new SpreadRow(input, Toggle));
        Budget = new BudgetViewModel(this);
        Tabs[0].On = true;
        Tabs[1].Shown = HasDistribution;
        Tabs[2].Shown = HasBudget;
        Measured = new MeasuredViewModel(this);
    }

    /// <summary>Step B: the predicted spread beside each measured string, under the result.</summary>
    public MeasuredViewModel Measured { get; }
    /// <summary>The units the sheet shows (step B's sections show in them).</summary>
    public UnitSet Units => _units;

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty] string _loadTitle = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLoadNote))] string _loadNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SamplesBad))] string _samplesText = "";
    [ObservableProperty] string _seedText = "";
    [ObservableProperty] bool _hasDays;
    [ObservableProperty] string _tab = ResultTab;

    // the run
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _running;
    [ObservableProperty] bool _canRun;
    [ObservableProperty] double _progress;
    [ObservableProperty] string _progressText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRunNote))] string _runNote = "";

    // the result
    [ObservableProperty] bool _hasResult;
    [ObservableProperty] bool _hasStats;
    [ObservableProperty] string _resultHeader = "";
    [ObservableProperty] string _velocityMean = "";
    [ObservableProperty] string _velocitySd = "";
    [ObservableProperty] string _velocityEs = "";
    [ObservableProperty] string _velocityP5 = "";
    [ObservableProperty] string _velocityP50 = "";
    [ObservableProperty] string _velocityP95 = "";
    [ObservableProperty] string _velocityOwn = "";
    [ObservableProperty] string _pressureMean = "";
    [ObservableProperty] string _pressureSd = "";
    [ObservableProperty] string _pressureEs = "";
    [ObservableProperty] string _pressureP5 = "";
    [ObservableProperty] string _pressureP50 = "";
    [ObservableProperty] string _pressureP95 = "";
    [ObservableProperty] string _pressureOwn = "";
    /// <summary>"The load as it is" line shows: there are statistics and GMP gives a result for the load as it is (N3).</summary>
    [ObservableProperty] bool _showOwn;
    [ObservableProperty] string _countsText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCountsNote))] string _countsNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasModelNote))] string _modelNote = "";

    public bool CanEdit => !ReadOnly && !Busy;
    /// <summary>A run of the sheet or of its budget goes on: Run, the spread boxes, Undo and Redo wait (S5, N4).</summary>
    bool Busy => Running || Budget is { Running: true };
    public bool HasFileNote => FileNote.Length > 0;
    public bool HasLoadNote => LoadNote.Length > 0;
    public bool HasRunNote => RunNote.Length > 0;
    public bool HasCountsNote => CountsNote.Length > 0;
    public bool HasModelNote => ModelNote.Length > 0;
    public bool SamplesBad => SamplesText.Trim().Length > 0 && ReadSamples(SamplesText) == null;
    public bool IsResultTab => Tab == ResultTab;
    public bool IsDistributionTab => Tab == DistributionTab;
    public bool IsBudgetTab => Tab == BudgetTab;
    partial void OnTabChanged(string value)
    {
        foreach (var t in Tabs) t.On = t.Id == value;
        OnPropertyChanged(nameof(IsResultTab));
        OnPropertyChanged(nameof(IsDistributionTab));
        OnPropertyChanged(nameof(IsBudgetTab));
    }
    partial void OnRunningChanged(bool value) => BusyChanged();
    partial void OnReadOnlyChanged(bool value) { foreach (var r in Rows) r.CanEdit = CanEdit; }

    /// <summary>Step B: the Distribution region (histograms, the ceiling, the PDF and the CSV).</summary>
    public bool HasDistribution => true;
    /// <summary>The budget region has something once there is a result to share out; its tab shows then.</summary>
    public bool HasBudget => _result != null;
    /// <summary>More than one region to choose from: the tab strip shows.</summary>
    public bool HasTabs => HasDistribution || HasBudget;

    public string SpeedUnit => Format.Label(_units.Result(Quantity.Velocity));
    public string PressureUnit => Format.Label(_units.Result(Quantity.Pressure));
    public string File => _book?.File ?? "";

    /// <summary>The data as it is now (tests).</summary>
    public SpreadsFile? Data => _book?.Data;
    /// <summary>The last result shown (null: none); in GMP's base units. Step B's regions draw from it.</summary>
    public McResult? Result => _result;

    /// <summary>The open load's spreads as the core takes them, and how a run is made (step B runs with them).</summary>
    public McSpreads CurrentSpreads => Current is { } s ? SpreadStore.ToCore(s) : McSpreads.None;
    public McOptions CurrentOptions => Current is { } s ? new McOptions(s.Samples, s.Seed, CentreTemp(s)) : new McOptions();

    // ── opening and closing ──────────────────────────────────────────────────────────────────────────────────────

    public void Open(UnitSet units)
    {
        _units = units;
        UnitsChanged();
        if (_book == null)
        {
            _book = Store is { } st ? SpreadStore.Open(st()) : null;
            ReadOnly = _book?.ReadOnly ?? false;
            FileNote = _book?.Notice ?? "";
            if (_book?.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        _loose = _fresh = null;
        ClearResult();
        Tab = ResultTab;
        Reload();
        IsOpen = true;
    }

    /// <summary>Closes the sheet; a box that does not read keeps it open, marked (as the other side sheets). A run going on
    /// is cancelled, and its result, should it come, is dropped.</summary>
    [RelayCommand]
    public void Close()
    {
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        _run?.Cancel();
        _run = null;
        Running = false;
        Progress = 0;
        ProgressText = "";
        IsOpen = false;
    }

    public void Relocalize()
    {
        foreach (var t in Tabs) t.Relocalize();
        if (IsOpen) { Reload(); ShowResult(); }
    }

    public void SetUnits(UnitSet units)
    {
        Commit();
        _units = units;
        UnitsChanged();
        if (IsOpen) { Reload(); ShowResult(); }
    }

    void UnitsChanged()
    {
        OnPropertyChanged(nameof(SpeedUnit));
        OnPropertyChanged(nameof(PressureUnit));
    }

    // ── the load's spreads ───────────────────────────────────────────────────────────────────────────────────────

    LoadLink? Link => CurrentLoad() is { } s ? LoadLinks.For(s) : null;

    /// <summary>The open load's record (not changed here): from the file, or the loose one of an unsaved load.</summary>
    LoadSpreads? Current
    {
        get
        {
            if (CurrentLoad() == null) return null;
            if (Link is { } link) return (_book != null ? SpreadStore.LoadOf(_book.Data, link) : null) ?? (_fresh ??= NewLoose());
            return _loose ??= NewLoose();
        }
    }

    // a saved load with no record yet: what is shown (its seed drawn once), and what the record starts from when made
    LoadSpreads? _fresh;
    LoadSpreads NewLoose() => new() { Seed = NewSeed() };

    double? CentreTemp(LoadSpreads s) => s.Day.Length > 0 && DayChoices.FirstOrDefault(d => d.Id == s.Day)?.TempC is { } t ? t : null;

    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && (SamplesText != _storedSamples || Rows.Any(r => r.SdText != r.Stored) || DistributionDraft);

    /// <summary>The SD typed in a row, in the input's base unit; null when it does not read.</summary>
    internal static double? ReadSd(string text, SpreadRow row)
    {
        if (!Format.TryParseShown(text, Loc.Culture, out double v) || v < 0 || row.Unit is not { } u) return null;
        double sd = v * u.Factor;
        return double.IsFinite(sd) && sd <= SpreadStore.MaxSd(row.Input) * (1 + 1e-9) ? Math.Min(sd, SpreadStore.MaxSd(row.Input)) : null;
    }

    static int? ReadSamples(string text) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && v == Math.Floor(v) && v >= MonteCarlo.MinSamples && v <= MonteCarlo.MaxSamples ? (int)v : null;

    /// <summary>Writes the boxes that were changed as one undo step (the sheet calls it as a box is left). A box that does
    /// not read is not written and stays marked; an emptied SD box is 0. False when a box does not read or the write failed.</summary>
    public bool Commit()
    {
        if (!HasDraft || ReadOnly) return true;
        bool ok = true;
        var sds = new List<(McInput Input, double Sd)>();
        foreach (var r in Rows)
        {
            if (r.SdText == r.Stored) continue;
            if (r.SdText.Trim().Length == 0) { sds.Add((r.Input, 0)); continue; }
            if (ReadSd(r.SdText, r) is { } sd) sds.Add((r.Input, sd)); else ok = false;
        }
        int? samples = null;
        if (SamplesText != _storedSamples)
        {
            samples = ReadSamples(SamplesText);
            if (samples == null) ok = false;
        }
        var typed = Rows.Select(r => r.SdText).ToList();
        string typedSamples = SamplesText;
        bool done = sds.Count == 0 && samples == null || Edit(s =>
        {
            foreach (var (input, sd) in sds) SpreadStore.Input(s, input).Sd = sd;
            if (samples is { } n) s.Samples = n;
        });
        if (!CommitDistribution()) ok = false;   // The ceiling box
        if (done && ok) return true;
        for (int i = 0; i < Rows.Count; i++) Rows[i].SdText = typed[i];
        SamplesText = typedSamples;
        return false;
    }

    bool _writeFailed;

    /// <summary>Changes the open load's spreads: one undo step in spreads.json, or the loose record of an unsaved load.</summary>
    bool Edit(Action<LoadSpreads> edit)
    {
        if (ReadOnly || CurrentLoad() == null) return false;
        if (Link is not { } link)
        {
            edit(_loose ??= NewLoose());
            Reload();
            return true;
        }
        if (_book == null) return false;
        int seed = (_fresh ??= NewLoose()).Seed;
        bool done = _book.Change(f => edit(SpreadStore.For(f, link, () => seed)), out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Spreads.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload();
        return done;
    }

    void Toggle(SpreadRow row)
    {
        bool on = row.On;
        Commit();
        if (!Edit(s => SpreadStore.Input(s, row.Input).On = on)) Reload();
    }

    string ShowSd(double sd, UnitDef u) => (sd / u.Factor).ToString("0.####", Loc.Culture);

    void Reload()
    {
        var s = CurrentLoad();
        LoadTitle = s == null ? "" : LoadLinks.IdentityOf(s) is var id && id.FileName.Length > 0 ? id.FileName : Loc.T("Spreads.Unsaved");
        LoadNote = s == null ? Loc.T("Spreads.NoLoad") : LoadLinks.For(s) == null ? Loc.T("Spreads.NotSaved") : "";
        ShowDays(s);
        var cur = Current;
        var doc = s != null ? new LoadDocument(new XDocument(s.Doc.Snapshot())) : null;
        foreach (var r in Rows)
        {
            var field = MonteCarlo.Field(r.Input);
            r.Unit = Format.UnitOf(field, _units);
            r.Loading = true;
            r.Title = Loc.T("Spreads.Input." + r.Input);
            r.UnitText = Format.Label(r.Unit);
            var input = cur != null ? SpreadStore.Input(cur, r.Input) : null;
            r.On = input?.On ?? false;
            r.Own = doc != null && r.Input != McInput.Temperature ? LoadEdit.GetBase(doc, field) : double.NaN;
            r.Stored = input is { Sd: > 0 } i ? ShowSd(i.Sd, r.Unit) : "";
            r.SdText = r.Stored;
            r.Refresh();
            r.OwnText = doc != null && r.Input != McInput.Temperature
                ? Loc.F("Spreads.LoadHas", $"{Format.In(LoadEdit.GetBase(doc, field), r.Unit, r.Unit.Decimals + 1)} {r.UnitText}")
                : doc != null ? Loc.F("Spreads.CentredOn", $"{Format.In(CentreTemp(cur!) ?? LoadEdit.GetBase(doc, field), r.Unit, 1)} {r.UnitText}") : "";
            r.CanEdit = CanEdit;
            r.Loading = false;
        }
        _storedSamples = cur != null ? Format.Number(cur.Samples, 0).Replace(Loc.Culture.NumberFormat.NumberGroupSeparator, "") : "";
        SamplesText = _storedSamples;
        SeedText = cur != null ? cur.Seed.ToString(Loc.Culture) : "";
        CanUndo = _book?.CanUndo == true && Link != null && !Busy;
        CanRedo = _book?.CanRedo == true && Link != null && !Busy;
        CanRun = s != null && !Busy;
        if (_result != null && cur != null && !SameRun(_result, cur)) ClearResult();
        Reloaded?.Invoke();
    }

    bool SameRun(McResult r, LoadSpreads s) =>
        r.Spreads == SpreadStore.ToCore(s) && r.Samples == s.Samples && r.Seed == s.Seed && r.CentreTempC == CentreTemp(s);

    void ShowDays(LoadSession? s)
    {
        DayChoices.Clear();
        var own = new SpreadDay("", null) { Title = Loc.T("Spreads.LoadsOwnTemperature") };
        DayChoices.Add(own);
        if (s != null && LoadLinks.For(s) is { } link && ReadDays() is { } f)
        {
            var unit = RangeDays.TemperatureUnit(_units);
            foreach (var d in RangeDays.Ordered(f))
            {
                if (d.Load is not { } l || RangeDays.PowderTempC(d) is not { } t || !RangeDays.PowderOk(t)) continue;
                if (!BrassLots.PathComparer.Equals(l.Path, link.Path) && LoadLinks.FingerprintOf(l) != link.Fingerprint) continue;
                string date = EntryDates.Show(d.Date, Loc.Culture);
                DayChoices.Add(new SpreadDay(d.Id, t)
                {
                    Title = Loc.F("Spreads.DayAt", date.Trim().Length > 0 ? date : Loc.T("RangeDay.NoDate"), $"{Format.In(t, unit, 1)} {Format.Label(unit)}"),
                });
            }
        }
        HasDays = DayChoices.Count > 1;
        string day = Current?.Day ?? "";
        if (DayChoices.All(d => d.Id != day)) day = "";
        foreach (var d in DayChoices) d.On = d.Id == day;
    }

    /// <summary>The range days, read as they are on disk (nothing renamed or written); null when there are none.</summary>
    RangeDayFile? ReadDays()
    {
        try
        {
            var store = Store();
            return SideStore.ReadOne(RangeDays.Kind, store.PathOf(RangeDays.Name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // ── commands ─────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    public void ChooseDay(SpreadDay day)
    {
        if (!CanEdit) return;
        Commit();
        Edit(s => s.Day = day.Id);
    }

    [RelayCommand]
    public void ChooseTab(SpreadTab tab) => Tab = tab.Id;

    /// <summary>A new seed (the old result is cleared: it belongs to the old seed).</summary>
    [RelayCommand]
    public void ReRoll()
    {
        if (!CanEdit) return;
        Commit();
        int seed = NewSeed();
        if (Edit(s => s.Seed = seed)) Say?.Invoke(Loc.F("Spreads.SeedSpoken", seed.ToString(Loc.Culture)));
    }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null || Link == null || Busy) return;
        Commit();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Spreads.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null || Link == null || Busy) return;
        Commit();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Spreads.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void ShowFile() { if (_book != null) Reveal.InFolder(_book.File); }

    /// <summary>Stops the run going on (nothing is shown from it).</summary>
    [RelayCommand]
    public void Cancel() => _run?.Cancel();

    /// <summary>Runs the Monte Carlo on the open load with its spreads, through GMP's engine on background threads. The load
    /// is not changed. The result is dropped when the sheet was closed or the run cancelled before it came.</summary>
    [RelayCommand]
    public async Task Run()
    {
        if (Busy || !IsOpen) return;
        if (!Commit()) return;
        if (CurrentLoad() is not { } s || Current is not { } cur) return;
        var snapshot = s.Doc.Snapshot();
        var settings = s.Settings;
        var spreads = SpreadStore.ToCore(cur);
        var options = new McOptions(cur.Samples, cur.Seed, CentreTemp(cur));
        _run?.Cancel();
        var cancel = _run = new CancellationTokenSource();
        var token = cancel.Token;
        Running = true;
        CanRun = false;
        RunNote = "";
        Progress = 0;
        ProgressText = Loc.F("Spreads.Progress", Format.Number(0, 0), Format.Number(options.Samples, 0));
        McResult? result = null;
        try
        {
            result = await RunWork(() => MonteCarlo.Run(snapshot, settings, spreads, options, done => UiJobs.Post(() =>
            {
                if (_run != cancel || !IsOpen) return;
                Progress = (double)done / options.Samples;
                ProgressText = Loc.F("Spreads.Progress", Format.Number(done, 0), Format.Number(options.Samples, 0));
            }), token));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("running the Monte Carlo", e); }
        finally
        {
            if (_run == cancel) { Running = false; ProgressText = ""; Progress = 0; }
        }
        // closed, cancelled or replaced while it ran: nothing is written into the sheet
        if (cancel.IsCancellationRequested || !IsOpen || _run != cancel)
        {
            if (IsOpen && _run == cancel) { RunNote = Loc.T("Spreads.Cancelled"); Say?.Invoke(RunNote); }
            return;
        }
        if (result == null) { ClearResult(); RunNote = Loc.T("Spreads.NoResult"); Say?.Invoke(RunNote); return; }
        _result = result;
        ShowResult();
        ResultChanged?.Invoke();
        Say?.Invoke(HasStats
            ? Loc.F("Spreads.RanSpoken", VelocitySd, SpeedUnit, PressureSd, PressureUnit)
            : RunNote);
    }

    void ClearResult()
    {
        bool had = _result != null;
        _result = null;
        HasResult = HasStats = ShowOwn = false;
        (VelocityMean, VelocitySd, VelocityEs, VelocityP5, VelocityP50, VelocityP95, VelocityOwn) = ("", "", "", "", "", "", "");
        (PressureMean, PressureSd, PressureEs, PressureP5, PressureP50, PressureP95, PressureOwn) = ("", "", "", "", "", "", "");
        (ResultHeader, CountsText, CountsNote, ModelNote) = ("", "", "", "");
        if (had) ResultChanged?.Invoke();
    }

    void ShowResult()
    {
        if (_result is not { } r) return;
        HasResult = true;
        var v = _units.Result(Quantity.Velocity);
        var p = _units.Result(Quantity.Pressure);
        ResultHeader = Loc.F("Spreads.ResultHeader", Format.Number(r.Samples, 0), r.Seed.ToString(Loc.Culture));
        CountsText = Loc.F("Spreads.Counts", Format.Number(r.Ran, 0), Format.Number(r.Refused, 0), Format.Number(r.OutOfRange, 0));
        var notes = new List<string>();
        if (!r.Spreads.AnyVaries) notes.Add(Loc.T("Spreads.NoSpreadOn"));
        if (r.Refused > 0) notes.Add(Loc.F("Spreads.RefusedNote", Format.Number(r.Refused, 0)));
        if (r.OutOfRange > 0) notes.Add(Loc.F("Spreads.OutOfRangeNote", Format.Number(r.OutOfRange, 0)));
        if (r.ChargeTooHigh > 0) notes.Add(Loc.F("Spreads.ChargeTooHighNote", Format.Number(r.ChargeTooHigh, 0)));
        if (r.Own == null) notes.Add(Loc.T("Spreads.NoOwn"));
        ModelNote = r.Own is { } own ? Simulation.ModelTextOf(own) : "";
        VelocityOwn = r.Own != null ? Format.In(r.OwnVelocity, v, 0) : "";
        PressureOwn = r.Own != null ? Format.In(r.OwnPressure, p, 0) : "";
        if (r.VelocityStats is not { } vs || r.PressureStats is not { } ps)
        {
            HasStats = ShowOwn = false;
            notes.Insert(0, Loc.F("Spreads.TooFew", Format.Number(r.Ran, 0)));
            CountsNote = string.Join(" ", notes);
            (VelocityMean, VelocitySd, VelocityEs, VelocityP5, VelocityP50, VelocityP95) = ("", "", "", "", "", "");
            (PressureMean, PressureSd, PressureEs, PressureP5, PressureP50, PressureP95) = ("", "", "", "", "", "");
            return;
        }
        HasStats = true;
        ShowOwn = r.Own != null;
        CountsNote = string.Join(" ", notes);
        // a spread is a difference: the unit's factor only (a °F offset never enters a velocity or a pressure)
        VelocityMean = Format.In(vs.Mean, v, 0);
        VelocitySd = Format.Number((vs.Sd ?? 0) / v.Factor, 1);
        VelocityEs = Format.Number(vs.Es / v.Factor, 1);
        VelocityP5 = Format.In(vs.P5, v, 0);
        VelocityP50 = Format.In(vs.P50, v, 0);
        VelocityP95 = Format.In(vs.P95, v, 0);
        PressureMean = Format.In(ps.Mean, p, 0);
        PressureSd = Format.Number((ps.Sd ?? 0) / p.Factor, 0);
        PressureEs = Format.Number(ps.Es / p.Factor, 0);
        PressureP5 = Format.In(ps.P5, p, 0);
        PressureP50 = Format.In(ps.P50, p, 0);
        PressureP95 = Format.In(ps.P95, p, 0);
    }
}
