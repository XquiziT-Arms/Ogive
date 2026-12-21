using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using SpreadStore = Ogive.Core.Store.Spreads;

namespace Ogive.Features.Downrange;

/// <summary>A finished vertical-spread run: Monte Carlo of the muzzle velocity and the heights it gives down range.</summary>
public sealed record DownrangeSpreadRun(McResult Mc, IReadOnlyList<VerticalSpreadRow> Rows);

/// <summary>One row of the vertical-spread table, as shown.</summary>
public sealed record DownrangeSpreadLine(string Range, string Sd, string Span, string SpanMil, string SpanMoa, string Spoken)
{
    public string[] Cells => [Range, Sd, Span, SpanMil, SpanMoa];
}

/// <summary>The vertical spread: the muzzle velocities of the Monte Carlo (the spreads set for the load on the Spreads
/// sheet, its samples and seed, centred on the same powder temperature as the trajectory), each flown at the trajectory's zero
/// angle through GMP's integrator. Spreads.json is only read here, never written.</summary>
public sealed partial class DownrangeViewModel
{
    CancellationTokenSource? _spreadRun;
    DownrangeSpreadRun? _spread;

    /// <summary>Runs the work on a background thread (tests run it in place).</summary>
    public Func<Func<DownrangeSpreadRun>, Task<DownrangeSpreadRun>> RunWork { get; set; } = work => Task.Run(work);

