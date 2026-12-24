using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;

namespace Ogive.Features.Trust;

/// <summary>A reason's words, in the language and units in use. They say how far the estimate is
/// backed by the user's own shots; they never grade a load, and model numbers are model estimates.</summary>
public static class TrustWords
{
    static string Charge(double kg, UnitSet u) => Format.Charge(kg, u) + " " + Format.Label(Format.ChargeUnit(u));
    static string Speed(double ms, UnitSet u) => Format.Velocity(ms, u) + " " + Format.Label(u.Result(Quantity.Velocity));
    static string Share(double f, int digits = 1) => Format.Percent(f, digits) + " %";

    public static string Title(TrustReason r) => Loc.T($"Trust.{r.Kind}.Title");

    public static string Why(TrustReason r, UnitSet u)
    {
        string key = $"Trust.{r.Kind}.{r.Case}";
        string N(int n) => n.ToString("N0", Loc.Culture);
        return r.Kind switch
        {
            TrustKind.Shots => r.Case == "Some" ? Loc.F(key, N(r.Count), N(r.Count2)) : Loc.T(key),
            TrustKind.Distance => Loc.F(key, Charge(r.A, u), Charge(r.B, u), Share(r.C)),
            TrustKind.Agree => r.Case == "NoNumbers" ? Loc.F(key, Charge(r.A, u))
                : Loc.F(key, Charge(r.A, u), Speed(r.B, u), Share(r.C, 2), Share(TrustCheck.CloseShare)),
            TrustKind.Compressed or TrustKind.Unburnt or TrustKind.Burnout => Loc.F(key, Share(r.A, 0)),
            _ => Loc.T(key),
        };
    }

    public static string Tone(TrustTone t) => t switch { TrustTone.Backs => "ok", TrustTone.Weakens => "warn", _ => "muted" };
    public static string Icon(TrustTone t) => t switch { TrustTone.Backs => "check", TrustTone.Weakens => "alert", _ => "info" };
    public static string ToneText(TrustTone t) => Loc.T("Trust.Tone." + t);
    public static string LinkText(TrustLink l) => l switch
    {
        TrustLink.LessonFill => Loc.F("Trust.Go.Lesson", Loc.T("Lessons.fill.Title")),
        TrustLink.LessonBurnout => Loc.F("Trust.Go.Lesson", Loc.T("Lessons.burnout.Title")),
        TrustLink.None => "",
        _ => Loc.T("Trust.Go." + l),
    };

    public static string LevelText(TrustLevel l) => l == TrustLevel.None ? "" : Loc.T("Trust.Level." + l);
    public static string ChipText(TrustLevel l) => l == TrustLevel.None ? "" : Loc.T("Trust.Chip." + l);
    public static string LevelTone(TrustLevel l) => l switch { TrustLevel.Backed => "ok", TrustLevel.Partly => "warn", _ => "muted" };
    public static string LevelIcon(TrustLevel l) => l switch { TrustLevel.Backed => "check", TrustLevel.Partly => "alert", _ => "info" };

    /// <summary>(10): the Canvas's caution beside the pressure badge when the rifle runs well ahead of the
    /// model ("" when it does not).</summary>
    public static string Ahead(TrustReport r, UnitSet u) =>
        r.RifleAhead ? Loc.F("Canvas.Ahead.Gap", Speed(r.AheadMs, u), Share(r.AheadShareOf)) : "";

    public static string Summary(TrustReport r) => r.Level switch
    {
        TrustLevel.Backed => Loc.T("Trust.Summary.Backed"),
        TrustLevel.Partly => Loc.F("Trust.Summary.Partly", r.Weakening.ToString("N0", Loc.Culture)),
        TrustLevel.NotYet => Loc.T("Trust.Summary.NotYet"),
        _ => "",
    };
}

/// <summary>One reason on the sheet.</summary>
public sealed partial class TrustItem(TrustReason reason, TrustViewModel owner) : ObservableObject
{
    public TrustReason Reason { get; } = reason;
    public string Title => TrustWords.Title(Reason);
    public string Why => TrustWords.Why(Reason, owner.Units);
    public string Tone => TrustWords.Tone(Reason.Tone);
    public string Icon => TrustWords.Icon(Reason.Tone);
    public string ToneText => TrustWords.ToneText(Reason.Tone);
    public bool HasLink => Reason.Link != TrustLink.None;
    public string LinkText => TrustWords.LinkText(Reason.Link);
    public string LinkName => Loc.F("Trust.GoName", LinkText, Title);
    [RelayCommand] void Go() => owner.Go(this);
}

/// <summary>The trust badge of the canvas's result and its sheet. After every run of the open load
/// the badge is worked out again (<see cref="TrustCheck"/>, off the UI thread: GMP's Chrono vs Sim runs each measured
/// charge); a late answer for an older run or another load is dropped. The load is only read and nothing is written: no
/// side file, no mark. The badge never hides or changes a result.</summary>
public sealed partial class TrustViewModel : ObservableObject
{
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    public Func<Bnp1PowderStore?> Store { get; set; } = () => null;
    public Func<UserDb?> User { get; set; } = () => null;
    /// <summary>Runs the check (off the UI thread in the app; inline in tests).</summary>
    public Func<Func<TrustReport>, Task<TrustReport>> Work { get; set; } = work => Task.Run(work);
    /// <summary>Follows a reason's link (the shell; the sheet is closed first).</summary>
    public Action<TrustLink>? Follow { get; set; }

