using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using UnitQuantity = Grt.Core.Quantity;

namespace Ogive.Features.Spreads;

/// <summary>One bar of the budget: an input, its share of the full run's variance and what goes with it, as shown.</summary>
public sealed partial class BudgetLine(McInput input) : ObservableObject
{
    public McInput Input { get; } = input;
    [ObservableProperty] string _title = "";
    [ObservableProperty] string _sdText = "";
    /// <summary>The bar: the share of the whole (0 to 1; a share past 1 fills it).</summary>
    [ObservableProperty] double _bar;
    [ObservableProperty] string _shareText = "";
    [ObservableProperty] string _aloneText = "";
    [ObservableProperty] string _slopeText = "";
    [ObservableProperty] string _whatIfText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNote))] string _note = "";
    public bool HasNote => Note.Length > 0;
    /// <summary>What a screen reader says for the row.</summary>
    [ObservableProperty] string _spoken = "";
}

/// <summary>Which quantity's spread the budget shares out on screen.</summary>
public sealed partial class BudgetChoice(BudgetQuantity quantity, string key) : ObservableObject
{
    public BudgetQuantity Quantity { get; } = quantity;
    public string Title => Loc.T(key);
    [ObservableProperty] bool _on;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>The Spreads sheet's Budget region. Which spread costs the most velocity SD and pressure
/// spread: for each input with a spread, a run with only that spread on (the same seed, so the same draws) gives its
/// share of the full run's variance and the SD it alone gives; GMP's slope at the load cross-checks it; and a what-if
/// runs the full spreads again with that one halved (recomputed, never extrapolated). Shares are shown as they come
/// out, never scaled to 100 %: when the full run is far from the inputs added up sample by sample the sheet says they
/// work together; when only the sum is far, it says the draws lined up by chance. Nothing is written
/// to the load or to spreads.json; a late result never writes into a closed sheet or over a newer result.</summary>
public sealed partial class BudgetViewModel : ObservableObject
{
    readonly SpreadsViewModel _sheet;
    CancellationTokenSource? _run;
    BudgetResult? _budget;

    public BudgetViewModel(SpreadsViewModel sheet)
    {
        _sheet = sheet;
        Choices[0].On = true;
        sheet.ResultChanged += OnResultChanged;
        sheet.Reloaded += () => { Show(); Plan(); };
        sheet.PropertyChanged += OnSheetChanged;
    }

    /// <summary>Runs the budget's work (tests and the shots tool run it inline or hold it).</summary>
    public Func<Func<BudgetResult>, Task<BudgetResult>> RunWork { get; set; } = work => Task.Run(work);

    public ObservableCollection<BudgetLine> Lines { get; } = [];
    public IReadOnlyList<BudgetChoice> Choices { get; } =
        [new(BudgetQuantity.Velocity, "Spreads.Budget.VelocitySd"), new(BudgetQuantity.Pressure, "Spreads.Budget.PressureSd")];

