using System.Collections.ObjectModel;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;

namespace Ogive.Features.SecondOpinion;

/// <summary>The head of a model's column: its name, its heat loss, its curve's colour and line, and its marks (in use now,
/// closest to the measured velocities, burn rate seeded).</summary>
public sealed record OpinionHead(string Name, string Sub, string Tone, string Line, bool InUse, bool Closest, bool Seeded)
{
    public string Spoken => string.Join(", ", new[]
    {
        Name, Sub, Line,
        InUse ? Loc.T("Second.InUse") : "", Closest ? Loc.T("Second.Closest") : "", Seeded ? Loc.T("Second.Seeded") : "",
    }.Where(t => t.Length > 0));
}

/// <summary>A cell of the table: the text, and whether it is the highest or lowest of a quantity the models disagree on.</summary>
public sealed record OpinionCell(string Text, bool Marked);

/// <summary>A line of the table: a quantity, a cell per model, and what the models do on it ("agree" or "disagree here",
/// a fact, never an answer). <see cref="Split"/> colours the verdict.</summary>
public sealed record OpinionLine(string Label, IReadOnlyList<OpinionCell> Cells, string Verdict, bool Split)
{
    public bool HasVerdict => Verdict.Length > 0;
    public string Spoken => Label + ": " + string.Join(", ", Cells.Select(c => c.Text)) + (HasVerdict ? ". " + Verdict : "");
}

/// <summary>The Second opinion sheet. The open load through GMP's models side by side (the model of Gordon's
/// Reloading Tool, and BNP1 at each heat loss GMP offers), on one pressure chart, one velocity chart and one table, with
/// where they agree and where they disagree, and which model's velocities are closest to the measured shots. Model
/// estimates; nothing is written and the load is not changed. No Avalonia types here.</summary>
public sealed partial class SecondOpinionViewModel : ObservableObject
{
    /// <summary>The first model's curve (Gordon's): brass and solid on both charts, as Compare draws its first load.</summary>
    public const ChartTone MainTone = ChartTone.Accent;

    readonly RunGate _gate = new();
    UnitSet _units = UnitSet.Metric;
    bool _bnp1;
    double _heatLoss = 1;
    LoadSession? _load;

    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    /// <summary>Runs the models off the screen's thread; tests and the screenshots run them at once.</summary>
    public Func<Func<OpinionRun>, Task<OpinionRun>> RunWork { get; set; } = work => Task.Run(work);

