using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;

namespace Ogive.Features.Canvas;

/// <summary>An input the sensitivity's pair can change.</summary>
public sealed record SenseInput(FieldDef Field)
{
    public string Name => Field.FullLabel;
    public override string ToString() => Name;
}

/// <summary>The sensitivity's second way of looking: two inputs changed together, each two steps down to two up, as a
/// small table of what that does to the result picked (pressure, velocity or barrel time). Every cell is one run of
/// GMP's engine (<see cref="Sensitivity.Pair"/>). It runs in the background, only while the sensitivity view shows
/// the pair; the newest request wins, and a late answer for another load, another result or another pair is
/// dropped.</summary>
public sealed partial class CanvasViewModel
{
    /// <summary>False: each input alone (the bars). True: two inputs together (the table).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SenseAlone))]
    bool _senseTogether;
    public bool SenseAlone => !SenseTogether;
    [RelayCommand] void SenseEachAlone() => SenseTogether = false;
    [RelayCommand] void SenseTwoTogether() => SenseTogether = true;
    partial void OnSenseTogetherChanged(bool value) => RefreshPair();

    public IReadOnlyList<SenseInput> SenseInputs { get; } = Sensitivity.Inputs.Select(f => new SenseInput(f)).ToList();
    [ObservableProperty] SenseInput? _senseA;
    [ObservableProperty] SenseInput? _senseB;
    partial void OnSenseAChanged(SenseInput? value) => RefreshPair();
    partial void OnSenseBChanged(SenseInput? value) => RefreshPair();

    [ObservableProperty] HeatGridModel _sensePairChart = HeatGridModel.Empty;
    [ObservableProperty] string _sensePairNote = "";
    [ObservableProperty] bool _hasSensePair;

    /// <summary>The background job behind the pair (awaited by the tests and the screenshots).</summary>
    public Task SensingPair { get; private set; } = Task.CompletedTask;
    SensePair? _pair;
    CancellationTokenSource? _pairCancel;
    long _pairRun;

    void RefreshPair()
    {
        SenseA ??= SenseInputs.First(i => i.Field == Fields.Charge);
        SenseB ??= SenseInputs.First(i => i.Field == Fields.SeatingDepth);
        if (!IsSense || !SenseTogether) { ++_pairRun; _pairCancel?.Cancel(); return; }   // a job no one will see stops
        long run = ++_pairRun;
        _pairCancel?.Cancel();
        if (_session is not { } s || _sim is not { HasNumbers: true } now)
        {
            _pair = null; ShowPair();
            return;
        }
        if (SenseA.Field == SenseB.Field)
        {
            _pair = null; ShowPair(Loc.T("Sense.PickTwoInputs"));
            return;
        }
        if (_pair is { } kept && ReferenceEquals(kept.Now, now) && kept.A == SenseA.Field && kept.B == SenseB.Field) { ShowPair(); return; }
        var cancel = _pairCancel = new CancellationTokenSource();
        var (a, b) = (SenseA.Field, SenseB.Field);
        var load = s.Doc.Snapshot();
        var settings = s.Settings;
        SensingPair = Task.Run(() =>
        {
            SensePair? result = null;
            try { result = Sensitivity.Pair(load, now, settings, a, b, cancel.Token); }
            catch (OperationCanceledException) { return; }
            catch (Exception x) when (x is not OutOfMemoryException) { System.Diagnostics.Trace.TraceError($"Ogive sensitivity pair failed: {x}"); }
            Post(() =>
            {
                // only the newest request lands, and only on the load and result it was asked for
                if (run != _pairRun || cancel.IsCancellationRequested || !ReferenceEquals(s, _session) || !ReferenceEquals(now, _sim)) return;
                _pair = result;
                ShowPair(result == null ? Loc.T("Sense.PairHasNoResult") : null);
            });
        });
    }

    void ShowPair(string? note = null)
    {
        if (_pair is not { } pair)
        {
            SensePairChart = HeatGridModel.Empty;
            HasSensePair = false;
            SensePairNote = note ?? "";
            return;
        }
        string Step(double f) => f == 0 ? "0" : Loc.F("Common.Percent", Format.Signed((f * 100).ToString("+0;-0;0", Loc.Culture)));
        string Percent(double fraction) => Loc.F("Common.Percent", Format.Signed((fraction * 100).ToString("+0.0;-0.0;0.0", Loc.Culture)));
        int n = pair.Steps.Count;
        var cells = new HeatCell[n * n];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
            {
                var change = pair.Change(i, j, SenseOf);
                var sim = pair.Cells[i, j];
                bool over = sim is { HasNumbers: true, Level: PressureLevel.Over };
                bool near = sim is { HasNumbers: true, Level: PressureLevel.Near };
                string text = change is { } c ? Percent(c) : "–";
                string spoken = Loc.F("Sense.PairSpoken", pair.A.FullLabel, Step(pair.Steps[i]), pair.B.FullLabel, Step(pair.Steps[j]), text)
                    + (over ? " " + Loc.T("Ladder.OverTheLimit") : near ? " " + Loc.T("Ladder.NearTheLimit") : "");
                cells[i * n + j] = new(change, text, over, near, spoken);
            }
        SensePairChart = new(pair.Steps.Select(Step).ToList(), pair.Steps.Select(Step).ToList(), cells, pair.A.FullLabel, pair.B.FullLabel);
        HasSensePair = true;
        SensePairNote = "";
    }
}