    [ObservableProperty] BudgetQuantity _quantity = BudgetQuantity.Velocity;
    [ObservableProperty] bool _running;
    [ObservableProperty] bool _canRun;
    [ObservableProperty] double _progress;
    [ObservableProperty] string _progressText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRunNote))] string _runNote = "";
    [ObservableProperty] string _planText = "";
    [ObservableProperty] bool _hasBudget;
    [ObservableProperty] string _header = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSumText))] string _sumText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasInteractNote))] string _interactNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasBudgetNote))] string _budgetNote = "";
    /// <summary>The full run's lost samples and the common samples the shares are over (said when not all of them).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSamplesNote))] string _samplesNote = "";

    public bool HasRunNote => RunNote.Length > 0;
    public bool HasSumText => SumText.Length > 0;
    public bool HasInteractNote => InteractNote.Length > 0;
    public bool HasBudgetNote => BudgetNote.Length > 0;
    public bool HasSamplesNote => SamplesNote.Length > 0;

    /// <summary>The budget shown (null: none); in GMP's base units.</summary>
    public BudgetResult? Result => _budget;

    /// <summary>The sheet's Run and spread boxes are locked while the budget runs (S5).</summary>
    partial void OnRunningChanged(bool value) => _sheet.BusyChanged();

    partial void OnQuantityChanged(BudgetQuantity value)
    {
        foreach (var c in Choices) c.On = c.Quantity == value;
        Show();
    }

    [RelayCommand]
    public void ChooseQuantity(BudgetChoice choice) => Quantity = choice.Quantity;

    /// <summary>Stops the budget going on (nothing is shown from it).</summary>
    [RelayCommand]
    public void Cancel() => _run?.Cancel();

    /// <summary>Works out the budget for the sheet's result, on background threads through GMP's engine. The result is
    /// dropped when the sheet closed, the run was cancelled, or the result it belongs to changed before it came.</summary>
    [RelayCommand]
    public async Task Run()
    {
        if (Running || !_sheet.IsOpen || _sheet.Result is not { } full || _sheet.CurrentLoad() is not { } s) return;
        var spreads = _sheet.CurrentSpreads;
        var options = _sheet.CurrentOptions;
        if (!spreads.AnyVaries || !ToleranceBudget.Matches(full, spreads, options)) return;
        var snapshot = s.Doc.Snapshot();
        var settings = s.Settings;
        _run?.Cancel();
        var cancel = _run = new CancellationTokenSource();
        var token = cancel.Token;
        Running = true;
        CanRun = false;
        RunNote = "";
        Progress = 0;
        int total = ToleranceBudget.RunsFor(spreads, true) * full.Samples;
        ProgressText = Loc.F("Spreads.Progress", Format.Number(0, 0), Format.Number(total, 0));
        BudgetResult? result = null;
        try
        {
            result = await RunWork(() => ToleranceBudget.Run(snapshot, settings, spreads, options, full, (done, all) => UiJobs.Post(() =>
            {
                if (_run != cancel || !_sheet.IsOpen) return;
                Progress = (double)done / all;
                ProgressText = Loc.F("Spreads.Progress", Format.Number(done, 0), Format.Number(all, 0));
            }), token));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("working out the tolerance budget", e); }
        finally
        {
            if (_run == cancel) { Running = false; ProgressText = ""; Progress = 0; Plan(); }
        }
        // closed, cancelled, replaced, or the result it belongs to changed while it ran: nothing is written into the sheet
        if (cancel.IsCancellationRequested || !_sheet.IsOpen || _run != cancel || _sheet.Result != full)
        {
            if (_sheet.IsOpen && _run == cancel && _sheet.Result == full) { RunNote = Loc.T("Spreads.Cancelled"); _sheet.Say?.Invoke(RunNote); }
            return;
        }
        if (result == null) { RunNote = Loc.T("Spreads.NoResult"); _sheet.Say?.Invoke(RunNote); return; }
        _budget = result;
        Show();
        _sheet.Say?.Invoke(Lines.Count > 0 && Lines[0].ShareText.Length > 0
            ? Loc.F("Spreads.Budget.Spoken", Lines[0].Title, Lines[0].ShareText)
            : BudgetNote);
    }

    void OnResultChanged()
    {
        // a new result, or none: the budget belonged to the old one
        _run?.Cancel();
        _run = null;
        Running = false;
        Progress = 0;
        ProgressText = "";
        RunNote = "";
        _budget = null;
        Show();
        Plan();
        _sheet.BudgetShownChanged();
    }

    void OnSheetChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SpreadsViewModel.IsOpen) && !_sheet.IsOpen)
        {
            _run?.Cancel();
            _run = null;
            Running = false;
            Progress = 0;
            ProgressText = "";
            RunNote = "";
        }
        else if (e.PropertyName == nameof(SpreadsViewModel.Running)) Plan();
    }

    /// <summary>What a run would do, and whether it can be made now.</summary>
    void Plan()
    {
        foreach (var c in Choices) c.Relocalize();
        var spreads = _sheet.CurrentSpreads;
        bool ready = _sheet.IsOpen && _sheet.Result is { } r && ToleranceBudget.Matches(r, spreads, _sheet.CurrentOptions);
        CanRun = ready && spreads.AnyVaries && !Running && !_sheet.Running;
        PlanText = !ready ? ""
            : !spreads.AnyVaries ? Loc.T("Spreads.Budget.NoneVaries")
            : Loc.F("Spreads.Budget.Plan", Format.Number(ToleranceBudget.RunsFor(spreads, true), 0), Format.Number(_sheet.Result!.Samples, 0));
    }

    /// <summary>Shows the budget in the sheet's units and language, the chosen quantity's shares biggest first.</summary>
    void Show()
    {
        Lines.Clear();
        if (_budget is not { } b)
        {
            HasBudget = false;
            (Header, SumText, InteractNote, BudgetNote, SamplesNote) = ("", "", "", "", "");
            return;
        }
        HasBudget = true;
        var q = Quantity;
        var units = _sheet.UnitsNow;
        var unit = units.Result(q == BudgetQuantity.Velocity ? UnitQuantity.Velocity : UnitQuantity.Pressure);
        int decimals = q == BudgetQuantity.Velocity ? 1 : 0;
        string Spread(double sd) => $"{Format.Number(sd / unit.Factor, decimals)} {Format.Label(unit)}";
        Header = Loc.F("Spreads.ResultHeader", Format.Number(b.Options.Samples, 0), b.Options.Seed.ToString(Loc.Culture));
        BudgetNote = b.Rows.Count == 0 ? Loc.T("Spreads.Budget.NoneVaries")
            : !b.HasFull(q) ? Loc.T(b.Full.Stat(q) == null ? "Spreads.Budget.FullTooFew" : "Spreads.Budget.NoFullSpread")
            : "";
        // no total when a row cannot tell its share: said, not hidden (N10)
        SumText = b.ShareSum(q) is { } sum ? Loc.F("Spreads.Budget.Sum", Percent(sum))
            : b.HasFull(q) && b.Rows.Count > 0 ? Loc.T("Spreads.Budget.NoSum") : "";
        // judged against the one-at-a-time runs added up sample by sample, not against 100 % (S4)
        InteractNote = b.Interacts(q) ? Loc.T("Spreads.Budget.Interact") : b.Chance(q) ? Loc.T("Spreads.Budget.Chance") : "";
        var samples = new List<string>();
        if (b.Full.Lost > 0) samples.Add(Loc.F("Spreads.Budget.FullLost", Format.Number(b.Full.Lost, 0), Format.Number(b.Full.Samples, 0)));
        if (b.Rows.Count > 1 && b.Common.Count < b.Common.Samples)
            samples.Add(Loc.F("Spreads.Budget.Common", Format.Number(b.Common.Count, 0), Format.Number(b.Common.Samples, 0)));
        SamplesNote = b.Rows.Count == 0 ? "" : string.Join(" ", samples);
        string now = b.Full.Sd(q) is { } f ? Spread(f) : "";
        foreach (var row in b.Sorted(q))
        {
            var inputUnit = Format.UnitOf(MonteCarlo.Field(row.Input), units);
            string Sd(double sd, string? differFrom = null) => $"{ShowSd(sd / inputUnit.Factor, differFrom)} {Format.Label(inputUnit)}";
            string yours = ShowSd(row.Sd / inputUnit.Factor);
            var line = new BudgetLine(row.Input) { Title = Loc.T("Spreads.Input." + row.Input), SdText = Loc.F("Spreads.Budget.YourSd", Sd(row.Sd)) };
            var share = b.Share(row, q);
            line.Bar = share is { } sh ? Math.Clamp(sh, 0, 1) : 0;
            line.ShareText = share is { } s2 ? Percent(s2) : "";
            line.AloneText = row.AloneSd(q) is { } alone ? Loc.F("Spreads.Budget.Alone", Spread(alone)) : Loc.T("Spreads.Budget.AloneTooFew");
            line.SlopeText = b.SlopeShare(row, q) is { } slope && row.Slope is { } sl
                ? Loc.F("Spreads.Budget.Slope", Percent(slope), Spread(sl.SdFor(q, row.Sd)))
                : Loc.T("Spreads.Budget.NoSlope");
            line.WhatIfText = row.WhatIf.Sd(q) is { } w && now.Length > 0
                ? Loc.F(q == BudgetQuantity.Velocity ? "Spreads.Budget.WhatIfVelocity" : "Spreads.Budget.WhatIfPressure", Sd(row.WhatIfSd, yours), Spread(w), now)
                : Loc.F("Spreads.Budget.WhatIfTooFew", Sd(row.WhatIfSd, yours));
            line.Note = row.Alone.Lost > 0 ? Loc.F("Spreads.Budget.Lost", Format.Number(row.Alone.Lost, 0), Format.Number(row.Alone.Samples, 0)) : "";
            line.Spoken = string.Join(", ", new[] { line.Title, line.ShareText, line.AloneText }.Where(t => t.Length > 0));
            Lines.Add(line);
        }
    }

    /// <summary>Shows a budget made elsewhere (tests: a hand-built one).</summary>
    internal void Show(BudgetResult budget)
    {
        _budget = budget;
        Show();
    }

    /// <summary>An SD in the input's unit: up to 4 decimals, more when that would show 0 or the same text as
    /// <paramref name="differFrom"/> (the halved SD of a tiny one must not read as the SD itself, N12).</summary>
    internal static string ShowSd(double value, string? differFrom = null)
    {
        string text = value.ToString("0.####", Loc.Culture);
        for (int d = 5; d <= 12 && value != 0 && (text == differFrom || !text.Any(c => c is >= '1' and <= '9')); d++)
            text = value.ToString("0." + new string('#', d), Loc.Culture);
        return text;
    }

    /// <summary>A share in percent: whole numbers from 10 %, one decimal under it.</summary>
    static string Percent(double fraction) => Loc.F("Common.Percent", Format.Percent(fraction, fraction >= 0.095 ? 0 : 1));
}
