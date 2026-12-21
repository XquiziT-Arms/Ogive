using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Optics;

/// <summary>A scope in the list, kept and updated in place while the scope is there.</summary>
public sealed partial class ScopeRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty] bool _on;
    public string Spoken => Detail.Length > 0 ? $"{Title}, {Detail}" : Title;
    public override string ToString() => Spoken;
}

/// <summary>One of two choices (the click's unit, the way the sight height is measured).</summary>
public sealed partial class OpticsChoice(string value, string key) : ObservableObject
{
    public string Value { get; } = value;
    public string Title => Loc.T(key);
    [ObservableProperty] bool _on;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>A kept tall-target test, as shown.</summary>
public sealed record TestLine(string Id, string Title, string Detail, double? Factor, bool CanUse)
{
    public string Spoken => $"{Title}, {Detail}";
}

/// <summary>A kept zero, as shown.</summary>
public sealed record ZeroLine(string Id, string Title, string Detail)
{
    public string Spoken => $"{Title}, {Detail}";
}

/// <summary>A line of the zero-shift log, as shown.</summary>
public sealed record ShiftLine(string Title, string Detail)
{
    public string Spoken => $"{Title}, {Detail}";
}

/// <summary>The Optics &amp; zero sheet. The user's scopes, each on a rifle (named as typed: the rifles link it later), with
/// its sight height and its click in MOA or mil; a tall-target test helper (clicks dialled against the move measured on the
/// target) that gives the real click factor the dope card uses; the zeros (date, distance, ammunition lot, load, conditions,
/// the turrets' clicks) and the zero-shift log of a change of load or lot; and a helper that measures the sight height on the
/// rifle. All of it plain maths on what was typed (<see cref="OpticsMath"/>), kept in optics.json, a side file (<see
/// cref="SideStore"/>); every change is one step of the sheet's own undo, a box written when it is left. No load advice and no
/// hold advice.</summary>
public sealed partial class OpticsViewModel : ObservableObject
{
    public const string Bell = "bell", Tube = "tube";

    static readonly UnitDef Metre = new(Quantity.Length, "m", 1, 0);
    static readonly UnitDef Yard = new(Quantity.Length, "yd", Grt.Engine.Units.Yard, 0);

    SideBook<OpticsFile>? _book;
    string _selected = "";
    Boxes _stored = new("", "", "", "", "");
    UnitSet _units = UnitSet.Metric;

    record struct Boxes(string Name, string Rifle, string Sight, string Click, string Notes);

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>Today, for a new test's or zero's date (tests set it).</summary>
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }

