using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Spreads;

/// <summary>A choice of range day for one string: "" (found by itself), <see cref="StringDays.SheetTemperature"/>, or a
/// range day's id.</summary>
public sealed record MeasuredDayChoice(string Id, string Title);

/// <summary>One measured string on the Spreads sheet: what was measured, the range day its powder temperature comes from,
/// and, after "Compare", the model estimate beside it.</summary>
public sealed partial class MeasuredRow(MeasuredString s, Action<MeasuredRow> picked) : ObservableObject
{
    internal bool Loading;
    internal MeasuredString String { get; } = s;
    /// <summary>The powder temperature the string is predicted at (null: the sheet's centre).</summary>
    internal double? TempC;
    internal McResult? Result;

    public ObservableCollection<MeasuredDayChoice> DayChoices { get; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DayPickName))] string _title = "";
    [ObservableProperty] string _detail = "";
    [ObservableProperty] MeasuredDayChoice? _dayPick;
    [ObservableProperty] bool _canPick;
    [ObservableProperty] string _dayText = "";
    [ObservableProperty] string _measuredSd = "";
    [ObservableProperty] string _measuredInterval = "";
    [ObservableProperty] string _measuredEs = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFewNote))] string _fewNote = "";
    [ObservableProperty] bool _hasPrediction;
    [ObservableProperty] string _predictedSd = "";
    [ObservableProperty] string _predictedEs = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasVerdict))] string _verdictText = "";
    [ObservableProperty] SdVerdict? _verdict;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNote))] string _note = "";

    /// <summary>The day menu's name for a screen reader: it says whose day it is, as every row has one.</summary>
    public string DayPickName => Loc.F("Spreads.Measured.DayPickFor", Title);
    /// <summary>Whether the string has the 2 shots or more a spread needs (a one-shot string is left out of the comparison).</summary>
    internal bool Comparable => String.Spread.Shots >= 2;
    public bool HasFewNote => FewNote.Length > 0;
    public bool HasVerdict => VerdictText.Length > 0;
    public bool HasNote => Note.Length > 0;

    partial void OnDayPickChanged(MeasuredDayChoice? value) { if (!Loading && value != null) picked(this); }
}

/// <summary>The Spreads sheet's "Predicted and measured" section. Each measured string of
/// the open load (the chrono records) beside the model estimate for it (<see cref="MeasuredSpread"/>): the sheet's
/// spreads, samples and seed, run at the string's own charge and at the powder temperature of the range day it was shot
/// on (the plan links, or the day the user picks; picks kept in string-days.json). The measured SD is shown with its
/// 90 % interval, in words when the shots are few; the comparison says only whether the predicted SD falls inside it.
/// Nothing runs until "Compare". A late result never writes into a closed sheet or over changed spreads.</summary>
public sealed partial class MeasuredViewModel : ObservableObject
{
    readonly SpreadsViewModel _sheet;
    SideBook<StringDaysFile>? _book;
    CancellationTokenSource? _run;
    RunKey? _key, _shown;
    bool _filling;

    /// <summary>What a set of predictions belongs to: the sheet's spreads and options, and each string with its charge and
    /// powder temperature.</summary>
    sealed record RunKey(McSpreads Spreads, int Samples, int Seed, double? Centre, string Strings);

    public MeasuredViewModel(SpreadsViewModel sheet)
    {
        _sheet = sheet;
        sheet.Reloaded += Refresh;
        sheet.PropertyChanged += SheetChanged;
    }

    /// <summary>Runs the comparison's work (tests run it on their own thread or hold it).</summary>
    public Func<Func<IReadOnlyList<McResult>>, Task<IReadOnlyList<McResult>>> RunWork { get; set; } = work => Task.Run(work);

    public ObservableCollection<MeasuredRow> Rows { get; } = [];

