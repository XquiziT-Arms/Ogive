using System.ComponentModel;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Card;
using SpreadStore = Ogive.Core.Store.Spreads;

namespace Ogive.Features.Spreads;

/// <summary>One line of a histogram's legend: which line, its words and its value as shown (with the unit).</summary>
public sealed record HistLegend(HistMarkKind Kind, bool Pressure, string Label, string Value);

/// <summary>The Spreads sheet's Distribution region. A velocity and a pressure histogram of the last
/// run's samples, with the load's own (zero-spread) result, the mean, the 5th/95th percentiles and the pressure ceiling
/// marked; how many samples reach that ceiling, as a count and a percent, said to be a model estimate; and the run as a
/// one-page PDF or its samples as a CSV. The ceiling is the cartridge's maximum allowed pressure in the load (GMP's
/// pMaxZul) unless the user types one; it is kept in spreads.json (one undo step). Nothing here changes the load.</summary>
public sealed partial class DistributionViewModel : ObservableObject
{
    readonly SpreadsViewModel _owner;
    string _storedCeiling = "";
    string _paperSource = "";   // the ceiling's source as the PDF says it
    McResult? _shown;

    public DistributionViewModel(SpreadsViewModel owner)
    {
        _owner = owner;
        owner.ResultChanged += Refresh;
        owner.Reloaded += Refresh;
        owner.PropertyChanged += OwnerChanged;
        Refresh();
    }

    /// <summary>Asks where to save: (title, suggested name, "pdf" or "csv"); null when the user cancels.</summary>
    public Func<string, string, string, Task<string?>>? PickSave { get; set; }
    /// <summary>The paper was chosen (the shell keeps it with the card's).</summary>
    public Action<CardPaper>? PaperChosen { get; set; }
    /// <summary>The PDF or CSV being written (one at a time).</summary>
    public Task Writing { get; private set; } = Task.CompletedTask;

