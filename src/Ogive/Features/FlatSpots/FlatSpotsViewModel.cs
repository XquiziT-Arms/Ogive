using System.Collections.ObjectModel;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;

namespace Ogive.Features.FlatSpots;

/// <summary>A measured sheet of the load as a choice: its id, its title and the charges the read can use.</summary>
public sealed record FlatSheet(long Id, string Title)
{
    public override string ToString() => Title;
}

/// <summary>One charge of the read, as shown: the charge, its shots, the mean ± its interval, the SD and the model estimate.</summary>
public sealed record FlatChargeLine(string Charge, string Shots, string Mean, string Range, string Model, string Spoken)
{
    public string[] Cells => [Charge, Shots, Mean, Range, Model];
    public override string ToString() => Spoken;
}

/// <summary>One neighbour step of the read, as shown: the step, the velocity change ± its interval, the change per unit of
/// charge ± its interval, the model's, and whether the shots tell the step apart from the ladder.</summary>
public sealed record FlatStepLine(string Step, string Change, string PerUnit, string Model, string Read, bool Told, string Spoken)
{
    public string[] Cells => [Step, Change, PerUnit, Model, Read];
    public override string ToString() => Spoken;
}

/// <summary>The Flat spots sheet. From the velocities measured on one of the open load's measured sheets
/// it shows where the velocity changed least per charge step: each charge's mean with its interval, every neighbour step,
/// the stretches the shots tell apart from the ladder as a whole (<see cref="FlatSpotStats"/>), and plainly "can't tell with
/// this many shots" when they are too few. Beside them the model's velocity curve and its change per step, from GMP's
/// engine (run off the screen's thread). Statistics only: no screen picks or names a charge to load. The sheet chosen is
/// kept for the load in memory; nothing is written and the load is never changed.</summary>
public sealed partial class FlatSpotsViewModel : ObservableObject
{
    UnitSet _units = UnitSet.Metric;
    bool _quiet;
    int _generation;

    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    /// <summary>Runs GMP's engine for the model away from the screen's thread (tests run it at once).</summary>
    public Func<Func<FlatModel>, Task<FlatModel>> RunWork { get; set; } = work => Task.Run(work);
    /// <summary>Set by the shell: show these stretches on the ladder target view (Group statistics).</summary>
    public Action? ShowOnLadder { get; set; }

