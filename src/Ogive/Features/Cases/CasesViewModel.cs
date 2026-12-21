using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Cases;

/// <summary>A lot in the list.</summary>
public sealed partial class CasesLotRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty] bool _on;
    public string Spoken => Detail.Length > 0 ? $"{Title}, {Detail}" : Title;
    public override string ToString() => Spoken;
}

/// <summary>One of a row of choices (the sheet's parts, what to sort by, the kind of measurement).</summary>
public sealed partial class CasesChoice(string key, string titleKey) : ObservableObject
{
    public string Key { get; } = key;
    public string Title => Loc.T(titleKey);
    [ObservableProperty] bool _on;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
    public override string ToString() => Title;
}

/// <summary>A case as weighed last, in the shown units, with its bin by the sort chosen.</summary>
public sealed record CaseRow(int Number, string NumberText, string Empty, string Powder, string Water, string Capacity, string Kept, string Bin)
{
    public string Spoken => string.Join(", ", new[] { NumberText, Empty, Powder, Water, Capacity, Kept, Bin }.Where(x => x.Length > 0));
    /// <summary>The row's Delete says which case it is for.</summary>
    public string DeleteName => Loc.F("Common.RowName", Loc.T("Cases.DeleteCase"), Loc.F("Cases.CaseNumber", NumberText));
}

/// <summary>A set kept from the assistant.</summary>
public sealed record CaseSetRow(string Id, string Title)
{
    public string DeleteName => Loc.F("Common.RowName", Loc.T("Cases.DeleteSet"), Title);
}

/// <summary>A bin of cases.</summary>
public sealed record CaseBinRow(string Letter, string Range, string Count, string Cases)
{
    public string Spoken => $"{Letter}, {Range}, {Count}, {Cases}";
}

/// <summary>A measurement in the log.</summary>
public sealed record CaseMeasureRow(string Id, string DateText, string CaseText, string Value, string Note)
{
    public bool HasNote => Note.Length > 0;
    public string Spoken => string.Join(", ", new[] { DateText, CaseText, Value, Note }.Where(x => x.Length > 0));
    public string DeleteName => Loc.F("Common.RowName", Loc.T("Cases.DeleteMeasure"), Spoken);
}

/// <summary>The Cases sheet. For each of the brass lots: the cases weighed in the bulk density
/// (Pcd) assistant and kept there (Weights); the cases sorted into bins by weight or capacity, with a histogram, bins worked
/// out from the data and a label for each bin (Sorting); and logs of runout, neck wall and headspace (Logs). Everything
/// lives in brass-cases.json, a side file (<see cref="BrassCases"/>), shared with the assistant; every change is one step of
/// the sheet's own undo and is written at once. Measurements of the user's own cases, not model numbers.</summary>
public sealed partial class CasesViewModel : ObservableObject
{
    public const string Weights = "weights", Sorting = "sorting", Logs = "logs";
    public const string ByWeight = "weight", ByCapacity = "capacity";

    SideBook<CasesFile>? _book;
    string _selected = "";
    UnitSet _units = UnitSet.Metric;

    public Func<SideStore> Store { get; set; } = () => new SideStore();
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    /// <summary>The brass lots (the Brass sheet's book).</summary>
    public Func<BrassFile?> BrassData { get; set; } = () => null;
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    public Func<string, Task>? Copy { get; set; }

