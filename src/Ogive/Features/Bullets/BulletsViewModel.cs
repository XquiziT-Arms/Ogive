using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Bullets;

/// <summary>A lot in the list, kept and updated in place while the lot is there.</summary>
public sealed partial class BulletLotRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty] bool _on;
    public string Spoken => Detail.Length > 0 ? $"{Title}, {Detail}" : Title;
    public override string ToString() => Spoken;
}

/// <summary>A measured bullet of the chosen lot, in the shown units ("" for a measurement not taken).</summary>
public sealed record BulletPieceRow(int No, string NoText, string Weight, string Bto, string Bearing, string Length, string Spoken);

/// <summary>A measurement to sort and chart by, as a choice.</summary>
public sealed partial class BulletMeasureChoice(BulletMeasure measure) : ObservableObject
{
    public BulletMeasure Measure { get; } = measure;
    public string Title => Loc.T("Bullets.Measure." + Measure);
    [ObservableProperty] bool _on;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>How the distance to the lands is measured, as a choice.</summary>
public sealed partial class LandsKindChoice(string kind) : ObservableObject
{
    public string Kind { get; } = kind;
    public string Title => Loc.T("Bullets.LandsAs." + Kind);
    [ObservableProperty] bool _on;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>A sort group: the bin's edges and the bullets in it by number.</summary>
public sealed record BulletGroupRow(string Range, string Members, string Spoken);

/// <summary>A step of the jump planner, as the table shows it. The model's numbers are a model estimate.</summary>
public sealed record SeatingStepRow(string Oal, string Cbto, string Reading, string Jump, string Magazine, string Pressure, string Velocity,
    string Time, bool Own, bool Shallow, bool Into, bool TooLong, bool Ran, string Spoken, bool Over = false)
{
    /// <summary>A step whose peak pressure is over the load's pressure limit is marked in the table.</summary>
    public string OverText => Over ? Loc.T("Ladder.OverLimitTitle") : "";

    public string OwnText => Own ? Loc.T("Bullets.OwnStep") : "";
}

/// <summary>The Bullets sheet. The user's bullet lots with their own measurements of each bullet
/// (weight, base to ogive, bearing surface, overall length), sorted into groups by one of them with the histogram;
/// the open load's lengths (COAL and CBTO, with what the user's comparator reads through the offset they type), the
/// magazine fit, the jump to the lands from the barrel log, and the jump planner: a seating ladder through GMP's
/// engine showing each step's pressure, velocity and barrel time (a model estimate; it picks nothing). The bullet is drawn
/// to scale from the measured lengths. Everything lives in bullets.json, a side file (<see cref="SideStore"/>), never in
/// the load; every change is one step of the sheet's own undo and is written at once. A box is written when it is left.</summary>
public sealed partial class BulletsViewModel : ObservableObject
{
    SideBook<BulletFile>? _book;
    string _lot = "";
    (string Name, string Notes, string Offset, string Magazine) _stored = ("", "", "", "");
    LoadSession? _watched;
    CancellationTokenSource? _running;
    long _run;
    bool _planned;
    LoadSession? _rangeFor;

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>Today, for a new lot's date (tests set it).</summary>
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    /// <summary>The rifles as the shell's Rifles sheet holds them, for the distance to the lands; null: none.</summary>
    public Func<RifleFile?> RiflesData { get; set; } = () => null;
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    /// <summary>Where a finished plan is shown (the UI thread; tests run it at once).</summary>
    public Action<Action> Post { get; set; } = UiJobs.Post;

    UnitSet _units = UnitSet.Metric;

