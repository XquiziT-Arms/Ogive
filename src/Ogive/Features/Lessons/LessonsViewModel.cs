using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;

namespace Ogive.Features.Lessons;

/// <summary>A lesson in the sheet's progress list: its number, title and done mark.</summary>
public sealed partial class LessonLine(Lesson lesson, int number) : ObservableObject
{
    public Lesson Lesson { get; } = lesson;
    public string Id => Lesson.Id;
    public int Number { get; } = number;
    public string Icon => Lesson.Icon;
    public string Title => Loc.F("Lessons.Numbered", Number, Lesson.Title);
    /// <summary>What a screen reader says for the line: the title and whether it is done.</summary>
    public string Spoken => Done ? Loc.F("Lessons.LineDone", Title) : Title;
    [ObservableProperty] bool _on;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] bool _done;
    public void Relocalize() { OnPropertyChanged(nameof(Title)); OnPropertyChanged(nameof(Spoken)); }
}

/// <summary>One step of a lesson's "try it yourself": the input's value at it, in the units the sheet shows.</summary>
public sealed partial class LessonStep(int index) : ObservableObject
{
    public int Index { get; } = index;
    [ObservableProperty] string _text = "";
    [ObservableProperty] string _spoken = "";
    [ObservableProperty] bool _on;
    [ObservableProperty] bool _isStart;
}

/// <summary>A model estimate of the step's run beside the sample's: the value now and its change from the sample.</summary>
public sealed record LessonReadout(string Name, string Value, string Unit, string Change)
{
    public string Spoken => Change.Length > 0 ? Loc.F("Lessons.ReadoutSpoken", Name, Value, Unit, Change) : $"{Name}: {Value} {Unit}".TrimEnd();
}

/// <summary>Twelve short guided lessons on a made-up sample, each with a "try it yourself" that steps one
/// input and runs GMP's engine (<see cref="Lessons"/>). The sample is built in memory for every run and never saved;
/// the sheet never touches the user's load, and the only thing it keeps is which lessons are marked done (ids in the
/// preferences). The runs go off the UI thread; a late result never writes into a closed sheet or over a newer one.</summary>
public sealed partial class LessonsViewModel : ObservableObject
{
    UnitSet _units = UnitSet.Metric;
    CancellationTokenSource? _cancel;
    long _run;
    Simulation? _sample;
    Simulation? _now;
    readonly Dictionary<(string, int), Simulation> _runs = [];

    /// <summary>Runs a step through GMP's engine (tests run it on their own thread or hold it).</summary>
    public Func<Func<(Simulation Sample, Simulation Now)>, Task<(Simulation Sample, Simulation Now)>> Work { get; set; } = work => Task.Run(work);
    /// <summary>Where the done marks are kept: the preferences' lesson ids (null: kept for this sheet only).</summary>
    public Prefs? Prefs { get; set; }
    /// <summary>Saves the preferences after a done mark changes (the shell's <c>Prefs.Save</c>).</summary>
    public Action? SaveProgress { get; set; }

    public IReadOnlyList<LessonLine> Lines { get; } = Core.Lessons.All.Select((l, i) => new LessonLine(l, i + 1)).ToList();
    public ObservableCollection<LessonStep> Steps { get; } = [];
    public ObservableCollection<string> Paragraphs { get; } = [];
    public ObservableCollection<LessonReadout> Readouts { get; } = [];