    [ObservableProperty] bool _canRunSpread;
    [ObservableProperty] bool _spreadRunning;
    [ObservableProperty] double _spreadProgress;
    [ObservableProperty] string _spreadProgressText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSpreadNote))] string _spreadNote = "";
    [ObservableProperty] string _spreadSetup = "";
    [ObservableProperty] bool _hasSpread;
    [ObservableProperty] string _spreadSummary = "";
    [ObservableProperty] IReadOnlyList<DownrangeSpreadLine> _spreadLines = [];
    [ObservableProperty] IReadOnlyList<string> _spreadHeaders = [];

    public bool HasSpreadNote => SpreadNote.Length > 0;
    /// <summary>The run shown (tests; null: none).</summary>
    public DownrangeSpreadRun? SpreadResult => _spread;

    void SpreadInit() { }

    void RelabelSpread()
    {
        SpreadHeaders =
        [
            Loc.F("Downrange.ColRange", RangeUnit), Loc.F("Downrange.ColSd", DropUnit), Loc.F("Downrange.ColSpan", DropUnit),
            Loc.T("Downrange.ColSpanMil"), Loc.T("Downrange.ColSpanMoa"),
        ];
        if (_spread != null) ShowSpread(_spread);
    }

    /// <summary>The load's spreads as the Spreads sheet keeps them (read only); null without any.</summary>
    LoadSpreads? ReadSpreads()
    {
        if (CurrentLoad() is not { } s || LoadLinks.For(s) is not { } link) return null;
        try
        {
            var f = SideStore.ReadOne(SpreadStore.Kind, Store().PathOf(SpreadStore.Name));
            return f == null ? null : SpreadStore.LoadOf(f, link);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    void SpreadStateChanged()
    {
        var rec = Result != null ? ReadSpreads() : null;
        bool varies = rec != null && SpreadStore.ToCore(rec).AnyVaries;
        SpreadSetup = CurrentLoad() is { } s && LoadLinks.For(s) == null ? Loc.T("Downrange.SpreadNeedsSave")
            : Result == null ? Loc.T("Downrange.SpreadNeedsTrajectory")
            : !varies ? Loc.T("Downrange.SpreadNeedsSpreads")
            : Loc.F("Downrange.SpreadSetup", Format.Number(rec!.Samples, 0));
        CanRunSpread = varies && Result != null && !SpreadRunning;
    }

    void ClearSpread()
    {
        _spreadRun?.Cancel();
        _spreadRun = null;
        _spread = null;
        SpreadRunning = false;
        SpreadProgress = 0;
        SpreadProgressText = SpreadNote = SpreadSummary = "";
        SpreadLines = [];
        HasSpread = false;
    }

    /// <summary>Stops the vertical-spread run going on (nothing is shown from it).</summary>
    [RelayCommand]
    public void CancelSpread() => _spreadRun?.Cancel();

    /// <summary>Runs the Monte Carlo of the muzzle velocity with the load's spreads, then flies every velocity that ran, on
    /// background threads. Nothing is written; the result is dropped when the sheet was closed, the trajectory changed or
    /// the run cancelled before it came.</summary>
    [RelayCommand]
    public async Task RunSpread()
    {
        if (SpreadRunning || !IsOpen) return;
        if (!Commit()) return;
        if (CurrentLoad() is not { } s || Result is not { } result || ReadSpreads() is not { } rec) return;
        var spreads = SpreadStore.ToCore(rec);
        if (!spreads.AnyVaries) return;
        var snapshot = s.Doc.Snapshot();
        var settings = s.Settings;
        var options = new McOptions(rec.Samples, rec.Seed, DayTemp);
        string key = _flownKey;
        _spreadRun?.Cancel();
        var cancel = _spreadRun = new CancellationTokenSource();
        var token = cancel.Token;
        SpreadRunning = true;
        CanRunSpread = false;
        SpreadNote = "";
        SpreadProgress = 0;
        int total = options.Samples * 2;
        void Report(int done) => UiJobs.Post(() =>
        {
            if (_spreadRun != cancel || !IsOpen) return;
            SpreadProgress = Math.Clamp((double)done / total, 0, 1);
            SpreadProgressText = Loc.F("Downrange.SpreadProgress", Format.Number(100.0 * SpreadProgress, 0));
        });
        Report(0);
        DownrangeSpreadRun? run = null;
        try
        {
            run = await RunWork(() =>
            {
                var mc = MonteCarlo.Run(snapshot, settings, spreads, options, Report, token);
                var v = Core.Downrange.RanVelocities(mc);
                var rows = Core.Downrange.Spread(result, v, token, n => Report(options.Samples + n * options.Samples / Math.Max(1, v.Length)));
                return new DownrangeSpreadRun(mc, rows);
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("running the downrange vertical spread", e); }
        finally
        {
            if (_spreadRun == cancel) { SpreadRunning = false; SpreadProgress = 0; SpreadProgressText = ""; }
        }
        if (cancel.IsCancellationRequested || !IsOpen || _spreadRun != cancel || key != _flownKey)
        {
            if (IsOpen && _spreadRun == cancel) { SpreadNote = Loc.T("Downrange.SpreadCancelled"); Say?.Invoke(SpreadNote); }
            SpreadStateChanged();
            return;
        }
        SpreadStateChanged();
        if (run == null || run.Rows.Count == 0)
        {
            SpreadNote = Loc.T("Downrange.SpreadNoResult");
            Say?.Invoke(SpreadNote);
            return;
        }
        _spread = run;
        ShowSpread(run);
        Say?.Invoke(SpreadSummary);
    }

    void ShowSpread(DownrangeSpreadRun run)
    {
        SpreadLines = run.Rows.Select(r =>
        {
            double span = r.P95M - r.P5M;
            string range = F(RangeDef.FromBase(r.RangeM), 0), sd = F(DropDef.FromBase(r.SdM), DropDecimals + 1), sp = F(DropDef.FromBase(span), DropDecimals + 1);
            double rad = r.RangeM > 0 ? Math.Atan2(span, r.RangeM) : 0;
            string mil = F(Grt.Engine.Exterior.Units.RadToMil(rad), 2), moa = F(Grt.Engine.Exterior.Units.RadToMoa(rad), 2);
            return new DownrangeSpreadLine(range, sd, sp, mil, moa, Loc.F("Downrange.SpreadSpoken", range, RangeUnit, sd, DropUnit, sp, mil, moa));
        }).ToList();
        HasSpread = SpreadLines.Count > 0;
        var vu = _units.Result(Quantity.Velocity);
        var stats = run.Mc.VelocityStats;
        string vsd = stats?.Sd is { } d ? Format.In(d, vu, 1) : Loc.T("Downrange.NoBcValue");
        SpreadSummary = Loc.F("Downrange.SpreadSummary", Format.Number(run.Mc.Ran, 0), Format.Number(run.Mc.Samples, 0), vsd, SpeedUnit);
        SpreadNote = run.Mc.Ran < run.Mc.Samples ? Loc.F("Downrange.SpreadLeftOut", Format.Number(run.Mc.Samples - run.Mc.Ran, 0)) : "";
    }
}