    [ObservableProperty] bool _hasResult;
    [ObservableProperty] bool _hasStats;
    [ObservableProperty] HistogramModel _velocityChart = HistogramModel.Empty;
    [ObservableProperty] HistogramModel _pressureChart = HistogramModel.Empty;
    [ObservableProperty] string _velocityChartName = "";
    [ObservableProperty] string _pressureChartName = "";
    [ObservableProperty] IReadOnlyList<HistLegend> _velocityLegend = [];
    [ObservableProperty] IReadOnlyList<HistLegend> _pressureLegend = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CeilingBad), nameof(HasDraft))] string _ceilingText = "";
    [ObservableProperty] string _ceilingHint = "";
    [ObservableProperty] string _ceilingSource = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPast))] string _pastText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPastNote))] string _pastNote = "";
    [ObservableProperty] bool _canEdit;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsA4))] bool _isLetter;

    public bool IsA4 => !IsLetter;
    public CardPaper Paper => IsLetter ? CardPaper.Letter : CardPaper.A4;
    public bool HasPast => PastText.Length > 0;
    public bool HasPastNote => PastNote.Length > 0;
    public string PressureUnit => Format.Label(PressureDef);
    public bool CeilingBad => CeilingText.Trim().Length > 0 && ReadCeiling(CeilingText) == null;
    /// <summary>The ceiling box was typed in and not yet written.</summary>
    public bool HasDraft => CeilingText != _storedCeiling;

    UnitDef VelocityDef => _owner.DistUnits.Result(Quantity.Velocity);
    UnitDef PressureDef => _owner.DistUnits.Result(Quantity.Pressure);

    /// <summary>Sets the paper as the sheet opens (the card's choice).</summary>
    public void SetPaper(CardPaper paper) => IsLetter = paper == CardPaper.Letter;

    [RelayCommand] void UseA4() { IsLetter = false; PaperChosen?.Invoke(CardPaper.A4); }
    [RelayCommand] void UseLetter() { IsLetter = true; PaperChosen?.Invoke(CardPaper.Letter); }

    void OwnerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SpreadsViewModel.CanEdit) or nameof(SpreadsViewModel.ReadOnly) or nameof(SpreadsViewModel.Running))
            CanEdit = _owner.CanEdit && _owner.CurrentLoad() != null;
    }

    // ── the ceiling ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A typed ceiling in bar, read in the shown pressure unit: above 0 and no more than the most kept. Null when it
    /// does not read.</summary>
    internal double? ReadCeiling(string text)
    {
        if (!Format.TryParseShown(text, Loc.Culture, out double v) || !(v > 0)) return null;
        double bar = PressureDef.ToBase(v);
        return double.IsFinite(bar) && bar > 0 && bar <= SpreadStore.MaxCeilingBar ? bar : null;
    }

    string ShowCeiling(double bar) => bar > 0 ? PressureDef.FromBase(bar).ToString("0.##", Loc.Culture) : "";

    /// <summary>Writes the ceiling box when it was changed (one undo step); emptied, the cartridge's own limit is used
    /// again. False when it does not read (it stays as typed and marked) or the write failed.</summary>
    public bool CommitCeiling()
    {
        if (!HasDraft) return true;
        if (!_owner.CanEdit) { CeilingText = _storedCeiling; return true; }
        string typed = CeilingText;
        double? bar = typed.Trim().Length == 0 ? 0 : ReadCeiling(typed);
        if (bar is not { } value) return false;
        if (_owner.DistEdit(s => s.Ceiling = value))
        {
            // the stored value shown again, also when the typed text was the same value in another form ("4300.0")
            CeilingText = _storedCeiling = ShowCeiling(_owner.DistRecord?.Ceiling ?? 0);
            OnPropertyChanged(nameof(HasDraft));
            return true;
        }
        CeilingText = typed;
        return false;
    }

    /// <summary>The cartridge's maximum allowed pressure in bar (GMP's pMaxZul): the last run's, else the open load's; 0 for none.</summary>
    double CartridgeLimit()
    {
        if (_owner.Result is { } r) return r.LimitBar > 0 && double.IsFinite(r.LimitBar) ? r.LimitBar : 0;
        if (_owner.CurrentLoad() is not { } s) return 0;
        double v = LoadEdit.GetBase(new LoadDocument(new XDocument(s.Doc.Snapshot())), Fields.MaxPressure);
        return v > 0 && double.IsFinite(v) ? v : 0;
    }

    /// <summary>The ceiling in use, bar: the user's, else the cartridge's; 0 for none. <paramref name="typed"/>: it is the user's.</summary>
    internal double Ceiling(out bool typed)
    {
        double own = _owner.DistRecord?.Ceiling ?? 0;
        typed = own > 0;
        return typed ? own : CartridgeLimit();
    }

    // ── showing ──────────────────────────────────────────────────────────────────────────────────────────────

    void Refresh()
    {
        CanEdit = _owner.CanEdit && _owner.CurrentLoad() != null;
        OnPropertyChanged(nameof(PressureUnit));
        var vu = VelocityDef;
        var pu = PressureDef;
        // the box: the stored value, unless a draft is typed and the stored value did not change under it
        double stored = _owner.DistRecord?.Ceiling ?? 0;
        string storedText = ShowCeiling(stored);
        if (CeilingText == _storedCeiling || storedText != _storedCeiling) CeilingText = storedText;
        _storedCeiling = storedText;
        OnPropertyChanged(nameof(HasDraft));
        double limit = CartridgeLimit();
        string limitText = limit > 0 ? $"{Format.In(limit, pu, 0)} {Format.Label(pu)}" : "";
        CeilingHint = limit > 0 ? ShowCeiling(limit) : "";
        double ceiling = Ceiling(out bool typed);
        CeilingSource = typed
            ? limit > 0 ? Loc.F("Spreads.Dist.FromYou", limitText) : Loc.T("Spreads.Dist.FromYouNoLimit")
            : limit > 0 ? Loc.F("Spreads.Dist.FromCartridge", limitText) : Loc.T("Spreads.Dist.NoCeiling");
        _paperSource = typed ? CeilingSource   // on paper: the same, without "type a value"
            : limit > 0 ? Loc.F("Spreads.Dist.Pdf.FromCartridge", limitText) : Loc.T("Spreads.Dist.Pdf.NoCeiling");

        var r = _owner.Result;
        _shown = r;
        HasResult = r != null;
        HasStats = r?.VelocityStats != null && r.PressureStats != null;
        if (r == null)
        {
            VelocityChart = PressureChart = HistogramModel.Empty;
            VelocityChartName = PressureChartName = "";
            VelocityLegend = PressureLegend = [];
            PastText = PastNote = "";
            return;
        }
        (VelocityChart, VelocityLegend, VelocityChartName) = Chart(r, false, vu, 0, typed);
        (PressureChart, PressureLegend, PressureChartName) = Chart(r, true, pu, ceiling, typed);
        var (past, ran) = McCeiling.Count(r, ceiling);
        PastText = ceiling > 0 && ran > 0
            ? Loc.F("Spreads.Dist.Past", Format.Number(past, 0), Format.Number(ran, 0), McCeiling.Percent(past, ran))
            : "";
        int left = r.Refused + r.OutOfRange;
        PastNote = ceiling > 0 && ran > 0 && left > 0 ? Loc.F("Spreads.Dist.PastLeftOut", Format.Number(left, 0)) : "";
    }

    /// <summary>One quantity's histogram (in the shown unit), its legend and its spoken name.</summary>
    (HistogramModel, IReadOnlyList<HistLegend>, string) Chart(McResult r, bool pressure, UnitDef u, double ceilingBar, bool typed)
    {
        var raw = pressure ? r.Pressure : r.Velocity;
        var values = new List<double>(r.Samples);
        for (int i = 0; i < r.Samples; i++)
            if (r.Outcome[i] == McOutcome.Ran && double.IsFinite(raw[i])) values.Add(u.FromBase(raw[i]));
        var bins = McHistogram.Of(values);
        string unit = Format.Label(u);
        string Show(double bar) => $"{Format.In(bar, u, 0)} {unit}";
        var marks = new List<HistMark>();
        var legend = new List<HistLegend>();
        double own = pressure ? r.OwnPressure : r.OwnVelocity;
        if (double.IsFinite(own))
        {
            marks.Add(new(HistMarkKind.Own, u.FromBase(own)));
            legend.Add(new(HistMarkKind.Own, pressure, Loc.T("Spreads.Dist.Own"), Show(own)));
        }
        if ((pressure ? r.PressureStats : r.VelocityStats) is { } st)
        {
            marks.Add(new(HistMarkKind.Mean, u.FromBase(st.Mean)));
            marks.Add(new(HistMarkKind.P5, u.FromBase(st.P5)));
            marks.Add(new(HistMarkKind.P95, u.FromBase(st.P95)));
            legend.Add(new(HistMarkKind.Mean, pressure, Loc.T("Spreads.Dist.Mean"), Show(st.Mean)));
            legend.Add(new(HistMarkKind.P5, pressure, Loc.T("Spreads.Dist.P5"), Show(st.P5)));
            legend.Add(new(HistMarkKind.P95, pressure, Loc.T("Spreads.Dist.P95"), Show(st.P95)));
        }
        string ceilingLabel = "";
        if (pressure && ceilingBar > 0)
        {
            marks.Add(new(HistMarkKind.Ceiling, u.FromBase(ceilingBar)));
            ceilingLabel = Loc.F("Spreads.Dist.CeilingAt", Show(ceilingBar));
            legend.Add(new(HistMarkKind.Ceiling, pressure, Loc.T(typed ? "Spreads.Dist.CeilingYours" : "Spreads.Dist.CeilingCartridge"), Show(ceilingBar)));
        }
        string axis = Loc.T(pressure ? "Spreads.Pressure" : "Spreads.Velocity");
        var model = new HistogramModel(bins, pressure) { Marks = marks, AxisName = axis, Unit = unit, CeilingLabel = ceilingLabel };
        string name = values.Count == 0 ? axis
            : Loc.F("Spreads.Dist.ChartName", axis, Format.Number(values.Count, 0), Format.Number(values.Min(), 0), Format.Number(values.Max(), 0), unit);
        return (model, legend, name);
    }

    // ── the PDF and the CSV ──────────────────────────────────────────────────────────────────────────────────

    string BaseName => _owner.LoadTitle.Length > 0 ? _owner.LoadTitle : Loc.T("Spreads.Title");

    /// <summary>What the printed summary holds, every text in the user's language and units; null with no result.</summary>
    public SpreadsSheet? Sheet()
    {
        if (_shown is not { } r) return null;
        var spreads = new List<(string, string)>();
        foreach (var input in McSpreads.Inputs)
        {
            if (!r.Spreads[input].Varies) continue;
            var u = McSamplesCsv.InputUnit(input, _owner.DistUnits);
            spreads.Add((Loc.T("Spreads.Input." + input), $"{Format.Number(r.Spreads[input].Sd / u.Factor, Math.Max(1, u.Decimals + 1))} {Format.Label(u)}"));
        }
        var o = _owner;
        string[] heads = [Loc.T("Spreads.Dist.OwnCaps"), Loc.T("Spreads.MeanCaps"), Loc.T("Spreads.SdCaps"), Loc.T("Spreads.EsCaps"),
            Loc.T("Spreads.P5Caps"), Loc.T("Spreads.P50Caps"), Loc.T("Spreads.P95Caps")];
        var rows = new List<(string, string[])>
        {
            ($"{Loc.T("Spreads.Velocity")} ({o.SpeedUnit})", [o.VelocityOwn, o.VelocityMean, o.VelocitySd, o.VelocityEs, o.VelocityP5, o.VelocityP50, o.VelocityP95]),
            ($"{Loc.T("Spreads.Pressure")} ({o.PressureUnit})", [o.PressureOwn, o.PressureMean, o.PressureSd, o.PressureEs, o.PressureP5, o.PressureP50, o.PressureP95]),
        };
        var notes = new[] { o.CountsNote, Loc.T("Spreads.CutNote"), o.ModelNote, Loc.T("Spreads.NotAdvice") }.Where(n => n.Length > 0).ToList();
        string footer = string.Join(" · ", new[] { BaseName, Loc.F("Plan.Pdf.SeedShort", r.Seed), DateTime.Now.ToString("d", Loc.Culture) });
        return new SpreadsSheet(Loc.T("Spreads.Dist.Pdf.Heading"), BaseName, o.ResultHeader, o.CountsText, spreads, heads, rows,
            VelocityChart, PressureChart, VelocityLegend, PressureLegend, _paperSource, PastText, PastNote, notes, footer);
    }

    string PdfName => Format.FileName(Loc.F("Spreads.Dist.FileName", BaseName), "Spreads") + ".pdf";
    string CsvName => Format.FileName(Loc.F("Spreads.Dist.CsvFileName", BaseName), "Samples") + ".csv";

    /// <summary>Saves the one-page summary where the user picks (written off the screen's thread, whole or not at all).</summary>
    [RelayCommand]
    public async Task SavePdf()
    {
        if (!CommitCeiling()) return;   // the box is marked; the stored ceiling is not printed under it
        if (!Writing.IsCompleted) { _owner.Say?.Invoke(Loc.T("Spreads.Dist.StillWriting")); return; }
        if (Sheet() is not { } sheet) { _owner.Say?.Invoke(Loc.T("Spreads.Dist.NothingToSave")); return; }
        if (PickSave == null || await PickSave(Loc.T("Spreads.Dist.SaveTitle"), PdfName, "pdf") is not { } path) return;
        var paper = Paper;
        try
        {
            Writing = Task.Run(() => SpreadsPdf.Write(sheet, path, paper));
            await Writing;
            _owner.Say?.Invoke(Loc.F("Shell.Saved0", Path.GetFileName(path)));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { _owner.SayProblem?.Invoke(Loc.F("Shell.CouldntSave0", Trouble.Reason(e)), e); }
    }

    /// <summary>Prints the summary as the card prints: the PDF in a temp folder of its own, handed to the system.</summary>
    [RelayCommand]
    public async Task Print()
    {
        if (!CommitCeiling()) return;
        if (!Writing.IsCompleted) { _owner.Say?.Invoke(Loc.T("Spreads.Dist.StillWriting")); return; }
        if (Sheet() is not { } sheet) { _owner.Say?.Invoke(Loc.T("Spreads.Dist.NothingToSave")); return; }
        var paper = Paper;
        try
        {
            string path = CardPdf.PrintPath(PdfName);
            Writing = Task.Run(() => SpreadsPdf.Write(sheet, path, paper));
            await Writing;
            switch (CardPrinter.Print(path))
            {
                case PrintResult.Printed: _owner.Say?.Invoke(Loc.T("Spreads.Dist.SentToPrinter")); break;
                case PrintResult.Opened: _owner.Say?.Invoke(Loc.T("Spreads.Dist.OpenedToPrint")); break;
                default: _owner.SayProblem?.Invoke(Loc.T("Spreads.Dist.CouldNotPrint"), null); break;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { _owner.SayProblem?.Invoke(Loc.F("Spreads.Dist.CouldNotPrint0", Trouble.Reason(e)), e); }
    }

    /// <summary>The last run's samples as CSV text (null with no result): words in Ogive's language, numbers and the separator
    /// in the system's formats, as the ladder's CSV.</summary>
    public string? Csv() => _shown is { } r ? McSamplesCsv.Csv(r, _owner.DistUnits, BaseName) : null;

    /// <summary>Exports the samples as a .csv where the user picks (GMP's whole-or-nothing write, with a BOM as the ladder's).</summary>
    [RelayCommand]
    public async Task ExportCsv()
    {
        if (!Writing.IsCompleted) { _owner.Say?.Invoke(Loc.T("Spreads.Dist.StillWriting")); return; }
        if (Csv() is not { } text) { _owner.Say?.Invoke(Loc.T("Spreads.Dist.NothingToSave")); return; }
        if (PickSave == null || await PickSave(Loc.T("Spreads.Dist.CsvTitle"), CsvName, "csv") is not { } path) return;
        try
        {
            Writing = Task.Run(() => AtomicFile.WriteAllText(path, text, new System.Text.UTF8Encoding(true)));
            await Writing;
            _owner.Say?.Invoke(Loc.F("Shell.Saved0", Path.GetFileName(path)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _owner.SayProblem?.Invoke(Loc.F("Shell.CouldntSave0", Trouble.Reason(e)), e); }
    }
}
