using System.Collections.ObjectModel;
using System.Globalization;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using ExplorerStore = Ogive.Core.Store.Explorer;

namespace Ogive.Features.Explorer;

/// <summary>A barrel-time node to pick: GMP's node, its time for the load's barrel, and (with the load's own result) how
/// far the load is from it.</summary>
public sealed record SeekNodeChoice(double Number, string Name, string Text, ObtTool.NodeLevel Level, bool Nearest)
{
    public override string ToString() => Text;
}

/// <summary>The Goal seek region. The charge for a target muzzle velocity or peak pressure (GMP's
/// charge search) and the seating depth whose barrel time lands on a node GMP lists, each one run at a time on a
/// background thread through <see cref="GoalSeek"/>. The inputs are kept per load in explorer.json, one undo step each; no
/// result is kept. The load is never changed: a result opens as a new unsaved load.</summary>
public sealed partial class ExplorerViewModel
{
    readonly RunGate _seekGate = new();
    ChargeSeek? _charge;
    string _chargeStamp = "";
    SeatingSeek? _seating;
    string _seatingStamp = "";
    bool _quietNode, _nodesStale;
    string _storedTarget = "";

    /// <summary>Runs a search's work (tests run it at once, or hold it).</summary>
    public Func<Func<object>, Task<object>> SeekWork { get; set; } = work => Task.Run(work);
    /// <summary>The search's last work (tests).</summary>
    public ChargeSeek? ChargeResult => _charge;
    public SeatingSeek? SeatingResult => _seating;