    public ObservableCollection<FlatSheet> Sheets { get; } = [];
    public ObservableCollection<FlatChargeLine> ChargeLines { get; } = [];
    public ObservableCollection<FlatStepLine> StepLines { get; } = [];
    public ObservableCollection<string> StretchLines { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] string _loadTitle = "";
    [ObservableProperty] bool _hasSheets;
    [ObservableProperty] FlatSheet? _selected;
    [ObservableProperty] bool _hasRead;
    [ObservableProperty] string _verdict = "";
    [ObservableProperty] bool _thin;
    [ObservableProperty] bool _found;
    [ObservableProperty] string _ladderLine = "";
    [ObservableProperty] string _spreadLine = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNotes))] string _notes = "";
    [ObservableProperty] string _modelLine = "";
    [ObservableProperty] bool _running;
    [ObservableProperty] FlatChartModel _chart = FlatChartModel.Empty;
    [ObservableProperty] IReadOnlyList<string> _chargeHeaders = [];
    [ObservableProperty] IReadOnlyList<string> _stepHeaders = [];
    [ObservableProperty] string _noSheetText = "";

    public bool HasNotes => Notes.Length > 0;
    public bool CanShowOnLadder => Found && ShowOnLadder != null;
    /// <summary>The read shown (tests; null: none).</summary>
    public FlatRead? Read { get; private set; }
    /// <summary>The model shown (tests).</summary>
    public FlatModel Model { get; private set; } = FlatModel.None;
    /// <summary>The model run in flight (tests await it).</summary>
    public Task Computing { get; private set; } = Task.CompletedTask;

    UnitDef ChargeUnit => Format.ChargeUnit(_units);
    UnitDef VelocityUnit => _units.Result(Quantity.Velocity);
    string Cu => Format.Label(ChargeUnit);
    string Vu => Format.Label(VelocityUnit);

    partial void OnFoundChanged(bool value) => OnPropertyChanged(nameof(CanShowOnLadder));

    // ── opening and closing ──────────────────────────────────────────────────────────────────────────────────────

    public void Open(UnitSet units)
    {
        _units = units;
        IsOpen = true;
        Relabel();
        Reload();
    }

    [RelayCommand]
    public void Close()
    {
        _generation++;
        IsOpen = false;
        Running = false;
    }

    /// <summary>Closes this sheet and shows the stretches on the ladder target view.</summary>
    [RelayCommand]
    void Ladder()
    {
        if (ShowOnLadder is not { } show) return;
        Close();
        show();
    }

    public void Relocalize()
    {
        Relabel();
        if (IsOpen) Reload();
    }

    public void SetUnits(UnitSet units)
    {
        _units = units;
        Relabel();
        if (IsOpen) Show(keepModel: true);
    }

    /// <summary>The load's measured sheets changed (or another load is open): read again.</summary>
    public void Refresh()
    {
        if (IsOpen) Reload();
    }

    void Relabel()
    {
        // The headings keep each unit whole (Format.Whole: a word joiner after its "/" and
        // "-"), so hu "90 %-os intervallum (ft/s)" never breaks as "(ft/" over "s)"; the spoken texts keep Format.Label
        string Cu = Format.Whole(this.Cu), Vu = Format.Whole(this.Vu);
        ChargeHeaders =
        [
            Loc.F("FlatSpots.ColCharge", Cu), Loc.T("FlatSpots.ColShots"), Loc.F("FlatSpots.ColMean", Vu),
            Loc.F("FlatSpots.ColRange", Vu), Loc.F("FlatSpots.ColModel", Vu),
        ];
        StepHeaders =
        [
            Loc.F("FlatSpots.ColStep", Cu), Loc.F("FlatSpots.ColChange", Vu), Loc.F("FlatSpots.ColPerUnit", Vu, Cu),
            Loc.F("FlatSpots.ColModelPerUnit", Vu, Cu), Loc.T("FlatSpots.ColRead"),
        ];
        NoSheetText = Loc.T("FlatSpots.NoSheet");
    }

    void Reload()
    {
        var s = CurrentLoad();
        _quiet = true;
        try
        {
            Sheets.Clear();
            LoadTitle = s?.Title ?? "";
            if (s != null)
                foreach (var sheet in Measurements.Sheets(s.Doc))
                    Sheets.Add(new FlatSheet(sheet.Id, Loc.F("FlatSpots.SheetTitle", sheet.Title, FlatSpotStats.Usable(sheet))));
            HasSheets = Sheets.Count > 0;
            var chosen = s == null ? null : FlatSpotStats.SheetFor(s);
            Selected = chosen == null ? Sheets.FirstOrDefault() : Sheets.FirstOrDefault(x => x.Id == chosen.Id);
        }
        finally { _quiet = false; }
        Model = FlatModel.None;
        Show(keepModel: false);
    }

    partial void OnSelectedChanged(FlatSheet? value)
    {
        if (_quiet || !IsOpen || value == null) return;
        if (CurrentLoad() is { } s) FlatSpotStats.Choose(s, value.Id);
        Model = FlatModel.None;
        Show(keepModel: false);
    }

    MeasureSheet? SheetShown(LoadSession s) =>
        Selected is { } sel ? Measurements.Sheets(s.Doc).FirstOrDefault(x => x.Id == sel.Id) : null;

    /// <summary>Reads the chosen sheet and shows it; unless the model is kept, runs GMP's engine for it afresh.</summary>
    void Show(bool keepModel)
    {
        var s = CurrentLoad();
        var sheet = s == null ? null : SheetShown(s);
        Read = sheet == null ? null : FlatSpotStats.Of(sheet.Charges);
        HasRead = Read != null;
        Fill();
        if (keepModel || s == null || Read == null || Read.Charges.Count == 0)
        {
            if (!keepModel) { _generation++; Running = false; ModelLine = ""; }
            return;
        }
        Compute(s, Read);
    }

    void Compute(LoadSession s, FlatRead read)
    {
        int gen = ++_generation;
        XDocument snapshot = s.Doc.Snapshot();
        var settings = s.Settings;
        var charges = read.Charges.Select(c => c.ChargeKg).ToList();
        Running = true;
        ModelLine = Loc.T("FlatSpots.ModelRunning");
        Computing = Run();

        async Task Run()
        {
            FlatModel? model = null;
            try { model = await RunWork(() => FlatSpotStats.Model(snapshot, settings, charges)); }
            catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("running the flat-spot model", e); }
            if (gen != _generation || !IsOpen) return;
            Running = false;
            Model = model ?? new FlatModel([], [], "");   // not None: the line says the model gave no numbers
            Fill();
        }
    }

    // ── showing ─────────────────────────────────────────────────────────────────────────────────────────────────

    double PerUnit(double msPerKg) => VelocityUnit.FromBase(msPerKg) / ChargeUnit.FromBase(1);
    string Slope(double msPerKg) => Format.Signed(Format.Number(PerUnit(msPerKg), 1));
    string Speed(double ms) => Format.In(ms, VelocityUnit, 0);
    string SpeedHalf(double ms) => Format.In(ms, VelocityUnit, 1);
    string ChargeText(double kg) => Format.Charge(kg, _units);

    /// <summary>Which model made the curve, in the words the canvas uses; "" for the model of Gordon's Reloading Tool.</summary>
    static string ModelText(string label) =>
        !label.StartsWith("BNP1", StringComparison.Ordinal) ? ""
        : label.Contains("seeded", StringComparison.Ordinal) ? Loc.T("Sim.Bnp1ModelBurnRateSeeded") : Loc.T("Sim.Bnp1Model");

    void Fill()
    {
        ChargeLines.Clear();
        StepLines.Clear();
        StretchLines.Clear();
        var read = Read;
        if (read == null)
        {
            Verdict = LadderLine = SpreadLine = Notes = ModelLine = "";
            Thin = Found = false;
            Chart = FlatChartModel.Empty;
            return;
        }
        var model = Model;
        bool hasModel = model.AtCharges.Count == read.Charges.Count && model.AtCharges.Count > 0;
        var points = new List<FlatPoint>();
        for (int i = 0; i < read.Charges.Count; i++)
        {
            var c = read.Charges[i];
            double half = i < read.MeanHalfMs.Count ? read.MeanHalfMs[i] : double.NaN;
            string charge = ChargeText(c.ChargeKg), mean = Speed(c.MeanMs);
            string range = double.IsFinite(half) ? Speed(c.MeanMs - half) + " – " + Speed(c.MeanMs + half) : "–";
            string at = hasModel && model.AtCharges[i] is { } v ? Speed(v) : "–";
            ChargeLines.Add(new(charge, c.Shots.ToString(Loc.Culture), mean, range, at,
                Loc.F("FlatSpots.ChargeSpoken", charge + " " + Cu, c.Shots, mean + " " + Vu, range == "–" ? "–" : range + " " + Vu,
                    at == "–" ? "–" : at + " " + Vu)));
            points.Add(new(ChargeUnit.FromBase(c.ChargeKg), VelocityUnit.FromBase(c.MeanMs), double.IsFinite(half) ? VelocityUnit.FromBase(half) : double.NaN, c.Shots));
        }

        foreach (var w in read.Steps)
        {
            string step = ChargeText(w.FromKg) + " → " + ChargeText(w.ToKg);
            double dc = w.ToKg - w.FromKg;
            string change = Format.Signed(Format.Number(VelocityUnit.FromBase(w.ChangeMs), 1)) + " ± " + Format.Number(VelocityUnit.FromBase(w.Half * dc), 1);
            string per = Slope(w.Slope) + " ± " + Format.Number(PerUnit(w.Half), 1);
            string mod = FlatSpotStats.ModelSlope(read, model, w) is { } ms ? Slope(ms) : "–";
            string told = w.Told ? Loc.T("FlatSpots.ToldLess") : "–";
            StepLines.Add(new(step, change, per, mod, told, w.Told,
                Loc.F("FlatSpots.StepSpoken", step + " " + Cu, change + " " + Vu, per, mod, told)));
        }

        foreach (var w in read.Stretches)
        {
            string mod = FlatSpotStats.ModelSlope(read, model, w) is { } ms ? Slope(ms) : "–";
            StretchLines.Add(Loc.F("FlatSpots.Stretch", ChargeText(w.FromKg), ChargeText(w.ToKg), Cu, Slope(w.Slope), Format.Number(PerUnit(w.Half), 1),
                Vu, w.Steps, mod));
        }

        var t = read.Trend;
        Thin = read.Thin;
        Found = read.Verdict == FlatVerdict.Found;
        Verdict = read.Verdict switch
        {
            FlatVerdict.TooFew => Loc.T("FlatSpots.TooFew"),
            FlatVerdict.NotRising => Loc.T("FlatSpots.NotRising"),
            FlatVerdict.CantTell when read.Least is { } l => Loc.F("FlatSpots.CantTell", ChargeText(l.FromKg), ChargeText(l.ToKg), Cu),
            FlatVerdict.CantTell => Loc.T("FlatSpots.NotRising"),
            FlatVerdict.NoneLess => Loc.T("FlatSpots.NoneLess"),
            _ => Loc.F("FlatSpots.Found", read.Stretches.Count),
        };
        LadderLine = t is { Slope: { } b, SlopeLow: { } blo, SlopeHigh: { } bhi }
            ? Loc.F("Measure.Stats.Trend", Slope(b), Vu, Cu, Slope(blo), Slope(bhi)) : "";
        SpreadLine = t.PooledSdMs is { } sp
            ? Loc.F("FlatSpots.Spread", SpeedHalf(sp), Vu, t.Df) + " " + (read.Windows > 0 ? Loc.F("FlatSpots.Windows", read.Windows) : "")
            : "";
        var notes = new List<string>();
        int few = read.Charges.Count(c => c.Shots < ShotStats.FewShots);
        if (few > 0) notes.Add(Loc.F("FlatSpots.FewShots", few, ShotStats.FewShots));
        if (t.LeftOut > 0) notes.Add(Loc.F("Measure.Stats.LeftOut", t.LeftOut));
        Notes = string.Join(" ", notes.Select(n => n.TrimEnd()));
        ModelLine = Running ? Loc.T("FlatSpots.ModelRunning")
            : !hasModel ? (read.Charges.Count > 0 && !ReferenceEquals(model, FlatModel.None) ? Loc.T("FlatSpots.ModelNone") : ModelLine)
            : Loc.T("FlatSpots.ModelNote") + (ModelText(model.Label) is { Length: > 0 } mt ? " " + mt : "");

        var curve = model.Curve.Select(q => (ChargeUnit.FromBase(q.ChargeKg), VelocityUnit.FromBase(q.VelocityMs))).ToList();
        Chart = points.Count == 0 ? FlatChartModel.Empty : new FlatChartModel(points, curve, Cu, Vu)
        {
            Stretches = read.Stretches.Select(w => (ChargeUnit.FromBase(w.FromKg), ChargeUnit.FromBase(w.ToKg))).ToList(),
            AxisName = Loc.T("Ladder.Charge"),
            MeasuredName = Loc.F("FlatSpots.ChartMeasured", Vu),
            ModelName = Loc.T("FlatSpots.ChartModel"),
            StretchName = Loc.T("FlatSpots.ChartStretch"),
            ShotsLabel = n => Loc.F("Measure.Stats.ShotsN", n),
            Spoken = Loc.F("FlatSpots.ChartSpoken", points.Count, read.Stretches.Count),
        };
    }
}
