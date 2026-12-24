using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Controls;
using Ogive.Core;

namespace Ogive.Features.Synth;

/// <summary>One target row: tick, target, min and max in the shown unit (null unit: milliseconds).</summary>
public sealed partial class SynthTargetRow(string labelKey, UnitDef? unit) : ObservableObject
{
    public string Label => Loc.T(labelKey);
    public string Unit => unit is null ? "ms" : Format.Label(unit);
    [ObservableProperty] bool _enabled;
    [ObservableProperty] string _targetText = "";
    [ObservableProperty] string _minText = "";
    [ObservableProperty] string _maxText = "";
    /// <summary>The row's "Discard results with …" ticks.</summary>
    public SynthFilterRow? Filter { get; internal set; }

    // the value a configuration file gave each box, with the text it was shown as: while the text is unchanged the
    // file's exact value is kept, so a file opened and saved again comes out byte for byte in any unit and language
    readonly Exact _target = new(), _min = new(), _max = new();

    /// <summary>A box in engine units (bar, m/s, ms); 0 when empty or not a number.</summary>
    double Base(string text) => Format.TryParse(text, out double v) && v > 0 ? unit?.ToBase(v) ?? v : 0;

    /// <summary>GMP's band (SynthRowViewModel.Band): engine units, an unticked row is not set.</summary>
    public SynthBand Band() => Enabled ? new(Value(_target, TargetText), Value(_min, MinText), Value(_max, MaxText)) : default;

    /// <summary>The row as GMP's configuration file keeps it (SynthRowViewModel.Config): engine units, ticked or not.</summary>
    public SynthConfigRow Config() => new(Enabled, Value(_target, TargetText), Value(_min, MinText), Value(_max, MaxText));

    /// <summary>GMP's SynthRowViewModel.Apply: the row from a configuration file, 0 shown as an empty box.</summary>
    public void Apply(SynthConfigRow row)
    {
        Enabled = row.Enabled;
        // a value below 0 (a hand-edited file) is shown empty and is empty: GMP's empty is 0
        static double Pos(double v) => v > 0 ? v : 0;
        TargetText = _target.Set(Pos(row.Target), Text(row.Target));
        MinText = _min.Set(Pos(row.Min), Text(row.Min));
        MaxText = _max.Set(Pos(row.Max), Text(row.Max));
    }

    double Value(Exact box, string text) => box.Of(text) ?? Base(text);
    string Text(double value) => SynthViewModel.Text(value > 0 ? unit?.FromBase(value) ?? value : 0);
}

/// <summary>A value read from a configuration file and the text it was shown as.</summary>
sealed class Exact
{
    string? _text;
    double _value;

    public string Set(double value, string text)
    {
        (_value, _text) = (value, text);
        return text;
    }

    /// <summary>The file's value while the box still shows the text it was given; null once it was typed over.</summary>
    public double? Of(string text) => _text != null && _text == text ? _value : null;
}

/// <summary>A "Discard results with …" row (GMP's SynthFilterRow): its two boxes, enabled while the target row is
/// set. Burnt powder has only a min box.</summary>
public sealed partial class SynthFilterRow(string labelKey, bool hasMax) : ObservableObject
{
    public string Label => Loc.T(labelKey);
    public bool HasMax { get; } = hasMax;
    [ObservableProperty] bool _enabled;
    [ObservableProperty] bool _min;
    [ObservableProperty] bool _max;
}

/// <summary>GMP's result order (its SynthSort, Gordon's Reloading Tool's result_sortby).</summary>
public enum SynthSort { None, PUp, PDown, VUp, VDown, BtUp, BtDown, BltUp, BltDown }

/// <summary>One choice in the sort menu.</summary>
public sealed partial class SynthSortChoice(SynthSort sort, string labelKey) : ObservableObject
{
    public SynthSort Sort { get; } = sort;
    public string Label => Loc.T(labelKey);
    [ObservableProperty] bool _chosen;
}

/// <summary>One value beside the results diagram (GMP's SynthValue).</summary>
public sealed record SynthValue(string Label, string Text);

/// <summary>A powder in the found list or the list to develop.</summary>
public sealed record SynthPowder(PowderRow Row, string Name, string Detail);

/// <summary>A kept result: GMP's line of values, a ✔ or ✘ in front of each targeted one, and the pressure warning.</summary>
public sealed record SynthLine(SynthHit Hit, string Name, string Values, string Warning, bool Over, bool Near)
{
    public bool HasWarning => Warning.Length > 0;
}