    public Task Working { get; private set; } = Task.CompletedTask;

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] string _lessonId = Core.Lessons.All[0].Id;
    [ObservableProperty] string _title = "";
    [ObservableProperty] string _icon = "";
    [ObservableProperty] string _position = "";
    [ObservableProperty] string _tryText = "";
    [ObservableProperty] string _lookText = "";
    [ObservableProperty] string _stepName = "";
    [ObservableProperty] string _stepNow = "";
    [ObservableProperty] int _step;
    [ObservableProperty] bool _busy;
    [ObservableProperty] bool _hasResult;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNote))] string _note = "";
    public bool HasNote => Note.Length > 0;
    [ObservableProperty] ChartModel _chart = ChartModel.Empty;
    [ObservableProperty] string _chartName = "";
    [ObservableProperty] string _legend = "";
    [ObservableProperty] string _progress = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DoneLabel))] bool _isDone;
    public string DoneLabel => IsDone ? Loc.T("Lessons.MarkNotDone") : Loc.T("Lessons.MarkDone");
    [ObservableProperty] bool _canBack;
    [ObservableProperty] bool _canNext;
    [ObservableProperty] bool _canReset;

    public Lesson Current => Core.Lessons.Find(LessonId) ?? Core.Lessons.All[0];

    // ── opening and closing ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Opens the sheet at a lesson: the one asked for, else the first not marked done.</summary>
    public void Open(UnitSet units, string? lesson = null)
    {
        _units = units;
        var done = new HashSet<string>(Prefs?.LessonsDone ?? [], StringComparer.Ordinal);
        foreach (var l in Lines) l.Done = done.Contains(l.Id);
        string id = lesson != null && Core.Lessons.Find(lesson) != null ? lesson
            : Lines.FirstOrDefault(l => !l.Done)?.Id ?? Lines[0].Id;
        IsOpen = true;
        Show(id);
    }

    [RelayCommand]
    public void Close()
    {
        Stop();
        Busy = false;
        IsOpen = false;
    }

    void Stop()
    {
        _run++;
        _cancel?.Cancel();
        _cancel = null;
    }

    public void Relocalize()
    {
        foreach (var l in Lines) l.Relocalize();
        OnPropertyChanged(nameof(DoneLabel));
        if (!IsOpen) return;
        ShowText();
        ShowSteps();
        ShowResult();
    }

    public void SetUnits(UnitSet units)
    {
        _units = units;
        if (!IsOpen) return;
        ShowSteps();
        ShowResult();
    }

    // ── choosing a lesson and a step ────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    public void ChooseLesson(LessonLine line) => Show(line.Id);

    [RelayCommand]
    public void Back() { int i = Index(); if (i > 0) Show(Lines[i - 1].Id); }

    [RelayCommand]
    public void Next() { int i = Index(); if (i < Lines.Count - 1) Show(Lines[i + 1].Id); }

    [RelayCommand]
    public void ChooseStep(LessonStep step) => GoTo(step.Index);

    /// <summary>Back to the sample as it is.</summary>
    [RelayCommand]
    public void Reset() => GoTo(Current.Start);

    /// <summary>One step down or up (the keyboard's Left and Right on the steps).</summary>
    public void Nudge(int by) => GoTo(Step + by);

    [RelayCommand]
    public void ToggleDone()
    {
        var line = Lines[Index()];
        line.Done = !line.Done;
        IsDone = line.Done;
        if (Prefs != null)
        {
            // ids this Ogive does not know stay as they were; the known ones follow the list's order
            var others = Prefs.LessonsDone.Where(id => Core.Lessons.Find(id) == null);
            Prefs.LessonsDone = Core.Lessons.Known(Lines.Where(l => l.Done).Select(l => l.Id)).Concat(others).ToList();
            SaveProgress?.Invoke();
        }
        ShowProgress();
    }

    int Index() => Math.Max(0, Lines.ToList().FindIndex(l => l.Id == LessonId));

    void Show(string id)
    {
        LessonId = id;
        foreach (var l in Lines) l.On = l.Id == id;
        var lesson = Current;
        Steps.Clear();
        for (int i = 0; i < lesson.Count; i++) Steps.Add(new LessonStep(i) { IsStart = i == lesson.Start });
        Step = lesson.Start;
        ShowText();
        ShowSteps();
        Run();
    }

    void GoTo(int step)
    {
        step = Math.Clamp(step, 0, Current.Count - 1);
        if (step == Step) return;
        Step = step;
        ShowSteps();
        Run();
    }

    void ShowText()
    {
        var lesson = Current;
        int i = Index();
        Title = lesson.Title;
        Icon = lesson.Icon;
        Position = Loc.F("Lessons.Position", i + 1, Lines.Count);
        Paragraphs.Clear();
        foreach (var p in lesson.Body.Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) Paragraphs.Add(p);
        TryText = lesson.Try;
        LookText = lesson.Look;
        IsDone = Lines[i].Done;
        CanBack = i > 0;
        CanNext = i < Lines.Count - 1;
        ShowProgress();
    }

    void ShowProgress() => Progress = Loc.F("Lessons.Progress", Lines.Count(l => l.Done), Lines.Count);

    /// <summary>The steps' labels: the input's value at each, or the made-up powder's name.</summary>
    void ShowSteps()
    {
        var lesson = Current;
        StepName = lesson.Kind == LessonStepKind.Powder ? Loc.T("Lessons.PowderStep") : lesson.Field?.FullLabel ?? "";
        foreach (var s in Steps)
        {
            s.On = s.Index == Step;
            string value = StepText(lesson, s.Index);
            s.Text = s.IsStart ? Loc.F("Lessons.StepSample", value) : value;   // the sample's step says so, not by look alone
            s.Spoken = Loc.F(s.IsStart ? "Lessons.StepSpokenStart" : "Lessons.StepSpoken", StepName, value, s.Index + 1, Steps.Count);
        }
        StepNow = Steps.Count > Step ? Steps[Step].Spoken : "";
        CanReset = Step != lesson.Start;
    }

    string StepText(Lesson lesson, int step)
    {
        if (lesson.Kind == LessonStepKind.Powder) return Loc.T("Lessons.Powder." + LessonSample.Powders[(int)lesson.Steps[step]]);
        if (lesson.Field is not { } f) return "";
        var (text, unit) = Canvas.FieldViewModel.Shown(f, Core.Lessons.ValueAt(lesson, step), _units);
        return $"{text} {unit}".TrimEnd();
    }

    // ── the runs ─────────────────────────────────────────────────────────────────────────────────────────────────

    void Run()
    {
        var lesson = Current;
        int step = Step;
        Stop();   // a run still going is for another step now: dropped
        if (_sample != null && _runs.TryGetValue((lesson.Id, step), out var known)) { _now = known; Busy = false; ShowResult(); return; }
        long run = _run;
        var token = (_cancel = new CancellationTokenSource()).Token;
        var sample = _sample;
        Busy = true;
        Working = Finish(Work(() =>
        {
            token.ThrowIfCancellationRequested();
            var s = sample ?? Core.Lessons.RunSample();
            token.ThrowIfCancellationRequested();
            return (s, step == lesson.Start ? s : Core.Lessons.Run(lesson, step));
        }));

        async Task Finish(Task<(Simulation Sample, Simulation Now)> work)
        {
            (Simulation Sample, Simulation Now)? result = null;
            try { result = await work; }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Trace.TraceError($"Ogive lesson run failed: {e}"); }
            if (run != _run || !IsOpen) return;   // closed, or a newer run: dropped
            Busy = false;
            if (result is { } r)
            {
                _sample = r.Sample;
                _runs[(lesson.Id, step)] = r.Now;
                _now = r.Now;
            }
            else _now = null;
            ShowResult();
        }
    }

    double V(double ms) => _units.Result(Quantity.Velocity).FromBase(ms) - _units.Result(Quantity.Velocity).FromBase(0);
    double P(double bar) => _units.Result(Quantity.Pressure).FromBase(bar) - _units.Result(Quantity.Pressure).FromBase(0);

    /// <summary>The chart and the model estimates of the step on screen, beside the sample's.</summary>
    void ShowResult()
    {
        Readouts.Clear();
        if (_now is not { HasNumbers: true } now || _sample is not { HasNumbers: true } sample)
        {
            HasResult = false;
            Chart = ChartModel.Empty;
            Note = _now is { } failed && !Busy ? string.Join(" ", failed.Notices().Where(n => n.Serious).Select(n => n.Text)) : "";
            return;
        }
        var r = now.Result;
        var s = sample.Result;
        bool start = ReferenceEquals(now, sample);
        var pu = _units.Result(Quantity.Pressure);
        var vu = _units.Result(Quantity.Velocity);
        string Change(string text) => start ? "" : Format.Signed(text);
        Readouts.Add(new(Loc.T("Lessons.Velocity"), Format.MuzzleVelocity(r.MuzzleVelocity, _units), Format.Label(vu),
            Change(V(r.MuzzleVelocity - s.MuzzleVelocity).ToString("+0;-0;0", Loc.Culture))));
        Readouts.Add(new(Loc.T("Lessons.PeakPressure"), Format.Pressure(r.MaxPressure, _units), Format.Label(pu),
            Change(P(r.MaxPressure - s.MaxPressure).ToString("+#,##0;-#,##0;0", Loc.Culture))));
        Readouts.Add(new(Loc.T("Lessons.MuzzlePressure"), Format.Pressure(r.MuzzlePressure, _units), Format.Label(pu),
            Change(P(r.MuzzlePressure - s.MuzzlePressure).ToString("+#,##0;-#,##0;0", Loc.Culture))));
        Readouts.Add(new(Loc.T("Lessons.CaseFill"), Format.Percent(r.LoadRatio, 1), "%",
            Change(((r.LoadRatio - s.LoadRatio) * 100).ToString("+0.0;-0.0;0.0", Loc.Culture) + "%")));
        Readouts.Add(new(Loc.T("Lessons.Burnt"), Format.Percent(r.z, 1), "%",
            Change(((r.z - s.z) * 100).ToString("+0.0;-0.0;0.0", Loc.Culture) + "%")));
        Readouts.Add(new(Loc.T("Lessons.BarrelTime"), Format.Milliseconds(r.MuzzleTime), "ms",
            Change((r.MuzzleTime - s.MuzzleTime).ToString("+0.000;-0.000;0.000", Loc.Culture))));

        var overlays = start ? new List<ChartOverlay>()
            : [new ChartOverlay(Loc.T("Lessons.TheSample"), sample.TimeMs, sample.PressureBar.Select(pu.FromBase).ToArray(), ChartOverlay.Other)];
        Chart = new(now.TimeMs, now.PressureBar.Select(pu.FromBase).ToArray(), ChartTone.Pressure, "ms", Format.Label(pu))
        {
            Limit = now.MaxAllowedBar > 0 ? pu.FromBase(now.MaxAllowedBar) : null, LimitLabel = Loc.T("Lessons.MadeUpLimit"),
            ShotStart = now.ShotStartBar > 0 ? pu.FromBase(now.ShotStartBar) : null,
            MarkPeak = true, XDecimals = 3, Overlays = overlays,
        };
        ChartName = Loc.F("Lessons.ChartName", Format.Label(pu), Format.Pressure(r.MaxPressure, _units), Format.MuzzleVelocity(r.MuzzleVelocity, _units), Format.Label(vu));
        Legend = start ? Loc.T("Lessons.LegendSample") : Loc.T("Lessons.LegendStep");
        var notes = now.Notices().Select(n => n.Text).ToList();
        Note = string.Join(" ", notes);
        HasResult = true;
    }
}
