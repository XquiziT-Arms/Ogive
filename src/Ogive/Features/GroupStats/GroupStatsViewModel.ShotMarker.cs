using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;

namespace Ogive.Features.GroupStats;

/// <summary>A string of the open ShotMarker export, as a choice.</summary>
public sealed record SmChoice(int Index, string Title)
{
    public override string ToString() => Title;
}

/// <summary>One shot of the string, as shown: its number, velocity, vertical impact, yaw and pitch.</summary>
public sealed record SmShotLine(string Shot, string Velocity, string Vertical, string Yaw, string Pitch, string Spoken)
{
    public string[] Cells => [Shot, Velocity, Vertical, Yaw, Pitch];
    public override string ToString() => Spoken;
}

/// <summary>The ShotMarker view of Group statistics. A ShotMarker export opened here (read only, kept in
/// memory while Ogive runs, never written anywhere) shows per string each shot's velocity against its vertical impact
/// with the least-squares line, its slope, r² and n, and a plain word when the string shows no clear link; and each
/// shot's yaw and pitch from the shot log with their mean and SD (<see cref="ShotMarkerExtras"/>). Display only.</summary>
public sealed partial class GroupStatsViewModel
{
    public const int ShotMarker = 3;

    /// <summary>Asks for a ShotMarker export (.csv or .tar); null when none is chosen. Set by the shell.</summary>
    public Func<Task<string?>>? PickShotMarker { get; set; }
    /// <summary>Runs the read (tests run it in place).</summary>
    public Func<Func<IReadOnlyList<SmStringExtras>>, Task<IReadOnlyList<SmStringExtras>>> SmWork { get; set; } = f => Task.Run(f);

    public ObservableCollection<SmChoice> SmStrings { get; } = [];
    public ObservableCollection<SmShotLine> SmLines { get; } = [];