/// <summary>Powder synthesis: GMP's parametric powder search (its PowderSynthesisViewModel, Gordon's Reloading Tool's
/// PropellantSynthesisWin) with Ogive's face. Finding powders is <see cref="PowderSearch"/>; each charge is
/// <see cref="PowderSynthesis.Compute"/> through <see cref="PowderSynth.RunAsync"/>. It works on a copy of the load
/// taken when it opens; a result is opened as a new load (the original is never changed), and from there its powder
/// can go to the user's database the way every entry is saved.</summary>
public sealed partial class SynthViewModel : ObservableObject
{
    LoadSession? _session;
    XDocument? _load;
    // the load the listed results were found for: "Open as load" builds on it, never on the load as it is now
    XDocument? _runLoad;
    Settings? _settings;
    IReadOnlyList<PowderRow> _rows = [];
    bool _shotshell;
    UnitSet _units = UnitSet.Metric;
    CancellationTokenSource? _cts;
    // bumped on every open and close: a result, a status or a file that arrives for an earlier opening is dropped
    int _gen;
    SynthTargets _runTargets = new();
    readonly Exact _tolerance = new(), _lvMin = new(), _lvMax = new(), _zMin = new();

    /// <summary>Set by the shell: open a result as a new load built on the load it was found for; open it and save
    /// its powder to the user's database; ask before a long run (text, continue button).</summary>
    public Action<XDocument, SynthHit>? OpenLoad { get; set; }
    public Action<XDocument, SynthHit>? SavePowder { get; set; }
    public Func<string, string, Task<bool>>? Ask { get; set; }
    /// <summary>Set by the shell: pick a configuration file to open; pick where to save one (suggested name); pick
    /// where to save the results list (suggested name, HTML or plain text); a result's diagram as PNG (width, height).</summary>
    public Func<Task<string?>>? PickOpenConfig { get; set; }
    public Func<string, Task<string?>>? PickSaveConfig { get; set; }
    public Func<string, bool, Task<string?>>? PickSaveResults { get; set; }
    /// <summary>Draws a result's two charts as a PNG of the given size (the HTML export's diagram pictures); null
    /// when it cannot, and the cell stays empty.</summary>
    public Func<ChartModel, ChartModel, int, int, byte[]?>? DrawCharts { get; set; }
    /// <summary>Set by the shell: a short note after a file was written.</summary>
    public Action<string>? Wrote { get; set; }

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Brp), nameof(Bp), nameof(Br), nameof(LoadFactorText))] PowderFactor _factor;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Both), nameof(Above), nameof(Below))] PowderRange _range = PowderRange.Both;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(All), nameof(DbOnly), nameof(UserOnly))] PowderSource _source = PowderSource.All;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ToleranceBad))] string _toleranceText = "50";
    [ObservableProperty] string _findStatus = "";
    [ObservableProperty] string _problem = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StartText), nameof(Idle))] bool _busy;
    [ObservableProperty] string _progressText = "";
    [ObservableProperty] bool _lvEnabled;
    [ObservableProperty] string _lvMinText = "";
    [ObservableProperty] string _lvMaxText = "";
    [ObservableProperty] bool _zEnabled;
    [ObservableProperty] string _zMinText = "";
    [ObservableProperty] string _loadName = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SortText)), NotifyPropertyChangedFor(nameof(SortLabel))] SynthSort _sortBy;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelected))] SynthLine? _selected;
    [ObservableProperty] string _diagramTitle = "";
    [ObservableProperty] ChartModel _pressureChart = ChartModel.Empty;
    [ObservableProperty] ChartModel _velocityChart = ChartModel.Empty;
    [ObservableProperty] IReadOnlyList<SynthValue> _diagramValues = [];

    public bool Brp => Factor == PowderFactor.Combined;
    public bool Bp => Factor == PowderFactor.Progressivity;
    public bool Br => Factor == PowderFactor.Brisance;
    public bool Both => Range == PowderRange.Both;
    public bool Above => Range == PowderRange.Above;
    public bool Below => Range == PowderRange.Below;
    public bool All => Source == PowderSource.All;
    public bool DbOnly => Source == PowderSource.Db;
    public bool UserOnly => Source == PowderSource.User;
    public bool Idle => !Busy;
    public bool ToleranceBad => !(Format.TryParse(ToleranceText, out double t) && t >= 0);
    public string StartText => Loc.T(Busy ? "Synth.Cancel" : "Synth.Start");
    public bool HasProblem => Problem.Length > 0;
    public bool HasFound => Found.Count > 0;
    public bool HasPowders => Powders.Count > 0;
    public bool HasResults => Results.Count > 0;

    /// <summary>The load powder's value of the chosen factor, as GMP shows it.</summary>
    public string LoadFactorText => _session is { } s ? PowderSynth.OwnValue(s.Doc, Factor).ToString("0.0000", Loc.Culture) : "";

    public ObservableCollection<SynthPowder> Found { get; } = [];
    public ObservableCollection<SynthPowder> Powders { get; } = [];
    public ObservableCollection<SynthLine> Results { get; } = [];
    public SynthTargetRow P { get; private set; } = new("Synth.Pressure", null);
    public SynthTargetRow V { get; private set; } = new("Synth.Velocity", null);
    public SynthTargetRow Bt { get; } = new("Synth.Bt", null);
    public SynthTargetRow Blt { get; } = new("Synth.Blt", null);
    public IReadOnlyList<SynthTargetRow> Rows => [P, V, Bt, Blt];

    /// <summary>GMP's "Discard results with …" rows: pressure, velocity, BT, BLT, load ratio, burnt powder. All
    /// unticked to start with, as in GMP; a row can be ticked while its target row is.</summary>
    public IReadOnlyList<SynthFilterRow> Filters { get; } =
    [
        new("Synth.FilterP", true), new("Synth.FilterV", true), new("Synth.FilterBT", true), new("Synth.FilterBLT", true),
        new("Synth.FilterLV", true), new("Synth.FilterZ", false),
    ];

    /// <summary>The ticks as the engine takes them (GMP's CurrentFilters).</summary>
    public SynthFilters CurrentFilters() => new(Filters[0].Min, Filters[0].Max, Filters[1].Min, Filters[1].Max,
        Filters[2].Min, Filters[2].Max, Filters[3].Min, Filters[3].Max, Filters[4].Min, Filters[4].Max, Filters[5].Min);

    /// <summary>The sort menu, in GMP's order.</summary>
    public IReadOnlyList<SynthSortChoice> SortChoices { get; } =
    [
        new(SynthSort.None, "Synth.SortNone"), new(SynthSort.PUp, "Synth.SortPUp"), new(SynthSort.PDown, "Synth.SortPDown"),
        new(SynthSort.VUp, "Synth.SortVUp"), new(SynthSort.VDown, "Synth.SortVDown"), new(SynthSort.BtUp, "Synth.SortBtUp"),
        new(SynthSort.BtDown, "Synth.SortBtDown"), new(SynthSort.BltUp, "Synth.SortBltUp"), new(SynthSort.BltDown, "Synth.SortBltDown"),
    ];

    public SynthFilterRow LvFilter => Filters[4];
    public SynthFilterRow ZFilter => Filters[5];

    /// <summary>The results box shows the list, or the selected result's diagram.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowList))] bool _showDiagram;
    public bool ShowList => !ShowDiagram;
    [RelayCommand] void UseList() => ShowDiagram = false;
    [RelayCommand] void UseDiagram() => ShowDiagram = true;

    public string SortText => Loc.T("Synth.SortBy") + ": " + SortLabel;
    /// <summary>The sort button shows only the chosen column; its tooltip says "Sort by: ...".</summary>
    public string SortLabel => SortChoices[(int)SortBy].Label;
    public bool HasSelected => Selected != null;

    public SynthViewModel()
    {
        SortChoices[0].Chosen = true;
        Follow(P, 0); Follow(V, 1); Follow(Bt, 2); Follow(Blt, 3);
    }

    /// <summary>A filter row is enabled while its target row is (GMP's Filter).</summary>
    void Follow(SynthTargetRow row, int filter)
    {
        row.Filter = Filters[filter];
        Filters[filter].Enabled = row.Enabled;
        row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SynthTargetRow.Enabled)) Filters[filter].Enabled = row.Enabled; };
    }

    partial void OnLvEnabledChanged(bool value) => Filters[4].Enabled = value;
    partial void OnZEnabledChanged(bool value) => Filters[5].Enabled = value;

    partial void OnProblemChanged(string value) => OnPropertyChanged(nameof(HasProblem));

    [RelayCommand] void UseBrp() => Factor = PowderFactor.Combined;
    [RelayCommand] void UseBp() => Factor = PowderFactor.Progressivity;
    [RelayCommand] void UseBr() => Factor = PowderFactor.Brisance;
    [RelayCommand] void UseBoth() => Range = PowderRange.Both;
    [RelayCommand] void UseAbove() => Range = PowderRange.Above;
    [RelayCommand] void UseBelow() => Range = PowderRange.Below;
    [RelayCommand] void UseAll() => Source = PowderSource.All;
    [RelayCommand] void UseDb() => Source = PowderSource.Db;
    [RelayCommand] void UseUser() => Source = PowderSource.User;

    /// <summary>Opens on a copy of the session's load. Reopened on the same load, the lists and targets stay; the
    /// found powders and results stay only while the load is unchanged since they were found.</summary>
    public void Open(LoadSession session, Settings settings, IReadOnlyList<PowderRow> rows, UnitSet units)
    {
        _settings = settings;
        _rows = rows;
        _load = session.Doc.Snapshot();
        _shotshell = PowderSynth.IsShotshell(_load);
        LoadName = session.Title;
        if (!ReferenceEquals(session, _session) || !Equals(units, _units))
        {
            _session = session;
            _units = units;
            // the boxes keep what they held (a settings file's exact values included), shown in the new units
            var (p, v) = (P.Config(), V.Config());
            P = new("Synth.Pressure", units.Result(Quantity.Pressure));
            V = new("Synth.Velocity", units.Result(Quantity.Velocity));
            P.Apply(p);
            V.Apply(v);
            Follow(P, 0);
            Follow(V, 1);
            OnPropertyChanged(nameof(P));
            OnPropertyChanged(nameof(V));
            OnPropertyChanged(nameof(Rows));
            Found.Clear();
            Powders.Clear();
            Results.Clear();
            Selected = null;
            FindStatus = ProgressText = "";
            _runLoad = null;
        }
        else if (_runLoad is { } run && run.ToString(SaveOptions.DisableFormatting) != _load.ToString(SaveOptions.DisableFormatting))
        {
            Found.Clear();
            Results.Clear();
            Selected = null;
            FindStatus = ProgressText = "";
            _runLoad = null;
        }
        _gen++;
        Problem = _shotshell ? Loc.T("Synth.Shotshell") : rows.Count == 0 ? Loc.T("Synth.NoPowders") : "";
        OnPropertyChanged(nameof(LoadFactorText));
        Changed();
        IsOpen = true;
    }

    [RelayCommand]
    public void Close()
    {
        _gen++;
        // a run stopped by closing says so when the sheet opens again, not where it had got to
        if (Busy) ProgressText = Loc.T("Synth.Cancelled");
        _cts?.Cancel();
        IsOpen = false;
    }

    /// <summary>GMP's Find: the powders within the ‰ window around the load powder's factor.</summary>
    [RelayCommand]
    void Find()
    {
        if (_session is not { } s || ToleranceBad) return;
        double t = Tolerance();
        Found.Clear();
        foreach (var r in PowderSynth.Find(s.Doc, _rows, Factor, t, Range, Source)) Found.Add(Item(r));
        _runLoad ??= _load;
        FindStatus = Loc.F("Synth.FindStatus", Found.Count);
        Changed();
    }

    SynthPowder Item(PowderRow r) => new(r, PowderSynth.Text(r),
        $"Brp {r.Factor(PowderFactor.Combined).ToString("0.0000", Loc.Culture)}  ·  Bp {r.Factor(PowderFactor.Progressivity).ToString("0.0000", Loc.Culture)}  ·  Br {r.Factor(PowderFactor.Brisance).ToString("0.0000", Loc.Culture)}"
        + (r.User ? "  ·  " + Loc.T("Synth.Yours") : ""));

    [RelayCommand]
    void Add(SynthPowder? p)
    {
        if (p != null && Powders.All(x => !ReferenceEquals(x.Row, p.Row))) Powders.Add(p);
        Changed();
    }

    [RelayCommand]
    void AddAll()
    {
        foreach (var p in Found.ToList()) Add(p);
    }

    [RelayCommand]
    void Remove(SynthPowder? p)
    {
        if (p != null && !Busy) Powders.Remove(p);
        Changed();
    }

    /// <summary>The rows as the engine takes them (engine units, load ratio and burnt as fractions).</summary>
    public SynthTargets Targets() => new(P.Band(), V.Band(), Bt.Band(), Blt.Band(),
        LvEnabled ? Fraction(Number(_lvMin, LvMinText)) : 0, LvEnabled ? Fraction(Number(_lvMax, LvMaxText)) : 0,
        ZEnabled ? Fraction(Number(_zMin, ZMinText)) : 0);

    static double Fraction(double percent) => percent > 0 ? percent / 100 : 0;

    /// <summary>A box as GMP's Number reads it (0 when not a number), or the configuration file's exact value while
    /// the box still shows it.</summary>
    static double Number(Exact box, string text) => box.Of(text) ?? (Format.TryParse(text, out double v) ? v : 0);

    double Tolerance() => Number(_tolerance, ToleranceText);

    /// <summary>GMP's Text: 0 as an empty box, else up to three decimals.</summary>
    internal static string Text(double value) => value == 0 ? "" : value.ToString("#,##0.###", Loc.Culture);

    /// <summary>GMP's Start (and, while running, Cancel): refuses shotshells, wants a target, asks past 20 powders.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    async Task Start()
    {
        if (Busy) { _cts?.Cancel(); return; }
        if (_load is null || _settings is null) return;
        if (_shotshell) { Problem = Loc.T("Synth.Shotshell"); return; }
        var targets = Targets().Normalized();
        if (!targets.Any) { Problem = Loc.T("Synth.NoTarget"); return; }
        var list = Powders.ToList();
        if (list.Count == 0) return;
        int gen = _gen;
        if (list.Count > 20 && Ask != null && !await Ask(Loc.F("Synth.Many", list.Count / 20 * 20), Loc.T("Synth.Continue"))) return;
        if (gen != _gen || Busy) return;
        Problem = "";
        Results.Clear();
        Selected = null;
        _runLoad = _load;
        _runTargets = targets;
        Changed();
        Busy = true;
        using var cts = _cts = new CancellationTokenSource();
        try
        {
            var run = await PowderSynth.RunAsync(_load, _settings, targets, CurrentFilters(), list.Select(p => p.Row).ToList(),
                (i, name) => { if (gen == _gen) ProgressText = Loc.F("Synth.Progress", i + 1, list.Count, name); },
                hit =>
                {
                    if (gen != _gen) return;
                    var line = Line(hit);
                    Insert(line);
                    Selected ??= line;
                    Changed();
                }, cts.Token);
            if (gen == _gen)
                ProgressText = run.NoCaseVolume ? Loc.T("Synth.NoCaseVolume")
                    : run.Cancelled ? Loc.T("Synth.Cancelled")
                    : Loc.F("Synth.Finished", run.Hits.Count, run.Discarded);
        }
        finally
        {
            if (ReferenceEquals(_cts, cts)) _cts = null;
            Busy = false;
        }
    }

    /// <summary>GMP's result line (SynthResultDisplayValues_Create): charge, p, v, BT, BLT, fill, burnt, efficiency,
    /// energy; a targeted value carries ✔, or ✘ when out of tolerance.</summary>
    SynthLine Line(SynthHit h)
    {
        var r = h.Result;
        var c = Loc.Culture;
        static string Mark(SynthMark m, string text) => m.Targeted ? (m.Out ? "✘ " : "✔ ") + text : m.Out ? "✘ " + text : text;
        string Pct(double f, string key) => $"{Loc.T(key)} {(f * 100).ToString("0.0", c)} %";
        string Ms(double ms, string key) => $"{Loc.T(key)} {ms.ToString("0.0000", c)} ms";
        string blt = h.Marks.Blt is { Targeted: false, Out: true } ? $"{Loc.T("Synth.CellBlt")} {Loc.T("Synth.Invalid")}" : Ms(r.BulletLeadTime10Pmax, "Synth.CellBlt");
        var parts = new[]
        {
            $"{Format.Charge(h.ChargeKg, _units)} {Format.Label(Format.ChargeUnit(_units))}",
            Mark(h.Marks.P, $"{Format.Pressure(r.MaxPressure, _units)} {Format.Label(_units.Result(Quantity.Pressure))}"),
            Mark(h.Marks.V, $"{Format.Velocity(r.MuzzleVelocity, _units)} {Format.Label(_units.Result(Quantity.Velocity))}"),
            Mark(h.Marks.Bt, Ms(r.MuzzleTime, "Synth.CellBt")),
            h.Marks.Blt.Targeted ? Mark(h.Marks.Blt, blt) : blt,
            Mark(h.Marks.Lv, Pct(r.LoadRatio, "Synth.CellFill")),
            Mark(h.Marks.Z, Pct(r.z, "Synth.CellBurnt")),
            Pct(r.Efficiency, "Synth.CellEff"),
            $"{Format.Energy(r.MuzzleEnergy, _units)} {Format.Label(_units.Result(Quantity.Energy))}",
        };
        string warning = h.Level switch
        {
            PressureLevel.Over => Loc.T("Synth.OverLimit"),
            PressureLevel.Near => Loc.T("Synth.NearLimit"),
            _ => h.Marks.AnyOut ? Loc.T("Synth.OutOfTolerance") : "",
        };
        return new(h, h.Powder, string.Join("  ·  ", parts), warning, h.Level == PressureLevel.Over, h.Level != PressureLevel.Over && warning.Length > 0);
    }

    // ---- order ----

    [RelayCommand]
    void Sort(SynthSortChoice? choice)
    {
        if (choice != null) SortBy = choice.Sort;
    }

    partial void OnSortByChanged(SynthSort value)
    {
        foreach (var c in SortChoices) c.Chosen = c.Sort == value;
        var sorted = Results.ToList();
        Results.Clear();
        foreach (var r in sorted) Insert(r);
    }

    /// <summary>Inserts in the chosen order (GMP's Insert, Gordon's Reloading Tool's rlistAddRow_AutoSort); stable,
    /// so equal values keep run order.</summary>
    void Insert(SynthLine line)
    {
        if (SortBy == SynthSort.None) { Results.Add(line); return; }
        int i = Results.Count;
        while (i > 0 && Compare(line, Results[i - 1]) < 0) i--;
        Results.Insert(i, line);
    }

    int Compare(SynthLine x, SynthLine y)
    {
        Result a = x.Hit.Result, b = y.Hit.Result;
        return SortBy switch
        {
            SynthSort.PUp => a.MaxPressure.CompareTo(b.MaxPressure),
            SynthSort.PDown => b.MaxPressure.CompareTo(a.MaxPressure),
            SynthSort.VUp => a.MuzzleVelocity.CompareTo(b.MuzzleVelocity),
            SynthSort.VDown => b.MuzzleVelocity.CompareTo(a.MuzzleVelocity),
            SynthSort.BtUp => a.MuzzleTime.CompareTo(b.MuzzleTime),
            SynthSort.BtDown => b.MuzzleTime.CompareTo(a.MuzzleTime),
            SynthSort.BltUp => a.BulletLeadTime10Pmax.CompareTo(b.BulletLeadTime10Pmax),
            SynthSort.BltDown => b.BulletLeadTime10Pmax.CompareTo(a.BulletLeadTime10Pmax),
            _ => 0,
        };
    }

    // ---- diagram ----

    /// <summary>A result's diagram button: selects it and shows its diagram.</summary>
    [RelayCommand]
    void Show(SynthLine? line)
    {
        if (line == null) return;
        Selected = line;
        ShowDiagram = true;
    }

    partial void OnSelectedChanged(SynthLine? value) => Draw();

    /// <summary>A result's pressure and velocity along the bullet's travel, as GMP's results diagram (SynthChart, Gordon's
    /// Reloading Tool's synth_ResultsDiagram) draws them: the load's pressure limit, the peak, z1, z2 and the burnout
    /// point marked.</summary>
    internal (ChartModel Pressure, ChartModel Velocity) Charts(SynthHit h)
    {
        var r = h.Result;
        var pts = r.Points;
        if (pts.Count == 0) return (ChartModel.Empty, ChartModel.Empty);
        UnitDef lu = _units.Result(Quantity.Length), pu = _units.Result(Quantity.Pressure), vu = _units.Result(Quantity.Velocity);
        var x = pts.Select(pt => lu.FromBase(pt.xp)).ToArray();
        var marks = new List<ChartMark>();
        void Mark(int i, string label)
        {
            if (i >= 0 && i < pts.Count) marks.Add(new(lu.FromBase(pts[i].xp), label));
        }
        Mark(r.PointIdxZ1, "z1");
        Mark(r.PointIdxZ2, "z2");
        if (r.BurnoutInBarrel) Mark(r.PointIdxBurnout, Loc.T("Canvas.AllBurnt"));
        var runW = _runLoad is { } run ? GrtLoad.Parse(run).W : null;
        double maxBar = runW?.pMaxZul ?? 0, shotStart = runW?.ps ?? 0;
        int xd = lu.Symbol == "in" ? 2 : 0;
        var pressure = new ChartModel(x, pts.Select(pt => pu.FromBase(pt.pressure)).ToArray(), ChartTone.Pressure, Format.Label(lu), Format.Label(pu))
        {
            Limit = maxBar > 0 ? pu.FromBase(maxBar) : null, ShotStart = shotStart > 0 ? pu.FromBase(shotStart) : null,
            LimitLabel = Loc.T("Canvas.Limit"), MarkPeak = true, XDecimals = xd, Marks = marks,
        };
        var velocity = new ChartModel(x, pts.Select(pt => vu.FromBase(pt.velocity)).ToArray(), ChartTone.Velocity, Format.Label(lu), Format.Label(vu))
        {
            XDecimals = xd,
        };
        return (pressure, velocity);
    }

    void Draw()
    {
        if (Selected?.Hit is not { } h || h.Result.Points.Count == 0)
        {
            (DiagramTitle, PressureChart, VelocityChart, DiagramValues) = ("", ChartModel.Empty, ChartModel.Empty, []);
            return;
        }
        var r = h.Result;
        DiagramTitle = h.Powder;
        (PressureChart, VelocityChart) = Charts(h);
        string Q(string text, Quantity q) => text + " " + Format.Label(_units.Result(q));
        string Ms(double ms) => ms.ToString("0.0000", Loc.Culture) + " ms";
        string Pct(double f) => Loc.F("Common.Percent", Format.Percent(f, 1));
        DiagramValues =
        [
            new(Loc.T("Synth.DiagCharge"), $"{Format.Charge(h.ChargeKg, _units)} {Format.Label(Format.ChargeUnit(_units))}"),
            new(Loc.T("Synth.RepP"), Q(Format.Pressure(r.MaxPressure, _units), Quantity.Pressure)),
            new(Loc.T("Synth.RepV"), Q(Format.Velocity(r.MuzzleVelocity, _units), Quantity.Velocity)),
            new(Loc.T("Synth.DiagEnergy"), Q(Format.Energy(r.MuzzleEnergy, _units), Quantity.Energy)),
            new(Loc.T("Synth.RepBt"), Ms(r.MuzzleTime)),
            new(Loc.T("Synth.RepBlt"), Ms(r.BulletLeadTime10Pmax)),
            new(Loc.T("Synth.RepLv"), Pct(r.LoadRatio)),
            new(Loc.T("Synth.RepZ"), Pct(r.z)),
            new(Loc.T("Synth.DiagEfficiency"), Pct(r.Efficiency)),
        ];
    }

    // ---- configuration file ----

    static readonly string[] SortKeys = ["", "p_up", "p_down", "v_up", "v_down", "bt_up", "bt_down", "blt_up", "blt_down"];
    static readonly System.Text.UTF8Encoding Utf8 = new(false);

    /// <summary>The sheet's settings and powder list as GMP's configuration file keeps them (its ToConfig).</summary>
    public PowderSearchConfig ToConfig() => new(Source, Range, Factor, Tolerance(),
        P.Config(), V.Config(), Bt.Config(), Blt.Config(),
        LvEnabled, Number(_lvMin, LvMinText), Number(_lvMax, LvMaxText), ZEnabled, Number(_zMin, ZMinText),
        CurrentFilters(), SortKeys[(int)SortBy],
        Powders.Select(p => new PowderKey(p.Row.Info.Maker, p.Row.Info.Name, p.Row.Info.LotId)).ToList());

    /// <summary>Fills the sheet from a configuration (GMP's Apply). A powder found in neither database is left out, as
    /// GMP and Gordon's Reloading Tool do; a database powder wins over one of the user's with the same name.</summary>
    public void Apply(PowderSearchConfig c)
    {
        (Source, Range, Factor) = (c.Source, c.Range, c.Factor);
        ToleranceText = _tolerance.Set(c.Tolerance, c.Tolerance.ToString("0.###", Loc.Culture));
        P.Apply(c.P); V.Apply(c.V); Bt.Apply(c.Bt); Blt.Apply(c.Blt);
        LvEnabled = c.LvEnabled;
        LvMinText = _lvMin.Set(c.LvMin, Text(c.LvMin));
        LvMaxText = _lvMax.Set(c.LvMax, Text(c.LvMax));
        ZEnabled = c.ZEnabled;
        ZMinText = _zMin.Set(c.ZMin, Text(c.ZMin));
        var f = c.Filters;
        bool[] boxes = [f.PMin, f.PMax, f.VMin, f.VMax, f.BtMin, f.BtMax, f.BltMin, f.BltMax, f.LvMin, f.LvMax, f.ZMin, false];
        for (int i = 0; i < Filters.Count; i++) (Filters[i].Min, Filters[i].Max) = (boxes[2 * i], boxes[2 * i + 1]);
        SortBy = Array.IndexOf(SortKeys, c.SortBy) is var s and > 0 ? (SynthSort)s : SynthSort.None;
        if (!Busy)
        {
            Powders.Clear();
            foreach (var key in c.Powders)
                if (_rows.Where(r => r.Info.Maker == key.Maker && r.Info.Name == key.Name && r.Info.LotId == key.LotId)
                        .OrderBy(r => r.User).FirstOrDefault() is { } row)
                    Powders.Add(Item(row));
        }
        Changed();
    }

    /// <summary>GMP's Open configuration: read with GMP's bounded reader and parser over the sheet as it is.</summary>
    [RelayCommand]
    async Task OpenConfig()
    {
        if (PickOpenConfig is null) return;
        int gen = _gen;
        if (await PickOpenConfig() is not { } path || gen != _gen) return;
        try
        {
            var text = await Task.Run(() => BoundedFile.ReadAllText(path));
            if (gen != _gen) return;
            Apply(PowderSearchConfig.Parse(text, ToConfig()));
            Problem = "";
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
        {
            if (gen == _gen) Problem = Loc.F("Synth.ConfigError", path, e.Message);
        }
    }

    /// <summary>GMP's Save configuration as: the file as GMP and Gordon's Reloading Tool write it.</summary>
    [RelayCommand]
    async Task SaveConfig()
    {
        if (PickSaveConfig is null) return;
        int gen = _gen;
        var text = ToConfig().ToXml();
        if (await PickSaveConfig(LoadName) is not { } path || gen != _gen) return;
        Write(path, text);
    }

    void Write(string path, string text)
    {
        try
        {
            AtomicFile.WriteAllText(path, text, Utf8);
            Problem = "";
            Wrote?.Invoke(Loc.F("Synth.Saved", Path.GetFileName(path)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trouble.Log("Synthesis save", e);
            Problem = Loc.F("Synth.CouldNotSave", Trouble.Reason(e));
        }
    }

    // ---- results list ----

    /// <summary>The results list as GMP's Report builds it: the load, the windows as typed and the results marked
    /// against the last run's targets.</summary>
    public SynthReport Report()
    {
        static SynthTolRow Row(SynthTargetRow r) => r.Enabled
            ? SynthTolRow.From(r.TargetText, r.MinText, r.MaxText, r.Unit) : SynthTolRow.From("", "", "", r.Unit);
        var tolerances = new[]
        {
            Row(P), Row(V), Row(Bt), Row(Blt),
            LvEnabled ? SynthTolRow.From("", LvMinText, LvMaxText, "%") : SynthTolRow.From("", "", "", "%"),
            ZEnabled ? SynthTolRow.From("", ZMinText, "", "%") : SynthTolRow.From("", "", "", "%"),
        };
        var load = _runLoad ?? _load ?? new XDocument(new XElement("GordonsReloadingTool"));
        double pMax = _runLoad is { } run ? GrtLoad.Parse(run).W.pMaxZul : 0;
        var file = _session?.Path is { Length: > 0 } p ? Path.GetFileName(p) : LoadName;
        return new(SynthReportHeader.Of(file, load, _units), tolerances, Results.Select(l => l.Hit).ToList(), _runTargets, pMax, _units,
            "Ogive " + Features.Shell.ShellViewModel.Version)
        {
            Picture = DrawCharts is { } draw ? (hit, w, h) => { var (pc, vc) = Charts(hit); return draw(pc, vc, w, h); } : null,
        };
    }

    [RelayCommand] Task ExportText() => Export(false);
    [RelayCommand] Task ExportHtml() => Export(true);

    /// <summary>GMP's Save the result list as plain text / HTML.</summary>
    async Task Export(bool html)
    {
        if (PickSaveResults is null || !HasResults) return;
        int gen = _gen;
        var name = (_session?.Path is { Length: > 0 } p ? Path.GetFileNameWithoutExtension(p) : LoadName) + " - " + Loc.T("Synth.ResultsName");
        var report = Report();
        if (await PickSaveResults(name, html) is not { Length: > 0 } path || gen != _gen) return;
        Write(path, html ? report.ToHtml() : report.ToText());
    }

    /// <summary>Opens a file with the system's program for it (the browser for HTML); false when none could. Tests
    /// replace it so nothing is launched.</summary>
    public Func<string, bool> OpenFile { get; set; } = SystemOpen;

    static bool SystemOpen(string path)
    {
        if (OperatingSystem.IsWindows()) return Features.Card.CardPrinter.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        var info = new System.Diagnostics.ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { UseShellExecute = false };
        info.ArgumentList.Add(path);
        return Features.Card.CardPrinter.Start(info);
    }

    /// <summary>A new file for a browser copy: in a folder of its own that only this user can open (made fresh each time,
    /// so a copy still open in a browser is never written over, and never in a folder another account could have made),
    /// with such folders from earlier days cleared. Under Ogive's own temp folder
    /// (<see cref="EntryLink.TempRoot"/>), and removed when Ogive ends and before a profile is sealed
    /// (<see cref="Ogive.Core.Privacy.TempFiles"/>).</summary>
    internal static string BrowserPath(string fileName) => BrowserPath(fileName, EntryLink.TempRoot);

    /// <summary><see cref="BrowserPath(string)"/> under <paramref name="root"/> (tests).</summary>
    internal static string BrowserPath(string fileName, string root) =>
        Path.Combine(Ogive.Core.Privacy.TempFiles.NewFolder(root, Ogive.Core.Privacy.TempFiles.BrowserPrefix), fileName);

    /// <summary>The browser copy's file name: the report's title as a file name, cut to whole characters within
    /// <paramref name="maxBytes"/> bytes of UTF-8 (Linux file systems allow 255 bytes, and a Cyrillic or CJK title
    /// of 120 characters can pass that), with ".html".</summary>
    internal static string BrowserName(string title, int maxBytes = 200)
    {
        string name = Format.FileName(title, "Synthesis");
        if (Utf8.GetByteCount(name) > maxBytes)
        {
            var cut = new StringBuilder();
            int bytes = 0;
            var chars = StringInfo.GetTextElementEnumerator(name);
            while (chars.MoveNext())
            {
                string c = chars.GetTextElement();
                if ((bytes += Utf8.GetByteCount(c)) > maxBytes) break;
                cut.Append(c);
            }
            name = cut.ToString().TrimEnd('.', ' ') is { Length: > 0 } n ? n : "Synthesis";
        }
        return name + ".html";
    }

    /// <summary>GMP's Show the result list (HTML): the HTML export written to a new file in a folder of its own in
    /// Ogive's temp folder (<see cref="BrowserPath(string)"/>) and opened in the system's browser. Nothing is saved where the user keeps
    /// files.</summary>
    [RelayCommand]
    void ShowInBrowser()
    {
        if (!HasResults) return;
        var report = Report();
        string path;
        try
        {
            path = BrowserPath(BrowserName(report.Title));
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream, Utf8)) writer.Write(report.ToHtml());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trouble.Log("Synthesis save", e);
            Problem = Loc.F("Synth.CouldNotSave", Trouble.Reason(e));
            return;
        }
        Problem = OpenFile(path) ? "" : Loc.F("Synth.CouldNotOpen", Path.GetFileName(path));
    }

    [RelayCommand]
    void OpenResult(SynthLine? line)
    {
        if (line != null && _runLoad is { } run) OpenLoad?.Invoke(run, line.Hit);
    }

    [RelayCommand]
    void SaveResult(SynthLine? line)
    {
        if (line != null && _runLoad is { } run) SavePowder?.Invoke(run, line.Hit);
    }

    void Changed()
    {
        OnPropertyChanged(nameof(HasFound));
        OnPropertyChanged(nameof(HasPowders));
        OnPropertyChanged(nameof(HasResults));
    }
}
