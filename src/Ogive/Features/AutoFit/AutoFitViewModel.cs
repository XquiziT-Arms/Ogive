using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.AutoFit;

/// <summary>One chrono string in the Auto Fit table: its tick box and its numbers in the units shown; the prediction and
/// gap before the fit (the original powder) and after it ("" while not run, or when the run failed).</summary>
public sealed partial class AutoFitRow : ObservableObject
{
    readonly Action _changed;

    internal AutoFitRow(int index, string name, string charge, string muzzle, Action changed) =>
        (Index, Name, Charge, Muzzle, _changed) = (index, name, charge, muzzle, changed);

    public int Index { get; }
    public string Name { get; }
    public string Charge { get; private set; }
    public string Muzzle { get; private set; }

    /// <summary>A language change: the numbers and the tip said again in place, so the row (and a keyboard user's
    /// place on its tick) stays.</summary>
    internal void Relabel(string charge, string muzzle)
    {
        (Charge, Muzzle) = (charge, muzzle);
        OnPropertyChanged(nameof(Charge));
        OnPropertyChanged(nameof(Muzzle));
        OnPropertyChanged(nameof(TickTip));
    }
    [ObservableProperty] string _sim = "";
    [ObservableProperty] string _gap = "";
    [ObservableProperty] string _gapTone = "muted";
    [ObservableProperty] string _simAfter = "";
    [ObservableProperty] string _gapAfter = "";
    [ObservableProperty] string _gapAfterTone = "muted";
    /// <summary>Predicted peak pressure at this charge before and after the fit (GMP's shared guard), in the pressure unit;
    /// "" while not run or when the run failed.</summary>
    [ObservableProperty] string _peak = "";
    [ObservableProperty] string _peakAfter = "";
    /// <summary>Used in the fit (untick strings shot with another lot, barrel or temperature).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Fade))] bool _isTicked;
    /// <summary>The tick can be changed (step 1 only).</summary>
    [ObservableProperty] bool _canTick = true;
    public double Fade => IsTicked ? 1 : 0.5;
    public string TickTip => IsTicked ? Loc.T("AutoFit.UsedInTheFitClick") : Loc.T("AutoFit.LeftOutClickToUse");

    [RelayCommand] void Toggle() { if (CanTick) IsTicked = !IsTicked; }

    partial void OnIsTickedChanged(bool value)
    {
        OnPropertyChanged(nameof(TickTip));
        _changed();
    }
}

/// <summary>OBT Auto Fit (a tester's spec, GMP's ObtAutoFitViewModel) as an Ogive sheet in three steps:
/// 1. the load's chrono strings against the original powder (always the database's, never a tuned copy), the straight
/// part ticked for the user, who changes the ticks; 2. GMP's fit, which can be stopped; 3. the strings against the
/// fitted powder, a plain verdict and what changed. Since it fits Gordon's model,
/// Kolbe's model or both, by two tick boxes ticked at first (Kolbe's off, with a note, when the powder has no Kolbe Ba
/// to start from); the table, chart and verdict show one model at a time, the load's at first. Nothing is saved until
/// the user presses Use this powder: Gordon's fit goes to the user database as "Name (fitted date)", Kolbe's Ba to the
/// User line "Auto Fit date" of the original powder, and both into the load in one undo step. A model whose fit did
/// not help is not saved.</summary>
public sealed partial class AutoFitViewModel : ObservableObject
{
    public Action<string> Say { get; set; } = _ => { };
    /// <summary>The user database or the Kolbe powders list was written.</summary>
    public Action Wrote { get; set; } = () => { };
    public Action<Action> Post { get; set; } = UiJobs.Post;
    public Func<DateTime> Today { get; set; } = () => DateTime.Today;

    /// <summary>One model's runs (GMP's Run): before (the original powder), the fit and after, and the verdict.</summary>
    sealed class Run
    {
        public AutoFitCheck? Before, After;
        public PowderModel? Fitted;
        public Bnp1Powder? Start, FittedKolbe;
        public string Verdict = "", Tone = "warn", Pressure = "";
        public bool CanUse;
        public IReadOnlyList<string> Changes = [];
        /// <summary>GMP's shared Auto Fit guard on this run (null until fitted).</summary>
        public AutoFitCaution? Caution;
        public void Clear()
        {
            After = null; Fitted = null; FittedKolbe = null; Verdict = Pressure = ""; Tone = "warn"; CanUse = false; Caution = null;
            Changes = [];
        }
        public void Reset() { Clear(); Before = null; Start = null; }
    }

    LoadSession? _session;
    ReloadingDb? _db;
    UserDb? _user;
    Prefs? _prefs;
    Settings? _settings;
    UnitSet _units = Format.Units(false);
    AutoFitStart? _start;
    readonly Run _gordons = new(), _kolbes = new();
    /// <summary>The strings step 3's result was fitted to, kept so a language change shows the result again instead of
    /// starting over.</summary>
    HashSet<int>? _fitTicked;
    /// <summary>The warning shown, as text in the language of the moment.</summary>
    Func<string>? _warn;
    /// <summary>The original powder's runs are in, so whether Kolbe's model can be fitted is known.</summary>
    bool _kolbeChecked;
    CancellationTokenSource _cts = new();
    int _gen;