    public ObservableCollection<OpinionHead> Heads { get; } = [];
    public ObservableCollection<OpinionLine> Lines { get; } = [];
    public ObservableCollection<OpinionLine> MeasuredLines { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] bool _running;
    [ObservableProperty] string _loadTitle = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNote))] string _note = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasResult))] OpinionRun? _result;
    [ObservableProperty] ChartModel _pressureChart = ChartModel.Empty;
    [ObservableProperty] ChartModel _velocityChart = ChartModel.Empty;
    [ObservableProperty] string _pressureCaption = "";
    [ObservableProperty] string _velocityCaption = "";
    [ObservableProperty] string _rule = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSeededNote))] string _seededNote = "";
    [ObservableProperty] string _measuredNote = "";
    [ObservableProperty] bool _hasMeasured;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasInUseNote))] string _inUseNote = "";
    [ObservableProperty] bool _hasCurves;

    public bool HasNote => Note.Length > 0;
    public bool HasResult => Result != null;
    public bool HasSeededNote => SeededNote.Length > 0;
    public bool HasInUseNote => InUseNote.Length > 0;
    /// <summary>The run going on (tests wait for it).</summary>
    public Task Working { get; private set; } = Task.CompletedTask;

    // ── opening and closing ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Opens the sheet on the open load and runs it through every model. <paramref name="bnp1"/> and
    /// <paramref name="heatLoss"/> are the model the loads run with now (its column is marked), <paramref name="covolume"/>
    /// GMP's BNP1 covolume switch as the user has it, <paramref name="storeFile"/> the app's BNP1 powders (read, never
    /// written).</summary>
    public void Open(UnitSet units, bool bnp1, double heatLoss, bool covolume, string storeFile)
    {
        if (CurrentLoad() is not { } s) return;
        _units = units;
        _bnp1 = bnp1;
        _heatLoss = heatLoss;
        _load = s;
        LoadTitle = s.Title;
        Clear();
        Note = "";
        IsOpen = true;
        Working = Run(s, covolume, storeFile);
    }

    [RelayCommand]
    public void Close()
    {
        _gate.Stop();
        Running = false;
        IsOpen = false;
        _load = null;
    }

    public void Relocalize()
    {
        if (IsOpen && Result != null) Show(Result);
    }

    public void SetUnits(UnitSet units)
    {
        _units = units;
        if (IsOpen && Result != null) Show(Result);
    }

    // ── the run ──────────────────────────────────────────────────────────────────────────────────────────────────

    async Task Run(LoadSession s, bool covolume, string storeFile)
    {
        var snapshot = s.Doc.Snapshot();
        string stamp = RunGate.StampOf(snapshot);
        var charges = Measurements.Sheets(s.Doc).SelectMany(m => m.Charges).ToList();
        var ticket = _gate.Start(s, stamp);
        var token = ticket.Token;
        Running = true;
        OpinionRun run;
        try { run = await RunWork(() => Ogive.Core.SecondOpinion.Run(new XDocument(snapshot), storeFile, covolume, charges, token)); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            bool mine = _gate.Current(ticket, IsOpen, _load, () => StampNow(s));
            _gate.Done(ticket);
            if (mine)
            {
                Running = false;
                if (e is not OperationCanceledException) { Trouble.Log("second opinion", e); Note = Loc.T("Second.Failed"); }
            }
            return;
        }
        bool current = _gate.Current(ticket, IsOpen, _load, () => StampNow(s));
        _gate.Done(ticket);
        if (!current) { if (!_gate.Busy) Running = false; return; }   // closed, or the load changed: dropped
        Running = false;
        Show(run);
    }

    static string StampNow(LoadSession s) => RunGate.StampOf(s.Doc.Snapshot());

    void Clear()
    {
        Result = null;
        Heads.Clear();
        Lines.Clear();
        MeasuredLines.Clear();
        PressureChart = VelocityChart = ChartModel.Empty;
        HasCurves = false;
        SeededNote = MeasuredNote = InUseNote = Rule = "";
        HasMeasured = false;
    }

    // ── what is shown ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A model's name in the verdicts and the chart legend: "Gordon's", or Kolbe's with its heat loss in the words
    /// the column heads use (GMP's menu words full, none or a percentage, never "0 %" under a head "None").</summary>
    public static string NameOf(OpinionModel m) => m.Bnp1 ? Loc.F("Second.Bnp1At0", HeatText(m.HeatLoss)) : "Gordon's";

    /// <summary>A heat-loss step in the words of GMP's model menu: full, none or a percentage.</summary>
    public static string HeatText(double step) => step >= 1 ? Loc.T("Shell.Full") : step <= 0 ? Loc.T("Shell.None")
        : Loc.F("Common.Percent", (step * 100).ToString("0", Loc.Culture));

    /// <summary>The legend colour of a column: brass for the first, then the three pin colours in turn.</summary>
    public static string ToneOf(int index) => index == 0 ? CurveChart.ToneName(MainTone) ?? "" : "pin" + ColorOf(index);
    static int ColorOf(int index) => (index - 1) % 3;
    /// <summary>The line style slot of a column (<see cref="CurveChart.LineFor"/>): solid for the first; the others dashed,
    /// dotted and dash-dot, shifted once the colours come round again, so no two curves are drawn alike.</summary>
    public static int SlotOf(int index) => index == 0 ? 0 : 1 + ((index - 1) + (index - 1) / 3) % 3;
    public static string LineOf(int index) => Loc.T("YourData.Compare." + CurveChart.LineFor(SlotOf(index)));

    void Show(OpinionRun run)
    {
        Clear();
        Result = run;
        var rows = run.Rows;
        var vu = _units.Result(Quantity.Velocity);
        var pu = _units.Result(Quantity.Pressure);
        var lu = _units.Result(Quantity.Length);
        int inUse = -1;
        for (int i = 0; i < rows.Count; i++)
        {
            var m = rows[i].Model;
            bool use = m.IsInUse(_bnp1, _heatLoss);
            if (use) inUse = i;
            Heads.Add(new(m.Bnp1 ? Loc.T("W79Model.TagKolbe") : "Gordon's",   // GMP's model names
                m.Bnp1 ? Loc.F("Second.HeatLoss0", HeatText(m.HeatLoss)) : Loc.T("Second.GordonSub"),
                ToneOf(i), LineOf(i), use, run.Closest.Contains(i), rows[i].Seeded));
        }
        InUseNote = inUse < 0 && _bnp1 ? Loc.F("Second.NotAStep0", HeatText(EngineModel.HeatLoss(_heatLoss))) : "";

        string none = "—";
        string Diff(UnitDef u, double v, int d) => Format.Number(u.FromBase(v) - u.FromBase(0), d);
        int ld = FinderCsv.BurnoutDecimals(lu);
        Add(Loc.F("Second.Peak0", Format.Whole(pu)), OpinionQuantity.Peak, r => Format.Pressure(r.PeakBar, _units), s => Diff(pu, s, 0) + " " + Format.Label(pu));
        Add(Loc.F("Second.Velocity0", Format.Whole(vu)), OpinionQuantity.Velocity, r => Format.MuzzleVelocity(r.VelocityMs, _units), s => Diff(vu, s, 0) + " " + Format.Label(vu));
        Add(Loc.F("Second.Burnout0", Format.Whole(lu)), OpinionQuantity.Burnout,
            r => r.BurnoutInBarrel ? Format.In(r.BurnoutM, lu, ld) : Loc.T("Explorer.NotInBarrel"), s => Diff(lu, s, ld) + " " + Format.Label(lu));
        Add(Loc.T("Second.TimeToPeak"), OpinionQuantity.TimeToPeak, r => Format.Milliseconds(r.TimeToPeakMs), s => Loc.F("Common.Milliseconds", Format.Milliseconds(s)));
        Lines.Add(new(Loc.T("Second.Burnt"), rows.Select(r => new OpinionCell(r.HasNumbers ? Format.Percent(r.Burnt, 1) : none, false)).ToList(), "", false));
        Rule = Loc.F("Second.Rule0", Loc.F("Common.Percent", Format.Number(Ogive.Core.SecondOpinion.AgreeShare * 100, 0)));

        void Add(string label, OpinionQuantity q, Func<OpinionRow, string> cell, Func<double, string> spread)
        {
            var s = run.Of(q);
            bool split = s.CanCompare && !s.Agree;
            var cells = rows.Select((r, i) => new OpinionCell(r.HasNumbers ? cell(r) : none, split && (i == s.Highest || i == s.Lowest))).ToList();
            Lines.Add(new(label, cells, Verdict(s, spread), split));
        }

        string Verdict(OpinionSpread s, Func<double, string> spread)
        {
            if (!s.CanCompare) return Loc.T("Second.CannotCompare");
            if (s.NoneInBarrel) return Loc.T("Second.AllBurning");
            if (s.Mixed) return Loc.F("Second.SplitBurnout0", NameOf(rows[s.Lowest].Model), NameOf(rows[s.Highest].Model));
            string pct = Loc.F("Common.Percent", Format.Number(s.Share * 100, 1));
            return s.Agree
                ? Loc.F("Second.Agree0", spread(s.Spread), pct)
                : Loc.F("Second.Disagree0", spread(s.Spread), pct, NameOf(rows[s.Highest].Model), NameOf(rows[s.Lowest].Model));
        }

        // the measured shots: GMP's Chrono vs Sim per model, velocity only
        if (run.SharedCharges > 0)
        {
            HasMeasured = true;
            MeasuredLines.Add(new(Loc.F("Second.Miss0", Format.Whole(vu)),
                run.MissMs.Select((v, i) => new OpinionCell(double.IsFinite(v) ? Diff(vu, v, 1) : none, run.Closest.Contains(i))).ToList(),
                Loc.F("Second.ClosestIs0", string.Join(", ", run.Closest.Select(i => NameOf(rows[i].Model)))), false));
            MeasuredNote = Loc.F("Second.MeasuredNote0", Format.Number(run.SharedCharges, 0));
        }
        else MeasuredNote = Loc.T("Second.NoMeasured");

        SeededNote = rows.Any(r => r.Seeded) ? Loc.T("Second.SeededNote") : "";
        if (rows.All(r => !r.HasNumbers)) Note = Loc.T("Second.NoNumbers");
        else if (rows.Any(r => !r.HasNumbers)) Note = Loc.T("Second.SomeNoNumbers");

        // the curves: Gordon's as the chart's own curve (brass and solid, as its column head says), BNP1 over it; without
        // a result from Gordon's model there are no curves (the BNP1 burn rate is then not seeded either)
        const int main = 0;
        if (!rows[main].HasNumbers) return;
        var ms = rows[main].Sim!;
        var others = Enumerable.Range(0, rows.Count).Where(i => i != main && rows[i].HasNumbers).ToList();
        PressureChart = new(ms.TimeMs, ms.PressureBar.Select(pu.FromBase).ToArray(), MainTone, "ms", Format.Label(pu))
        {
            XDecimals = 3,
            Overlays = others.Select(i => new ChartOverlay(NameOf(rows[i].Model), rows[i].Sim!.TimeMs, rows[i].Sim!.PressureBar.Select(pu.FromBase).ToArray(), ColorOf(i)) { Slot = SlotOf(i) }).ToList(),
        };
        VelocityChart = new(ms.TravelM.Select(lu.FromBase).ToArray(), ms.VelocityMs.Select(vu.FromBase).ToArray(), MainTone, Format.Label(lu), Format.Label(vu))
        {
            XDecimals = lu.Symbol == "in" ? 2 : 0, YDecimals = 0,
            Overlays = others.Select(i => new ChartOverlay(NameOf(rows[i].Model), rows[i].Sim!.TravelM.Select(lu.FromBase).ToArray(), rows[i].Sim!.VelocityMs.Select(vu.FromBase).ToArray(), ColorOf(i)) { Slot = SlotOf(i) }).ToList(),
        };
        PressureCaption = Loc.F("YourData.Compare.PressureOverTime0", Format.Label(pu));
        VelocityCaption = Loc.F("YourData.Compare.VelocityAlongBarrel0", Format.Label(vu));
        HasCurves = true;
    }
}
