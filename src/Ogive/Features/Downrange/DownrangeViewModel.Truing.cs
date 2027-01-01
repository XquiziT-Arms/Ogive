using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Downrange;

/// <summary>One row of the BC truing: a distance and what was measured there (a speed, or a drop), as typed, and
/// the model's value there after a truing was found.</summary>
public sealed partial class TruingRow : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Bad))] string _range = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Bad))] string _value = "";
    [ObservableProperty] string _model = "";
    public bool Empty => Range.Trim().Length == 0 && Value.Trim().Length == 0;
    /// <summary>One box typed and the other not, or a box that does not read.</summary>
    public bool Bad => !Empty && (!Format.TryParseShown(Range, Loc.Culture, out _) || !Format.TryParseShown(Value, Loc.Culture, out _));
}

/// <summary>BC truing on the Downrange sheet. The drag the sheet flies (the G1 or G7 BC, or a scale on the bullet's
/// shape curve) is trued from the user's own measurements (<see cref="BcTruing"/>): speeds at two or more distances, or drops
/// past the zero from a measured muzzle velocity, in the air and wind of the boxes above (a range day's, when "Use this
/// day's air and wind" was pressed). A value found can be kept with the load's downrange inputs (<see cref="TruedDrag"/>,
/// marked trued, with the date and method, one undo step) and is then a fifth drag choice, Trued; the load and the database
/// keep their own BC, and nothing else changes unless Trued is chosen.</summary>
public sealed partial class DownrangeViewModel
{
    public const string Trued = DownrangeStore.Trued;
    public const int TruingRowCount = 5;