    public ObservableCollection<AutoFitRow> Rows { get; } = [];
    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsPick), nameof(IsFitting), nameof(IsResult), nameof(StepTitle), nameof(StepHelp), nameof(CanShowBoth), nameof(CanTickKolbe))]
    [NotifyCanExecuteChangedFor(nameof(FitCommand))]
    int _step = 1;
    public bool IsPick => Step == 1;
    public bool IsFitting => Step == 2;
    public bool IsResult => Step == 3;
    public string StepTitle => Loc.T($"AutoFit.Step{Step}");
    public string StepHelp => Loc.T($"AutoFit.Help{Step}");
    [ObservableProperty] string _powderName = "";
    [ObservableProperty] string _originText = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(FitCommand))] bool _checking;
    [ObservableProperty] string _suggestionText = "";
    [ObservableProperty] string _pickText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasWarning))] string _warning = "";
    public bool HasWarning => Warning.Length > 0;
    [ObservableProperty] double _progress;
    [ObservableProperty] string _progressText = "";
    [ObservableProperty] string _verdict = "";
    [ObservableProperty] string _verdictTone = "warn";
    [ObservableProperty] string _rangeText = "";
    [ObservableProperty] IReadOnlyList<string> _changes = [];
    /// <summary>Step 3: predicted speed and peak pressure before and after the fit at the highest ticked charge.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPressureText))] string _pressureText = "";
    public bool HasPressureText => PressureText.Length > 0;
    /// <summary>Step 3: the shown model's fit tripped GMP's shared guard (values moved far, or the pressure fell as
    /// the speed rose): a caution, never "Good fit"; Use stays, the user decides.</summary>
    [ObservableProperty] bool _cautioned;
    [ObservableProperty] string _saveText = "";
    [ObservableProperty] bool _canUse;
    [ObservableProperty] LadderChartModel _chart = LadderChartModel.Empty;

    /// <summary>Fit Gordon's model (ticked at first).</summary>
    [ObservableProperty] bool _fitGordons = true;
    /// <summary>Fit Kolbe's model (ticked at first; off when the powder has no Kolbe Ba to start from).</summary>
    [ObservableProperty] bool _fitKolbe = true;
    /// <summary>The powder has a Kolbe Ba to start from (the Kolbe powders list is there and has one for it).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanShowBoth), nameof(CanTickKolbe), nameof(KolbeNote), nameof(HasKolbeNote))]
    [NotifyCanExecuteChangedFor(nameof(FitCommand))]
    bool _kolbeAvailable;
    public bool CanTickKolbe => KolbeAvailable && IsPick;
    /// <summary>Why Kolbe's model can't be fitted, when it can't.</summary>
    public string KolbeNote => _kolbeChecked && !KolbeAvailable ? Loc.T("AutoFit.KolbeHasNoBa") : "";
    public bool HasKolbeNote => KolbeNote.Length > 0;

    /// <summary>The table, chart and verdict show Kolbe's model (else Gordon's).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowGordons))] bool _showKolbe;
    public bool ShowGordons { get => !ShowKolbe; set => ShowKolbe = !value; }
    /// <summary>Both models can be shown: step 1 with a Kolbe Ba, step 3 when both were fitted.</summary>
    public bool CanShowBoth => KolbeAvailable && (Step != 3 || _gordons.After != null && _kolbes.After != null);

    /// <summary>The chronograph's distance from the muzzle (ft or m) and the bullet's BCs: the speeds are taken back to
    /// the muzzle with them, as GMP's OBT window does.</summary>
    [ObservableProperty] string _distanceText = "";
    [ObservableProperty] string _g1Text = "";
    [ObservableProperty] string _g7Text = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasInputProblem))] string _inputProblem = "";
    public bool HasInputProblem => InputProblem.Length > 0;
    public string DistanceUnit => RangeDays.Imperial(_units) ? "ft" : "m";

    UnitDef Vel => _units.Result(Quantity.Velocity);
    UnitDef Mass => Format.ChargeUnit(_units);
    UnitDef Pres => _units.Result(Quantity.Pressure);
    public string ChargeHeader => Loc.F("AutoFit.ChargeIn", Format.Whole(Mass));
    public string MuzzleHeader => Loc.F("AutoFit.MeasuredIn", Format.Whole(Vel));
    public string SimHeader => Loc.F("AutoFit.PredictedIn", Format.Whole(Vel));
    public string SimAfterHeader => Loc.F("AutoFit.AfterFitIn", Format.Whole(Vel));
    public string PeakHeader => Loc.F("AutoFit.PeakIn", Format.Whole(Pres));
    public string SimLegend => IsResult ? Loc.T("AutoFit.FittedPowder") : Loc.T("AutoFit.OriginalPowder");
    public string MeasuredLegend => Loc.T("AutoFit.MeasuredAtTheMuzzle");

    HashSet<int> Ticked => Rows.Where(r => r.IsTicked).Select(r => r.Index).ToHashSet();
    Run Shown => ShowKolbe ? _kolbes : _gordons;

    /// <summary>Opens the sheet on the load, in either model (GMP no longer refuses Kolbe's). Refused (a toast,
    /// false) when the load has no measured strings.</summary>
    public bool Open(LoadSession session, ReloadingDb db, UserDb user, Prefs prefs, Settings settings, UnitSet units)
    {
        if (!ChronoSim.Usable(Measurements.Sheets(session.Doc).SelectMany(s => s.Charges).ToList()))
        {
            Say(Loc.T("AutoFit.ThisLoadHasNoMeasured"));
            return false;
        }
        (_session, _db, _user, _prefs, _settings, _units) = (session, db, user, prefs, settings, units);
        // Both models ticked at first, the table shows the load's model
        FitGordons = FitKolbe = true;
        ShowKolbe = settings.Model == InteriorModel.Bnp1 && session.Bnp1Store != null;
        double distance = prefs.ChronoDistanceM ?? 0;
        ShowDistance(distance);
        double g1 = session.Doc.GetNumber("projectile", "g1bc"), g7 = session.Doc.GetNumber("projectile", "g7bc");
        G1Text = g1 > 0 ? g1.ToString("0.###", Loc.Culture) : "";
        G7Text = g7 > 0 ? g7.ToString("0.###", Loc.Culture) : "";
        foreach (var n in new[] { nameof(DistanceUnit), nameof(ChargeHeader), nameof(MuzzleHeader), nameof(SimHeader), nameof(SimAfterHeader), nameof(PeakHeader) }) OnPropertyChanged(n);
        IsOpen = true;
        Restart();
        return true;
    }

    string Distance(double m) => (RangeDays.Imperial(_units) ? m / Grt.Engine.Units.Foot : m).ToString("0.##", Loc.Culture);

    /// <summary>The distance as the user gave it, in metres: a units switch shows it again from this, never from the
    /// rounded text, so 10 ft stays 10 ft. Null while the box holds no number.</summary>
    double? _metres;
    bool _showing;

    void ShowDistance(double metres)
    {
        _showing = true;
        DistanceText = Distance(metres);
        _showing = false;
        _metres = metres;
    }

    partial void OnDistanceTextChanged(string value)
    {
        if (_showing) return;
        _metres = Num(value) is { } d ? (RangeDays.Imperial(_units) ? d * Grt.Engine.Units.Foot : d) : null;
        if (IsOpen) Restart();
    }
    partial void OnG1TextChanged(string value) { if (IsOpen) Restart(); }
    partial void OnG7TextChanged(string value) { if (IsOpen) Restart(); }

    static double? Num(string text) => text.Trim().Length == 0 ? 0 : Format.TryParse(text, out var v) && v >= 0 ? v : null;

    /// <summary>Step 1 from the start: the strings taken back to the muzzle, the original powder found, and its run of
    /// every string in Gordon's model and, from the Kolbe powders list's Ba for it, in Kolbe's (off the UI thread).</summary>
    void Restart()
    {
        if (_session is not { } s || _db is not { } db || _user is not { } user || _settings is not { } settings) return;
        _cts.Cancel();
        _cts = new();
        int gen = ++_gen;
        Checking = false;   // a check this restart cancelled never reports back
        _relocalize = false;   // everything is worked out again in the language of the moment
        Step = 1;
        Rows.Clear();
        _gordons.Reset();
        _kolbes.Reset();
        (_start, _fitTicked, _kolbeChecked) = (null, null, false);
        KolbeAvailable = false;
        OnPropertyChanged(nameof(KolbeNote));
        OnPropertyChanged(nameof(HasKolbeNote));
        Warn(null);
        PickText = SuggestionText = "";
        Chart = LadderChartModel.Empty;
        if (_metres is not { } metres || Num(G1Text) is not { } g1 || Num(G7Text) is not { } g7)
        {
            InputProblem = Loc.T("AutoFit.TypeANumber");
            return;
        }
        if (metres > 0 && g1 <= 0 && g7 <= 0) { InputProblem = Loc.T("AutoFit.ABcIsNeeded"); return; }
        InputProblem = "";
        if (_prefs is { } prefs && prefs.ChronoDistanceM != metres && metres is > 0 and <= Prefs.MaxChronoDistanceM) { prefs.ChronoDistanceM = metres; prefs.Save(); }
        AutoFitStart start;
        try { start = Ogive.Core.AutoFit.Start(s.Doc.Snapshot(), db, user, metres, g1, g7); }
        catch (InvalidDataException) { Warn(() => Loc.T("AutoFit.ThisLoadHasNoMeasured")); return; }
        catch (AutoFitDatabaseException e) { OriginText = ""; Warn(() => Loc.F("AutoFit.CouldNotReadTheDatabase", e.Message)); return; }
        _start = start;
        PowderName = start.Original.Key.ToString();
        ShowOrigin(start);
        AddRows(start, _ => true);
        Checking = true;
        var load = s.Doc.Snapshot();
        var store = s.Bnp1Store;
        var ct = _cts.Token;
        Task.Run(() =>
        {
            AutoFitCheck? before = null, kolbe = null;
            Bnp1Powder? kolbeStart = null;
            string? failed = null;
            var all = Ogive.Core.AutoFit.All(start);
            try
            {
                before = ObtAutoFit.Check(start.Original, load, start.Strings, all, ObtAutoFit.Gordons(settings), ct);
                // GMP: a powder whose Kolbe Ba cannot be had is only fitted in Gordon's model
                try { kolbeStart = Ogive.Core.AutoFit.KolbeStart(store, start, ct); }
                catch (Exception e) when (e is not OperationCanceledException) { Trouble.Log("Auto Fit Kolbe start", e); kolbeStart = null; }
                if (kolbeStart is not null) kolbe = ObtAutoFit.CheckKolbe(kolbeStart, start.OriginalLoad, start.Strings, all, settings, ct);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) { Trouble.Log("Auto Fit", e); failed = Trouble.Reason(e, calculation: true); }
            Post(() =>
            {
                if (gen != _gen) return;
                if (before is not null) ShowBefore(before, kolbeStart, kolbe);
                else Warn(() => Loc.F("AutoFit.TheCalculationCouldNotRun", failed ?? ""));
                Checking = false;   // last, so whoever waits on it sees the ticks and the stats
            });
        });
    }

    void ShowOrigin(AutoFitStart start) => OriginText = start.Origin switch
    {
        AutoFitOrigin.Database => Loc.F("AutoFit.StartingFromTheOriginal", PowderName),
        AutoFitOrigin.UserDb => Loc.F("AutoFit.StartingFromYourOwn", PowderName),
        _ => Loc.F("AutoFit.NotInTheDatabases", PowderName),
    };

    void AddRows(AutoFitStart start, Func<int, bool> ticked)
    {
        for (int i = 0; i < start.Strings.Count; i++)
        {
            var x = start.Strings[i];
            Rows.Add(new AutoFitRow(i, x.Name, Format.Charge(x.ChargeKg, _units), Speed(x.MuzzleMs), OnTicksChanged) { IsTicked = ticked(i), CanTick = Step == 1 });
        }
    }

    void Warn(Func<string>? text)
    {
        _warn = text;
        Warning = text?.Invoke() ?? "";
    }

    void ShowBefore(AutoFitCheck gordons, Bnp1Powder? kolbeStart, AutoFitCheck? kolbe)
    {
        (_gordons.Before, _kolbes.Start, _kolbes.Before) = (gordons, kolbeStart, kolbe);
        _kolbeChecked = true;
        KolbeAvailable = kolbe is not null;
        if (!KolbeAvailable) (FitKolbe, ShowKolbe) = (false, false);
        var before = Shown.Before!;
        var suggested = ObtAutoFit.SuggestRange(before.Points);
        _suggested = suggested;
        foreach (var r in Rows) r.IsTicked = suggested.Contains(r.Index);
        ShowSuggestion();
        ShowRuns();
        OnTicksChanged();
    }

    IReadOnlyCollection<int> _suggested = [];

    /// <summary>The shown model's runs into the table and the chart, and (step 3) its verdict and what changed.</summary>
    void ShowRuns()
    {
        var run = Shown;
        if (run.Before is not { } before) return;
        for (int i = 0; i < Rows.Count; i++)
        {
            var p = before.Points[i];
            Rows[i].Sim = p.SimMs is { } sim ? Speed(sim) : "";
            Rows[i].Gap = Gap(p.GapMs);
            var a = run.After?.Points[i];
            Rows[i].SimAfter = a?.SimMs is { } sa ? Speed(sa) : "";
            Rows[i].GapAfter = Gap(a?.GapMs);
            Rows[i].GapAfterTone = !Rows[i].IsTicked || a?.GapMs is not { } g ? "muted" : Math.Abs(g) <= run.After!.ToleranceMs ? "ok" : "warn";
            Rows[i].Peak = Pressure(p);
            Rows[i].PeakAfter = Pressure(a);
        }
        GapTones(before);
        Chart = ChartOf((run.After ?? before).Points);
        Verdict = run.Verdict;
        VerdictTone = run.Tone;
        Changes = run.Changes;
        PressureText = run.Pressure;
        Cautioned = run.Caution?.Any == true;
    }

    void ShowSuggestion()
    {
        SuggestionText = "";
        if (_suggested.Count == 0 || _start is not { } start) return;
        var kg = _suggested.Select(i => start.Strings[i].ChargeKg).ToList();
        SuggestionText = Loc.F("AutoFit.SuggestedTheStrings", _suggested.Count, Format.Charge(kg.Min(), _units), Format.Charge(kg.Max(), _units), Format.Label(Mass));
    }

    partial void OnFitGordonsChanged(bool value) => OnTicksChanged();
    partial void OnFitKolbeChanged(bool value) => OnTicksChanged();
    partial void OnShowKolbeChanged(bool value)
    {
        ShowRuns();
        OnTicksChanged();
    }

    /// <summary>A tick changed: the step 1 stats again from the runs already made (no new run).</summary>
    void OnTicksChanged()
    {
        FitCommand.NotifyCanExecuteChanged();
        if (Shown.Before is not { } before || Step != 1) return;
        ShowStats(before);
    }

    void GapTones(AutoFitCheck before)
    {
        var s = ObtAutoFit.Stats(before.Points, Ticked);
        foreach (var r in Rows)
            r.GapTone = !r.IsTicked || before.Points[r.Index].GapMs is not { } g ? "muted" : Math.Abs(g) <= s.ToleranceMs ? "ok" : "warn";
    }

    void ShowStats(AutoFitCheck before)
    {
        var s = ObtAutoFit.Stats(before.Points, Ticked);
        GapTones(before);
        Warn(!AModelTicked ? () => Loc.T("AutoFit.TickAModel")
            : s.Used < ObtAutoFit.MinStrings ? () => Loc.T("AutoFit.TickAtLeastTwoStrings")
            : !s.Straight ? () => Loc.T("AutoFit.TheGapsOfTheTicked") : null);
        PickText = s.Used > 0
            ? Loc.F("AutoFit.StringsTickedAverageGap", s.Used, Gap(s.AverageGapMs), Format.Label(Vel), Gap(s.LargestGapMs), Speed(s.ToleranceMs))
            : "";
    }

    bool AModelTicked => FitGordons || FitKolbe && KolbeAvailable;

    bool CanFit() => Step == 1 && !Checking && _gordons.Before != null && Ticked.Count >= ObtAutoFit.MinStrings && AModelTicked;

    [RelayCommand(CanExecute = nameof(CanFit))]
    async Task Fit()
    {
        if (_start is not { } start || _session is not { } s || _settings is not { } settings || _gordons.Before is null) return;
        var ticked = Ticked;
        bool gordons = FitGordons, kolbe = FitKolbe && KolbeAvailable && _kolbes.Start != null;
        Warn(null);
        Progress = 0;
        ProgressText = "";
        _gordons.Clear();
        _kolbes.Clear();
        Step = 2;
        _cts = new();
        var ct = _cts.Token;
        int gen = _gen;
        int parts = (gordons ? 1 : 0) + (kolbe ? 1 : 0), part = 0;
        IProgress<FitProgress> Reporter(string modelKey, int at) => new Progress<FitProgress>(p =>
        {
            Progress = ((p.MaxRuns > 0 ? (double)p.Runs / p.MaxRuns : 0) + at) / parts;
            ProgressText = Loc.F("AutoFit.ModelRunOfUpTo", Loc.T(modelKey), p.Runs, p.MaxRuns);
        });
        var load = s.Doc.Snapshot();
        bool stopped = false;
        try
        {
            if (gordons)
            {
                var progress = Reporter("W79Model.Gordons", part++);
                var (fit, after) = await Task.Run(() =>
                {
                    var f = ObtAutoFit.Fit(start.Original, load, start.Strings, ticked, settings, progress, ct);
                    ct.ThrowIfCancellationRequested();
                    return (f, f.Aborted ? null : ObtAutoFit.Check(f.Model, load, start.Strings, ticked, ObtAutoFit.Gordons(settings), ct));
                }, ct);
                stopped = fit.Aborted;
                if (!stopped) (_gordons.Fitted, _gordons.After) = (fit.Model, after);
            }
            if (kolbe && !stopped)
            {
                var progress = Reporter("W79Model.Kolbes", part++);
                var seed = _kolbes.Start!;
                var (fit, after) = await Task.Run(() =>
                {
                    var f = ObtAutoFit.FitKolbe(seed, start.OriginalLoad, start.Strings, ticked, settings, progress, ct);
                    ct.ThrowIfCancellationRequested();
                    return (f, f.Aborted || f.Runs == 0 ? null
                        : ObtAutoFit.CheckKolbe(seed with { Ba = f.Ba, Seeded = false }, start.OriginalLoad, start.Strings, ticked, settings, ct));
                }, ct);
                stopped = after is null;
                if (!stopped) (_kolbes.FittedKolbe, _kolbes.After) = (seed with { Ba = fit.Ba, Seeded = false }, after);
            }
        }
        catch (OperationCanceledException) { stopped = true; }
        catch (Exception e)
        {
            if (gen != _gen || !IsOpen) return;
            _gordons.Clear();
            _kolbes.Clear();
            Step = 1;
            ShowRuns();
            Trouble.Log("Auto Fit", e);
            Warn(() => Loc.F("AutoFit.TheCalculationCouldNotRun", Trouble.Reason(e, calculation: true)));
            return;
        }
        if (gen != _gen || !IsOpen) return;
        if (stopped)
        {
            _gordons.Clear();
            _kolbes.Clear();
            Step = 1;
            ShowRuns();
            Warn(() => Loc.T("AutoFit.TheFitWasStopped"));
            return;
        }
        ShowResult(start, ticked);
    }

    void ShowResult(AutoFitStart start, HashSet<int> ticked)
    {
        _fitTicked = ticked;
        // GMP's shared guard before the verdicts: a fit that moved its values far, or whose pressure fell as its speed
        // rose, gets a caution instead of "Good fit"
        if (_gordons is { After: { } ga, Before: { } gb, Fitted: { } gm })
            _gordons.Caution = ObtAutoFit.Caution(start.Original, gm, gb, ga, ticked);
        if (_kolbes is { After: { } ka, Before: { } kb })
            _kolbes.Caution = ObtAutoFit.Caution(kb, ka, ticked, []);   // Ba alone: nothing to trade it against
        Judge(_gordons, ticked);
        Judge(_kolbes, ticked);
        _gordons.Changes = _gordons.Fitted is { } m ? ObtAutoFit.Changes(start.Original, m)
            .Select(c => Loc.F("AutoFit.Change", c.Name, Value(c.Before), Value(c.After), ChangePercent(c.Before, c.After))).ToList() : [];
        _kolbes.Changes = _kolbes.FittedKolbe is { } k && _kolbes.Start is { } seed
            ? [Loc.F("AutoFit.Change", "Ba", Format.Signed(Bnp1Powders.Show(seed.Ba)), Format.Signed(Bnp1Powders.Show(k.Ba)), ChangePercent(seed.Ba, k.Ba))]
            : [];
        var kg = ticked.Select(i => start.Strings[i].ChargeKg).ToList();
        RangeText = Loc.F("AutoFit.TrustTheFittedPowderOnly", Format.Charge(kg.Min(), _units), Format.Charge(kg.Max(), _units), Format.Label(Mass));
        var save = new List<string>();
        if (_gordons.After != null)
            save.Add(_gordons.CanUse ? Loc.F("AutoFit.UseThisPowderSavesIt", SaveName) : Loc.T("AutoFit.GordonsNotSaved"));
        if (_kolbes.After != null)
            save.Add(_kolbes.CanUse ? Loc.F("AutoFit.UseThisPowderSavesKolbe", KolbeSaveName, PowderName) : Loc.T("AutoFit.KolbesNotSaved"));
        SaveText = string.Join("\n", save);
        CanUse = _gordons.CanUse || _kolbes.CanUse;
        Step = 3;
        // one model fitted: that one is shown (no switch); the switch set by hand stays otherwise
        if (_gordons.After == null) ShowKolbe = true;
        else if (_kolbes.After == null) ShowKolbe = false;
        ShowRuns();
        OnPropertyChanged(nameof(SimLegend));
        OnPropertyChanged(nameof(CanShowBoth));
    }

    /// <summary>The verdict of one fitted model: close, better or worse than the original (GMP's Judge). A fit that
    /// would be close or better but tripped the guard gets the caution instead (Use stays, the user decides).</summary>
    void Judge(Run run, HashSet<int> ticked)
    {
        if (run.After is not { } after || run.Before is null) return;
        var before = ObtAutoFit.Stats(run.Before.Points, ticked);
        double was = Math.Abs(before.LargestGapMs ?? double.PositiveInfinity), now = Math.Abs(after.LargestGapMs ?? double.PositiveInfinity);
        string unit = Format.Label(Vel);
        run.Pressure = TopPressure(run.Caution);
        if (run.Caution is { Any: true } caution && (after.Close || now < was))
        {
            var lines = new List<string> { Loc.F("AutoFit.Caution", Gap(after.LargestGapMs), unit, Gap(before.LargestGapMs)) };
            if (caution.MovedFar)
                lines.Add(Loc.F("AutoFit.CautionMoved",
                    string.Join(", ", caution.FarMoves.Select(m => $"{m.Name} {ChangePercent(m.Before, m.After)}"))));
            if (caution.PressureFellAsSpeedRose)
                lines.Add(Loc.F("AutoFit.CautionPressure", TopNumbers(caution)));
            run.Verdict = string.Join("\n", lines);
            (run.Tone, run.CanUse) = ("warn", true);
        }
        else if (after.Close)
        {
            run.Verdict = Loc.F("AutoFit.GoodFitEveryTickedString", Speed(after.ToleranceMs), unit, Gap(before.LargestGapMs));
            (run.Tone, run.CanUse) = ("ok", true);
        }
        else if (now < was)
        {
            run.Verdict = Loc.F("AutoFit.BetterButNotEveryString", Gap(after.LargestGapMs), unit, Gap(before.LargestGapMs), Speed(after.ToleranceMs));
            (run.Tone, run.CanUse) = ("warn", true);
        }
        else
        {
            run.Verdict = Loc.F("AutoFit.TheFitDidNotHelp", Gap(after.LargestGapMs), unit, Gap(before.LargestGapMs));
            (run.Tone, run.CanUse) = ("danger", false);
        }
    }

    /// <summary>"Name (fitted yyyy-MM-dd)" (a tester's Q5), GMP's name.</summary>
    public string SaveName => _start is { } s ? ObtAutoFit.FittedName(s.Original.Key.Name, Today()) : "";

    /// <summary>The Kolbe line's name: "Auto Fit yyyy-MM-dd", GMP's name.</summary>
    public string KolbeSaveName => ObtAutoFit.KolbeLineName(Today());

    [RelayCommand] void Stop() => _cts.Cancel();

    [RelayCommand] void ShowGordonsModel() => ShowKolbe = false;
    [RelayCommand] void ShowKolbesModel() { if (KolbeAvailable) ShowKolbe = true; }

    /// <summary>Step 3 ▸ Back: the strings against the original powder again, to change the ticks and fit again.</summary>
    [RelayCommand]
    void Back()
    {
        if (Shown.Before is null) return;
        _gordons.Clear();
        _kolbes.Clear();
        _fitTicked = null;
        CanUse = false;
        SaveText = "";
        Step = 1;
        foreach (var r in Rows) r.CanTick = true;
        ShowRuns();
        OnPropertyChanged(nameof(SimLegend));
        OnTicksChanged();
    }

    partial void OnStepChanged(int value)
    {
        foreach (var r in Rows) r.CanTick = value == 1;
    }

    /// <summary>Use this powder: each model's fit that helped is saved (Gordon's to the user database, Kolbe's Ba as a
    /// User line of the original powder) and put in the load, one undo step; the sheet closes.</summary>
    [RelayCommand]
    void Use()
    {
        if (!CanUse || _session is not { } s || _user is not { } user || _start is not { } start || _settings is not { } settings) return;
        var gordons = _gordons.CanUse ? _gordons.Fitted : null;
        Bnp1Entry? kolbe = null;
        if (_kolbes.CanUse && _kolbes.FittedKolbe is { } k)
            kolbe = new Bnp1Entry(k.Base, k.Ba, "fitted", Loc.T("AutoFit.ObtAutoFit"), DateTime.UtcNow)
            {
                Name = KolbeSaveName,
                Covolume = settings.Bnp1Covolume,
                HeatLoss = settings.Bnp1HeatLoss,
            };
        if (gordons is null && kolbe is null) return;
        AutoFitSaved saved;
        Exception? kolbeError;
        try { saved = Ogive.Core.AutoFit.Accept(s, user, gordons, SaveName, kolbe, start.Original.Key, out kolbeError); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentOutOfRangeException)
        {
            Trouble.Log("Auto Fit save", e);
            Warn(() => Loc.F("AutoFit.CouldNotSave", Trouble.Reason(e)));
            return;
        }
        if (kolbeError is not null) Trouble.Log("Auto Fit Kolbe save", kolbeError);
        Wrote();
        Close();
        var said = saved switch
        {
            { GordonsName: { } g, KolbeLine: { } l } => Loc.F("AutoFit.BothSaved", g, l, PowderName),
            { GordonsName: { } g } => Loc.F("AutoFit.SavedAndPutInThe", g),
            { KolbeLine: { } l } => Loc.F("AutoFit.KolbeLineSaved", l, PowderName),
            _ => "",
        };
        if (kolbeError is not null) said += " " + Loc.F("AutoFit.CouldNotSave", Trouble.Reason(kolbeError));
        Say(said);
    }

    /// <summary>Don't use / Cancel: nothing is changed; a running check or fit stops.</summary>
    [RelayCommand]
    public void Close()
    {
        _gen++;
        _relocalize = false;
        _cts.Cancel();
        IsOpen = false;
    }

    public void SetUnits(UnitSet units)
    {
        _units = units;
        if (!IsOpen) return;
        foreach (var n in new[] { nameof(DistanceUnit), nameof(ChargeHeader), nameof(MuzzleHeader), nameof(SimHeader), nameof(SimAfterHeader), nameof(PeakHeader) }) OnPropertyChanged(n);
        if (_metres is { } m) ShowDistance(m);
        Restart();   // always: at distance 0 the text does not change, yet every cell must change unit
    }

    public void Relocalize()
    {
        foreach (var n in new[] { nameof(StepTitle), nameof(StepHelp), nameof(ChargeHeader), nameof(MuzzleHeader), nameof(SimHeader), nameof(SimAfterHeader), nameof(PeakHeader), nameof(SimLegend), nameof(MeasuredLegend), nameof(KolbeNote), nameof(HasKolbeNote) })
            OnPropertyChanged(n);
        if (!IsOpen) return;
        if (Step == 2) _relocalize = true;   // shown again once the fit ends
        else Rerender();
    }

    bool _relocalize;

    partial void OnStepChanged(int oldValue, int newValue)
    {
        if (oldValue == 2 && _relocalize && IsOpen) { _relocalize = false; Post(Rerender); }
    }

    /// <summary>A language change: the sheet shown again in the new language as it stands, the user's ticks, the model
    /// ticks and the shown model and a step 3 result kept (no new run). A fit still running shows its result in the new
    /// language when it ends. Only a sheet that has nothing to keep yet (a box without a number, a database not read) is
    /// worked out again.</summary>
    void Rerender()
    {
        if (!IsOpen) return;   // closed since the language change was posted: nothing to show, no fit to run
        if (_start is not { } start) { Restart(); return; }
        var (ticked, warn) = (Ticked, _warn);
        if (Rows.Count == start.Strings.Count)
            for (int i = 0; i < Rows.Count; i++)
                Rows[i].Relabel(Format.Charge(start.Strings[i].ChargeKg, _units), Speed(start.Strings[i].MuzzleMs));
        else
        {
            Rows.Clear();
            AddRows(start, ticked.Contains);
        }
        ShowOrigin(start);
        if (Shown.Before is { } before)
        {
            ShowSuggestion();
            if (Step == 1) ShowStats(before);
            if (Step == 3 && _fitTicked is { } fitTicked) ShowResult(start, fitTicked);
            else ShowRuns();
        }
        // the warning that was shown, now in the new language (rebuilding the rows must not change it)
        Warn(warn);
        FitCommand.NotifyCanExecuteChanged();
    }

    LadderChartModel ChartOf(IReadOnlyList<AutoFitPoint> points)
    {
        var ran = points.Where(p => p.SimMs != null).OrderBy(p => p.String.ChargeKg).ToList();
        if (ran.Select(p => p.String.ChargeKg).Distinct().Count() < 2) return LadderChartModel.Empty;
        UnitDef cu = Mass, vu = Vel;
        return new(ran.Select(p => new LadderChartPoint(cu.FromBase(p.String.ChargeKg), vu.FromBase(p.SimMs!.Value), 0, true)).ToList(),
            Format.Label(cu), Format.Label(vu), "")
        {
            ShowPressure = false,
            ChargeDecimals = cu.Symbol == "grain" ? 1 : 2,
            AxisName = Loc.T("Ladder.Charge"),
            MeasuredName = Loc.T("AutoFit.Measured"),
            Measured = points.Select(p => new MeasuredPoint(cu.FromBase(p.String.ChargeKg), vu.FromBase(p.String.MuzzleMs), null)).ToList(),
        };
    }

    string Speed(double ms) => Format.In(ms, Vel, 1);

    /// <summary>The point's predicted peak pressure in the user's pressure unit; "" when the run failed.</summary>
    string Pressure(AutoFitPoint? p) => p?.SimBar is { } bar ? Format.Pressure(bar, _units) : "";

    /// <summary>"Highest ticked charge …: speed a → b, peak pressure c → d", or "" when it didn't run both times.</summary>
    string TopPressure(AutoFitCaution? c) =>
        c is { TopBefore.SimBar: not null, TopAfter.SimBar: not null, TopBefore.SimMs: not null, TopAfter.SimMs: not null }
            ? Loc.F("AutoFit.TopPressure", TopNumbers(c)) : "";

    /// <summary>The charge and its unit, speed before → after and unit, pressure before → after and unit ({0}–{7}).</summary>
    object[] TopNumbers(AutoFitCaution c) =>
    [
        Format.Charge(c.TopBefore!.String.ChargeKg, _units), Format.Label(Mass),
        Speed(c.TopBefore.SimMs!.Value), Speed(c.TopAfter!.SimMs!.Value), Format.Label(Vel),
        Pressure(c.TopBefore), Pressure(c.TopAfter), Format.Label(Pres),
    ];

    string Gap(double? ms)
    {
        if (ms is not { } v) return "";
        var x = Math.Round(Vel.FromBase(v), 1);
        if (x == 0) x = 0;   // no "−0.0"
        return Format.Signed((x > 0 ? "+" : "") + x.ToString("0.0", Loc.Culture));
    }

    static string Value(double v) => Format.Signed(v.ToString("0.#####", Loc.Culture));

    // GMP's: the change over the original's size, to a tenth, signed
    static string ChangePercent(double before, double after) => before == 0 ? "–"
        : Loc.F("Common.Percent", Format.Signed(((after - before) / Math.Abs(before) * 100).ToString("+0.0;-0.0;0.0", Loc.Culture)));

    /// <summary>For tests and screenshots.</summary>
    internal AutoFitStart? Start => _start;
    internal PowderModel? Fitted => _gordons.Fitted;
    internal Bnp1Powder? FittedKolbe => _kolbes.FittedKolbe;
    internal Bnp1Powder? KolbeStart => _kolbes.Start;
    internal Task WhenChecked()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Watch(object? _, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Checking) && !Checking) { PropertyChanged -= Watch; done.TrySetResult(); }
        }
        // subscribe first, then look: a check that ends between the look and the subscription is not missed
        PropertyChanged += Watch;
        if (!Checking) { PropertyChanged -= Watch; done.TrySetResult(); }
        return done.Task;
    }
}
