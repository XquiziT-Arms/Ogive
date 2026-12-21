using System.Collections.ObjectModel;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.YourData;

/// <summary>A load that can be compared: an open tab, a file, or a kept version. <see cref="Read"/> gives its text (null when it
/// cannot be read); it may run off the screen's thread.</summary>
public sealed record CompareSource(string Key, string Title, Func<XDocument?> Read);

/// <summary>One of the two to four places of Compare. The first is the one the others are measured against. Each has the
/// colour and the line style its curve is drawn in on both charts: the first brass and solid, the others the pin colours,
/// dashed, dotted and dash-dot (<see cref="CurveChart.LineFor"/>).</summary>
public sealed partial class CompareSlot(int index, YourDataViewModel owner) : ObservableObject
{
    public int Index { get; } = index;
    public YourDataViewModel Owner { get; } = owner;
    public string Letter => ((char)('A' + Index)).ToString();
    public string Tone => ToneOf(Index);
    public string Line => LineOf(Index);
    /// <summary>The legend colour of a place: the tone both charts draw its curve in.</summary>
    public static string ToneOf(int index) => index == 0 ? CurveChart.ToneName(YourDataViewModel.MainTone) ?? "" : "pin" + (index - 1);
    /// <summary>The legend's word for a place's line: the style both charts stroke it with.</summary>
    public static string LineOf(int index) => Loc.T("YourData.Compare." + CurveChart.LineFor(index));
    public string Name => Loc.F("YourData.Compare.Slot0", Letter);
    [ObservableProperty] CompareSource? _source;
    public bool CanRemove => Index >= 2;
    partial void OnSourceChanged(CompareSource? value) => Owner.SlotChanged();
    public void Relocalize() { OnPropertyChanged(nameof(Line)); OnPropertyChanged(nameof(Name)); }
}

/// <summary>A cell of the compare table: the text, and whether it differs from the first load's.</summary>
public sealed record CompareCell(string Text, bool Changed);

/// <summary>A line of the compare table.</summary>
public sealed record CompareLine(string Label, IReadOnlyList<CompareCell> Cells, bool Changed)
{
    public string Spoken => Label + ": " + string.Join(", ", Cells.Select(c => c.Text));
}

/// <summary>The head of a compare column: the load's name, its letter and its curve's colour.</summary>
public sealed record CompareHead(string Letter, string Title, string Tone, string Line);

/// <summary>What a compare run read and ran: each load (null when it could not be read) and GMP's result for it (null when
/// it could not be run).</summary>
public sealed record CompareRun(IReadOnlyList<string> Titles, IReadOnlyList<LoadDocument?> Docs, IReadOnlyList<Simulation?> Sims);

public sealed partial class YourDataViewModel
{
    public const int MinSlots = 2, MaxSlots = 4;
    /// <summary>The first load's curve: brass on the pressure chart and the velocity chart alike, so its legend colour holds
    /// for both (the velocity chart's own blue would sit next to the second load's teal).</summary>
    public const ChartTone MainTone = ChartTone.Accent;

    readonly RunGate _gate = new();
    readonly List<string> _files = [];
    readonly List<CompareSource> _versions = [];

    public ObservableCollection<CompareSource> CompareSources { get; } = [];
    public ObservableCollection<CompareSlot> Slots { get; } = [];
    public ObservableCollection<CompareHead> CompareHeads { get; } = [];
    public ObservableCollection<CompareLine> CompareInputs { get; } = [];
    public ObservableCollection<CompareLine> CompareResults { get; } = [];

