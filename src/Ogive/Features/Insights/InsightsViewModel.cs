using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Insights;

/// <summary>A load behind a pattern, as a link that opens it.</summary>
public sealed partial class InsightLoadItem(string path, string name, Action<string> open) : ObservableObject
{
    public string Path { get; } = path;
    public string Name { get; } = name;
    public string OpenName => Loc.F("Insights.OpenLoad", Name);

    [RelayCommand]
    void Open() => open(Path);
}

/// <summary>One pattern as the sheet shows it.</summary>
public sealed record InsightCard(string Kind, string Title, string Value, string Interval, string Backing, string Verdict, bool TooFew,
    string Note, IReadOnlyList<InsightLoadItem> Loads, string Spoken)
{
    public bool HasInterval => Interval.Length > 0;
    public bool HasNote => Note.Length > 0;
}

/// <summary>Patterns across the user's own measured data (<see cref="Core.Insights"/>): measured
/// against the model per powder, per rifle and per powder lot, the temperature shift per powder, and the drift with
/// barrel wear. Each pattern says how many strings and shots back it, says "too few to tell" when the data is thin, and
/// links to the loads behind it. The sheet reads the loads and side files and never writes anything: no load, side file
/// or setting is changed by it, and it gives no load advice. A late result after the sheet closed is dropped
/// (<see cref="RunGate"/>).</summary>
public sealed partial class InsightsViewModel : ObservableObject
{
    readonly RunGate _gate = new();
    UnitSet _units = UnitSet.Metric;
    InsightsResult? _result;
    InsightFiles _files = InsightFiles.None;

    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>The loads open in tabs (read as they are now, unsaved changes and all).</summary>
    public Func<IReadOnlyList<LoadSession>> OpenLoads { get; set; } = () => [];
    /// <summary>The load files the user keeps (the loads folder and recent loads).</summary>
    public Func<IReadOnlyList<string>> LoadPaths { get; set; } = () => [];
    public Func<Settings> SettingsNow { get; set; } = () => new Settings();
    /// <summary>Opens a load file in a tab (the shell's own open).</summary>
    public Action<string>? OpenLoad { get; set; }
    public Action<string>? Say { get; set; }
    /// <summary>Where the reading runs (a test runs it in place, or holds it).</summary>
    public Func<Func<InsightsResult>, Task<InsightsResult>> RunWork { get; set; } = work => Task.Run(work);

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] bool _running;
    [ObservableProperty] double _progress;
    [ObservableProperty] string _progressText = "";
    [ObservableProperty] string _note = "";
    [ObservableProperty] bool _hasNote;
    [ObservableProperty] string _summary = "";
    [ObservableProperty] bool _hasResult;
    [ObservableProperty] bool _hasOffsets;
    [ObservableProperty] bool _hasTemperature;
    [ObservableProperty] bool _hasWear;
    [ObservableProperty] string _thinRule = "";

    public ObservableCollection<InsightCard> Offsets { get; } = [];
    public ObservableCollection<InsightCard> Temperature { get; } = [];
    public ObservableCollection<InsightCard> Wear { get; } = [];

    /// <summary>The last result (tests read it).</summary>
    public InsightsResult? Result => _result;

    partial void OnNoteChanged(string value) => HasNote = value.Length > 0;

    UnitDef VelocityUnit => _units.Result(Quantity.Velocity);
    UnitDef TempUnit => RangeDays.TemperatureUnit(_units);

    /// <summary>Opens the sheet and reads the patterns.</summary>
    public void Open(UnitSet units)
    {
        _units = units;
        IsOpen = true;
        ShowRule();
        _ = Read();
    }

    [RelayCommand]
    public void Close()
    {
        _gate.Stop();
        IsOpen = false;
        Running = false;
        Progress = 0;
        ProgressText = "";
    }

    [RelayCommand]
    public void Cancel() => _gate.Cancel();

    [RelayCommand]
    public Task Refresh() => Read();

    public void Relocalize()
    {
        if (!IsOpen) return;
        ShowRule();
        Show();
    }

    public void SetUnits(UnitSet units)
    {
        _units = units;
        if (!IsOpen) return;
        ShowRule();
        Show();
    }

    void ShowRule()
    {
        double span = TempUnit.FromBase(Core.Insights.MinTempSpanC) - TempUnit.FromBase(0);
        ThinRule = Loc.F("Insights.ThinRule", Core.Insights.MinStrings, Core.Insights.MinShots,
            Format.Number(span, 0), Format.Label(TempUnit), Format.Number(Core.Insights.MinRoundSpan, 0));
    }

    T? ReadOne<T>(SideKind<T> kind, string name) where T : SideDoc, new()
    {
        try { return SideStore.ReadOne(kind, Store().PathOf(name)); }
        catch (Exception e) when (Trouble.IsFileProblem(e)) { return null; }
    }

    /// <summary>Reads the loads and side files and works out the patterns away from the window. Nothing is written.</summary>
    public async Task Read()
    {
        if (!IsOpen) return;
        var files = new InsightFiles(ReadOne(RangeDays.Kind, RangeDays.Name), ReadOne(StringDays.Kind, StringDays.Name),
            ReadOne(RangePlans.Kind, RangePlans.Name), ReadOne(Core.Store.Rifles.Kind, Core.Store.Rifles.Name), ReadOne(LotsData.Kind, LotsData.Name))
        {
            Conditions = ReadOne(StringConditions.Kind, StringConditions.Name), Weather = ReadOne(WeatherLogs.Kind, WeatherLogs.Name),   // Read only
        };
        // the open loads as they are now (copies: the work never holds a tab's document)
        var open = new List<InsightSource>();
        foreach (var s in OpenLoads())
            if (LoadLinks.For(s) is { } link && open.All(o => !BrassLots.PathComparer.Equals(o.Link.Path, link.Path)))
                open.Add(new(link, new LoadDocument(s.Doc.Snapshot(), s.Path)));
        var paths = LoadPaths().Concat(LinkedPaths(files)).Where(p => p.Length > 0)
            .Select(p => { try { return System.IO.Path.GetFullPath(p); } catch (Exception e) when (e is ArgumentException or NotSupportedException) { return ""; } })
            .Where(p => p.Length > 0 && open.All(o => !BrassLots.PathComparer.Equals(o.Link.Path, p)))
            .Distinct(BrassLots.PathComparer).ToList();
        var settings = SettingsNow();
        var ticket = _gate.Start(null, "");
        var token = ticket.Token;
        int total = open.Count + paths.Count;
        Running = true;
        Note = "";
        Progress = 0;
        ProgressText = Loc.F("Insights.Progress", Format.Number(0, 0), Format.Number(total, 0));
        InsightsResult? result = null;
        int unread = 0;
        try
        {
            result = await RunWork(() =>
            {
                var loads = new List<InsightSource>(open);
                foreach (var p in paths)
                {
                    token.ThrowIfCancellationRequested();
                    if (ReadLoad(p) is { } src) loads.Add(src);
                    else Interlocked.Increment(ref unread);
                }
                return Core.Insights.Compute(loads, settings, files, token, done => UiJobs.Post(() =>
                {
                    if (!_gate.Owns(ticket) || !IsOpen) return;
                    Progress = total > 0 ? (double)done / Math.Max(1, loads.Count) : 0;
                    ProgressText = Loc.F("Insights.Progress", Format.Number(done, 0), Format.Number(loads.Count, 0));
                }));
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("reading the patterns in the user's data", e); }
        bool owned = _gate.Owns(ticket);
        bool current = _gate.Current(ticket, IsOpen, null, () => "");
        _gate.Done(ticket);
        if (owned) { Running = false; ProgressText = ""; Progress = 0; }
        if (!current)
        {
            if (IsOpen && owned && ticket.Cancelled) { Note = Loc.T("Insights.Cancelled"); Say?.Invoke(Note); }
            return;
        }
        if (result == null) { Note = Loc.T("Insights.Failed"); Say?.Invoke(Note); return; }
        _result = result;
        _files = files;
        _unread = unread;
        Show();
        Say?.Invoke(Summary);
    }

    int _unread;

    // every load a side file links to (Rifles' barrel uses, Lots' loads, range days), so a load shot in a rifle is read
    // even when it is not in the loads folder or the recent list
    static IEnumerable<string> LinkedPaths(InsightFiles f) =>
        (f.Rifles?.Uses.Select(u => u.Load.Path) ?? [])
            .Concat(f.Lots?.Loads.Select(l => l.Load.Path) ?? [])
            .Concat(f.Days?.Days.Select(d => d.Load?.Path ?? "") ?? []);

    static InsightSource? ReadLoad(string path)
    {
        try
        {
            if (!System.IO.File.Exists(path) || !GrtLoadFile.IsLoadPath(path)) return null;
            var doc = GrtLoadFile.Open(path);
            return new(LoadLinks.Of(path, LoadLinks.IdentityOf(doc, path)), doc);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    // ── showing ─────────────────────────────────────────────────────────────────────────────────────────────────

    void Show()
    {
        Offsets.Clear();
        Temperature.Clear();
        Wear.Clear();
        if (_result is not { } r) { HasResult = HasOffsets = HasTemperature = HasWear = false; Summary = ""; return; }
        foreach (var i in r.Items)
        {
            var card = Card(i);
            (i.Kind switch { InsightKind.Temperature => Temperature, InsightKind.Wear => Wear, _ => Offsets }).Add(card);
        }
        HasResult = true;
        HasOffsets = Offsets.Count > 0;
        HasTemperature = Temperature.Count > 0;
        HasWear = Wear.Count > 0;
        var parts = new List<string> { Loc.F("Insights.LoadsRead", r.Loads), Loc.F("Insights.StringsCount", r.Strings), Loc.F("Insights.ShotsCount", r.Shots) };
        if (r.NoModel > 0) parts.Add(Loc.F("Insights.NoModelCount", r.NoModel));
        if (_unread > 0) parts.Add(Loc.F("Insights.UnreadCount", _unread));
        Summary = r.Strings == 0 ? Loc.T("Insights.NoData") : string.Join("  ·  ", parts);
    }

    string Signed(double ms, int decimals = 1)
    {
        double v = VelocityUnit.FromBase(ms) - VelocityUnit.FromBase(0);
        string f = decimals == 2 ? "+#,0.00;−#,0.00;0.00" : "+#,0.0;−#,0.0;0.0";
        return v.ToString(f, Loc.Culture);
    }

    string GroupTitle(Insight i)
    {
        switch (i.Kind)
        {
            case InsightKind.Rifle:
                return _files.Rifles is { } rf && Core.Store.Rifles.Find(rf, i.Group) is { } rifle && rifle.Name.Trim().Length > 0
                    ? rifle.Name.Trim() : Loc.T("Insights.UnnamedRifle");
            case InsightKind.Lot:
                return _files.Lots is { } lf && LotsData.Find(lf, i.Group) is { } lot ? LotsData.Title(lot, Loc.T("Insights.UnnamedLot")) : Loc.T("Insights.UnnamedLot");
            case InsightKind.Wear:
                if (_files.Rifles is not { } f || Core.Store.Rifles.RifleOf(f, i.Group) is not { } r) return Loc.T("Insights.UnnamedRifle");
                int at = r.Barrels.FindIndex(b => b.Id == i.Group);
                var barrel = r.Barrels[at];
                string rn = r.Name.Trim().Length > 0 ? r.Name.Trim() : Loc.T("Insights.UnnamedRifle");
                string bn = barrel.Name.Trim().Length > 0 ? barrel.Name.Trim() : Loc.F("Insights.BarrelN", at + 1);
                return $"{rn} · {bn}";
            default:
                return i.Group;
        }
    }

    InsightCard Card(Insight i)
    {
        string unit = Format.Label(VelocityUnit);
        string kind = Loc.T(i.Kind switch
        {
            InsightKind.Powder => "Insights.KindPowder",
            InsightKind.Rifle => "Insights.KindRifle",
            InsightKind.Lot => "Insights.KindLot",
            InsightKind.Temperature => "Insights.KindTemperature",
            _ => "Insights.KindWear",
        });
        string title = GroupTitle(i);
        // the step the slope is shown over: 10 degrees of the user's unit, or 100 rounds
        double step = i.Kind == InsightKind.Temperature ? 10 * (TempUnit.ToBase(1) - TempUnit.ToBase(0)) : i.Kind == InsightKind.Wear ? 100 : 1;
        string tu = Format.Label(TempUnit);
        string V(double x) => Signed(x * step);
        string value = "", interval = "", note = "";
        switch (i.Kind)
        {
            case InsightKind.Temperature:
                value = i.Value is { } d ? Loc.F("Insights.TempValue", V(d), unit, tu) : "";
                if (i.Low is { } tl && i.High is { } th) interval = Loc.F("Insights.TempInterval", V(tl), V(th), unit, tu);
                note = i.Observed is { } o && i.Predicted is { } p ? Loc.F("Insights.TempParts", V(o), V(p), unit, tu) : "";
                break;
            case InsightKind.Wear:
                value = i.Value is { } w ? Loc.F("Insights.WearValue", V(w), unit) : "";
                if (i.Low is { } wl && i.High is { } wh) interval = Loc.F("Insights.WearInterval", V(wl), V(wh), unit);
                note = Loc.T("Insights.WearNote");
                break;
            default:
                value = i.Value is { } m ? Loc.F("Insights.OffsetValue", V(m), unit) : "";
                if (i.Low is { } ol && i.High is { } oh) interval = Loc.F("Insights.OffsetInterval", V(ol), V(oh), unit);
                break;
        }
        string backing = Loc.F("Insights.StringsCount", i.Strings) + "  ·  " + Loc.F("Insights.ShotsCount", i.Shots);
        string verdict = i.Verdict switch
        {
            InsightVerdict.TooFew => Loc.T("Insights.TooFew"),
            InsightVerdict.CannotTell => Loc.T("Insights.CannotTell"),
            InsightVerdict.Above => Loc.T(i.Kind switch
            {
                InsightKind.Temperature => "Insights.TempAbove",
                InsightKind.Wear => "Insights.WearAbove",
                _ => "Insights.OffsetAbove",
            }),
            _ => Loc.T(i.Kind switch
            {
                InsightKind.Temperature => "Insights.TempBelow",
                InsightKind.Wear => "Insights.WearBelow",
                _ => "Insights.OffsetBelow",
            }),
        };
        var loads = i.Loads.Select(l => new InsightLoadItem(l.Path, l.Name, OpenThis)).ToList();
        string spoken = string.Join(". ", new[] { kind, title, value, interval, backing, verdict }.Where(x => x.Length > 0));
        return new(kind, title, value, interval, backing, verdict, i.Verdict == InsightVerdict.TooFew, note, loads, spoken);
    }

    void OpenThis(string path)
    {
        if (OpenLoad == null) return;
        Close();
        OpenLoad(path);
    }
}