    public ObservableCollection<CasesLotRow> Lots { get; } = [];
    public ObservableCollection<CaseRow> Cases { get; } = [];
    public ObservableCollection<CaseSetRow> Sets { get; } = [];
    public ObservableCollection<CaseBinRow> Bins { get; } = [];
    public ObservableCollection<CaseMeasureRow> Measures { get; } = [];
    public IReadOnlyList<CasesChoice> Parts { get; } = [new(Weights, "Cases.Part.Weights"), new(Sorting, "Cases.Part.Sorting"), new(Logs, "Cases.Part.Logs")];
    public IReadOnlyList<CasesChoice> SortChoices { get; } = [new(ByWeight, "Cases.By.Weight"), new(ByCapacity, "Cases.By.Capacity")];
    public IReadOnlyList<CasesChoice> Kinds { get; } = CaseMeasure.Kinds.Select(k => new CasesChoice(k, "Cases.Kind." + k)).ToList();

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoLots))] bool _hasLots;
    [ObservableProperty] bool _hasSelected;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty] string _lotTitle = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsWeights), nameof(ShowsSorting), nameof(ShowsLogs))] string _part = Weights;
    [ObservableProperty] string _sortBy = ByWeight;
    [ObservableProperty] string _kind = CaseMeasure.Runout;

    // weights
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoCases))] bool _hasCases;
    [ObservableProperty] string _casesSummary = "";

    // sorting
    [ObservableProperty, NotifyPropertyChangedFor(nameof(WidthBad)), NotifyPropertyChangedFor(nameof(WidthNote))] string _widthText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(WidthNote))] string _widthHint = "";
    [ObservableProperty] string _suggestedText = "";
    [ObservableProperty] HistogramModel _chart = HistogramModel.Empty;
    [ObservableProperty] string _chartName = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoSorted))] bool _hasSorted;
    [ObservableProperty] string _sortSummary = "";
    [ObservableProperty] string _labelsText = "";
    [ObservableProperty] string _sortUnit = "";

    // logs
    [ObservableProperty] bool _hasMeasures;
    [ObservableProperty] string _statsText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewDateBad))] string _newDate = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewCaseBad))] string _newCase = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewValuesBad))] string _newValues = "";
    [ObservableProperty] string _newNote = "";

    public bool NoLots => !HasLots;
    public bool NoCases => !HasCases;
    public bool NoSorted => !HasSorted;
    public bool CanEdit => !ReadOnly;
    public bool HasFileNote => FileNote.Length > 0;
    public bool ShowsWeights => Part == Weights;
    public bool ShowsSorting => Part == Sorting;
    public bool ShowsLogs => Part == Logs;
    public string SelectedId => _selected;
    public string File => _book?.File ?? "";
    public string DateHint => Loc.F("Brass.DateHint", EntryDates.Example(Loc.Culture));
    public string MassUnit => Format.Label(MassDef);
    public string VolumeUnit => Format.Label(VolumeDef);
    public string LengthUnit => Format.Label(LengthDef);
    public string ValuesHint => Loc.F("Cases.ValuesHint", LengthUnit);

    public bool WidthBad => WidthText.Trim().Length > 0 && TypedWidth() == null;
    /// <summary>A width that does not read is told in words under the box, not only in red;
    /// the view says it when the box loses the keys (<see cref="SayWidthBad"/>).</summary>
    public string WidthNote => !WidthBad ? "" : WidthHint.Length > 0 ? Loc.F("Cases.WidthBad", WidthHint, SortUnit) : Loc.T("Cases.WidthBadPlain");
    public void SayWidthBad() { if (WidthBad) Say?.Invoke(WidthNote); }
    public bool NewDateBad => EntryDates.Store(NewDate, Loc.Culture) == null;
    public bool NewCaseBad => NewCase.Trim().Length > 0 && ParseCase(NewCase) == null;
    public bool NewValuesBad => NewValues.Trim().Length > 0 && ParseValues(NewValues) == null;

    UnitDef MassDef => Format.ChargeUnit(_units);
    UnitDef VolumeDef => Format.UnitOf(Fields.CaseVolume, _units);
    UnitDef LengthDef => Format.UnitOf(Fields.CaseLength, _units);
    /// <summary>Measurements are shown to one decimal more than a case length (a hundredth of a mm, a ten-thousandth of an inch).</summary>
    int LengthDecimals => Math.Min(LengthDef.Decimals + 1, 5);
    UnitDef SortDef => SortBy == ByCapacity ? VolumeDef : MassDef;

    /// <summary>The data as it is now (tests).</summary>
    public CasesFile? Data => _book?.Data;

    /// <summary>Opens the sheet on a lot (null: the open load's lot, else the one chosen before, else the first).</summary>
    public void Open(UnitSet units, string? lotId = null)
    {
        _units = units;
        Book();
        if (lotId != null) _selected = lotId;
        else if (CurrentLoad() is { } s && LoadLinks.For(s) is { } link && BrassData() is { } brass && BrassLots.UseOf(brass, link) is { } use) _selected = use.Lot;
        if (NewDate.Length == 0) NewDate = EntryDates.Show(EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)), Loc.Culture);
        Pick(Parts, Part);
        Pick(SortChoices, SortBy);
        Pick(Kinds, Kind);
        UnitsChanged();
        Reload();
        IsOpen = true;
    }

    /// <summary>The kept weights' book, read the first time it is asked (the Pcd assistant keeps weights in it without this
    /// sheet being opened). Null never: a file that cannot be read gives a book that is read-only.</summary>
    public SideBook<CasesFile> Book()
    {
        if (_book == null)
        {
            _book = BrassCases.Open(Store());
            ReadOnly = _book.ReadOnly;
            FileNote = _book.Notice ?? "";
            if (_book.Notice is { } notice) SayProblem?.Invoke(notice, null);
            _book.Changed += () => { if (_book.Notice is { } n && n != FileNote) FileNote = n; };
        }
        return _book;
    }

    [RelayCommand]
    public void Close() => IsOpen = false;

    public void Relocalize()
    {
        foreach (var c in Parts.Concat(SortChoices).Concat(Kinds)) c.Relocalize();
        OnPropertyChanged(nameof(DateHint));
        OnPropertyChanged(nameof(ValuesHint));
        if (IsOpen) Reload();
    }

    public void SetUnits(UnitSet units)
    {
        _units = units;
        WidthText = "";
        UnitsChanged();
        if (IsOpen) Reload();
    }

    void UnitsChanged()
    {
        OnPropertyChanged(nameof(MassUnit));
        OnPropertyChanged(nameof(VolumeUnit));
        OnPropertyChanged(nameof(LengthUnit));
        OnPropertyChanged(nameof(ValuesHint));
    }

    static void Pick(IReadOnlyList<CasesChoice> choices, string key)
    {
        foreach (var c in choices) c.On = c.Key == key;
    }

    bool Change(Action<CasesFile> edit)
    {
        if (_book == null || ReadOnly) return false;
        bool done = _book.Change(edit, out var problem);
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Cases.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload();
        return done;
    }

    void Reload()
    {
        if (_book is not { } book) return;
        var brass = BrassData() ?? new BrassFile();
        var data = book.Data;
        if (brass.Lots.All(l => l.Id != _selected)) _selected = brass.Lots.Count > 0 ? brass.Lots[0].Id : "";
        for (int i = Lots.Count - 1; i >= 0; i--)
            if (brass.Lots.All(l => l.Id != Lots[i].Id)) Lots.RemoveAt(i);
        for (int i = 0; i < brass.Lots.Count; i++)
        {
            var lot = brass.Lots[i];
            int at = -1;
            for (int j = 0; j < Lots.Count; j++) if (Lots[j].Id == lot.Id) { at = j; break; }
            CasesLotRow row;
            if (at < 0) Lots.Insert(i, row = new CasesLotRow(lot.Id));
            else { row = Lots[at]; if (at != i) Lots.Move(at, i); }
            row.Title = NameOf(lot);
            var kept = BrassCases.Of(data, lot.Id);
            row.Detail = string.Join(" · ", new[] { Loc.F("Cases.LotWeighed", BrassCases.Latest(kept).Count), Loc.F("Cases.LotMeasured", kept?.Logs.Count ?? 0), lot.Cartridge.Trim() }.Where(x => x.Length > 0));
            row.On = lot.Id == _selected;
        }
        HasLots = brass.Lots.Count > 0;
        var sel = BrassLots.Find(brass, _selected);
        HasSelected = sel != null;
        LotTitle = sel != null ? NameOf(sel) : "";
        var cases = sel != null ? BrassCases.Of(data, sel.Id) : null;
        var letters = ShowSorting(cases);
        ShowWeights(cases, letters);
        ShowLogs(cases);
        CanUndo = book.CanUndo;
        CanRedo = book.CanRedo;
        Reloaded?.Invoke();
    }

    /// <summary>Raised after the sheet was filled again (the view puts the focus back when its control went away).</summary>
    public event Action? Reloaded;

    static string NameOf(BrassLot lot) => lot.Name.Trim().Length > 0 ? lot.Name.Trim() : Loc.T("Brass.Unnamed");

    string Mass(double? kg) => kg is { } v ? Format.In(v, MassDef, MassDef.Decimals + 1) : "";

    void ShowWeights(LotCases? lot, IReadOnlyDictionary<int, string> letters)
    {
        Cases.Clear();
        var kept = new Dictionary<int, string>();
        if (lot != null)
            foreach (var s in lot.Sets)
                foreach (var c in s.Cases) kept[c.Number] = EntryDates.Show(s.Date, Loc.Culture);
        foreach (var c in BrassCases.Latest(lot))
        {
            string capacity = BulkDensity.Net(c.EmptyKg, c.WaterKg) is { } w ? Format.In(BulkDensity.CaseVolume(w), VolumeDef, VolumeDef.Decimals + 1) : "";
            Cases.Add(new CaseRow(c.Number, c.Number.ToString(Loc.Culture), Mass(c.EmptyKg), Mass(c.PowderKg), Mass(c.WaterKg), capacity,
                kept.GetValueOrDefault(c.Number, ""), letters.GetValueOrDefault(c.Number, "")));
        }
        HasCases = Cases.Count > 0;
        Sets.Clear();
        if (lot != null)
            for (int i = lot.Sets.Count - 1; i >= 0; i--)
            {
                var s = lot.Sets[i];
                Sets.Add(new CaseSetRow(s.Id, Loc.F("Cases.SetTitle", EntryDates.Show(s.Date, Loc.Culture), CaseSort.Ranges(s.Cases.Select(c => c.Number), Loc.Culture))));
            }
        CasesSummary = HasCases ? Loc.F("Cases.Summary", Cases.Count, Sets.Count) : "";
    }

    double? TypedWidth()
    {
        if (!Format.TryParseShown(WidthText, Loc.Culture, out double w) || !double.IsFinite(w) || w <= 0) return null;
        return w;
    }

    /// <summary>The sorting part; returns each case's bin letter (for the weights table).</summary>
    IReadOnlyDictionary<int, string> ShowSorting(LotCases? lot)
    {
        var u = SortDef;
        SortUnit = Format.Label(u);
        var shown = CaseSort.Values(lot, SortBy == ByCapacity ? CaseSortBy.Capacity : CaseSortBy.Weight)
            .Select(c => new SortedCase(c.Number, u.FromBase(c.Value))).ToList();
        Bins.Clear();
        var letters = new Dictionary<int, string>();
        double? suggested = CaseSort.SuggestWidth(shown.Select(c => c.Value).ToList());
        HasSorted = shown.Count > 0 && suggested != null;
        if (!HasSorted)
        {
            (Chart, ChartName, SortSummary, LabelsText, SuggestedText, WidthHint) = (HistogramModel.Empty, "", "", "", "", "");
            return letters;
        }
        double width = TypedWidth() ?? suggested!.Value;
        int dec = Decimals(width);
        WidthHint = Number(suggested!.Value, Decimals(suggested.Value));
        SuggestedText = Loc.F("Cases.Suggested", WidthHint, SortUnit);
        var bins = CaseSort.Bins(shown, width);
        string lotName = LotTitle;
        var labels = new List<string>();
        foreach (var b in bins)
        {
            string range = $"{Number(b.Low, dec)}–{Number(b.High, dec)}";
            string count = Loc.F("Cases.BinCount", b.Cases.Count);
            string list = CaseSort.Ranges(b.Cases, Loc.Culture);
            Bins.Add(new CaseBinRow(b.Letter, $"{range} {SortUnit}", count, list));
            labels.Add(Loc.F("Cases.Label", lotName, b.Letter, range, SortUnit, b.Cases.Count, list));
            foreach (int n in b.Cases) letters[n] = b.Letter;
        }
        LabelsText = string.Join(Environment.NewLine, labels);
        var stats = CaseSort.Stats(shown.Select(c => c.Value))!.Value;
        int sd = u.Decimals + 1;
        SortSummary = Loc.F("Cases.SortSummary", stats.Count, Number(stats.Mean, sd), stats.Sd is { } s ? Number(s, sd + 1) : "–", Number(stats.Spread, sd), SortUnit);
        string axis = Loc.T(SortBy == ByCapacity ? "Cases.Axis.Capacity" : "Cases.Axis.Weight");
        Chart = new HistogramModel(CaseSort.Histogram(shown, width), false)
        {
            Marks = [new HistMark(HistMarkKind.Mean, stats.Mean)],
            AxisName = axis,
            Unit = SortUnit,
        };
        ChartName = Loc.F("Cases.ChartName", axis, bins.Count, SortSummary);
        return letters;
    }

    static string Number(double v, int decimals) => Format.Number(v, decimals);

    /// <summary>The fewest decimals that show a bin width (0.25 needs two, 2 none).</summary>
    internal static int Decimals(double width)
    {
        for (int d = 0; d < 6; d++)
        {
            double scaled = width * Math.Pow(10, d);
            if (Math.Abs(scaled - Math.Round(scaled)) < 1e-6 * Math.Max(1, scaled)) return d;
        }
        return 6;
    }

    void ShowLogs(LotCases? lot)
    {
        Measures.Clear();
        var entries = lot?.Logs.Where(m => m.Kind == Kind).ToList() ?? [];
        var u = LengthDef;
        int dec = LengthDecimals;
        foreach (var (m, _) in entries.Select((m, i) => (m, i)).OrderByDescending(x => EntryDates.Parse(x.m.Date) ?? DateTime.MinValue).ThenByDescending(x => x.i))
            Measures.Add(new CaseMeasureRow(m.Id, EntryDates.Show(m.Date, Loc.Culture), m.Case is { } n ? Loc.F("Cases.CaseNumber", n) : "",
                $"{Format.In(m.ValueM, u, dec)} {LengthUnit}", m.Note));
        HasMeasures = Measures.Count > 0;
        var stats = CaseSort.Stats(entries.Select(m => u.FromBase(m.ValueM)));
        StatsText = stats is { } s
            ? Loc.F("Cases.Stats", s.Count, Number(s.Mean, dec), s.Sd is { } sd ? Number(sd, dec) : "–", Number(s.Min, dec), Number(s.Max, dec), Number(s.Spread, dec), LengthUnit)
            : "";
    }

    static int? ParseCase(string text) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && v >= 1 && v <= BrassCases.MaxNumber && Math.Abs(v - Math.Round(v)) < 1e-9 ? (int)Math.Round(v) : null;

    /// <summary>The values typed, in metres: one or more numbers apart by spaces or semicolons; null when one is not a
    /// length in range or none is typed.</summary>
    List<double>? ParseValues(string text)
    {
        var parts = text.Split([' ', '\t', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var list = new List<double>();
        foreach (var p in parts)
        {
            if (!Format.TryParseShown(p, Loc.Culture, out double v)) return null;
            double m = LengthDef.ToBase(v);
            if (!double.IsFinite(m) || m < 0 || m > BrassCases.MaxM) return null;
            list.Add(m);
        }
        return list;
    }

    // ── commands ─────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    void Select(CasesLotRow row)
    {
        if (row.Id == _selected) return;
        _selected = row.Id;
        WidthText = "";
        Reload();
    }

    public void SelectLot(string id)
    {
        _selected = id;
        WidthText = "";
        Reload();
    }

    [RelayCommand]
    public void ChoosePart(CasesChoice c)
    {
        Part = c.Key;
        Pick(Parts, Part);
    }

    [RelayCommand]
    public void ChooseSort(CasesChoice c)
    {
        if (SortBy == c.Key) return;
        SortBy = c.Key;
        Pick(SortChoices, SortBy);
        WidthText = "";
        Reload();
    }

    [RelayCommand]
    public void ChooseKind(CasesChoice c)
    {
        Kind = c.Key;
        Pick(Kinds, Kind);
        Reload();
    }

    partial void OnWidthTextChanged(string value)
    {
        if (IsOpen && _book != null) Reload();
    }

    /// <summary>Back to the width worked out from the data.</summary>
    [RelayCommand]
    public void UseSuggested() => WidthText = "";

    [RelayCommand]
    public async Task CopyLabels()
    {
        if (LabelsText.Length == 0 || Copy == null) return;
        await Copy(LabelsText);
        Say?.Invoke(Loc.T("Cases.LabelsCopied"));
    }

    [RelayCommand]
    public void DeleteSet(CaseSetRow row)
    {
        string id = _selected;
        if (Change(f => BrassCases.DeleteSet(f, id, row.Id))) Say?.Invoke(Loc.T("Cases.SetDeleted"));
    }

    [RelayCommand]
    public void DeleteCase(CaseRow row)
    {
        string id = _selected;
        if (Change(f => BrassCases.DeleteCase(f, id, row.Number))) Say?.Invoke(Loc.F("Cases.CaseDeleted", row.NumberText));
    }

    /// <summary>Adds the values typed to the chosen kind's log: one entry each, all with the date, case and note typed.</summary>
    [RelayCommand]
    public void AddMeasure()
    {
        if (!HasSelected || ReadOnly) return;
        string? date = EntryDates.Store(NewDate, Loc.Culture);
        if (date == null) { Say?.Invoke(Loc.F("Brass.DateNotRead", EntryDates.Example(Loc.Culture))); return; }
        int? number = NewCase.Trim().Length > 0 ? ParseCase(NewCase) : null;
        if (NewCase.Trim().Length > 0 && number == null) { Say?.Invoke(Loc.T("Cases.CaseNotRead")); return; }
        if (ParseValues(NewValues) is not { } values) { Say?.Invoke(Loc.F("Cases.ValuesNeeded", LengthUnit)); return; }
        string id = _selected, kind = Kind, note = NewNote.Trim();
        var entries = values.Select(v => new CaseMeasure { Id = BrassCases.NewId(), Kind = kind, Date = date, Case = number, ValueM = v, Note = note }).ToList();
        if (Change(f => BrassCases.AddMeasures(f, id, entries)))
        {
            (NewValues, NewNote) = ("", "");
            if (number != null) NewCase = "";
            Say?.Invoke(Loc.F("Cases.Added", entries.Count));
        }
    }

    [RelayCommand]
    public void DeleteMeasure(CaseMeasureRow row)
    {
        string id = _selected;
        Change(f => BrassCases.DeleteMeasure(f, id, row.Id));
    }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null) return;
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Cases.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null) return;
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Cases.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    void ShowFile()
    {
        if (_book != null) Reveal.InFolder(System.IO.File.Exists(_book.File) ? _book.File : Path.GetDirectoryName(_book.File)!);
    }
}