    [ObservableProperty] bool _hasStrings;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCompareNote))] string _compareNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty] bool _canCompare;
    [ObservableProperty] bool _running;
    [ObservableProperty] double _progress;
    [ObservableProperty] string _progressText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRunNote))] string _runNote = "";
    [ObservableProperty] string _speedUnit = "";
    [ObservableProperty] bool _hasResult;
    [ObservableProperty] string _esNote = "";

    public bool HasCompareNote => CompareNote.Length > 0;
    public bool HasFileNote => FileNote.Length > 0;
    public bool HasRunNote => RunNote.Length > 0;

    /// <summary>The picks as they are now (tests).</summary>
    public StringDaysFile? Data => _book?.Data;

    void SheetChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SpreadsViewModel.IsOpen) && !_sheet.IsOpen) Stop();
    }

    /// <summary>The sheet closed (or what was being compared changed): a comparison going on is cancelled and its result,
    /// should it come, is dropped. Predictions shown go too, as the sheet's own result does: while the sheet is closed the
    /// load can change, and they would no longer be the load's.</summary>
    void Stop()
    {
        _run?.Cancel();
        _run = null;
        Running = false;
        Progress = 0;
        ProgressText = "";
        _shown = null;
        foreach (var r in Rows) r.Result = null;
    }

    // ── filling ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Fills the section again (the sheet filled again: opened, changed, another language or unit). Predictions are
    /// kept only while they still belong to the sheet's spreads, options and strings; a comparison going on for others is
    /// cancelled.</summary>
    void Refresh()
    {
        if (_filling) return;
        _filling = true;
        try { Fill(); }
        finally { _filling = false; }
    }

    void Fill()
    {
        var units = _sheet.Units;
        var v = units.Result(Quantity.Velocity);
        SpeedUnit = Format.Label(v);
        var s = _sheet.CurrentLoad();
        if (s == null) { Clear(); return; }
        if (_book == null)
        {
            try { _book = StringDays.Open(_sheet.Store()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _book = null; }
            if (_book?.Notice is { } notice) { FileNote = notice; _sheet.SayProblem?.Invoke(notice, null); }
        }
        var link = LoadLinks.For(s);
        var snapshot = s.Doc.Snapshot();
        var strings = MeasuredSpread.Strings(new LoadDocument(new XDocument(snapshot)));
        var days = link != null ? MeasuredSpread.DaysOf(ReadOne(RangeDays.Kind, RangeDays.Name), link) : [];
        var plans = link != null ? ReadOne(RangePlans.Kind, RangePlans.Name) : null;
        // A string's own conditions (typed, or from a weather log over its time) beat its range day; read only
        var conditions = link != null ? ReadOne(StringConditions.Kind, StringConditions.Name) : null;
        var weather = conditions != null ? ReadOne(WeatherLogs.Kind, WeatherLogs.Name) : null;
        var options = _sheet.CurrentOptions;
        var spreads = _sheet.CurrentSpreads;
        double sheetTemp = options.CentreTempC ?? MonteCarlo.OwnValue(snapshot, McInput.Temperature);
        var tUnit = RangeDays.TemperatureUnit(units);
        string T(double c) => $"{Format.In(c, tUnit, 1)} {Format.Label(tUnit)}";
        string DayTitle(RangeDay d)
        {
            string date = EntryDates.Show(d.Date, Loc.Culture);
            return Loc.F("Spreads.DayAt", date.Trim().Length > 0 ? date : Loc.T("RangeDay.NoDate"), T(RangeDays.PowderTempC(d)!.Value));
        }

        var old = Rows.ToList();
        Rows.Clear();
        bool canPick = link != null && _book != null && !_book.ReadOnly;
        foreach (var str in strings)
        {
            string pick = link != null && _book != null ? StringDays.PickOf(_book.Data, link, str.Sheet, str.TitleIndex, str.Charge, str.MassKg) : "";
            var auto = MeasuredSpread.DayOf(str, "", days, plans);
            var found = MeasuredSpread.DayOf(str, pick, days, plans);
            var row = new MeasuredRow(str, Picked) { Loading = true };
            row.TempC = found.Day != null ? RangeDays.PowderTempC(found.Day) : null;
            // a day (or the sheet's temperature) the user picked for the string stays theirs
            double? own = link != null && pick.Length == 0 ? RangeConditions.StringPowderTempC(conditions, weather, link, str) : null;
            if (own != null) row.TempC = own;
            row.Title = Loc.F("Spreads.Measured.String", str.Sheet.Trim().Length > 0 ? str.Sheet : Loc.F("Measure.SheetN", str.SheetPosition + 1), str.Name);
            row.Detail = str.MassKg > 0
                ? Loc.F("Spreads.Measured.Detail", $"{Format.Charge(str.MassKg, units)} {Format.Label(Format.ChargeUnit(units))}", Format.Number(str.Spread.Shots, 0))
                : Loc.F("Spreads.Measured.DetailNoMass", Format.Number(str.Spread.Shots, 0));
            // the choices: found by itself (saying what was found), the sheet's temperature when that is not already it, the days
            row.DayChoices.Add(new("", Loc.F("Spreads.Measured.DayAuto", auto.Day is { } ad ? DayTitle(ad) : Loc.F("Spreads.Measured.SheetTemperature", T(sheetTemp)))));
            if (auto.Day != null || pick == StringDays.SheetTemperature)
                row.DayChoices.Add(new(StringDays.SheetTemperature, Loc.F("Spreads.Measured.SheetTemperature", T(sheetTemp))));
            foreach (var d in days) row.DayChoices.Add(new(d.Id, DayTitle(d)));
            string shownPick = found.Source switch
            {
                DaySource.Picked => found.Day!.Id,
                DaySource.PickedSheet => StringDays.SheetTemperature,
                _ => "",
            };
            row.DayPick = row.DayChoices.FirstOrDefault(c => c.Id == shownPick) ?? row.DayChoices[0];
            double used = row.TempC ?? sheetTemp;
            row.DayText = Loc.F(own != null ? "Weather.FromConditions" : found.Source switch
            {
                DaySource.Picked => "Spreads.Measured.FromPick",
                DaySource.Plan => "Spreads.Measured.FromPlan",
                DaySource.PickedSheet => "Spreads.Measured.FromSheetPicked",
                DaySource.PlanSeveral => "Spreads.Measured.PlanSeveral",
                _ => "Spreads.Measured.NoDay",
            }, T(used));
            if (found.PickGone && own == null) row.DayText += " " + Loc.F("Spreads.Measured.PickGone", T(RangeDays.PowderMinC), T(RangeDays.PowderMaxC));
            ShowMeasured(row, v);
            row.Loading = false;
            Rows.Add(row);
        }
        HasStrings = Rows.Count > 0;

        var key = KeyNow();
        if (Running && _key != key) { _key = null; Stop(); RunNote = ""; }
        foreach (var row in Rows) row.CanPick = canPick && !Running;   // after a comparison stopped just above
        if (_shown == key)
            for (int i = 0; i < Rows.Count && i < old.Count; i++)
                if (old[i].Result is { } r) { Rows[i].Result = r; ShowPredicted(Rows[i], v); }
        if (_shown != key) _shown = null;
        HasResult = Rows.Any(r => r.HasPrediction);
        EsNote = HasResult ? Loc.T("Spreads.Measured.EsNote") : "";
        bool comparable = Rows.Any(r => r.Comparable);
        CompareNote = !HasStrings ? ""
            : !spreads.AnyVaries ? Loc.T("Spreads.Measured.NeedsSpread")
            : !comparable ? Loc.T("Spreads.Measured.OnlyOneShot")
            : link == null ? Loc.T("Spreads.Measured.Unsaved")
            : "";
        CanCompare = comparable && spreads.AnyVaries && !Running;
    }

    void Clear()
    {
        Rows.Clear();
        HasStrings = HasResult = CanCompare = false;
        (CompareNote, EsNote) = ("", "");
        _shown = null;
    }

    T? ReadOne<T>(SideKind<T> kind, string name) where T : SideDoc, new()
    {
        try
        {
            var store = _sheet.Store();
            return SideStore.ReadOne(kind, store.PathOf(name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The measured side of a row: GMP's SD and ES, the 90 % interval, and the words for few shots. A spread
    /// is a difference: only the unit's factor.</summary>
    static void ShowMeasured(MeasuredRow row, UnitDef v)
    {
        var m = row.String.Spread;
        row.MeasuredSd = m.SdMs is { } sd ? Format.Number(sd / v.Factor, 1) : "–";
        row.MeasuredEs = m.EsMs is { } es ? Format.Number(es / v.Factor, 1) : "–";
        row.MeasuredInterval = m.SdLowMs is { } lo && m.SdHighMs is { } hi
            ? Loc.F("Spreads.Measured.Interval", Format.Number(lo / v.Factor, 1), Format.Number(hi / v.Factor, 1)) : "–";
        row.FewNote = m.Shots < 2 ? Loc.T("Spreads.Measured.OneShot")
            : m.Few ? Loc.F("Spreads.Measured.FewShots", Format.Number(m.Shots, 0)) : "";
        row.HasPrediction = false;
        (row.PredictedSd, row.PredictedEs, row.VerdictText, row.Note) = ("", "", "", "");
        row.Verdict = null;
    }

    /// <summary>The model side of a row, from its result.</summary>
    static void ShowPredicted(MeasuredRow row, UnitDef v)
    {
        if (row.Result is not { } r) return;
        var m = row.String.Spread;
        double? sd = r.VelocityStats?.Sd;
        double? es = MeasuredSpread.EsFor(r, m.Shots);
        var verdict = MeasuredSpread.Compare(sd, m);
        row.HasPrediction = true;
        row.PredictedSd = sd is { } p ? Format.Number(p / v.Factor, 1) : "–";
        row.PredictedEs = es is { } e ? Format.Number(e / v.Factor, 1) : "–";
        row.Verdict = verdict;
        row.VerdictText = verdict switch
        {
            SdVerdict.Inside => Loc.T("Spreads.Measured.Inside"),
            SdVerdict.MeasuredBigger => Loc.T("Spreads.Measured.MeasuredBigger"),
            SdVerdict.PredictedBigger => Loc.T("Spreads.Measured.PredictedBigger"),
            SdVerdict.NoPrediction => Loc.F("Spreads.TooFew", Format.Number(r.Ran, 0)),
            _ => "",
        };
        var notes = new List<string>();
        if (row.String.MassKg <= 0) notes.Add(Loc.T("Spreads.Measured.LoadCharge"));
        if (r.Ran < r.Samples) notes.Add(Loc.F("Spreads.Counts", Format.Number(r.Ran, 0), Format.Number(r.Refused, 0), Format.Number(r.OutOfRange, 0)));
        if (r.ChargeTooHigh > 0) notes.Add(Loc.F("Spreads.ChargeTooHighNote", Format.Number(r.ChargeTooHigh, 0)));
        row.Note = string.Join(" ", notes);
    }

    // ── the pick ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The user picked a string's range day: kept in string-days.json (a pick of "found by itself" takes the pick
    /// away). The predictions are cleared: a string's temperature changed.</summary>
    void Picked(MeasuredRow row)
    {
        if (_filling || row.DayPick is not { } choice || _book == null || _book.ReadOnly) return;
        if (_sheet.CurrentLoad() is not { } s || LoadLinks.For(s) is not { } link) return;
        var str = row.String;
        if (StringDays.PickOf(_book.Data, link, str.Sheet, str.TitleIndex, str.Charge, str.MassKg) == choice.Id) return;
        if (!_book.Change(f => StringDays.Pick(f, link, str.Sheet, str.TitleIndex, str.Charge, str.MassKg, choice.Id), out var problem))
            _sheet.SayProblem?.Invoke(Loc.T("Spreads.Measured.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; _sheet.SayProblem?.Invoke(n, null); }
        UiJobs.Post(Refresh);   // not inside the list's own selection change
    }

    // ── the comparison ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Stops the comparison going on (nothing is shown from it).</summary>
    [RelayCommand]
    public void Cancel() => _run?.Cancel();

    /// <summary>Predicts every string of 2 shots or more through GMP's engine on a background thread: one Monte Carlo for
    /// each different charge and powder temperature, with the sheet's spreads, samples and seed (a one-shot string has no
    /// SD to set a prediction beside, so none is run for it). The load is not changed. The result is
    /// dropped when the sheet was closed, the comparison cancelled, or the spreads or strings changed before it came.</summary>
    [RelayCommand]
    public async Task Compare()
    {
        if (Running || !_sheet.IsOpen) return;
        if (!_sheet.Commit()) return;
        Refresh();
        if (!CanCompare || _sheet.CurrentLoad() is not { } s) return;
        var snapshot = s.Doc.Snapshot();
        var settings = s.Settings;
        var spreads = _sheet.CurrentSpreads;
        var options = _sheet.CurrentOptions;
        var rows = Rows.Where(r => r.Comparable).ToList();
        var groups = rows.Select(r => (r.String.MassKg, r.TempC)).Distinct().ToList();
        int samples = MonteCarlo.ClampSamples(options.Samples), total = samples * groups.Count;
        var key = _key = KeyNow();
        _run?.Cancel();
        var cancel = _run = new CancellationTokenSource();
        var token = cancel.Token;
        Running = true;
        CanCompare = false;
        foreach (var r in Rows) r.CanPick = false;
        RunNote = "";
        Progress = 0;
        ProgressText = Loc.F("Spreads.Progress", Format.Number(0, 0), Format.Number(total, 0));
        IReadOnlyList<McResult>? results = null;
        try
        {
            results = await RunWork(() =>
            {
                var list = new List<McResult>();
                for (int g = 0; g < groups.Count; g++)
                {
                    int before = g * samples;
                    list.Add(MeasuredSpread.Predict(snapshot, settings, spreads, options, groups[g].MassKg, groups[g].TempC, done => UiJobs.Post(() =>
                    {
                        if (_run != cancel || !_sheet.IsOpen) return;
                        Progress = (double)(before + done) / total;
                        ProgressText = Loc.F("Spreads.Progress", Format.Number(before + done, 0), Format.Number(total, 0));
                    }), token));
                }
                return list;
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("comparing predicted and measured", e); }
        finally
        {
            if (_run == cancel) { _run = null; Running = false; ProgressText = ""; Progress = 0; }
        }
        // closed, cancelled, replaced or changed while it ran: nothing is written into the sheet
        if (cancel.IsCancellationRequested || !_sheet.IsOpen || _run != null || _key != key || KeyNow() != key)
        {
            if (_sheet.IsOpen && cancel.IsCancellationRequested && _key == key) { RunNote = Loc.T("Spreads.Measured.Cancelled"); _sheet.Say?.Invoke(RunNote); }
            if (_sheet.IsOpen) Refresh();
            return;
        }
        if (results == null || results.Count != groups.Count)
        {
            RunNote = Loc.T("Spreads.Measured.NoResult");
            _sheet.Say?.Invoke(RunNote);
            Refresh();
            return;
        }
        foreach (var r in Rows.Where(r => r.Comparable)) r.Result = results[groups.IndexOf((r.String.MassKg, r.TempC))];
        _shown = key;
        Refresh();
        int compared = Rows.Count(r => r.HasPrediction), inside = Rows.Count(r => r.Verdict == SdVerdict.Inside), bigger = Rows.Count(r => r.Verdict == SdVerdict.MeasuredBigger),
            smaller = Rows.Count(r => r.Verdict == SdVerdict.PredictedBigger);
        _sheet.Say?.Invoke(Loc.F("Spreads.Measured.Spoken", Format.Number(compared, 0), Format.Number(inside, 0), Format.Number(bigger, 0), Format.Number(smaller, 0)));
    }

    /// <summary>The key of what the section shows now (after <see cref="Fill"/>).</summary>
    RunKey KeyNow()
    {
        var o = _sheet.CurrentOptions;
        return new(_sheet.CurrentSpreads, o.Samples, o.Seed, o.CentreTempC,
            string.Join("|", Rows.Select(r => FormattableString.Invariant($"{r.String.SheetPosition}/{r.String.Charge}/{r.String.MassKg:R}/{r.TempC:R}/{r.String.Spread.Shots}"))));
    }
}