    public ObservableCollection<SeekNodeChoice> SeekNodes { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanSeek))] bool _seeking;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SeekTargetUnit), nameof(SeekTargetName))] bool _seekByPressure;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SeekTargetBad), nameof(HasDraft))] string _seekTargetText = "";
    [ObservableProperty] double _seekProgress;
    [ObservableProperty] bool _seekIndeterminate;
    [ObservableProperty] string _seekProgressText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSeekNote))] string _seekNote = "";
    [ObservableProperty] SeekNodeChoice? _seekNodePick;
    [ObservableProperty] string _nodesNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNodeLevelNote))] string _nodeLevelNote = "";

    // the charge found
    [ObservableProperty] bool _hasChargeResult;
    [ObservableProperty] string _chargeHeader = "";
    [ObservableProperty] string _chargeOutcome = "";
    [ObservableProperty] bool _chargeHasNumbers;
    [ObservableProperty] string _chargeCharge = "";
    [ObservableProperty] string _chargeVelocity = "";
    [ObservableProperty] string _chargePressure = "";
    [ObservableProperty] string _chargeFill = "";
    [ObservableProperty] string _chargeSpoken = "";

    // the seating found
    [ObservableProperty] bool _hasSeatingResult;
    [ObservableProperty] string _seatingHeader = "";
    [ObservableProperty] string _seatingOutcome = "";
    [ObservableProperty] bool _seatingHasNumbers;
    [ObservableProperty] string _seatingDepth = "";
    [ObservableProperty] string _seatingOal = "";
    [ObservableProperty] string _seatingCharge = "";
    [ObservableProperty] string _seatingVelocity = "";
    [ObservableProperty] string _seatingPressure = "";
    [ObservableProperty] string _seatingLead = "";
    [ObservableProperty] string _seatingDeviation = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSeatingExcluded))] string _seatingExcluded = "";
    [ObservableProperty] string _seatingRange = "";
    [ObservableProperty] string _seatingSpoken = "";

    public bool HasSeekNote => SeekNote.Length > 0;
    public bool HasNodeLevelNote => NodeLevelNote.Length > 0;
    public bool HasSeatingExcluded => SeatingExcluded.Length > 0;
    public bool CanSeek => IsOpen && CurrentLoad() != null && !Busy;
    public bool SeekTargetBad => SeekTargetText.Trim().Length > 0 && ReadTarget(SeekTargetText, SeekByPressure) == null;
    public string SeekTargetUnit => SeekByPressure ? PressureUnit : SpeedUnit;
    public string SeekTargetName => Loc.T(SeekByPressure ? "Explorer.Seek.TargetPressure" : "Explorer.Seek.TargetVelocity");
    public string DepthUnit => Format.Label(DepthDef);
    UnitDef DepthDef => Format.UnitOf(Fields.SeatingDepth, _units);
    /// <summary>The seating search's grid: the shown depth's last digit (0.01 mm, 0.001 in).</summary>
    public string SeatingToleranceText => Loc.F("Explorer.Seek.SeatingTolerance",
        $"{Format.Number(Math.Pow(10, -DepthDef.Decimals), DepthDef.Decimals)} {DepthUnit}");

    void SeekInit()
    {
        Reloaded += SeekReloaded;
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IsOpen))
            {
                if (!IsOpen) SeekClosed();
                OnPropertyChanged(nameof(CanSeek));
            }
            else if (e.PropertyName == nameof(CanEdit)) OnPropertyChanged(nameof(CanSeek));
        };
    }

    partial void OnSeekingChanged(bool value) => BusyChanged();

    partial void OnSeekNodePickChanged(SeekNodeChoice? value)
    {
        if (_quietNode || value == null) return;
        if ((Current?.Seek?.Node ?? 0) == value.Number) { ShowNodeLevel(); return; }
        if (!Edit(r => (r.Seek ??= new ExplorerSeek()).Node = value.Number)) SeekReloaded();
    }

    /// <summary>The sheet closed: a typed target that reads is written (one undo step), one that does not is dropped (unlike a
    /// ceiling that does not read, which keeps the sheet open); a search
    /// going on is cancelled (its result dropped); nothing shown stays.</summary>
    void SeekClosed()
    {
        _seekGate.Stop();
        Seeking = false;
        if (SeekTargetText != _storedTarget && !CommitTarget()) SeekTargetText = _storedTarget;
        (SeekProgress, SeekProgressText, SeekNote) = (0, "", "");
        ClearCharge();
        ClearSeating();
    }

    // ── the inputs ───────────────────────────────────────────────────────────────────────────────────────────

    ExplorerSeek SeekNow => Current?.Seek ?? new ExplorerSeek();

    /// <summary>A typed target in its base unit (m/s, bar), read in the shown unit: above 0 and no more than the most kept.</summary>
    internal double? ReadTarget(string text, bool pressure)
    {
        if (!Format.TryParseShown(text, Loc.Culture, out double v) || !(v > 0)) return null;
        var unit = pressure ? PressureDef : _units.Result(Quantity.Velocity);
        double value = unit.ToBase(v);
        double most = pressure ? ExplorerStore.MaxCeilingBar : ExplorerSeeks.MaxVelocity;
        return double.IsFinite(value) && value > 0 && value <= most ? value : null;
    }

    string ShowTarget(double value, bool pressure)
    {
        if (!(value > 0)) return "";
        var unit = pressure ? PressureDef : _units.Result(Quantity.Velocity);
        return unit.FromBase(value).ToString("0.##", Loc.Culture);
    }

    /// <summary>Writes the target box when it was changed (one undo step). False when it does not read (it stays marked).</summary>
    public bool CommitTarget()
    {
        if (SeekTargetText == _storedTarget) return true;
        if (Busy || CurrentLoad() == null) { SeekTargetText = _storedTarget; return true; }
        string typed = SeekTargetText;
        bool pressure = SeekByPressure;
        double? value = typed.Trim().Length == 0 ? 0 : ReadTarget(typed, pressure);
        if (value is not { } v) return false;
        if (Edit(r =>
        {
            r.Seek ??= new ExplorerSeek();
            if (pressure) r.Seek.Pressure = v; else r.Seek.Velocity = v;
        })) return true;
        SeekTargetText = typed;
        return false;
    }

    [RelayCommand] public void SeekVelocity() => SetTargetKind(ExplorerSeek.ByVelocity);
    [RelayCommand] public void SeekPressure() => SetTargetKind(ExplorerSeek.ByPressure);

    void SetTargetKind(string kind)
    {
        if (SeekNow.Target == kind) return;
        if (!CommitTarget()) return;
        if (!Edit(r => (r.Seek ??= new ExplorerSeek()).Target = kind)) SeekReloaded();
    }

    /// <summary>The sheet filled again (opened, an input or the ceiling changed, Undo, Redo, units, language): the inputs
    /// from the record, the node list from the load, and a result of other inputs cleared.</summary>
    void SeekReloaded()
    {
        var seek = SeekNow;
        bool pressure = seek.Target == ExplorerSeek.ByPressure;
        string storedText = ShowTarget(pressure ? seek.Pressure : seek.Velocity, pressure);
        if (SeekByPressure != pressure) { SeekByPressure = pressure; SeekTargetText = storedText; }
        else if (_hardReload || SeekTargetText == _storedTarget || storedText != _storedTarget) SeekTargetText = storedText;
        _storedTarget = storedText;
        OnPropertyChanged(nameof(SeekTargetBad));
        OnPropertyChanged(nameof(HasDraft));
        foreach (var n in new[] { nameof(SeekTargetUnit), nameof(SeekTargetName), nameof(DepthUnit), nameof(SeatingToleranceText), nameof(CanSeek) })
            OnPropertyChanged(n);
        if (IsSeekTab) ShowNodes(); else _nodesStale = true;   // GMP's engine runs only for the tab that shows it
        var s = CurrentLoad();
        if (_charge != null && (s == null || ChargeStamp(s) != _chargeStamp)) ClearCharge(); else ShowCharge();
        if (_seating != null && (s == null || SeatingStamp(s) != _seatingStamp)) ClearSeating(); else ShowSeating();
    }

    void ShowNodes()
    {
        _nodesStale = false;
        var list = new List<SeekNodeChoice>();
        string note = "";
        if (CurrentLoad() is { } s)
        {
            var load = s.Doc.Snapshot();
            // the canvas's own run when it is up to date with the load; otherwise one plain run of GMP's engine
            var latest = s.UpToDate && s.Latest is { } l && Math.Abs(l.BarrelLengthM - GrtLoad.Parse(load).W.xe) < 1e-12 ? l : null;
            Simulation? run = latest;
            if (run == null)
            {
                // GMP's engine on a damaged input: the "no barrel time" state, never a sheet that fails to open
                try { run = Simulation.Run(load, s.Settings); }
                catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("showing the barrel-time nodes", e); }
            }
            if (run is { HasNumbers: true } sim)
            {
                var t = BarrelTiming.Of(sim);
                list.AddRange(t.Nodes.Select(n => new SeekNodeChoice(n.Node.Number, n.Name,
                    Loc.F(n.Nearest ? "Explorer.Seek.NodeNearest" : "Explorer.Seek.Node", n.Name, Lead(n.TimeMs), Format.Signed(n.Deviation)),
                    n.Level, n.Nearest)));
                note = t.ShotStartTooHigh ? Loc.T("Explorer.Seek.ShotStartNote")
                    : t.Nearest is { } near ? Loc.F("Explorer.Seek.LoadTiming", LeadFrom10(t.LeadMs), near.Name, Format.Signed(near.Deviation))
                    : Loc.F("Explorer.Seek.LoadTimingNoNode", LeadFrom10(t.LeadMs));
            }
            else
            {
                double barrel = GrtLoad.Parse(load).W.xe;
                list.AddRange(Obt.Nodes(barrel, 1, true).Where(n => n.Number >= ExplorerSeeks.FirstNode && n.Number <= 10)
                    .Select(n => new SeekNodeChoice(n.Number, n.Name, Loc.F("Explorer.Seek.NodePlain", n.Name, Lead(n.Time)), ObtTool.Level(n), false)));
                note = Loc.T("Explorer.Seek.NoTiming");
            }
            double stored = SeekNow.Node;
            if (stored > 0 && list.All(c => c.Number != stored) && GoalSeek.NodeOf(load, stored) is { } extra)
            {
                list.Add(new SeekNodeChoice(extra.Number, extra.Name, Loc.F("Explorer.Seek.NodePlain", extra.Name, Lead(extra.Time)), ObtTool.Level(extra), false));
                list.Sort((a, b) => a.Number.CompareTo(b.Number));
            }
        }
        NodesNote = note;
        _quietNode = true;
        try
        {
            if (!list.Select(c => c.Text).SequenceEqual(SeekNodes.Select(c => c.Text)))
            {
                SeekNodePick = null;
                SeekNodes.Clear();
                foreach (var c in list) SeekNodes.Add(c);
            }
            double want = SeekNow.Node;
            SeekNodePick = SeekNodes.FirstOrDefault(c => c.Number == want) ?? SeekNodes.FirstOrDefault(c => c.Nearest) ?? SeekNodes.FirstOrDefault();
        }
        finally { _quietNode = false; }
        ShowNodeLevel();
    }

    void ShowNodeLevel() => NodeLevelNote = SeekNodePick?.Level switch
    {
        ObtTool.NodeLevel.Unreliable => Loc.T("Explorer.Seek.NodeUnreliable"),
        ObtTool.NodeLevel.Doubtful => Loc.T("Explorer.Seek.NodeDoubtful"),
        _ => "",
    };

    /// <summary>A barrel time as GMP's barrel-time window shows it: four decimals, in ms.</summary>
    static string Lead(double ms) => $"{ms.ToString("0.0000", Loc.Culture)} ms";

    /// <summary>The load's lead time said with what it is measured from ("1.2758 ms from 10 % of peak pressure to the
    /// muzzle", the canvas's own words for it), so it is never read as the canvas's total barrel time from shot start.</summary>
    static string LeadFrom10(double ms) => Loc.F("Canvas.BarrelTimeSpan", ms.ToString("0.0000", Loc.Culture));

    string Inv(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    string ChargeStamp(LoadSession s)
    {
        var seek = SeekNow;
        bool pressure = seek.Target == ExplorerSeek.ByPressure;
        return Stamp(s, Ceiling(out _)) + "\n" + seek.Target + "\n" + Inv(pressure ? seek.Pressure : seek.Velocity);
    }

    string SeatingStamp(LoadSession s) =>
        Stamp(s, Ceiling(out _)) + "\n" + Inv(SeekNodePick?.Number ?? 0) + "\n" + DepthDef.Symbol;

    // ── running ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Stops the search going on (nothing is shown from it).</summary>
    [RelayCommand]
    public void CancelSeek() => _seekGate.Cancel();

    bool StartCheck(out LoadSession s)
    {
        s = null!;
        if (Busy || !IsOpen) return false;
        if (!Commit() || !CommitTarget()) return false;
        if (CurrentLoad() is not { } load) return false;
        s = load;
        if (PowderSynth.IsShotshell(s.Doc.Snapshot())) { Note(Loc.T("Explorer.Seek.Shotshell")); return false; }
        return true;
    }

    void Note(string text) { SeekNote = text; Say?.Invoke(text); }

    /// <summary>The search is over: false (and why, said) when its result must not be shown: the sheet closed, the search
    /// cancelled or replaced, or the load, the ceiling or an input changed while it ran.</summary>
    bool Finish(RunGate.Ticket ticket, Func<string> stamp)
    {
        bool owned = _seekGate.Owns(ticket);
        bool current = _seekGate.Current(ticket, IsOpen, CurrentLoad(), stamp);
        _seekGate.Done(ticket);
        if (owned) { Seeking = false; SeekProgress = 0; SeekProgressText = ""; }
        if (current) return true;
        if (IsOpen && owned) Note(Loc.T(ticket.Cancelled ? "Explorer.Seek.Cancelled" : "Explorer.Seek.Changed"));
        return false;
    }

    /// <summary>Finds the charge where the model reaches the target, under the ceiling, through GMP's charge search on a
    /// background thread. The load is not changed.</summary>
    [RelayCommand]
    public async Task FindCharge()
    {
        if (!StartCheck(out var s)) return;
        var seek = SeekNow;
        var kind = seek.Target == ExplorerSeek.ByPressure ? SeekTarget.Pressure : SeekTarget.Velocity;
        double target = kind == SeekTarget.Pressure ? seek.Pressure : seek.Velocity;
        if (!(target > 0)) { Note(Loc.T(kind == SeekTarget.Pressure ? "Explorer.Seek.NeedPressure" : "Explorer.Seek.NeedVelocity")); return; }
        double ceiling = Ceiling(out _);
        if (kind == SeekTarget.Velocity && !(ceiling > 0)) { Note(Loc.T("Explorer.NeedCeiling")); return; }
        var snapshot = s.Doc.Snapshot();
        var settings = s.Settings;
        string stamp = ChargeStamp(s);
        var ticket = _seekGate.Start(s, stamp);
        var token = ticket.Token;
        Seeking = true;
        SeekNote = "";
        SeekIndeterminate = true;
        SeekProgressText = Loc.T("Explorer.Seek.SearchingCharge");
        object? result = null;
        try { result = await SeekWork(() => GoalSeek.ChargeFor(snapshot, settings, kind, target, ceiling, token)); }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("seeking a charge", e); }
        if (!Finish(ticket, () => CurrentLoad() is { } now ? ChargeStamp(now) : "")) return;
        if (result is not ChargeSeek found || found.Outcome == SeekOutcome.Cancelled) { ClearCharge(); Note(Loc.T("Explorer.NoResult")); return; }
        _charge = found;
        _chargeStamp = stamp;
        ShowCharge();
        Say?.Invoke(ChargeSpoken);
    }

    /// <summary>Finds the seating depth whose barrel time lands on the node picked, inside GMP's seating limits and under
    /// the ceiling, on a background thread. The charge stays the load's; the load is not changed.</summary>
    [RelayCommand]
    public async Task FindSeating()
    {
        if (!StartCheck(out var s)) return;
        if (SeekNodePick is not { } node) { Note(Loc.T("Explorer.Seek.NeedNode")); return; }
        double ceiling = Ceiling(out _);
        if (!(ceiling > 0)) { Note(Loc.T("Explorer.NeedCeiling")); return; }
        var snapshot = s.Doc.Snapshot();
        var settings = s.Settings;
        var unit = DepthDef;
        string stamp = SeatingStamp(s);
        var ticket = _seekGate.Start(s, stamp);
        var token = ticket.Token;
        Seeking = true;
        SeekNote = "";
        SeekIndeterminate = false;
        SeekProgress = 0;
        SeekProgressText = Loc.T("Explorer.Seek.SearchingSeating");
        object? result = null;
        try
        {
            result = await SeekWork(() => GoalSeek.SeatingFor(snapshot, settings, node.Number, ceiling, unit, 0, (done, of) => UiJobs.Post(() =>
            {
                if (!_seekGate.Owns(ticket) || !IsOpen) return;
                SeekProgress = (double)done / Math.Max(1, of);
                SeekProgressText = Loc.F("Explorer.Seek.Progress", Format.Number(done, 0));
            }), token));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("seeking a seating depth", e); }
        if (!Finish(ticket, () => CurrentLoad() is { } now ? SeatingStamp(now) : "")) return;
        if (result is not SeatingSeek found || found.Outcome == SeekOutcome.Cancelled) { ClearSeating(); Note(Loc.T("Explorer.NoResult")); return; }
        _seating = found;
        _seatingStamp = stamp;
        ShowSeating();
        Say?.Invoke(SeatingSpoken);
    }

    // ── showing ──────────────────────────────────────────────────────────────────────────────────────────────

    string WithUnit(string number, UnitDef u) => $"{number} {Format.Label(u)}";
    string ShowPressure(double bar) => WithUnit(Format.Pressure(bar, _units), PressureDef);
    string ShowVelocity(double ms) => WithUnit(Format.Velocity(ms, _units), _units.Result(Quantity.Velocity));
    string ShowCharge(double kg) { var cu = Format.ChargeUnit(_units); return WithUnit(Format.In(kg, cu, FinderCsv.ChargeDecimals(cu)), cu); }
    string ShowDepth(double m) => WithUnit(Format.In(m, DepthDef), DepthDef);

    void ClearCharge()
    {
        _charge = null;
        HasChargeResult = ChargeHasNumbers = false;
        (ChargeHeader, ChargeOutcome, ChargeCharge, ChargeVelocity, ChargePressure, ChargeFill, ChargeSpoken) = ("", "", "", "", "", "", "");
    }

    void ClearSeating()
    {
        _seating = null;
        HasSeatingResult = SeatingHasNumbers = false;
        (SeatingHeader, SeatingOutcome, SeatingDepth, SeatingOal, SeatingCharge, SeatingVelocity, SeatingPressure) = ("", "", "", "", "", "", "");
        (SeatingLead, SeatingDeviation, SeatingExcluded, SeatingRange, SeatingSpoken) = ("", "", "", "", "");
    }

    /// <summary>The pressure ceiling a result was found under, and where it comes from.</summary>
    string CeilingUsed(double bar) => bar > 0
        ? Loc.F("Explorer.Seek.CeilingUsed", ShowPressure(bar), CeilingSourcePlain)
        : Loc.T("Explorer.Seek.NoCeilingUsed");

    void ShowCharge()
    {
        if (_charge is not { } r) return;
        HasChargeResult = true;
        bool pressure = r.Kind == SeekTarget.Pressure;
        string target = pressure ? ShowPressure(r.Target) : ShowVelocity(r.Target);
        ChargeHeader = Loc.F(pressure ? "Explorer.Seek.ChargeForPressure" : "Explorer.Seek.ChargeForVelocity", target);
        var b = r.Hit.Row;
        string reached = r.HasNumbers ? pressure ? ShowPressure(b.PressureBar) : ShowVelocity(b.VelocityMs) : "";
        string outcome = r.Outcome switch
        {
            SeekOutcome.Reached => Loc.F(pressure ? "Explorer.Seek.PressureReached" : "Explorer.Seek.ChargeReached", target),   // a pressure is never passed
            SeekOutcome.NotInCase => Loc.F("Explorer.Seek.ChargeNotInCase", reached),
            SeekOutcome.CeilingFirst when pressure => Loc.F("Explorer.Seek.PressureAboveCeiling", ShowPressure(r.CeilingBar)),
            SeekOutcome.CeilingFirst => Loc.F("Explorer.Seek.CeilingFirst", ShowPressure(r.CeilingBar), reached),
            SeekOutcome.AtSmallest => Loc.T("Explorer.Seek.AtSmallest"),
            _ => Loc.T("Explorer.Seek.Refused"),
        };
        // a charge over a full case (GMP runs it up to a load ratio of 1.2) is said to be compressed, with its fill as shown
        if (r.Compressed) outcome += " " + Loc.F("Explorer.Seek.Compressed", $"{Format.Percent(b.LoadRatio, 1)} %");
        ChargeOutcome = $"{outcome} {CeilingUsed(r.CeilingBar)}";
        ChargeHasNumbers = r.HasNumbers;
        string none = Loc.T("Explorer.None");
        ChargeCharge = r.HasNumbers ? ShowCharge(r.Hit.ChargeKg) : none;
        ChargeVelocity = r.HasNumbers ? ShowVelocity(b.VelocityMs) : none;
        ChargePressure = r.HasNumbers ? ShowPressure(b.PressureBar) : none;
        ChargeFill = r.HasNumbers ? $"{Format.Percent(b.LoadRatio, 1)} %" : none;
        ChargeSpoken = r.HasNumbers
            ? Loc.F("Explorer.Seek.ChargeSpoken", ChargeHeader, ChargeCharge, ChargeVelocity, ChargePressure, ChargeFill, outcome)
            : $"{ChargeHeader}. {outcome}";
    }

    void ShowSeating()
    {
        if (_seating is not { } r) return;
        HasSeatingResult = true;
        SeatingHeader = Loc.F("Explorer.Seek.SeatingFor", r.NodeName.Length > 0 ? r.NodeName : "#" + r.Node.ToString(CultureInfo.InvariantCulture),
            double.IsFinite(r.NodeTimeMs) ? Lead(r.NodeTimeMs) : Loc.T("Explorer.None"));
        string outcome = r.Outcome switch
        {
            SeekOutcome.Reached => Loc.T("Explorer.Seek.SeatingReached"),
            SeekOutcome.OutOfRange when r.Toward == SeekSide.Shallower => Loc.F("Explorer.Seek.NeedsShallower", ShowDepth(r.LowM)),
            SeekOutcome.OutOfRange when r.Toward == SeekSide.Deeper => Loc.F("Explorer.Seek.NeedsDeeper", ShowDepth(r.HighM)),
            SeekOutcome.OutOfRange => Loc.T("Explorer.Seek.NodeNotReached"),
            SeekOutcome.CeilingFirst when r.HasNumbers => Loc.T("Explorer.Seek.NodePastCeiling"),
            SeekOutcome.CeilingFirst => Loc.T("Explorer.Seek.NothingUnderCeiling"),
            SeekOutcome.ShotStart => Loc.T("Explorer.Seek.ShotStart"),
            _ => Loc.T("Explorer.Seek.Refused"),
        };
        SeatingOutcome = $"{outcome} {CeilingUsed(Ceiling(out _))}";
        SeatingHasNumbers = r.HasNumbers;
        string none = Loc.T("Explorer.None");
        var b = r.Row;
        SeatingDepth = r.HasNumbers ? ShowDepth(r.SeatingM) : none;
        SeatingOal = r.HasNumbers && r.OalM > 0 ? ShowDepth(r.OalM) : none;
        SeatingCharge = r.HasNumbers ? ShowCharge(b.ChargeKg) : none;
        SeatingVelocity = r.HasNumbers ? ShowVelocity(b.VelocityMs) : none;
        SeatingPressure = r.HasNumbers ? ShowPressure(b.PressureBar) : none;
        SeatingLead = r.HasNumbers ? Lead(r.LeadMs) : none;
        SeatingDeviation = r.HasNumbers ? Format.Signed((r.Deviation * 100).ToString("+0.00;-0.00;+0.00", Loc.Culture) + "%") : none;
        SeatingExcluded = r.Excluded > 0 ? Loc.F("Explorer.Seek.Excluded", Format.Number(r.Excluded, 0), Format.Number(r.Runs, 0)) : "";
        SeatingRange = r.HighM > r.LowM ? Loc.F("Explorer.Seek.Range", ShowDepth(r.LowM), ShowDepth(r.HighM)) : "";
        SeatingSpoken = r.HasNumbers
            ? Loc.F("Explorer.Seek.SeatingSpoken", SeatingHeader, SeatingDepth, SeatingOal, LeadFrom10(r.LeadMs), SeatingDeviation, SeatingPressure, outcome)
            : $"{SeatingHeader}. {outcome}";
    }

    // ── opening a result ─────────────────────────────────────────────────────────────────────────────────────

    string PowderName(LoadSession s) => LoadLinks.IdentityOf(s).Powder is { Length: > 0 } p ? p : Loc.T("Explorer.Unsaved");

    /// <summary>The charge found as a new unsaved load (the open load is not changed).</summary>
    [RelayCommand]
    public void OpenCharge()
    {
        if (_charge is not { HasNumbers: true } r || CurrentLoad() is not { } s) return;
        if (ChargeStamp(s) != _chargeStamp) { ClearCharge(); Note(Loc.T("Explorer.Seek.Changed")); return; }
        LoadDocument doc;
        try { doc = GoalSeek.NewLoad(s.Doc.Snapshot(), chargeKg: r.Hit.ChargeKg); }
        catch (Exception e) when (e is not OutOfMemoryException) { SayProblem?.Invoke(Loc.T("Explorer.Seek.CouldntOpen"), e); return; }
        OpenLoad?.Invoke(doc, PowderName(s));
    }

    /// <summary>The seating found as a new unsaved load (the open load is not changed).</summary>
    [RelayCommand]
    public void OpenSeating()
    {
        if (_seating is not { HasNumbers: true } r || CurrentLoad() is not { } s) return;
        if (SeatingStamp(s) != _seatingStamp) { ClearSeating(); Note(Loc.T("Explorer.Seek.Changed")); return; }
        LoadDocument doc;
        try { doc = GoalSeek.NewLoad(s.Doc.Snapshot(), seatingM: r.SeatingM); }
        catch (Exception e) when (e is not OutOfMemoryException) { SayProblem?.Invoke(Loc.T("Explorer.Seek.CouldntOpen"), e); return; }
        OpenLoad?.Invoke(doc, PowderName(s));
    }
}