    public ObservableCollection<ScopeRow> Scopes { get; } = [];
    public IReadOnlyList<OpticsChoice> ClickUnits { get; } = [new(OpticsMath.Moa, "Optics.Moa"), new(OpticsMath.Mil, "Optics.Mil")];
    public IReadOnlyList<OpticsChoice> SightMethods { get; } = [new(Bell, "Optics.MethodBell"), new(Tube, "Optics.MethodTube")];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoScopes))] bool _hasScopes;
    [ObservableProperty] bool _hasSelected;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";

    // the scope's boxes: what is typed, not yet written
    [ObservableProperty] string _nameText = "";
    [ObservableProperty] string _rifleText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SightBad))] string _sightText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ClickBad))] string _clickText = "";
    [ObservableProperty] string _notesText = "";
    [ObservableProperty] string _factorText = "";
    [ObservableProperty] bool _hasFactor;

    // the sight-height helper
    [ObservableProperty] bool _isBell = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HelperABad))] string _helperA = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HelperBBad))] string _helperB = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HelperCBad))] string _helperC = "";
    [ObservableProperty] string _helperResult = "";
    [ObservableProperty] bool _canTakeSight;

    // the tall-target test being typed
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TestDateBad))] string _testDate = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TestDistanceBad))] string _testDistance = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TestClicksBad))] string _testClicks = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TestMeasuredBad))] string _testMeasured = "";
    [ObservableProperty] string _testResult = "";
    [ObservableProperty] bool _canKeepTest;
    [ObservableProperty] IReadOnlyList<TestLine> _tests = [];

    // the zero being typed
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ZeroDateBad))] string _zeroDate = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ZeroRangeBad))] string _zeroRange = "";
    [ObservableProperty] string _zeroLot = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ZeroElevationBad))] string _zeroElevation = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ZeroWindageBad))] string _zeroWindage = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ZeroAirBad))] string _zeroAir = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ZeroPressureBad))] string _zeroPressure = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ZeroHumidityBad))] string _zeroHumidity = "";
    [ObservableProperty] string _zeroNotes = "";
    [ObservableProperty] bool _zeroLinksLoad = true;
    [ObservableProperty] bool _hasOpenLoad;
    [ObservableProperty] string _openLoadText = "";
    [ObservableProperty] bool _canKeepZero;
    [ObservableProperty] IReadOnlyList<ZeroLine> _zeros = [];
    [ObservableProperty] IReadOnlyList<ShiftLine> _shifts = [];
    [ObservableProperty] string _shiftNote = "";

    public bool NoScopes => !HasScopes;
    public bool CanEdit => !ReadOnly;
    public bool HasFileNote => FileNote.Length > 0;
    public bool HasTests => Tests.Count > 0;
    public bool HasZeros => Zeros.Count > 0;
    public bool HasShifts => Shifts.Count > 0;
    public bool HasHelperResult => HelperResult.Length > 0;
    public bool HasTestResult => TestResult.Length > 0;
    partial void OnTestsChanged(IReadOnlyList<TestLine> value) => OnPropertyChanged(nameof(HasTests));
    partial void OnZerosChanged(IReadOnlyList<ZeroLine> value) => OnPropertyChanged(nameof(HasZeros));
    partial void OnShiftsChanged(IReadOnlyList<ShiftLine> value) => OnPropertyChanged(nameof(HasShifts));
    partial void OnHelperResultChanged(string value) => OnPropertyChanged(nameof(HasHelperResult));
    partial void OnTestResultChanged(string value) => OnPropertyChanged(nameof(HasTestResult));

    /// <summary>Distances: the range row.</summary>
    bool Imperial => RangeDays.Imperial(_units);
    /// <summary>Sight height and point-of-impact moves: the length row.</summary>
    bool SmallImperial => UnitRows.LengthImperial(_units);
    UnitDef SmallDef => SmallImperial ? UnitCatalog.Inch : UnitCatalog.Millimetre;
    int SmallDecimals => SmallImperial ? 3 : 1;
    int MoveDecimals => SmallImperial ? 2 : 1;
    UnitDef RangeDef => Imperial ? Yard : Metre;
    UnitDef TempUnit => RangeDays.TemperatureUnit(_units);
    UnitDef PressUnit => RangeDays.PressureUnit(_units);

    public string SmallUnit => Format.Label(SmallDef);
    public string RangeUnit => Format.Label(RangeDef);
    public string TemperatureUnit => Format.Label(TempUnit);
    public string PressureUnit => Format.Label(PressUnit);
    public string DateHint => Loc.F("RangeDay.DateHint", EntryDates.Example(Loc.Culture));
    /// <summary>The selected scope's click unit, as a label ("MOA", "mil").</summary>
    public string ClickUnit => UnitLabel(SelectedScope?.ClickUnit ?? OpticsMath.Moa);
    public string HelperALabel => Loc.T(IsBell ? "Optics.BellDiameter" : "Optics.Overall");
    public string HelperBLabel => Loc.T(IsBell ? "Optics.Gap" : "Optics.TubeDiameter");
    public string HelperCLabel => Loc.T(IsBell ? "Optics.BarrelDiameter" : "Optics.BoltDiameter");
    public string HelperHow => Loc.T(IsBell ? "Optics.BellHow" : "Optics.TubeHow");
    public string File => _book?.File ?? "";

    public static string UnitLabel(string unit) => Loc.T(unit == OpticsMath.Mil ? "Optics.Mil" : "Optics.Moa");

    public bool SightBad => Bad(SightText, v => SmallDef.ToBase(v), OpticsStore.SightOk);
    public bool ClickBad => Bad(ClickText, v => v, OpticsStore.ClickOk);
    public bool HelperABad => Bad(HelperA, v => SmallDef.ToBase(v), m => m > 0 && m <= OpticsStore.MaxSightM);
    public bool HelperBBad => Bad(HelperB, v => SmallDef.ToBase(v), m => IsBell ? m >= 0 && m <= OpticsStore.MaxSightM : m > 0 && m <= OpticsStore.MaxSightM);
    public bool HelperCBad => Bad(HelperC, v => SmallDef.ToBase(v), m => m > 0 && m <= OpticsStore.MaxSightM);
    public bool TestDateBad => TestDate.Trim().Length > 0 && EntryDates.Store(TestDate, Loc.Culture) == null;
    public bool TestDistanceBad => Bad(TestDistance, v => RangeDef.ToBase(v), OpticsStore.DistanceOk);
    public bool TestClicksBad => Bad(TestClicks, v => v, OpticsStore.DialledOk);
    public bool TestMeasuredBad => Bad(TestMeasured, v => SmallDef.ToBase(v), OpticsStore.MeasuredOk);
    public bool ZeroDateBad => ZeroDate.Trim().Length > 0 && EntryDates.Store(ZeroDate, Loc.Culture) == null;
    public bool ZeroRangeBad => Bad(ZeroRange, v => RangeDef.ToBase(v), OpticsStore.DistanceOk);
    public bool ZeroElevationBad => Bad(ZeroElevation, v => v, OpticsStore.TurretOk);
    public bool ZeroWindageBad => Bad(ZeroWindage, v => v, OpticsStore.TurretOk);
    public bool ZeroAirBad => Bad(ZeroAir, v => TempUnit.ToBase(v), RangeDays.AirOk);
    public bool ZeroPressureBad => Bad(ZeroPressure, v => PressUnit.ToBase(v), RangeDays.PressureOk);
    public bool ZeroHumidityBad => Bad(ZeroHumidity, v => v, RangeDays.HumidityOk);

    static double? Read(string text, Func<double, double> toBase, Func<double, bool> ok) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && toBase(v) is var b && ok(b) ? b : null;
    static bool Bad(string text, Func<double, double> toBase, Func<double, bool> ok) => text.Trim().Length > 0 && Read(text, toBase, ok) == null;

    /// <summary>A number with no more decimals than it has (up to <paramref name="max"/>): "0.25", "0.1", "0.9549".</summary>
    internal static string Plain(double v, int max) => v.ToString("0." + new string('#', Math.Clamp(max, 1, 6)), Loc.Culture);

    /// <summary>The data as it is now (tests).</summary>
    public OpticsFile? Data => _book?.Data;
    public string SelectedId => _selected;
    ScopeRecord? SelectedScope => _book != null ? OpticsStore.Find(_book.Data, _selected) : null;

    // ── opening and closing ──────────────────────────────────────────────────────────────────────────────────────

    public void Open(UnitSet units)
    {
        _units = units;
        UnitsChanged();
        if (_book == null)
        {
            _book = OpticsStore.Open(Store());
            ReadOnly = _book.ReadOnly;
            FileNote = _book.Notice ?? "";
            if (_book.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        if (TestDate.Length == 0) TestDate = TodayShown;
        if (ZeroDate.Length == 0) ZeroDate = TodayShown;
        Reload();
        IsOpen = true;
    }

    string TodayShown => EntryDates.Show(EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)), Loc.Culture);

    /// <summary>Closes the sheet; a scope's box that does not read keeps it open, marked (as the other side sheets), unless the
    /// write itself failed. The test and zero being typed are not kept until Keep is pressed.</summary>
    [RelayCommand]
    public void Close()
    {
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        IsOpen = false;
    }

    public void Relocalize()
    {
        foreach (var c in ClickUnits.Concat(SightMethods)) c.Relocalize();
        OnPropertyChanged(nameof(DateHint));
        HelperLabels();
        if (IsOpen) Reload();
    }

    public void SetUnits(UnitSet units)
    {
        Commit();
        // what is typed in the helpers and forms is in the old units: read it now, show it again in the new
        var keep = (A: Read(HelperA, v => SmallDef.ToBase(v), _ => true), B: Read(HelperB, v => SmallDef.ToBase(v), _ => true), C: Read(HelperC, v => SmallDef.ToBase(v), _ => true),
            Dist: Read(TestDistance, v => RangeDef.ToBase(v), _ => true), Meas: Read(TestMeasured, v => SmallDef.ToBase(v), _ => true),
            Range: Read(ZeroRange, v => RangeDef.ToBase(v), _ => true), Air: Read(ZeroAir, v => TempUnit.ToBase(v), _ => true), Press: Read(ZeroPressure, v => PressUnit.ToBase(v), _ => true));
        _units = units;
        UnitsChanged();
        string Again(double? v, UnitDef u, int dec, string was) => v is { } x ? Format.Editable(Format.In(x, u, dec)) : was;
        HelperA = Again(keep.A, SmallDef, SmallDecimals, HelperA);
        HelperB = Again(keep.B, SmallDef, SmallDecimals, HelperB);
        HelperC = Again(keep.C, SmallDef, SmallDecimals, HelperC);
        TestDistance = Again(keep.Dist, RangeDef, 1, TestDistance);
        TestMeasured = Again(keep.Meas, SmallDef, MoveDecimals, TestMeasured);
        ZeroRange = Again(keep.Range, RangeDef, 1, ZeroRange);
        ZeroAir = Again(keep.Air, TempUnit, 1, ZeroAir);
        ZeroPressure = Again(keep.Press, PressUnit, PressUnit.Decimals, ZeroPressure);
        if (IsOpen) Reload();
    }

    void UnitsChanged()
    {
        foreach (var n in new[] { nameof(SmallUnit), nameof(RangeUnit), nameof(TemperatureUnit), nameof(PressureUnit) }) OnPropertyChanged(n);
    }

    void HelperLabels()
    {
        foreach (var n in new[] { nameof(HelperALabel), nameof(HelperBLabel), nameof(HelperCLabel), nameof(HelperHow), nameof(HelperBBad) }) OnPropertyChanged(n);
    }

    // ── the scope's boxes ────────────────────────────────────────────────────────────────────────────────────────

    Boxes Typed => new(NameText, RifleText, SightText, ClickText, Lines(NotesText));

    /// <summary>A scope's box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && HasSelected && Typed != _stored;

    static string Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>Writes the scope's boxes that were changed as one undo step; the sheet calls it as a box is left. A box that
    /// does not read is not written and stays marked; an emptied number box clears. True when written or nothing to write.</summary>
    public bool Commit()
    {
        if (_book == null || !HasDraft || ReadOnly) return true;
        string id = _selected;
        var typed = Typed;
        var was = _stored;
        bool ok = true;
        (bool Set, double? Value) Num(string now, string before, Func<double, double> toBase, Func<double, bool> good)
        {
            if (now == before) return (false, null);
            if (now.Trim().Length == 0) return (true, null);
            var v = Read(now, toBase, good);
            if (v == null) { ok = false; return (false, null); }
            return (true, v);
        }
        var sight = Num(typed.Sight, was.Sight, v => SmallDef.ToBase(v), OpticsStore.SightOk);
        var click = Num(typed.Click, was.Click, v => v, OpticsStore.ClickOk);
        bool done = Change(f =>
        {
            if (OpticsStore.Find(f, id) is not { } s) return;
            (s.Name, s.Rifle, s.Notes) = (typed.Name, typed.Rifle, typed.Notes);
            if (sight.Set) s.SightHeightM = sight.Value;
            if (click.Set) s.ClickValue = click.Value;
        });
        if (done && ok) return true;
        (NameText, RifleText, SightText, ClickText, NotesText) = typed;
        return false;
    }

    bool _writeFailed;

    bool Change(Action<OpticsFile> edit)
    {
        if (_book == null || ReadOnly) return false;
        bool done = _book.Change(edit, out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Optics.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload();
        return done;
    }

    string ShowSight(double? m) => m is { } v ? Format.Editable(Format.In(v, SmallDef, SmallDecimals)) : "";
    string Angle(double v) => Up(v, Format.Signed(Format.Number(v, 2)));

    /// <summary>A change as shown with its sign: "+4", "−0.40", "0".</summary>
    static string Up(double v, string shown) => v > 0 && shown.Any(ch => ch is >= '1' and <= '9') ? "+" + shown : shown;

    // ── filling the sheet ────────────────────────────────────────────────────────────────────────────────────────

    void Reload()
    {
        if (_book is not { } book) return;
        var f = book.Data;
        var ordered = OpticsStore.Ordered(f);
        if (f.Scopes.All(s => s.Id != _selected)) _selected = ordered.Count > 0 ? ordered[0].Id : "";
        for (int i = Scopes.Count - 1; i >= 0; i--)
            if (f.Scopes.All(s => s.Id != Scopes[i].Id)) Scopes.RemoveAt(i);
        for (int i = 0; i < ordered.Count; i++)
        {
            var scope = ordered[i];
            int at = -1;
            for (int j = 0; j < Scopes.Count; j++) if (Scopes[j].Id == scope.Id) { at = j; break; }
            ScopeRow row;
            if (at < 0) Scopes.Insert(i, row = new ScopeRow(scope.Id));
            else { row = Scopes[at]; if (at != i) Scopes.Move(at, i); }
            row.Title = scope.Name.Trim().Length > 0 ? scope.Name.Trim() : Loc.T("Optics.NoName");
            row.Detail = string.Join(" · ", new[] { scope.Rifle.Trim(), ClickLine(scope) }.Where(x => x.Length > 0));
            row.On = scope.Id == _selected;
        }
        HasScopes = f.Scopes.Count > 0;
        var sel = OpticsStore.Find(f, _selected);
        HasSelected = sel != null;
        _stored = sel != null
            ? new(sel.Name, sel.Rifle, ShowSight(sel.SightHeightM), sel.ClickValue is { } c ? Plain(c, 4) : "", sel.Notes)
            : new("", "", "", "", "");
        (NameText, RifleText, SightText, ClickText, NotesText) = _stored;
        foreach (var u in ClickUnits) u.On = sel != null && u.Value == sel.ClickUnit;
        foreach (var m in SightMethods) m.On = m.Value == (IsBell ? Bell : Tube);
        OnPropertyChanged(nameof(ClickUnit));
        HasFactor = sel?.Factor != null;
        FactorText = sel == null ? ""
            : sel.Factor is { } fac && OpticsStore.RealClick(sel) is { } real
                ? Loc.F("Optics.FactorKept", Plain(fac, 4), Plain(real, 4), UnitLabel(sel.ClickUnit))
            : sel.Factor is { } fac2 ? Loc.F("Optics.FactorOnly", Plain(fac2, 4))
            : Loc.T("Optics.NoFactor");
        var s = CurrentLoad();
        HasOpenLoad = s != null && LoadLinks.For(s) != null;
        OpenLoadText = HasOpenLoad ? Loc.F("Optics.LinkOpenLoad", s!.Title) : Loc.T("Optics.NoOpenLoad");
        ShowTests(f, sel);
        ShowZeros(f, sel);
        UpdateHelper();
        UpdateTest();
        UpdateZero();
        CanUndo = book.CanUndo;
        CanRedo = book.CanRedo;
        Reloaded?.Invoke();
    }

    /// <summary>Raised after the sheet was filled again (the view puts the focus back when its control went away).</summary>
    public event Action? Reloaded;

    /// <summary>A scope's click as a short line: "0.25 MOA per click", with its factor when one was kept.</summary>
    internal static string ClickLine(ScopeRecord s) => s.ClickValue is not { } c ? ""
        : s.Factor is { } f ? Loc.F("Optics.ClickWithFactor", Plain(c, 4), UnitLabel(s.ClickUnit), Plain(f, 4))
        : Loc.F("Optics.Click", Plain(c, 4), UnitLabel(s.ClickUnit));

    string DateOf(string stored) => EntryDates.Show(stored, Loc.Culture) is var d && d.Trim().Length > 0 ? d : Loc.T("RangeDay.NoDate");
    string RangeText(double m) => $"{Format.In(m, RangeDef, 0)} {RangeUnit}";
    string MoveText(double m) => $"{Up(m, Format.Signed(Format.In(m, SmallDef, MoveDecimals)))} {SmallUnit}";
    static string ClicksText(double c) => Format.Signed(Plain(c, 2));

    void ShowTests(OpticsFile f, ScopeRecord? sel)
    {
        if (sel == null) { Tests = []; return; }
        Tests = OpticsStore.TestsOf(f, sel.Id).Select(t =>
        {
            string title = string.Join(" · ", new[] { DateOf(t.Date), t.DistanceM is { } d ? RangeText(d) : "" }.Where(x => x.Length > 0));
            double? factor = t is { Clicks: { } n, DistanceM: { } dist, MeasuredM: { } meas } && sel.ClickValue is { } cv
                ? OpticsMath.Factor(n, cv, sel.ClickUnit, dist, meas) : null;
            string what = t is { Clicks: { } n2, MeasuredM: { } m2 }
                ? Loc.F("Optics.TestDetail", Plain(n2, 2), $"{Format.In(m2, SmallDef, MoveDecimals)} {SmallUnit}") : "";
            string fac = factor is { } x ? Loc.F("Optics.FactorIs", Plain(x, 4)) : Loc.T("Optics.FactorNeedsClick");
            bool canUse = factor is { } y && OpticsStore.FactorOk(y) && CanEdit && sel.Factor != y;
            if (factor is { } z && !OpticsStore.FactorOk(z)) fac = Loc.F("Optics.FactorOutside", Plain(z, 4));
            return new TestLine(t.Id, title, string.Join(" · ", new[] { what, fac }.Where(x => x.Length > 0)), factor, canUse);
        }).ToList();
    }

    void ShowZeros(OpticsFile f, ScopeRecord? sel)
    {
        if (sel == null) { Zeros = []; Shifts = []; ShiftNote = ""; return; }
        var zeros = OpticsStore.ZerosOf(f, sel.Id);
        Zeros = zeros.Reverse().Select(z =>
        {
            string title = string.Join(" · ", new[] { DateOf(z.Date), z.RangeM is { } r ? RangeText(r) : "" }.Where(x => x.Length > 0));
            var parts = new List<string>();
            if (z.AmmoLot.Trim().Length > 0) parts.Add(Loc.F("Optics.LotIs", z.AmmoLot.Trim()));
            if (z.Load is { } l) parts.Add(LoadName(l));
            if (z.ElevationClicks is { } e || z.WindageClicks is { }) parts.Add(Loc.F("Optics.Turrets",
                z.ElevationClicks is { } e1 ? ClicksText(e1) : "–", z.WindageClicks is { } w1 ? ClicksText(w1) : "–"));
            var air = new List<string>();
            if (z.AirTempC is { } t) air.Add($"{Format.In(t, TempUnit, 1)} {TemperatureUnit}");
            if (z.PressurePa is { } p) air.Add($"{Format.In(p, PressUnit)} {PressureUnit}");
            if (z.HumidityPct is { } h) air.Add($"{Format.Number(h, 0)} %");
            if (air.Count > 0) parts.Add(string.Join(", ", air));
            if (z.Notes.Trim().Length > 0) parts.Add(z.Notes.Trim().Replace('\n', ' '));
            return new ZeroLine(z.Id, title, string.Join(" · ", parts));
        }).ToList();
        var shifts = OpticsMath.Shifts(sel, zeros);
        Shifts = shifts.Reverse().Select(ShowShift).ToList();
        ShiftNote = zeros.Count < 2 ? Loc.T("Optics.ShiftNeedsTwo") : shifts.Count == 0 ? Loc.T("Optics.ShiftNone") : "";
    }

    static string LoadName(LoadLink l)
    {
        string t = string.Join(" · ", new[] { l.FileName, l.Powder }.Where(x => x.Trim().Length > 0));
        return t.Length > 0 ? t : Path.GetFileName(l.Path);
    }

    ShiftLine ShowShift(ZeroShift z)
    {
        string what = z.LoadChanged && z.LotChanged ? Loc.T("Optics.ShiftLoadAndLot") : z.LoadChanged ? Loc.T("Optics.ShiftLoad") : Loc.T("Optics.ShiftLot");
        string title = Loc.F("Optics.ShiftTitle", DateOf(z.From.Date), DateOf(z.To.Date), what);
        string unit = UnitLabel(SelectedScope?.ClickUnit ?? OpticsMath.Moa);
        string One(string key, double? clicks, double? angle, double? move)
        {
            if (clicks is not { } c) return "";
            string n = Up(c, ClicksText(c));
            if (angle is not { } a) return Loc.F(key + "Clicks", n);
            if (move is not { } m || z.To.RangeM is not { } d) return Loc.F(key + "Angle", n, Angle(a), unit);
            return Loc.F(key, n, Angle(a), unit, MoveText(m), RangeText(d));
        }
        var parts = new[] { One("Optics.ShiftUp", z.ElevationClicks, z.ElevationAngle, z.ElevationMoveM), One("Optics.ShiftRight", z.WindageClicks, z.WindageAngle, z.WindageMoveM) }
            .Where(x => x.Length > 0).ToList();
        string from = string.Join(" → ", new[] { Describe(z.From), Describe(z.To) });
        string detail = parts.Count > 0 ? string.Join("; ", parts) : Loc.T("Optics.ShiftNoTurrets");
        return new ShiftLine(title, $"{from}. {detail}");
    }

    static string Describe(ZeroRecord z)
    {
        var bits = new List<string>();
        if (z.Load is { } l) bits.Add(LoadName(l));
        if (z.AmmoLot.Trim().Length > 0) bits.Add(Loc.F("Optics.LotIs", z.AmmoLot.Trim()));
        return bits.Count > 0 ? string.Join(", ", bits) : Loc.T("Optics.NoAmmo");
    }

    // ── the sight-height helper ──────────────────────────────────────────────────────────────────────────────────

    partial void OnHelperAChanged(string value) => UpdateHelper();
    partial void OnHelperBChanged(string value) => UpdateHelper();
    partial void OnHelperCChanged(string value) => UpdateHelper();
    partial void OnIsBellChanged(bool value)
    {
        foreach (var m in SightMethods) m.On = m.Value == (value ? Bell : Tube);
        HelperLabels();
        UpdateHelper();
    }

    /// <summary>The sight height the helper's three boxes give, m (null: a box is empty or does not read, or the result is
    /// not a sight height).</summary>
    public double? HelperSight
    {
        get
        {
            if (HelperABad || HelperBBad || HelperCBad) return null;
            var a = Read(HelperA, v => SmallDef.ToBase(v), _ => true);
            var b = Read(HelperB, v => SmallDef.ToBase(v), _ => true);
            var c = Read(HelperC, v => SmallDef.ToBase(v), _ => true);
            if (a is not { } x || b is not { } y || c is not { } z) return null;
            double h = IsBell ? OpticsMath.SightFromBell(x, y, z) : OpticsMath.SightFromTube(x, y, z);
            return h > 0 && OpticsStore.SightOk(h) ? h : null;
        }
    }

    void UpdateHelper()
    {
        var h = HelperSight;
        bool typed = HelperA.Trim().Length > 0 && HelperB.Trim().Length > 0 && HelperC.Trim().Length > 0;
        HelperResult = h is { } m ? Loc.F("Optics.HelperGives", $"{Format.In(m, SmallDef, SmallDecimals)} {SmallUnit}")
            : typed && !HelperABad && !HelperBBad && !HelperCBad ? Loc.T("Optics.HelperNoSight") : "";
        CanTakeSight = h != null && HasSelected && CanEdit;
    }

    [RelayCommand]
    public void ChooseSightMethod(OpticsChoice c) => IsBell = c.Value == Bell;

    /// <summary>Writes the helper's sight height into the scope (one undo step).</summary>
    [RelayCommand]
    public void TakeSight()
    {
        if (HelperSight is not { } h || !HasSelected || ReadOnly) return;
        if (!Commit()) return;
        string id = _selected;
        if (Change(f => { if (OpticsStore.Find(f, id) is { } s) s.SightHeightM = h; }))
            Say?.Invoke(Loc.F("Optics.TookSight", $"{Format.In(h, SmallDef, SmallDecimals)} {SmallUnit}"));
    }

    // ── the tall-target test ─────────────────────────────────────────────────────────────────────────────────────

    partial void OnTestDateChanged(string value) => UpdateTest();
    partial void OnTestDistanceChanged(string value) => UpdateTest();
    partial void OnTestClicksChanged(string value) => UpdateTest();
    partial void OnTestMeasuredChanged(string value) => UpdateTest();

    /// <summary>The test being typed: distance (m), clicks, measured move (m); null parts are empty or do not read.</summary>
    (double? Distance, double? Clicks, double? Measured) TestTyped =>
        (Read(TestDistance, v => RangeDef.ToBase(v), OpticsStore.DistanceOk), Read(TestClicks, v => v, OpticsStore.DialledOk),
         Read(TestMeasured, v => SmallDef.ToBase(v), OpticsStore.MeasuredOk));

    /// <summary>The factor the test being typed gives (null: not all typed, or no click on the scope).</summary>
    public double? TestFactor => SelectedScope is { ClickValue: { } cv } s && TestTyped is { Distance: { } d, Clicks: { } n, Measured: { } m }
        ? OpticsMath.Factor(n, cv, s.ClickUnit, d, m) : null;

    void UpdateTest()
    {
        var s = SelectedScope;
        var (d, n, m) = TestTyped;
        if (s == null) { TestResult = ""; CanKeepTest = false; return; }
        if (s.ClickValue is not { } cv) TestResult = Loc.T("Optics.TestNeedsClick");
        else if (d is { } dist && n is { } clicks && m is { } meas && OpticsMath.Factor(clicks, cv, s.ClickUnit, dist, meas) is { } f)
        {
            string unit = UnitLabel(s.ClickUnit);
            TestResult = Loc.F("Optics.TestResult", Plain(OpticsMath.Dialled(clicks, cv), 3), unit,
                Plain(OpticsMath.AngleOf(meas, dist, s.ClickUnit), 3), Plain(f, 4), Plain(OpticsMath.RealClick(cv, f), 4))
                + (OpticsStore.FactorOk(f) ? "" : " " + Loc.F("Optics.FactorOutside", Plain(f, 4)));
        }
        else TestResult = "";
        CanKeepTest = CanEdit && d != null && n != null && m != null && !TestDateBad;
    }

    /// <summary>Keeps the test as typed (one undo step); its factor is shown with it and can then be used.</summary>
    [RelayCommand]
    public void KeepTest()
    {
        if (!CanKeepTest || SelectedScope is not { } s) return;
        if (!Commit()) return;
        var (d, n, m) = TestTyped;
        var test = new TallTargetTest
        {
            Id = OpticsStore.NewId(), Scope = s.Id, Date = TestDate.Trim().Length > 0 ? EntryDates.Store(TestDate, Loc.Culture) ?? "" : "",
            DistanceM = d, Clicks = n, MeasuredM = m,
        };
        if (Change(f => f.Tests.Add(test)))
        {
            (TestClicks, TestMeasured) = ("", "");
            Say?.Invoke(Loc.T("Optics.TestKept"));
        }
    }

    /// <summary>Takes a kept test's factor as the scope's (one undo step): the dope card's clicks then use it.</summary>
    [RelayCommand]
    public void UseFactor(TestLine line)
    {
        if (line.Factor is not { } f || !OpticsStore.FactorOk(f) || !HasSelected || ReadOnly) return;
        if (!Commit()) return;
        string id = _selected;
        if (Change(x => { if (OpticsStore.Find(x, id) is { } s) s.Factor = f; })) Say?.Invoke(Loc.F("Optics.FactorTaken", Plain(f, 4)));
    }

    [RelayCommand]
    public void ClearFactor()
    {
        if (!HasSelected || ReadOnly) return;
        if (!Commit()) return;
        string id = _selected;
        Change(x => { if (OpticsStore.Find(x, id) is { } s) s.Factor = null; });
    }

    [RelayCommand]
    public void DeleteTest(TestLine line)
    {
        if (ReadOnly) return;
        Commit();
        if (Change(f => f.Tests.RemoveAll(t => t.Id == line.Id))) Say?.Invoke(Loc.T("Optics.TestDeleted"));
    }

    // ── the zero ─────────────────────────────────────────────────────────────────────────────────────────────────

    partial void OnZeroDateChanged(string value) => UpdateZero();
    partial void OnZeroRangeChanged(string value) => UpdateZero();
    partial void OnZeroElevationChanged(string value) => UpdateZero();
    partial void OnZeroWindageChanged(string value) => UpdateZero();
    partial void OnZeroAirChanged(string value) => UpdateZero();
    partial void OnZeroPressureChanged(string value) => UpdateZero();
    partial void OnZeroHumidityChanged(string value) => UpdateZero();

    void UpdateZero() =>
        CanKeepZero = CanEdit && HasSelected && ZeroRange.Trim().Length > 0
            && !(ZeroDateBad || ZeroRangeBad || ZeroElevationBad || ZeroWindageBad || ZeroAirBad || ZeroPressureBad || ZeroHumidityBad);

    /// <summary>Keeps the zero as typed (one undo step), linked to the open load when that is ticked.</summary>
    [RelayCommand]
    public void KeepZero()
    {
        if (!CanKeepZero || SelectedScope is not { } s) return;
        if (!Commit()) return;
        var load = ZeroLinksLoad && CurrentLoad() is { } open ? LoadLinks.For(open) : null;
        var zero = new ZeroRecord
        {
            Id = OpticsStore.NewId(), Scope = s.Id, Date = ZeroDate.Trim().Length > 0 ? EntryDates.Store(ZeroDate, Loc.Culture) ?? "" : "",
            RangeM = Read(ZeroRange, v => RangeDef.ToBase(v), OpticsStore.DistanceOk), AmmoLot = ZeroLot.Trim(), Load = load,
            ElevationClicks = Read(ZeroElevation, v => v, OpticsStore.TurretOk), WindageClicks = Read(ZeroWindage, v => v, OpticsStore.TurretOk),
            AirTempC = Read(ZeroAir, v => TempUnit.ToBase(v), RangeDays.AirOk), PressurePa = Read(ZeroPressure, v => PressUnit.ToBase(v), RangeDays.PressureOk),
            HumidityPct = Read(ZeroHumidity, v => v, RangeDays.HumidityOk), Notes = Lines(ZeroNotes),
        };
        if (Change(f => f.Zeros.Add(zero)))
        {
            (ZeroElevation, ZeroWindage, ZeroNotes) = ("", "", "");
            Say?.Invoke(Loc.T("Optics.ZeroKept"));
        }
    }

    [RelayCommand]
    public void DeleteZero(ZeroLine line)
    {
        if (ReadOnly) return;
        Commit();
        if (Change(f => f.Zeros.RemoveAll(z => z.Id == line.Id))) Say?.Invoke(Loc.T("Optics.ZeroDeleted"));
    }

    // ── the scopes ───────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    void Select(ScopeRow row)
    {
        if (row.Id == _selected) return;
        Commit();
        _selected = row.Id;
        Reload();
    }

    /// <summary>A new scope, on the same rifle as the one selected; its sight height and click are typed next.</summary>
    [RelayCommand]
    public void NewScope()
    {
        Commit();
        string id = OpticsStore.NewId();
        var scope = new ScopeRecord { Id = id, Name = Loc.T("Optics.NewScopeName"), Rifle = SelectedScope?.Rifle ?? "" };
        if (Change(f => f.Scopes.Add(scope)))
        {
            _selected = id;
            Reload();
        }
    }

    [RelayCommand]
    public void DeleteScope()
    {
        if (!HasSelected) return;
        string id = _selected;
        if (Change(f => OpticsStore.Delete(f, id))) Say?.Invoke(Loc.T("Optics.Deleted"));
    }

    [RelayCommand]
    public void ChooseClickUnit(OpticsChoice c)
    {
        if (!HasSelected || ReadOnly) return;
        if (!Commit()) return;
        string id = _selected;
        // the factor belongs to the click it was measured on: a new unit drops it
        Change(f => { if (OpticsStore.Find(f, id) is { } s && s.ClickUnit != c.Value) { s.ClickUnit = c.Value; s.Factor = null; } });
    }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Optics.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Optics.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    void ShowFile()
    {
        if (_book != null) Reveal.InFolder(System.IO.File.Exists(_book.File) ? _book.File : Path.GetDirectoryName(_book.File)!);
    }
}