    public ObservableCollection<BulletLotRow> Lots { get; } = [];
    public ObservableCollection<BulletPieceRow> Pieces { get; } = [];
    public ObservableCollection<BulletGroupRow> Groups { get; } = [];
    public ObservableCollection<SeatingStepRow> Steps { get; } = [];
    public IReadOnlyList<BulletMeasureChoice> Measures { get; } = Enum.GetValues<BulletMeasure>().Select(m => new BulletMeasureChoice(m)).ToList();
    public IReadOnlyList<LandsKindChoice> LandsKinds { get; } = SeatingTools.LandsKinds.Select(k => new LandsKindChoice(k)).ToList();

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoLots))] bool _hasLots;
    [ObservableProperty] bool _hasSelected;
    [ObservableProperty] bool _hasPieces;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";

    // the lot's boxes
    [ObservableProperty] string _name = "";
    [ObservableProperty] string _notesText = "";
    [ObservableProperty] string _bulletText = "";

    // the new bullet's boxes
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewWeightBad))] string _newWeight = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewBtoBad))] string _newBto = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewBearingBad))] string _newBearing = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewLengthBad))] string _newLength = "";

    // the sort
    [ObservableProperty] BulletMeasure _measure = BulletMeasure.Weight;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BinBad))] string _binText = "";
    [ObservableProperty] string _statsText = "";
    [ObservableProperty] HistogramModel _histogram = HistogramModel.Empty;
    [ObservableProperty] bool _hasHistogram;
    [ObservableProperty] string _histogramSpoken = "";

    // the seating tools
    [ObservableProperty, NotifyPropertyChangedFor(nameof(OffsetBad))] string _offsetText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(MagazineBad))] string _magazineText = "";

    // the open load
    [ObservableProperty] bool _hasLoad;
    [ObservableProperty] string _loadNote = "";
    [ObservableProperty] string _oalText = "";
    [ObservableProperty] string _cbtoText = "";
    [ObservableProperty] string _readingText = "";
    [ObservableProperty] string _magazineFitText = "";
    [ObservableProperty] bool _magazineTooLong;
    [ObservableProperty] string _landsText = "";
    [ObservableProperty] string _jumpText = "";

    // the planner
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FromBad))] string _fromText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ToBad))] string _toText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StepsBad))] string _stepsText = "11";
    [ObservableProperty] bool _busy;
    [ObservableProperty] bool _hasSteps;
    [ObservableProperty] string _planNote = "";
    [ObservableProperty] bool _canPlan;

    // the drawing
    [ObservableProperty] BulletOutline? _outline;
    [ObservableProperty] bool _hasDrawing;
    [ObservableProperty] string _drawingNote = "";
    [ObservableProperty] string _drawingSpoken = "";

    public bool NoLots => !HasLots;
    public bool CanEdit => !ReadOnly;
    public bool HasFileNote => FileNote.Length > 0;
    public string LengthUnit => Format.Label(LengthDef);
    public string WeightUnit => Format.Label(WeightDef);
    public string MeasureUnit => Measure == BulletMeasure.Weight ? WeightUnit : LengthUnit;
    public string PressureUnit => Format.Label(_units.Result(Quantity.Pressure));
    public string VelocityUnit => Format.Label(_units.Result(Quantity.Velocity));
    public string SelectedId => _lot;
    public string File => _book?.File ?? "";
    /// <summary>The data as it is now (tests).</summary>
    public BulletFile? Data => _book?.Data;
    /// <summary>The bullet lots' book, read the first time it is asked; the Cast sheet adds its weights through it,
    /// so both sheets share one copy of bullets.json and one undo.</summary>
    public SideBook<BulletFile> Book { get { Current(); return _book!; } }
    /// <summary>The newest plan (tests).</summary>
    public SeatingPlan Plan { get; private set; } = SeatingPlan.Empty;
    /// <summary>The plan running now, or the last one (tests wait on it).</summary>
    public Task Running { get; private set; } = Task.CompletedTask;

    public bool NewWeightBad => Bad(NewWeight, WeightDef, BulletLots.WeightOk);
    public bool NewBtoBad => Bad(NewBto, LengthDef, BulletLots.LengthOk);
    public bool NewBearingBad => Bad(NewBearing, LengthDef, BulletLots.LengthOk);
    public bool NewLengthBad => Bad(NewLength, LengthDef, BulletLots.LengthOk);
    public bool BinBad => BinText.Trim().Length > 0 && !(Format.TryParseShown(BinText, Loc.Culture, out double w) && w > 0 && double.IsFinite(w));
    public bool OffsetBad => Bad(OffsetText, LengthDef, BulletLots.OffsetOk);
    public bool MagazineBad => Bad(MagazineText, LengthDef, BulletLots.MagazineOk);
    public bool FromBad => Bad(FromText, LengthDef, PlanLengthOk);
    public bool ToBad => Bad(ToText, LengthDef, PlanLengthOk);
    public bool StepsBad => ParseSteps(StepsText) == null;

    /// <summary>The unit of the bullet's and the cartridge's lengths: the overall length's (mm or in, with its decimals).</summary>
    UnitDef LengthDef => Format.UnitOf(Fields.Oal, _units);
    UnitDef WeightDef => Format.UnitOf(Fields.BulletWeight, _units);

    static bool PlanLengthOk(double m) => double.IsFinite(m) && m > 0 && m <= BulletLots.MaxMagazineM;

    static bool Bad(string text, UnitDef unit, Func<double, bool> ok) => text.Trim().Length > 0 && Parse(text, unit, ok) == null;

    static double? Parse(string text, UnitDef unit, Func<double, bool> ok)
    {
        if (!Format.TryParseShown(text, Loc.Culture, out double v)) return null;
        double b = unit.ToBase(v);
        return ok(b) ? b : null;
    }

    static int? ParseSteps(string text) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && v >= 2 && v <= Seating.MostSteps && Math.Abs(v - Math.Round(v)) < 1e-9 ? (int)Math.Round(v) : null;

    public void Open(UnitSet units)
    {
        _units = units;
        UnitsChanged();
        Current();
        PickMeasure(Measure);
        Watch(CurrentLoad());
        Reload();
        IsOpen = true;
        if (!ReferenceEquals(CurrentLoad(), _rangeFor) || FromText.Length == 0 && ToText.Length == 0) NewLoad();
    }

    /// <summary>The lots as they are now, read the first time it is asked.</summary>
    public BulletFile Current()
    {
        if (_book == null)
        {
            _book = BulletLots.Open(Store());
            ReadOnly = _book.ReadOnly;
            FileNote = _book.Notice ?? "";
            if (_book.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        return _book.Data;
    }

    // a load changed and run again while the sheet is open shows its lengths again; the plan is left as it ran
    void Watch(LoadSession? s)
    {
        if (ReferenceEquals(s, _watched)) return;
        if (_watched != null) _watched.Simulated -= OnSimulated;
        _watched = s;
        if (s != null) s.Simulated += OnSimulated;
    }

    void OnSimulated(Simulation _)
    {
        if (IsOpen) ShowLoad();
    }

    [RelayCommand]
    public void Close()
    {
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        IsOpen = false;
        Abandon();
        Watch(null);
    }

    /// <summary>The language changed: texts made here are made again.</summary>
    public void Relocalize()
    {
        foreach (var m in Measures) m.Relocalize();
        foreach (var k in LandsKinds) k.Relocalize();
        if (IsOpen) { Reload(); ShowPlan(Plan); }
    }

    public void SetUnits(UnitSet units)
    {
        if (IsOpen) Commit();
        var (from, to) = (Parse(FromText, LengthDef, PlanLengthOk), Parse(ToText, LengthDef, PlanLengthOk));
        double? bin = BinText.Trim().Length > 0 && !BinBad && Format.TryParseShown(BinText, Loc.Culture, out double w) ? MeasureDef.ToBase(w) - MeasureDef.ToBase(0) : null;
        _units = units;
        UnitsChanged();
        (NewWeight, NewBto, NewBearing, NewLength) = ("", "", "", "");
        if (from is { } f) FromText = Format.Editable(Format.In(f, LengthDef));
        if (to is { } t) ToText = Format.Editable(Format.In(t, LengthDef));
        if (bin is { } b) BinText = Format.Editable(Format.Number(MeasureDef.FromBase(b) - MeasureDef.FromBase(0), MeasureDef.Decimals + 1));
        if (IsOpen) { Reload(); ShowPlan(Plan); }
    }

    UnitDef MeasureDef => Measure == BulletMeasure.Weight ? WeightDef : LengthDef;

    void UnitsChanged()
    {
        foreach (var n in new[] { nameof(LengthUnit), nameof(WeightUnit), nameof(MeasureUnit), nameof(PressureUnit), nameof(VelocityUnit) })
            OnPropertyChanged(n);
    }

    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && (Name, Lines(NotesText), OffsetText, MagazineText) != _stored;

    static string Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>Writes what was typed in the lot's boxes and the seating tools as one undo step; the sheet calls it as a box
    /// is left. A length that does not read is not written and stays in its box marked. True when the boxes were written
    /// or there was nothing to write.</summary>
    public bool Commit()
    {
        if (_book == null || !HasDraft || ReadOnly) return true;
        string id = _lot, name = Name, notes = Lines(NotesText);
        bool lot = HasSelected;
        double? offset = OffsetText.Trim().Length == 0 ? null : Parse(OffsetText, LengthDef, BulletLots.OffsetOk);
        double? magazine = MagazineText.Trim().Length == 0 ? null : Parse(MagazineText, LengthDef, BulletLots.MagazineOk);
        bool keepOffset = OffsetBad, keepMagazine = MagazineBad;
        bool reads = !keepOffset && !keepMagazine;
        var keep = (Name, NotesText, OffsetText, MagazineText);
        bool done = Change(f =>
        {
            if (!keepOffset) f.Tools.ComparatorOffsetM = offset;
            if (!keepMagazine) f.Tools.MagazineM = magazine;
            if (lot && BulletLots.Find(f, id) is { } l) (l.Name, l.Notes) = (name, notes);
        });
        if (done && reads) return true;
        (Name, NotesText, OffsetText, MagazineText) = keep;
        return false;
    }

    bool _writeFailed;

    bool Change(Action<BulletFile> edit)
    {
        if (_book == null || ReadOnly) return false;
        bool done = _book.Change(edit, out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Bullets.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload();
        return done;
    }

    string LotTitle(BulletLot l) => l.Name.Trim().Length > 0 ? l.Name : Loc.T("Bullets.Unnamed");
    string Len(double m) => $"{Format.In(m, LengthDef)} {LengthUnit}";
    string Fine(double m) => $"{Format.In(m, LengthDef, LengthDef.Decimals + 1)} {LengthUnit}";
    string Mass(double kg) => $"{Format.In(kg, WeightDef)} {WeightUnit}";
    string Signed(double m) => Format.Signed(Format.In(m, LengthDef)) + " " + LengthUnit;

    /// <summary>Raised after the sheet was filled again (the view puts the focus back when its control went away).</summary>
    public event Action? Reloaded;

    void Reload()
    {
        if (_book is not { } book) return;
        var f = book.Data;
        if (f.Lots.All(l => l.Id != _lot)) _lot = f.Lots.Count > 0 ? f.Lots[^1].Id : "";
        for (int i = Lots.Count - 1; i >= 0; i--)
            if (f.Lots.All(l => l.Id != Lots[i].Id)) Lots.RemoveAt(i);
        for (int i = 0; i < f.Lots.Count; i++)
        {
            var l = f.Lots[i];
            int at = -1;
            for (int j = 0; j < Lots.Count; j++) if (Lots[j].Id == l.Id) { at = j; break; }
            BulletLotRow row;
            if (at < 0) Lots.Insert(i, row = new BulletLotRow(l.Id));
            else { row = Lots[at]; if (at != i) Lots.Move(at, i); }
            row.Title = LotTitle(l);
            row.Detail = string.Join(" · ", new[] { l.Bullet, Loc.F("Bullets.PiecesShort", l.Pieces.Count) }.Where(x => x.Trim().Length > 0));
            row.On = l.Id == _lot;
        }
        HasLots = f.Lots.Count > 0;
        var sel = BulletLots.Find(f, _lot);
        HasSelected = sel != null;
        _stored = (sel?.Name ?? "", sel?.Notes ?? "",
            f.Tools.ComparatorOffsetM is { } o ? Format.Editable(Format.In(o, LengthDef)) : "",
            f.Tools.MagazineM is { } mag ? Format.Editable(Format.In(mag, LengthDef)) : "");
        (Name, NotesText, OffsetText, MagazineText) = _stored;
        BulletText = sel != null && sel.Bullet.Trim().Length > 0 ? Loc.F("Bullets.BulletOf", sel.Bullet) : "";
        foreach (var k in LandsKinds) k.On = k.Kind == f.Tools.LandsAs;
        Pieces.Clear();
        if (sel != null)
            foreach (var p in sel.Pieces.OrderBy(p => p.No)) Pieces.Add(RowOf(p));
        HasPieces = Pieces.Count > 0;
        ShowSort(sel);
        ShowLoad();
        CanUndo = book.CanUndo;
        CanRedo = book.CanRedo;
        Reloaded?.Invoke();
    }

    BulletPieceRow RowOf(BulletPiece p)
    {
        string w = p.WeightKg is { } kg ? Format.In(kg, WeightDef) : "";
        string b = p.BtoM is { } bto ? Format.In(bto, LengthDef, LengthDef.Decimals + 1) : "";
        string s = p.BearingM is { } bs ? Format.In(bs, LengthDef, LengthDef.Decimals + 1) : "";
        string l = p.LengthM is { } len ? Format.In(len, LengthDef, LengthDef.Decimals + 1) : "";
        var said = new List<string> { Loc.F("Bullets.PieceNo", p.No) };
        if (w.Length > 0) said.Add($"{Loc.T("Bullets.Measure.Weight")} {w} {WeightUnit}");
        if (b.Length > 0) said.Add($"{Loc.T("Bullets.Measure.Bto")} {b} {LengthUnit}");
        if (s.Length > 0) said.Add($"{Loc.T("Bullets.Measure.Bearing")} {s} {LengthUnit}");
        if (l.Length > 0) said.Add($"{Loc.T("Bullets.Measure.Length")} {l} {LengthUnit}");
        return new(p.No, p.No.ToString(Loc.Culture), w, b, s, l, string.Join(", ", said));
    }

    // ── the sort ───────────────────────────────────────────────────────────────────────────────────────────────

    public void PickMeasure(BulletMeasure m)
    {
        if (Measure != m) BinText = "";
        Measure = m;
        foreach (var c in Measures) c.On = c.Measure == m;
        OnPropertyChanged(nameof(MeasureUnit));
        ShowSort(_book is { } b ? BulletLots.Find(b.Data, _lot) : null);
    }

    [RelayCommand] void ChooseMeasure(BulletMeasureChoice choice) => PickMeasure(choice.Measure);

    /// <summary>The bin width was typed: the groups are made again with it (blank: a round width of its own).</summary>
    public void ApplyBin() => ShowSort(_book is { } b ? BulletLots.Find(b.Data, _lot) : null);

    void ShowSort(BulletLot? lot)
    {
        Groups.Clear();
        var unit = MeasureDef;
        int decimals = unit.Decimals + (Measure == BulletMeasure.Weight ? 0 : 1);
        if (lot == null || BulletSort.Stats(lot.Pieces, Measure) is not { } st)
        {
            (Histogram, HasHistogram, HistogramSpoken) = (HistogramModel.Empty, false, "");
            StatsText = lot == null ? "" : Loc.T("Bullets.NoStats");
            return;
        }
        string Shown(double v) => Format.In(v, unit, decimals);
        string sd = st.Sd is { } s ? Format.Number(unit.FromBase(s) - unit.FromBase(0), decimals) : "–";
        string spread = Format.Number(unit.FromBase(st.Max) - unit.FromBase(st.Min), decimals);
        StatsText = Loc.F("Bullets.Stats", st.Count, $"{Shown(st.Mean)} {MeasureUnit}", $"{sd} {MeasureUnit}", $"{spread} {MeasureUnit}",
            Shown(st.Min), Shown(st.Max));
        double? width = !BinBad && BinText.Trim().Length > 0 && Format.TryParseShown(BinText, Loc.Culture, out double w) ? w : null;
        var (bins, groups) = BulletSort.Sort(lot.Pieces, Measure, unit.FromBase, width);
        Histogram = new HistogramModel(bins, false)
        {
            Marks = [new HistMark(HistMarkKind.Mean, unit.FromBase(st.Mean))],
            AxisName = Loc.T("Bullets.Measure." + Measure),
            Unit = MeasureUnit,
        };
        HasHistogram = !bins.IsEmpty;
        int dec = Math.Max(decimals, Decimals(bins.Width));
        foreach (var g in groups)
        {
            string range = $"{g.Letter} · " + Loc.F("Bullets.Group", Format.Number(g.Low, dec), Format.Number(g.High, dec), MeasureUnit);
            string members = Loc.F("Bullets.GroupMembers", g.Cases.Count, CaseSort.Ranges(g.Cases, Loc.Culture));
            Groups.Add(new(range, members, $"{range}: {members}"));
        }
        HistogramSpoken = Loc.F("Bullets.HistogramSpoken", Loc.T("Bullets.Measure." + Measure), groups.Count, st.Count);
    }

    // the decimals a bin edge needs to show its width (0.0005 needs 4)
    static int Decimals(double width)
    {
        for (int d = 0; d < 6; d++)
            if (Math.Abs(width * Math.Pow(10, d) - Math.Round(width * Math.Pow(10, d))) < 1e-6) return d;
        return 6;
    }

    // ── changes ────────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    void Select(BulletLotRow row)
    {
        Commit();
        _lot = row.Id;
        (NewWeight, NewBto, NewBearing, NewLength) = ("", "", "", "");
        Reload();
    }

    /// <summary>A new lot, named after the open load's bullet when one is open.</summary>
    [RelayCommand]
    public void NewLot()
    {
        Commit();
        string id = BulletLots.NewId();
        string bullet = BulletName(CurrentLoad());
        int n = (_book?.Data.Lots.Count ?? 0) + 1;
        var lot = new BulletLot
        {
            Id = id,
            Name = bullet.Length > 0 ? bullet : Loc.F("Bullets.NewLotName", n),
            Bullet = bullet,
            Date = EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)),
        };
        if (Change(f => f.Lots.Add(lot)))
        {
            _lot = id;
            Reload();
        }
    }

    static string BulletName(LoadSession? s)
    {
        if (s == null) return "";
        string name = s.Text("projectile", "ProjectileName").Trim();
        return name.Length > 0 ? name : string.Join(" ", new[] { s.Text("projectile", "mname"), s.Text("projectile", "pname") }.Select(x => x.Trim()).Where(x => x.Length > 0));
    }

    [RelayCommand]
    public void DeleteLot()
    {
        if (!HasSelected) return;
        string id = _lot;
        if (Change(f => BulletLots.Delete(f, id))) Say?.Invoke(Loc.T("Bullets.Deleted"));
    }

    /// <summary>Adds the bullet typed in the new-bullet row to the lot. At least one measurement is needed; one that does
    /// not read is not taken.</summary>
    [RelayCommand]
    public void AddPiece()
    {
        if (!HasSelected || ReadOnly) return;
        Commit();
        if (NewWeightBad || NewBtoBad || NewBearingBad || NewLengthBad) { Say?.Invoke(Loc.T("Bullets.PieceNotRead")); return; }
        double? w = NewWeight.Trim().Length > 0 ? Parse(NewWeight, WeightDef, BulletLots.WeightOk) : null;
        double? b = NewBto.Trim().Length > 0 ? Parse(NewBto, LengthDef, BulletLots.LengthOk) : null;
        double? s = NewBearing.Trim().Length > 0 ? Parse(NewBearing, LengthDef, BulletLots.LengthOk) : null;
        double? l = NewLength.Trim().Length > 0 ? Parse(NewLength, LengthDef, BulletLots.LengthOk) : null;
        if (w == null && b == null && s == null && l == null) { Say?.Invoke(Loc.T("Bullets.PieceEmpty")); return; }
        string id = _lot;
        bool full = false;
        bool done = Change(f =>
        {
            if (BulletLots.Find(f, id) is not { } lot) return;
            if (lot.Pieces.Count >= BulletLots.MaxPieces) { full = true; return; }
            lot.Pieces.Add(new BulletPiece { No = BulletLots.NextNo(lot), WeightKg = w, BtoM = b, BearingM = s, LengthM = l });
        });
        if (full) Say?.Invoke(Loc.F("Bullets.LotFull", BulletLots.MaxPieces));
        else if (done) (NewWeight, NewBto, NewBearing, NewLength) = ("", "", "", "");
    }

    [RelayCommand]
    public void DeletePiece(BulletPieceRow row)
    {
        string id = _lot;
        Change(f => BulletLots.Find(f, id)?.Pieces.RemoveAll(p => p.No == row.No));
    }

    [RelayCommand]
    void ChooseLandsKind(LandsKindChoice choice) => PickLandsKind(choice.Kind);

    public void PickLandsKind(string kind)
    {
        if (!SeatingTools.LandsKinds.Contains(kind) || ReadOnly) return;
        Commit();
        if (_book?.Data.Tools.LandsAs == kind) return;
        Change(f => f.Tools.LandsAs = kind);
        if (Plan.Steps.Count > 0) RunPlan();
    }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Bullets.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Bullets.NotWritten"), problem);
        Reload();
    }

    /// <summary>Shows the folder the side files are in.</summary>
    [RelayCommand]
    void ShowFile()
    {
        if (_book != null) Reveal.InFolder(System.IO.File.Exists(_book.File) ? _book.File : Path.GetDirectoryName(_book.File)!);
    }

    // ── the open load ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What the planner and the load's lengths are worked from: the open load's snapshot and lengths, the lot's
    /// pieces, the tools and the lands.</summary>
    (System.Xml.Linq.XDocument Snapshot, SeatingLengths Lengths, LoadSession Session)? LoadNow()
    {
        if (CurrentLoad() is not { } s) return null;
        var snap = s.Doc.Snapshot();
        try { return (snap, Seating.Read(snap), s); }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    BulletLot? SelectedLot => _book is { } b ? BulletLots.Find(b.Data, _lot) : null;
    SeatingTools Tools => _book?.Data.Tools ?? new();

    /// <summary>The lot's measured base to ogive (mean), for a CBTO when the load has no BBTO of its own.</summary>
    double? LotBto => SelectedLot is { } l ? BulletSort.Stats(l.Pieces, BulletMeasure.Bto)?.Mean : null;

    LandsSource? LandsNow(LoadSession s) => Seating.Lands(RiflesData(), LoadLinks.For(s));

    void ShowLoad()
    {
        Watch(CurrentLoad());
        (OalText, CbtoText, ReadingText, MagazineFitText, MagazineTooLong, LandsText, JumpText) = ("", "", "", "", false, "", "");
        if (LoadNow() is not { } now)
        {
            (HasLoad, LoadNote, CanPlan) = (false, Loc.T("Bullets.NoLoad"), false);
            ShowDrawing(null);
            return;
        }
        HasLoad = true;
        var len = now.Lengths;
        var tools = Tools;
        ShowDrawing(len);
        if (!len.Linked || !(len.OalM > 0))
        {
            (LoadNote, CanPlan) = (Loc.T("Bullets.NotLinked"), false);
            return;
        }
        (LoadNote, CanPlan) = ("", true);
        double oal = len.OalM;
        double? cbto = len.CbtoM ?? Seating.CbtoAt(len, len.DepthM, len.BbtoM ?? LotBto);
        OalText = Loc.F("Bullets.Oal", Fine(oal));
        CbtoText = cbto is { } c ? Loc.F(len.CbtoM != null ? "Bullets.Cbto" : "Bullets.CbtoFromLot", Fine(c)) : Loc.T("Bullets.CbtoNone");
        if (tools.ComparatorOffsetM is { } off && cbto is { } cc) ReadingText = Loc.F("Bullets.Reading", Fine(Seating.ToolReading(cc, off)));
        else if (cbto != null) ReadingText = Loc.T("Bullets.NoOffset");
        var fit = Seating.Fit(Seating.Longest(len, oal, SelectedLot?.Pieces), tools.MagazineM);
        if (fit == null) MagazineFitText = Loc.T("Bullets.NoMagazine");
        else
        {
            MagazineTooLong = !fit.Fits;
            MagazineFitText = Loc.F(fit.Fits ? "Bullets.Fits" : "Bullets.TooLong", Fine(Math.Abs(fit.RoomM)), Fine(fit.LongestM));
        }
        var link = LoadLinks.For(now.Session);
        var rifles = RiflesData();
        if (link == null || rifles == null || Core.Store.Rifles.UseOf(rifles, link) is null) { LandsText = Loc.T("Bullets.NoBarrel"); return; }
        if (LandsNow(now.Session) is not { } lands) { LandsText = Loc.T("Bullets.NoLands"); return; }
        string when = EntryDates.Show(lands.Date, Loc.Culture);
        string measured = Loc.T("Bullets.LandsAs." + tools.LandsAs);
        LandsText = Loc.F("Bullets.LandsFrom", Fine(lands.LengthM), measured, lands.Barrel.Trim().Length > 0 ? lands.Barrel : Loc.T("Bullets.ItsBarrel"),
            when.Trim().Length > 0 ? when : Loc.T("Bullets.NoDate"), lands.Rounds.ToString("N0", Loc.Culture));
        if (Seating.Jump(tools.LandsAs, lands.LengthM, oal, cbto) is { } jump)
            JumpText = Loc.F(jump >= 0 ? "Bullets.Jump" : "Bullets.IntoLands", Fine(Math.Abs(jump)));
        else JumpText = Loc.T("Bullets.JumpNeedsCbto");
    }

    void ShowDrawing(SeatingLengths? len)
    {
        var lot = SelectedLot;
        var (bto, bearing, length, _) = BulletSort.Means(lot?.Pieces ?? []);
        double diameter = len?.DiameterM ?? 0;
        double bulletLen = length ?? len?.BulletLenM ?? 0;
        if (len == null || !(diameter > 0) || !(bulletLen > 0))
        {
            (Outline, HasDrawing, DrawingSpoken) = (null, false, "");
            DrawingNote = Loc.T(len == null ? "Bullets.DrawingNoLoad" : "Bullets.DrawingNone");
            return;
        }
        var labels = new BulletLabels(
            Loc.F("Bullets.Dim.Length", Fine(bulletLen)),
            bto is { } b ? Loc.F("Bullets.Dim.Bto", Fine(b)) : "",
            bearing is { } s ? Loc.F("Bullets.Dim.Bearing", Fine(s)) : Loc.T("Bullets.Dim.BearingEstimated"),
            Len(diameter));
        var shape = BulletShape.Build(diameter, bulletLen, len.TailType, len.TailM, len.TailAM, len.TailBM, bearing, bto, labels);
        Outline = shape;
        HasDrawing = shape != null;
        if (shape == null) { DrawingNote = Loc.T("Bullets.DrawingNone"); DrawingSpoken = ""; return; }
        var notes = new List<string> { Loc.T(length != null ? "Bullets.DrawingMeasured" : "Bullets.DrawingFromLoad") };
        if (shape.Estimated) notes.Add(Loc.T("Bullets.DrawingEstimated"));
        DrawingNote = string.Join(" ", notes);
        DrawingSpoken = Loc.F("Bullets.DrawingSpoken", Fine(bulletLen), Len(diameter));
    }

    // ── the jump planner ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The planner's range when the sheet first opens with a load: from 1 mm shorter than the load to 0.5 mm longer,
    /// or to the lands when they are nearer and measured as an overall length. A range, never a choice.</summary>
    // another load: its own range, and the steps of the last one go
    void NewLoad()
    {
        _rangeFor = CurrentLoad();
        Abandon();
        _planned = false;
        ShowPlan(SeatingPlan.Empty);
        PlanNote = "";
        DefaultRange();
    }

    public void DefaultRange()
    {
        if (LoadNow() is not { } now || !now.Lengths.Linked || !(now.Lengths.OalM > 0)) return;
        double oal = now.Lengths.OalM, to = oal + 0.0005;
        if (Tools.LandsAs == SeatingTools.Overall && LandsNow(now.Session) is { } lands && lands.LengthM > oal && lands.LengthM < to) to = lands.LengthM;
        double from = Math.Max(oal - 0.001, oal * 0.5);
        FromText = Format.Editable(Format.In(from, LengthDef));
        ToText = Format.Editable(Format.In(to, LengthDef));
        if (StepsBad) StepsText = "11";
    }

    void Abandon()
    {
        _run++;
        _running?.Cancel();
        _running = null;
        Busy = false;
    }

    (System.Xml.Linq.XDocument Snapshot, Grt.Engine.Settings Settings, IReadOnlyList<double> Oals, SeatingTools Tools, double? Lands, double? Bto, List<BulletPiece> Lot)? PlanInputs()
    {
        Commit();
        if (LoadNow() is not { } now || !now.Lengths.Linked) { PlanNote = Loc.T("Bullets.NotLinked"); return null; }
        var from = Parse(FromText, LengthDef, PlanLengthOk);
        var to = Parse(ToText, LengthDef, PlanLengthOk);
        var count = ParseSteps(StepsText);
        if (from == null || to == null || count == null) { PlanNote = Loc.F("Bullets.PlanNotRead", Seating.MostSteps); return null; }
        var (lo, hi) = from.Value <= to.Value ? (from.Value, to.Value) : (to.Value, from.Value);
        var t = Tools;
        var tools = new SeatingTools { ComparatorOffsetM = t.ComparatorOffsetM, MagazineM = t.MagazineM, LandsAs = t.LandsAs };
        return (now.Snapshot, now.Session.Settings, Seating.Lengths(lo, hi, count.Value), tools, LandsNow(now.Session)?.LengthM, LotBto,
            (SelectedLot?.Pieces ?? []).Select(p => new BulletPiece { No = p.No, LengthM = p.LengthM }).ToList());
    }

    /// <summary>Runs the steps through GMP's engine off the UI thread (the newest run wins).</summary>
    [RelayCommand]
    public void RunPlan()
    {
        if (PlanInputs() is not { } i) { ShowPlan(SeatingPlan.Empty, keepNote: true); return; }
        Abandon();
        _planned = true;
        var cancel = _running = new CancellationTokenSource();
        var token = cancel.Token;
        long run = _run;
        Busy = true;
        PlanNote = Loc.T("Bullets.Running");
        Running = Task.Run(() =>
        {
            SeatingPlan? plan = null;
            try { plan = Seating.Plan(i.Snapshot, i.Settings, i.Oals, i.Tools, i.Lands, i.Bto, i.Lot, token); }
            catch (OperationCanceledException) { return; }
            catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Trace.TraceError($"Ogive seating plan failed: {e}"); }
            Post(() =>
            {
                if (run != _run || token.IsCancellationRequested) return;
                _running = null;
                Busy = false;
                ShowPlan(plan ?? SeatingPlan.Empty);
            });
        });
    }

    /// <summary>Runs the steps now, on this thread (screenshots, tests).</summary>
    public void RunPlanNow()
    {
        if (PlanInputs() is not { } i) { ShowPlan(SeatingPlan.Empty, keepNote: true); return; }
        Abandon();
        _planned = true;
        ShowPlan(Seating.Plan(i.Snapshot, i.Settings, i.Oals, i.Tools, i.Lands, i.Bto, i.Lot));
    }

    void ShowPlan(SeatingPlan plan, bool keepNote = false)
    {
        Plan = plan;
        Steps.Clear();
        var offset = Tools.ComparatorOffsetM;
        foreach (var s in plan.Steps) Steps.Add(RowOf(s, offset));
        HasSteps = Steps.Count > 0;
        if (keepNote) return;
        if (!HasSteps) { PlanNote = _planned ? Loc.T("Bullets.PlanNone") : ""; return; }
        PlanNote = plan.Steps.Any(s => s.Shallow) ? Loc.T("Bullets.ShallowNote") : "";
    }

    SeatingStepRow RowOf(SeatingStep s, double? offset)
    {
        string oal = Format.In(s.OalM, LengthDef, LengthDef.Decimals + 1);
        string cbto = s.CbtoM is { } c ? Format.In(c, LengthDef, LengthDef.Decimals + 1) : "–";
        string reading = s.CbtoM is { } cc && offset is { } off ? Format.In(Seating.ToolReading(cc, off), LengthDef, LengthDef.Decimals + 1) : "–";
        string jump = s.JumpM is { } j ? Format.Signed(Format.In(j, LengthDef, LengthDef.Decimals + 1)) : "–";
        string mag = s.Magazine is { } m ? Loc.T(m.Fits ? "Bullets.MagFits" : "Bullets.MagLong") : "–";
        bool ran = s.Valid;
        string p = ran ? Format.Pressure(s.PressureBar, _units) : "–";
        string v = ran ? Format.MuzzleVelocity(s.VelocityMs, _units) : "–";
        string t = ran && s.BarrelTimeMs > 0 ? Format.Milliseconds(s.BarrelTimeMs) : "–";
        var said = new List<string> { $"{Loc.T("Bullets.Col.Oal")} {oal} {LengthUnit}" };
        if (s.CbtoM != null) said.Add($"{Loc.T("Bullets.Col.Cbto")} {cbto} {LengthUnit}");
        if (s.JumpM != null) said.Add($"{Loc.T("Bullets.Col.Jump")} {jump} {LengthUnit}");
        if (s.Magazine != null) said.Add(mag);
        said.Add(ran ? Loc.F("Bullets.StepSpoken", $"{p} {PressureUnit}", $"{v} {VelocityUnit}", $"{t} ms") : Loc.T("Bullets.Refused"));
        bool over = ran && s.Point.Sim.Level == PressureLevel.Over;
        if (over) said.Add(Loc.T("Ladder.OverLimitTitle"));
        if (s.Shallow) said.Add(Loc.T("Bullets.Shallow"));
        if (s.Own) said.Add(Format.Plain(Loc.T("Bullets.OwnStep")));
        return new(oal, cbto, reading, jump, mag, p, v, t, s.Own, s.Shallow, s.JumpM is < 0, s.Magazine is { Fits: false }, ran, string.Join(", ", said), over);
    }
}