    [ObservableProperty] SmChoice? _smSelected;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSmFile))] string _smFile = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSmProblem))] string _smProblem = "";
    [ObservableProperty] bool _hasSmString;
    [ObservableProperty] VelocityVerticalModel _smChart = VelocityVerticalModel.Empty;
    [ObservableProperty] string _smFit = "";
    [ObservableProperty] string _smVerdict = "";
    [ObservableProperty] bool _smClear;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSmAngles))] string _smAngles = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSmAngleNote))] string _smAngleNote = "";
    [ObservableProperty] IReadOnlyList<string> _smHeaders = [];
    [ObservableProperty] bool _smBusy;

    IReadOnlyList<SmStringExtras> _sm = [];
    bool _smTar;

    public bool IsShotMarker => Mode == ShotMarker;
    public bool HasSmFile => SmFile.Length > 0;
    public bool HasSmProblem => SmProblem.Length > 0;
    public bool HasSmAngles => SmAngles.Length > 0;
    public bool HasSmAngleNote => SmAngleNote.Length > 0;
    /// <summary>The note about the load (none, no groups, not saved) is about the groups: not shown with a ShotMarker file.</summary>
    public bool ShowsLoadNote => HasLoadNote && !IsShotMarker;
    /// <summary>The strings read (tests).</summary>
    public IReadOnlyList<SmStringExtras> SmRead => _sm;

    [RelayCommand] void ShowShotMarker() { Commit(); Mode = ShotMarker; Show(); }

    partial void OnModeChanged(int value)
    {
        OnPropertyChanged(nameof(IsShotMarker));
        OnPropertyChanged(nameof(ShowsLoadNote));
    }

    partial void OnLoadNoteChanged(string value) => OnPropertyChanged(nameof(ShowsLoadNote));

    /// <summary>Asks for a ShotMarker export and reads it.</summary>
    [RelayCommand]
    public async Task OpenShotMarker()
    {
        if (PickShotMarker is null || SmBusy) return;
        if (await PickShotMarker() is not { } path) return;
        await ReadShotMarker(path);
    }

    /// <summary>Reads a ShotMarker export and shows its first string; a file that gives no string says why.</summary>
    public async Task ReadShotMarker(string path)
    {
        SmBusy = true;
        var log = new List<string>();
        IReadOnlyList<SmStringExtras> read;
        try { read = await SmWork(() => ShotMarkerExtras.Read(path, log)); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Trouble.Log("shotmarker extras", e);
            read = [];
            log.Add(Trouble.Reason(e));
        }
        finally { SmBusy = false; }
        string name = Path.GetFileName(path);
        _sm = read;
        _smTar = Path.GetExtension(path).Equals(".tar", StringComparison.OrdinalIgnoreCase);
        SmFile = Loc.F("GroupStats.SmFile", name);
        SmProblem = read.Count == 0 ? Loc.F("GroupStats.SmUnread", name) : read.All(x => x.Shots.Count == 0) ? Loc.T("GroupStats.SmNone") : "";
        FillSmStrings(0);
        if (Mode == ShotMarker) Show();
    }

    void RelabelShotMarker()
    {
        var vu = _units.Result(Quantity.Velocity);
        SmHeaders =
        [
            Loc.T("GroupStats.SmColShot"), Loc.F("GroupStats.SmColVelocity", Format.Label(vu)),
            Loc.F("GroupStats.SmColVertical", Imperial ? "in" : "mm"), Loc.T("GroupStats.SmColYaw"), Loc.T("GroupStats.SmColPitch"),
        ];
        if (_sm.Count > 0) FillSmStrings(SmSelected?.Index ?? 0);
    }

    void FillSmStrings(int pick)
    {
        _quiet = true;
        try
        {
            SmStrings.Clear();
            for (int i = 0; i < _sm.Count; i++)
            {
                var x = _sm[i];
                string distance = x.String.DistanceText;
                SmStrings.Add(new SmChoice(i, Loc.F("GroupStats.SmStringTitle", x.String.Name, distance, x.Shots.Count)));
            }
            SmSelected = SmStrings.ElementAtOrDefault(Math.Clamp(pick, 0, Math.Max(0, SmStrings.Count - 1)));
        }
        finally { _quiet = false; }
    }

    partial void OnSmSelectedChanged(SmChoice? value)
    {
        if (_quiet || !IsOpen || Mode != ShotMarker) return;
        Show();
    }

    /// <summary>The chosen string: the chart, the line in words, the verdict, the shots and their angles.</summary>
    void ShowShotMarkerString()
    {
        SmLines.Clear();
        SmChart = VelocityVerticalModel.Empty;
        SmFit = SmVerdict = SmAngles = SmAngleNote = "";
        SmClear = false;
        HasSmString = false;
        if (SmSelected is not { } pick || pick.Index >= _sm.Count) return;
        var x = _sm[pick.Index];
        HasSmString = true;
        var vu = _units.Result(Quantity.Velocity);
        bool imperial = Imperial;
        double yk = imperial ? 1 / 25.4 : 1;   // mm to the shown length
        double xk = vu.FromBase(1);             // m/s to the shown velocity
        int yd = imperial ? 2 : 1;
        string V(double ms) => Format.In(ms, vu, 0);
        string Y(double mm) => Format.Number(mm * yk, yd);
        string A(double deg) => Format.Number(deg, 2);

        foreach (var sh in x.Shots)
        {
            string n = sh.Number.ToString(Loc.Culture), v = V(sh.VelocityMs), y = Y(sh.VerticalMm);
            string yaw = sh.Angles is { } a ? A(a.YawDeg) : "–", pitch = sh.Angles is { } b ? A(b.PitchDeg) : "–";
            SmLines.Add(new SmShotLine(n, v, y, yaw, pitch, Loc.F("GroupStats.SmShotSpoken", n, v, y, yaw, pitch)));
        }

        var fit = x.Fit;
        string Slope(double mmPerMs) => imperial
            ? Format.Number(ShotMarkerExtras.InchesPer100Fps(mmPerMs), 2) + " " + Loc.T("GroupStats.SmSlopeIn")
            : Format.Number(mmPerMs, 2) + " " + Loc.T("GroupStats.SmSlopeMm");
        if (fit != null) SmFit = Loc.F("GroupStats.SmFit", Slope(fit.Slope), Format.Number(fit.R2, 2), fit.N);
        SmClear = x.Clear;
        SmVerdict = fit == null ? Loc.T("GroupStats.SmNoLine")
            : fit.N < ShotMarkerExtras.MinShots ? Loc.F("GroupStats.SmFewShots", fit.N, ShotMarkerExtras.MinShots)
            : !x.Clear ? Loc.F("GroupStats.SmWeak", Format.Number(ShotMarkerExtras.MinR2, 1))
            : Loc.F(fit.Slope > 0 ? "GroupStats.SmRises" : "GroupStats.SmFalls", Slope(Math.Abs(fit.Slope)));

        SmChart = new VelocityVerticalModel([.. x.Shots.Select(s => (s.VelocityMs * xk, s.VerticalMm * yk))],
            Loc.T("GroupStats.SmVelocity"), Format.Label(vu), Loc.T("GroupStats.SmVertical"), imperial ? "in" : "mm")
        {
            Labels = [.. x.Shots.Select(s => s.Number.ToString(Loc.Culture))],
            Line = fit is { } f ? (f.Slope * yk / xk, f.Intercept * yk) : null,
            Clear = x.Clear,
            LineName = Loc.T("GroupStats.SmLine"),
            LineWords = SmFit,
        };

        if (x.Yaw is { } yawSd && x.Pitch is { } pitchSd)
        {
            string Sd(MeanSd m) => double.IsFinite(m.Sd) ? A(m.Sd) : "–";
            SmAngles = Loc.F("GroupStats.SmAngles", A(yawSd.Mean), Sd(yawSd), A(pitchSd.Mean), Sd(pitchSd), yawSd.N);
        }
        else SmAngleNote = Loc.T(_smTar ? "GroupStats.SmNoAnglesTar" : "GroupStats.SmNoAngles");
    }
}