    public ObservableCollection<TruingRow> TruingRows { get; } = [.. Enumerable.Range(0, TruingRowCount).Select(_ => new TruingRow())];
    public IReadOnlyList<DownrangeChoice> TruingMethods { get; } = [new(DownrangeStore.Speeds), new(DownrangeStore.Drops)];
    public IReadOnlyList<DownrangeChoice> TruingUnits { get; } = [.. DownrangeStore.DropUnits.Select(u => new DownrangeChoice(u))];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ByDrops))] bool _bySpeeds = true;
    public bool ByDrops => !BySpeeds;
    [ObservableProperty] string _truingMv = "";
    [ObservableProperty] string _truingMvPlaceholder = "";
    [ObservableProperty] string _truingFor = "";
    [ObservableProperty] string _truingRangeHead = "";
    [ObservableProperty] string _truingValueHead = "";
    [ObservableProperty] string _truingModelHead = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasTruingText))] string _truingText = "";
    [ObservableProperty] bool _canKeepTruing;
    [ObservableProperty] bool _hasTrued;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasTruedText))] string _truedText = "";
    public bool HasTruingText => TruingText.Length > 0;
    public bool HasTruedText => TruedText.Length > 0;
    public string TruingMvUnit => SpeedUnit;

    string _dropUnit = "moa";
    string _truingLoad = "\0";
    TruedDrag? _found;

    readonly DownrangeChoice TruedChoice = new(Trued);

    TruingDropUnit DropUnitOf(string id) => id switch
    {
        "mil" => TruingDropUnit.Mil,
        "in" => TruingDropUnit.Inch,
        "cm" => TruingDropUnit.Cm,
        _ => TruingDropUnit.Moa,
    };

    static string DropUnitLabel(string id) => id switch { "moa" => "MOA", "mil" => "mil", "in" => "in", _ => "cm" };

    UnitDef SpeedDef => _units.Result(Quantity.Velocity);

    void RelabelTruing()
    {
        TruedChoice.Title = Loc.T("Downrange.DragTrued");
        TruingMethods[0].Title = Loc.T("Downrange.TruingBySpeeds");
        TruingMethods[1].Title = Loc.T("Downrange.TruingByDrops");
        foreach (var u in TruingUnits) u.Title = DropUnitLabel(u.Id);
        OnPropertyChanged(nameof(TruingMvUnit));
        TruingHeads();
    }

    void TruingHeads()
    {
        TruingRangeHead = Loc.F(BySpeeds ? "Downrange.TruingDistance" : "Downrange.ColRange", RangeUnit);
        TruingValueHead = BySpeeds ? Loc.F("Downrange.ColVelocity", SpeedUnit) : Loc.F("Downrange.TruingDrop", DropUnitLabel(_dropUnit));
        TruingModelHead = Loc.T("Downrange.TruingModel");
    }

    /// <summary>After every reload: the Trued choice (listed only while the load has a trued drag), what is kept, what the
    /// truing trues, and, for another load, rows of its own (the kept points, or empty).</summary>
    void ShowTruing(LoadSession? s, LoadDownrange r)
    {
        var t = CurrentLoad() != null ? r.Trued : null;
        HasTrued = t != null;
        if (t != null && !DragChoices.Contains(TruedChoice)) DragChoices.Add(TruedChoice);   // listed only while there is one
        else if (t == null) DragChoices.Remove(TruedChoice);
        TruedChoice.On = t != null && r.Drag == Trued;
        TruedText = t == null ? "" : TruedLine(t);
        string load = s == null ? "" : Link?.Path ?? "\u0001";
        if (load != _truingLoad)
        {
            _truingLoad = load;
            FillTruing(t);
        }
        foreach (var m in TruingMethods) m.On = (m.Id == DownrangeStore.Speeds) == BySpeeds;
        foreach (var u in TruingUnits) u.On = u.Id == _dropUnit;
        TruingMvPlaceholder = Velocity?.Velocity is { } v ? Format.Editable(Format.Velocity(v, _units)) : "";
        var (kind, _) = s != null ? DragOf(r, LoadBc.Of(s.Doc.Snapshot())) : (DragKind.G1, 0);
        TruingFor = s == null ? "" : Loc.F(kind == DragKind.Shape ? "Downrange.TruingForShape" : "Downrange.TruingFor", kind.ToString());
        TruingHeads();
    }

    /// <summary>The rows, method and unit from a kept truing (or all empty).</summary>
    void FillTruing(TruedDrag? t)
    {
        _found = null;
        CanKeepTruing = false;
        TruingText = "";
        TruingMv = "";
        foreach (var row in TruingRows) { row.Range = row.Value = row.Model = ""; }
        if (t == null) return;
        BySpeeds = t.Method != DownrangeStore.Drops;
        if (!BySpeeds) _dropUnit = t.Unit;
        var unit = DropUnitOf(_dropUnit);
        for (int i = 0; i < Math.Min(t.Points.Count, TruingRowCount); i++)
        {
            var p = t.Points[i];
            TruingRows[i].Range = Format.Editable(Format.Number(RangeDef.FromBase(p.RangeM), 1));
            TruingRows[i].Value = Format.Editable(BySpeeds ? Format.Number(SpeedDef.FromBase(p.Value), 1)
                : Format.Number(BcTruing.DropFromBase(p.Value, unit), 2));
        }
        if (!BySpeeds && t.MuzzleVelocity > 0) TruingMv = Format.Editable(Format.Number(SpeedDef.FromBase(t.MuzzleVelocity), 1));
    }

    /// <summary>What is kept: the trued value, how and when it was found.</summary>
    string TruedLine(TruedDrag t) =>
        Loc.F(t.Method == DownrangeStore.Drops ? "Downrange.BcTruedDrops" : "Downrange.BcTruedSpeeds", TruedValue(t.Drag, t.Value),
            EntryDates.Show(t.Date, Loc.Culture) is { Length: > 0 } d ? d : t.Date);

    /// <summary>"G7 BC 0.298", or for a shape curve "shape curve drag × 0.970".</summary>
    static string TruedValue(string drag, double value) => drag == Shape
        ? Loc.F("Downrange.TruedShape", Format.Number(value, 3))
        : $"{(drag == G7 ? "G7" : "G1")} BC {Format.Number(value, 3)}";

    [RelayCommand]
    public void ChooseTruingMethod(DownrangeChoice choice)
    {
        bool speeds = choice.Id == DownrangeStore.Speeds;
        if (speeds == BySpeeds) return;
        BySpeeds = speeds;
        foreach (var m in TruingMethods) m.On = m == choice;
        ForgetFound();
        TruingHeads();
    }

    [RelayCommand]
    public void ChooseTruingUnit(DownrangeChoice choice)
    {
        _dropUnit = choice.Id;
        foreach (var u in TruingUnits) u.On = u == choice;
        ForgetFound();
        TruingHeads();
    }

    void ForgetFound()
    {
        _found = null;
        CanKeepTruing = false;
        TruingText = "";
        foreach (var row in TruingRows) row.Model = "";
    }

    /// <summary>The shot to true: the sheet's conditions as the boxes stand, the drag table the sheet flies (the trued
    /// one's, when Trued is chosen), the load's bullet and the muzzle velocity shown; null and why when there is none.</summary>
    DownrangeShot? TruingShot(out string problem)
    {
        problem = "";
        if (CurrentLoad() is not { } s) { problem = Loc.T("Downrange.NoLoad"); return null; }
        var r = Shown;
        var state = DownrangeStore.ToState(r, Imperial);
        var snapshot = s.Doc.Snapshot();
        var (kind, bc) = DragOf(r, LoadBc.Of(snapshot));
        double mass = state.AeroJump ? Core.Downrange.MassKg(snapshot, _units) : Core.Downrange.MassKg(snapshot);
        var spin = state.AeroJump ? Core.Downrange.Spin(snapshot, _units) : null;
        if (!(mass > 0)) { problem = Loc.T("Downrange.NoMass"); return null; }
        ShapeDrag? shape = null;
        if (kind == DragKind.Shape)
        {
            var (curve, why) = ShapeOf(s.Doc, mass);
            if (curve == null) { problem = why; return null; }
            shape = curve;
        }
        return new DownrangeShot(state, kind, bc, Velocity?.Velocity ?? 0, mass, spin, shape);
    }

    /// <summary>Works out the trued drag from the rows; shows it, the model's value at each row and what is left over.</summary>
    [RelayCommand]
    public void FindTruing() => Find();

    TruedDrag? Find()
    {
        ForgetFound();
        if (!Commit()) return null;
        if (TruingShot(out string problem) is not { } shot) { TruingText = problem; return null; }
        // the rows typed, in the sheet's units, to SI
        var points = new List<TruingPoint>();
        var rows = new List<TruingRow>();
        var unit = DropUnitOf(_dropUnit);
        for (int i = 0; i < TruingRows.Count; i++)
        {
            var row = TruingRows[i];
            if (row.Empty) continue;
            if (!Format.TryParseShown(row.Range, Loc.Culture, out double range) || !Format.TryParseShown(row.Value, Loc.Culture, out double value))
            {
                TruingText = Loc.F("Downrange.TruingRowBad", Format.Number(i + 1, 0));
                return null;
            }
            points.Add(new TruingPoint(RangeDef.ToBase(range), BySpeeds ? SpeedDef.ToBase(value) : BcTruing.DropToBase(value, unit)));
            rows.Add(row);
        }
        double mv = 0;
        if (ByDrops)
        {
            if (TruingMv.Trim().Length == 0) mv = Velocity?.Velocity ?? 0;
            else if (Format.TryParseShown(TruingMv, Loc.Culture, out double typed)) mv = SpeedDef.ToBase(typed);
            if (!(mv > 0) || mv > 3000) { TruingText = Loc.T("Downrange.TruingNoMv"); return null; }
            shot = shot with { MuzzleVelocity = mv };
        }
        var outcome = BySpeeds ? BcTruing.FromSpeeds(shot, points) : BcTruing.FromDrops(shot, points, BcTruing.Angular(unit));
        if (outcome.Result is not { } found)
        {
            TruingText = ProblemText(outcome, shot, rows);
            return null;
        }
        for (int i = 0; i < rows.Count; i++)
        {
            double f = found.Fitted[i];
            rows[i].Model = F(BySpeeds ? SpeedDef.FromBase(f) : BcTruing.DropFromBase(f, unit), BySpeeds ? 1 : 2);
        }
        string drag = shot.Kind == DragKind.Shape ? Shape : shot.Kind == DragKind.G7 ? G7 : G1;
        string left = BySpeeds ? $"{F(SpeedDef.FromBase(found.Rms), 1)} {SpeedUnit}" : $"{F(BcTruing.DropFromBase(found.Rms, unit), 2)} {DropUnitLabel(_dropUnit)}";
        TruingText = Loc.F("Downrange.TruingFound", TruedValue(drag, found.Value), left);
        _found = new TruedDrag
        {
            Drag = drag, Value = found.Value, Method = BySpeeds ? DownrangeStore.Speeds : DownrangeStore.Drops,
            Date = DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            Unit = BySpeeds ? "" : _dropUnit, MuzzleVelocity = BySpeeds ? 0 : mv,
            Points = points.Select(p => new TruedPoint { RangeM = p.RangeM, Value = p.Value }).ToList(),
            Day = Shown.Day,
        };
        CanKeepTruing = CanEdit && DownrangeStore.Checked(_found) != null;
        return _found;
    }

    string ProblemText(TruingOutcome o, DownrangeShot shot, IReadOnlyList<TruingRow> rows)
    {
        string row = o.Point >= 0 && o.Point < rows.Count ? Format.Number(TruingRows.IndexOf(rows[o.Point]) + 1, 0) : "";
        return o.Problem switch
        {
            TruingProblem.TooFew => Loc.T(BySpeeds ? "Downrange.TruingTwoSpeeds" : "Downrange.TruingOneDrop"),
            TruingProblem.BadPoint => Loc.F("Downrange.TruingRowBad", row),
            TruingProblem.SameRange => Loc.F("Downrange.TruingSameRange", row),
            TruingProblem.NotSlower => Loc.F("Downrange.TruingNotSlower", row),
            TruingProblem.InsideZero => Loc.F("Downrange.TruingInsideZero", row),
            TruingProblem.NotBelow => Loc.F("Downrange.TruingNotBelow", row),
            TruingProblem.NoShot => Loc.T("Downrange.NoMass"),
            _ => shot.Kind == DragKind.Shape
                ? Loc.F("Downrange.TruingNoScale", row, Format.Number(BcTruing.MinScale, 1), Format.Number(BcTruing.MaxScale, 1))
                : Loc.F("Downrange.TruingNoBc", row, Format.Number(BcTruing.MinBc, 2), Format.Number(BcTruing.MaxBc, 1)),
        };
    }

    /// <summary>Keeps the value found (worked out again from the rows as they are) with the load's downrange inputs, and
    /// flies it: one undo step. The load and the database are not changed.</summary>
    [RelayCommand]
    public void KeepTruing()
    {
        if (!CanEdit || CurrentLoad() == null) return;
        if (Find() is not { } found || DownrangeStore.Checked(found) is not { } t) return;
        string text = TruingText;
        if (Edit(r => { r.Trued = t; r.Drag = Trued; }))
        {
            TruingText = text;
            Say?.Invoke(Loc.F("Downrange.TruingKept", TruedValue(t.Drag, t.Value)));
        }
    }

    /// <summary>Removes the kept trued drag (one undo step); the sheet flies the load's drag again when Trued was chosen.</summary>
    [RelayCommand]
    public void RemoveTruing()
    {
        if (!CanEdit || CurrentLoad() == null || !HasTrued) return;
        if (!Commit()) return;
        if (Edit(r => { r.Trued = null; if (r.Drag == Trued) r.Drag = ""; }))
            Say?.Invoke(Loc.T("Downrange.TruingRemoved"));
    }
}