    readonly RunGate _gate = new();
    object? _reportLoad;

    public UnitSet Units { get; private set; } = UnitSet.Metric;
    public TrustReport Report { get; private set; } = TrustReport.Empty;
    public ObservableCollection<TrustItem> Items { get; } = [];
    /// <summary>The last check's work (tests await it).</summary>
    public Task Working { get; private set; } = Task.CompletedTask;

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] string _loadTitle = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasBadge), nameof(BadgeText), nameof(ChipText), nameof(BadgeTone), nameof(BadgeIcon), nameof(ChipSpoken), nameof(Summary))]
    TrustLevel _level;
    [ObservableProperty] string _status = "";

    public bool HasBadge => Level != TrustLevel.None;
    public string BadgeText => TrustWords.LevelText(Level);
    public string ChipText => TrustWords.ChipText(Level);
    public string ChipSpoken => HasBadge ? Loc.F("Trust.ChipSpoken", BadgeText) : "";
    public string BadgeTone => TrustWords.LevelTone(Level);
    public string BadgeIcon => TrustWords.LevelIcon(Level);
    public string Summary => TrustWords.Summary(Report);
    /// <summary>(10): the rifle runs well ahead of the model at these charges (the Canvas says so beside
    /// the pressure badge, with <see cref="AheadText"/> and a way to Powder calibration).</summary>
    public bool HasAhead => Report.RifleAhead;
    public string AheadText => TrustWords.Ahead(Report, Units);
    public bool HasItems => Items.Count > 0;

    /// <summary>Works the badge out again for the open load after a run of it (<paramref name="sim"/>; the load's latest
    /// when null). Reads only.</summary>
    public void Refresh(Simulation? sim = null)
    {
        var s = CurrentLoad();
        var run = sim ?? s?.Latest;
        if (s == null || run == null)
        {
            _gate.Stop();
            Show(TrustReport.Empty, s);
            return;
        }
        var snapshot = s.Doc.Snapshot();
        var settings = s.Settings;
        var calibration = TrustCheck.CalibrationOf(s.Doc, run.Bnp1, Store(), User());
        var ticket = _gate.Start(s, RunGate.StampOf(snapshot));
        Working = Finish(s, ticket, Work(() => TrustCheck.Run(snapshot, run, settings, calibration, ticket.Token)));
    }

    async Task Finish(LoadSession s, RunGate.Ticket ticket, Task<TrustReport> work)
    {
        TrustReport report;
        try { report = await work; }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            bool mine = _gate.Current(ticket, true, CurrentLoad(), () => RunGate.StampOf(s.Doc.Snapshot()));
            _gate.Done(ticket);
            if (mine && e is not OperationCanceledException) { Trouble.Log("trust", e); Show(TrustReport.Empty, s); }
            return;
        }
        bool current = _gate.Current(ticket, true, CurrentLoad(), () => RunGate.StampOf(s.Doc.Snapshot()));
        _gate.Done(ticket);
        if (current) Show(report, s);
    }

    void Show(TrustReport report, LoadSession? s)
    {
        Report = report;
        _reportLoad = s;
        LoadTitle = s?.Title ?? "";
        Rebuild();
        Level = report.Level;
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(HasAhead));
        OnPropertyChanged(nameof(AheadText));
    }

    void Rebuild()
    {
        Items.Clear();
        foreach (var r in Report.Reasons) Items.Add(new TrustItem(r, this));
        OnPropertyChanged(nameof(HasItems));
        Status = CurrentLoad() == null ? Loc.T("Trust.NoLoad") : Report.Level == TrustLevel.None ? Loc.T("Trust.NoNumbers") : "";
    }

    /// <summary>Opens the sheet on the open load's last badge.</summary>
    public void OpenSheet(UnitSet units)
    {
        Units = units;
        if (!ReferenceEquals(_reportLoad, CurrentLoad())) Refresh();
        else Rebuild();
        IsOpen = true;
    }

    [RelayCommand] public void Close() => IsOpen = false;

    public void SetUnits(UnitSet units)
    {
        if (ReferenceEquals(units, Units)) return;
        Units = units;
        Rebuild();
        OnPropertyChanged(nameof(AheadText));
    }

    public void Relocalize()
    {
        Rebuild();
        foreach (var name in new[] { nameof(BadgeText), nameof(ChipText), nameof(ChipSpoken), nameof(Summary), nameof(AheadText) }) OnPropertyChanged(name);
    }

    /// <summary>(10): the caution's link, Powder calibration.</summary>
    [RelayCommand] void Calibrate() => Follow?.Invoke(TrustLink.Calibration);

    /// <summary>Follows a reason's link: the sheet closes first, so the place it opens is never under it.</summary>
    public void Go(TrustItem item)
    {
        if (item.Reason.Link == TrustLink.None) return;
        Close();
        Follow?.Invoke(item.Reason.Link);
    }
}