    /// <summary>Runs the loads off the screen's thread; tests and the screenshots run them at once.</summary>
    public Func<Func<CompareRun>, Task<CompareRun>> RunCompare { get; set; } = work => Task.Run(work);

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanCompare))] bool _running;
    [ObservableProperty] bool _compareOnlyChanges;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCompareNote))] string _compareNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCompare))] ChartModel _comparePressure = ChartModel.Empty;
    [ObservableProperty] ChartModel _compareVelocity = ChartModel.Empty;
    [ObservableProperty] string _comparePressureCaption = "";
    [ObservableProperty] string _compareVelocityCaption = "";

    public bool CanAddSlot => Slots.Count < MaxSlots;
    public bool CanCompare => !Running && Slots.All(s => s.Source != null);
    public bool HasCompareNote => CompareNote.Length > 0;
    public bool HasCompare => CompareInputs.Count > 0;
    public bool HasCurves => !ReferenceEquals(ComparePressure, ChartModel.Empty);
    /// <summary>The last run, as shown (tests).</summary>
    internal CompareRun? LastRun { get; private set; }

    void CompareInit()
    {
        for (int i = 0; i < MinSlots; i++) Slots.Add(new CompareSlot(i, this));
    }

    void ShowCompare()
    {
        FillCompareSources();
        foreach (var s in Slots) s.Relocalize();
        if (LastRun != null) ShowRun(LastRun);
    }

    /// <summary>The loads to choose from: every open tab (as it is now, saved or not), the files added, the versions sent
    /// from History. A slot keeps its choice when it is still there.</summary>
    void FillCompareSources()
    {
        var keep = Slots.Select(s => s.Source?.Key).ToList();
        var list = new List<CompareSource>();
        int n = 0;
        foreach (var s in OpenLoads())
        {
            var session = s;
            string key = "tab:" + (s.Path is { } p ? Path.GetFullPath(p) : "#" + n);
            list.Add(new(key, Loc.F("YourData.Compare.OpenTab0", s.Title) + (s.Changed ? " *" : ""), () => new XDocument(session.Doc.Snapshot())));
            n++;
        }
        foreach (var f in _files)
        {
            string file = f;
            list.Add(new("file:" + f, Path.GetFileNameWithoutExtension(f), () => GrtLoadFile.Open(file).Snapshot()));
        }
        list.AddRange(_versions);
        _slotFilling = true;
        try
        {
            CompareSources.Clear();
            foreach (var c in list) CompareSources.Add(c);
            for (int i = 0; i < Slots.Count; i++)
                Slots[i].Source = list.FirstOrDefault(c => c.Key == keep[i]) ?? (keep[i] == null ? list.ElementAtOrDefault(i) : null);
        }
        finally { _slotFilling = false; }
        SlotChanged();
    }

    CompareSource VersionSource(VersionRow row, HistoryLoadChoice load, string ext)
    {
        var v = row.Version;
        var source = new CompareSource("ver:" + v.Id, Loc.F("YourData.Compare.Version0", load.Title, row.When),
            () => LoadHistory.OpenVersion(StoreNow, v, ext)?.Snapshot());
        if (!_versions.Any(x => x.Key == source.Key)) _versions.Add(source);
        return source;
    }

    bool _slotFilling;

    internal void SlotChanged()
    {
        OnPropertyChanged(nameof(CanCompare));
        OnPropertyChanged(nameof(CanAddSlot));
        if (_slotFilling) return;
        if (LastRun != null && SlotStamp() != _shownStamp) ClearRun();
    }

    string _shownStamp = "";
    string SlotStamp() => string.Join("\n", Slots.Select(s => s.Source?.Key ?? ""));

    [RelayCommand]
    public void AddSlot()
    {
        if (Slots.Count >= MaxSlots) return;
        var slot = new CompareSlot(Slots.Count, this);
        Slots.Add(slot);
        slot.Source = CompareSources.FirstOrDefault(c => Slots.All(s => !ReferenceEquals(s.Source, c)));
        SlotChanged();
    }

    [RelayCommand]
    public void RemoveSlot(CompareSlot? slot)
    {
        if (slot == null || Slots.Count <= MinSlots || slot.Index != Slots.Count - 1) return;
        Slots.Remove(slot);
        SlotChanged();
        ClearRun();
    }

    /// <summary>Adds a load file to choose from (and puts it in the first empty place).</summary>
    [RelayCommand]
    public async Task AddFile()
    {
        string? path = await PickOpen(Loc.T("YourData.Compare.PickFile"), Loc.T("YourData.LoadFiles"), GrtLoadFile.Extensions.Select(e => e.TrimStart('.')).ToArray());
        if (path == null || !IsOpen) return;
        string full = Path.GetFullPath(path);
        if (!_files.Contains(full, BrassLots.PathComparer)) _files.Add(full);
        FillCompareSources();
        var added = CompareSources.First(c => c.Key == "file:" + full);
        if (Slots.Any(s => ReferenceEquals(s.Source, added))) return;
        var free = Slots.FirstOrDefault(s => s.Source == null);
        if (free == null && Slots.Count < MaxSlots) { AddSlot(); free = Slots[^1]; }
        (free ?? Slots[^1]).Source = added;
    }

    /// <summary>Reads and runs every chosen load with GMP's engine, off the screen's thread. A result that comes after the
    /// sheet closed or the choice changed is dropped.</summary>
    [RelayCommand]
    public async Task Compare()
    {
        if (!CanCompare) return;
        var picks = Slots.Select(s => s.Source!).ToList();
        var settings = Settings();
        var ticket = _gate.Start(null, SlotStamp());
        Running = true;
        CompareNote = "";
        CompareRun run;
        try { run = await RunCompare(() => Run(picks, settings, ticket.Token)); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            bool mine = _gate.Current(ticket, IsOpen, null, SlotStamp);
            _gate.Done(ticket);
            if (mine)
            {
                Running = false;
                if (e is not OperationCanceledException) { Trouble.Log("compare", e); CompareNote = Loc.T("YourData.Compare.Failed"); }
            }
            return;
        }
        bool current = _gate.Current(ticket, IsOpen, null, SlotStamp);
        _gate.Done(ticket);
        if (!current) { if (!_gate.Busy) Running = false; return; }
        Running = false;
        _shownStamp = SlotStamp();
        ShowRun(run);
    }

    void StopCompare()
    {
        _gate.Stop();
        Running = false;
    }

    /// <summary>Each load read and run through GMP's engine (<see cref="Simulation.Run"/>, GMP's <c>Interior.Run</c>), as the
    /// canvas runs it.</summary>
    internal static CompareRun Run(IReadOnlyList<CompareSource> picks, Grt.Engine.Settings settings, CancellationToken token)
    {
        var docs = new List<LoadDocument?>();
        var sims = new List<Simulation?>();
        foreach (var p in picks)
        {
            token.ThrowIfCancellationRequested();
            XDocument? x;
            try { x = p.Read(); }
            catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException) { Trouble.Log("compare read", e); x = null; }
            if (x == null) { docs.Add(null); sims.Add(null); continue; }
            docs.Add(new LoadDocument(new XDocument(x)));
            try { sims.Add(Simulation.Run(x, settings)); }
            catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException) { Trouble.Log("compare run", e); sims.Add(null); }
        }
        return new(picks.Select(p => p.Title).ToList(), docs, sims);
    }

    partial void OnCompareOnlyChangesChanged(bool value) { if (LastRun != null) ShowRun(LastRun); }

    void ClearRun()
    {
        LastRun = null;
        CompareHeads.Clear();
        CompareInputs.Clear();
        CompareResults.Clear();
        ComparePressure = CompareVelocity = ChartModel.Empty;
        OnPropertyChanged(nameof(HasCompare));
        OnPropertyChanged(nameof(HasCurves));
    }

    void ShowRun(CompareRun run)
    {
        ClearRun();
        LastRun = run;
        CompareNote = "";
        for (int i = 0; i < run.Titles.Count; i++)
            CompareHeads.Add(new(((char)('A' + i)).ToString(), run.Titles[i], CompareSlot.ToneOf(i), CompareSlot.LineOf(i)));
        int bad = run.Docs.ToList().FindIndex(d => d == null);
        if (bad >= 0) { CompareNote = Loc.F("YourData.Compare.Unreadable0", run.Titles[bad]); OnPropertyChanged(nameof(HasCompare)); return; }
        var docs = run.Docs.Select(d => d!).ToList();
        foreach (var row in LoadDiff.Table(docs, _units, CompareOnlyChanges))
            CompareInputs.Add(new(row.Label, row.Values.Select(v => new CompareCell(v, v != row.Values[0])).ToList(), row.Changed));
        var vu = _units.Result(Quantity.Velocity);
        var pu = _units.Result(Quantity.Pressure);
        var eu = _units.Result(Quantity.Energy);
        var lu = _units.Result(Quantity.Length);
        Result(Loc.F("YourData.Compare.Velocity0", Format.Label(vu)), s => Format.Velocity(s.Result.MuzzleVelocity, _units), run.Sims);
        Result(Loc.F("YourData.Compare.Pressure0", Format.Label(pu)), s => Format.Pressure(s.Result.MaxPressure, _units), run.Sims);
        Result(Loc.F("YourData.Compare.Energy0", Format.Label(eu)), s => Format.Energy(s.Result.MuzzleEnergy, _units), run.Sims);
        Result(Loc.T("YourData.Compare.Fill"), s => Loc.F("Common.Percent", Format.Percent(s.Result.LoadRatio, 1)), run.Sims);
        Result(Loc.T("YourData.Compare.Burnt"), s => Loc.F("Common.Percent", Format.Percent(s.Result.z, 1)), run.Sims);
        Result(Loc.T("YourData.Compare.BarrelTime"), s => Loc.F("Common.Milliseconds", Format.Milliseconds(s.Result.MuzzleTime)), run.Sims);
        if (run.Sims.Any(s => s is not { HasNumbers: true })) CompareNote = Loc.T("YourData.Compare.NoNumbers");
        if (run.Sims[0] is { HasNumbers: true } main)
        {
            var others = run.Sims.Select((s, i) => (s, i)).Skip(1).Where(x => x.s is { HasNumbers: true }).ToList();
            ComparePressure = new(main.TimeMs, main.PressureBar.Select(pu.FromBase).ToArray(), MainTone, "ms", Format.Label(pu))
            {
                XDecimals = 3,
                Overlays = others.Select(x => new ChartOverlay(run.Titles[x.i], x.s!.TimeMs, x.s.PressureBar.Select(pu.FromBase).ToArray(), x.i - 1) { Slot = x.i }).ToList(),
            };
            CompareVelocity = new(main.TravelM.Select(lu.FromBase).ToArray(), main.VelocityMs.Select(vu.FromBase).ToArray(), MainTone,
                Format.Label(lu), Format.Label(vu))
            {
                XDecimals = lu.Symbol == "in" ? 2 : 0, YDecimals = 0,
                Overlays = others.Select(x => new ChartOverlay(run.Titles[x.i], x.s!.TravelM.Select(lu.FromBase).ToArray(), x.s.VelocityMs.Select(vu.FromBase).ToArray(), x.i - 1) { Slot = x.i }).ToList(),
            };
            ComparePressureCaption = Loc.F("YourData.Compare.PressureOverTime0", Format.Label(pu));
            CompareVelocityCaption = Loc.F("YourData.Compare.VelocityAlongBarrel0", Format.Label(vu));
        }
        OnPropertyChanged(nameof(HasCompare));
        OnPropertyChanged(nameof(HasCurves));
    }

    void Result(string label, Func<Simulation, string> show, IReadOnlyList<Simulation?> sims)
    {
        var cells = sims.Select(s => s is { HasNumbers: true } ? show(s) : "—").ToList();
        CompareResults.Add(new(label, cells.Select(c => new CompareCell(c, c != cells[0])).ToList(), cells.Any(c => c != cells[0])));
    }
}
