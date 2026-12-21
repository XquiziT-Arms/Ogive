using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.GroupStats;

/// <summary>A sheet that can be read as a ladder: its title and its groups with hits.</summary>
public sealed record SheetChoice(string Sheet, string Title, int Groups)
{
    public override string ToString() => Title;
}

/// <summary>The charge a ladder's group was shot with, as typed in the user's charge unit; emptied, the charge a number in
/// the group's name gives (shown as the placeholder) is used.</summary>
public sealed partial class ChargeBox(string sheet, string group) : ObservableObject
{
    public string Sheet { get; } = sheet;
    public string Group { get; } = group;
    [ObservableProperty] string _label = "";
    [ObservableProperty] string _unit = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Bad))] string _text = "";
    [ObservableProperty] string _placeholder = "";
    internal string Stored { get; set; } = "";
    internal UnitDef? ChargeUnit { get; set; }
    bool _bad;
    public bool Bad { get => _bad || (Text != Stored && !Reads(out _)); set => SetProperty(ref _bad, value); }

    partial void OnTextChanged(string value) => _bad = false;

    /// <summary>Whether the typed text reads as a charge (kg; null when emptied).</summary>
    internal bool Reads(out double? kg)
    {
        kg = null;
        if (Text.Trim().Length == 0) return true;
        if (ChargeUnit == null || !Format.TryParseShown(Text, Loc.Culture, out double v)) return false;
        double b = ChargeUnit.ToBase(v);
        if (!GroupStatsStore.ChargeOk(b)) return false;
        kg = b;
        return true;
    }

    internal void Fill(string text, bool force)
    {
        if (force || Text == Stored || text != Stored) Text = text;
        Stored = text;
        OnPropertyChanged(nameof(Bad));
    }
}

/// <summary>One row of the ladder table, as shown.</summary>
public sealed record LadderLine(string Charge, string Shots, string Right, string Up, string Es, string MeanRadius, string Shift, string Spoken)
{
    public string[] Cells => [Charge, Shots, Right, Up, Es, MeanRadius, Shift];
    public override string ToString() => Spoken;
}

public sealed partial class GroupStatsViewModel
{
    public ObservableCollection<SheetChoice> Sheets { get; } = [];
    public ObservableCollection<ChargeBox> Charges { get; } = [];
    public ObservableCollection<LadderLine> LadderLines { get; } = [];

    [ObservableProperty] SheetChoice? _ladderSheet;
    [ObservableProperty] bool _hasLadder;
    [ObservableProperty] bool _hasSheets;
    [ObservableProperty] ImpactChartModel _ladderChart = ImpactChartModel.Empty;
    [ObservableProperty] IReadOnlyList<string> _ladderHeaders = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLadderNote))] string _ladderNote = "";
    [ObservableProperty] string _ladderSpread = "";
    /// <summary>The ladder shown (tests; null: none).</summary>
    public LadderRead? LadderResult { get; private set; }
    public bool HasLadderNote => LadderNote.Length > 0;

    UnitDef ChargeUnitDef => Format.ChargeUnit(_units);

    void RelabelLadder()
    {
        string cu = Format.Label(ChargeUnitDef);
        LadderHeaders =
        [
            Loc.F("GroupStats.ColCharge", cu), Loc.T("GroupStats.ColShots"), Loc.T("GroupStats.ColRight"), Loc.T("GroupStats.ColUp"),
            Loc.T("GroupStats.ColEs"), Loc.T("GroupStats.ColMr"), Loc.T("GroupStats.ColShift"),
        ];
    }

    /// <summary>The sheets with groups, the chosen one (kept, else the one with the most groups) and its groups' charge boxes.</summary>
    void FillLadder(LoadSession? s, LoadGroupStats r, bool force)
    {
        Sheets.Clear();
        foreach (var g in Groups.GroupBy(g => g.Sheet))
            Sheets.Add(new SheetChoice(g.Key, Loc.F("GroupStats.SheetTitle", NameOf(g.Key), g.Count()), g.Count()));
        HasSheets = Sheets.Count > 0;
        LadderSheet = Sheets.FirstOrDefault(c => c.Sheet == r.LadderSheet)
            ?? Sheets.OrderByDescending(c => c.Groups).FirstOrDefault();
        var keep = Charges.ToDictionary(b => (b.Sheet, b.Group));
        Charges.Clear();
        if (LadderSheet is not { } sheet || s == null) return;
        var unit = ChargeUnitDef;
        double loadKg = LoadCharge(s);
        foreach (var g in Groups.Where(g => g.Sheet == sheet.Sheet))
        {
            var box = keep.TryGetValue((g.Sheet, g.Group), out var old) ? old : new ChargeBox(g.Sheet, g.Group);
            box.ChargeUnit = unit;
            box.Label = NameOf(g.Group);
            box.Unit = Format.Label(unit);
            box.Placeholder = GroupLadder.ChargeFromName(g.Group, loadKg, UnitRows.Shows(_units, UnitRows.Weight)) is { } guess ? Format.Charge(guess, _units) : "";
            box.Fill(GroupStatsStore.ChargeOf(r, g.Sheet, g.Group) is { } kg ? Format.Editable(Format.Charge(kg, _units)) : "", force);
            Charges.Add(box);
        }
    }

    /// <summary>The load's charge (kg; 0 when it has none), to tell a charge in a group's name from other numbers.</summary>
    static double LoadCharge(LoadSession s)
    {
        try { double kg = LoadEdit.GetBase(s.Doc, Fields.Charge); return double.IsFinite(kg) && kg > 0 ? kg : 0; }
        catch (Exception e) when (e is FormatException or InvalidOperationException) { return 0; }
    }

    partial void OnLadderSheetChanged(SheetChoice? value)
    {
        if (_quiet || !IsOpen || value == null) return;
        Commit();
        Edit(r => r.LadderSheet = value.Sheet);
    }

    /// <summary>The steps of the ladder: each group of the sheet with the charge kept for it, else its name's, else none.</summary>
    internal IReadOnlyList<GroupStep> Steps()
    {
        var r = Shown;
        double loadKg = CurrentLoad() is { } s ? LoadCharge(s) : 0;
        return LadderSheet is not { } sheet ? [] : Groups.Where(g => g.Sheet == sheet.Sheet).Select(g => new GroupStep(
            GroupStatsStore.ChargeOf(r, g.Sheet, g.Group) ?? GroupLadder.ChargeFromName(g.Group, loadKg, UnitRows.Shows(_units, UnitRows.Weight)) ?? 0, g.Shots)).ToList();
    }

    /// <summary>A position in the read's unit, as the chart draws it: inches when the sheet is imperial.</summary>
    double Plot(double v, GroupUnit u) => u == GroupUnit.Mm && Imperial ? v / 25.4 : v;

    string PlotUnit(GroupUnit u) => u switch
    {
        GroupUnit.Mm => Imperial ? "in" : "mm",
        GroupUnit.Mil => "MIL",
        _ => "px",
    };

    void ShowLadderRead()
    {
        LadderLines.Clear();
        LadderResult = null;
        LadderChart = ImpactChartModel.Empty;
        LadderSpread = "";
        var steps = Steps();
        var read = steps.Count >= 2 ? GroupLadder.Of(steps) : null;
        HasLadder = read != null && read.Rows.Count >= 2;
        if (!HasLadder || read == null)
        {
            LadderNote = HasGroups ? Loc.T("GroupStats.LadderNeeds") : "";
            return;
        }
        LadderResult = read;
        var u = read.Unit;
        double d = read.DistanceM;
        string Signed(double v) => Format.Signed(Len(v, u, d, false));
        string WithHalf(double v, double? half) => Signed(v) + (half is { } h ? " ± " + Len(h, u, d, false) : "");
        var points = new List<ImpactPoint>();
        foreach (var row in read.Rows)
        {
            string charge = row.ChargeKg > 0 ? Format.Charge(row.ChargeKg, _units) : NameOf(row.Group);
            string right = WithHalf(row.Right, row.RightHalf), up = WithHalf(row.Up, row.UpHalf);
            string es = Len(row.Es, u, d, false), mr = Len(row.MeanRadius, u, d, false);
            string shift = row.Shift is { } sh ? Signed(sh) : "–";
            LadderLines.Add(new LadderLine(charge, row.Shots.ToString(Loc.Culture), right, up, es, mr, shift,
                Loc.F("GroupStats.LadderSpoken", charge, row.Shots, right, up, es, mr, shift)));
            points.Add(new ImpactPoint(charge, row.ChargeKg > 0 ? ChargeUnitDef.FromBase(row.ChargeKg) : double.NaN,
                Plot(row.Right, u), Plot(row.Up, u), row.RightHalf is { } rh ? Plot(rh, u) : null, row.UpHalf is { } uh ? Plot(uh, u) : null));
        }
        LadderChart = new ImpactChartModel(points, PlotUnit(u), Format.Label(ChargeUnitDef))
        {
            TargetName = Loc.T("GroupStats.ChartTarget"),
            UpName = Loc.T("GroupStats.ChartUp"),
            RightName = Loc.T("GroupStats.ChartRight"),
            ChargeName = Loc.T("GroupStats.ChartCharge"),
            Spoken = Loc.F("GroupStats.ChartSpoken", read.Rows.Count),
        };
        // The chronograph's flat stretches from the load's measured sheet, shaded behind the charge plot
        var bands = CurrentLoad() is { } fs ? FlatSpotStats.StretchesFor(fs) : [];
        if (bands.Count > 0)
            LadderChart = LadderChart with
            {
                Bands = bands.Select(b => (ChargeUnitDef.FromBase(b.FromKg), ChargeUnitDef.FromBase(b.ToKg))).ToList(),
                BandName = Loc.T("FlatSpots.LadderBand"),
                Spoken = LadderChart.Spoken + " " + Loc.F("FlatSpots.LadderBandSpoken", bands.Count),
            };
        var notes = new List<string> { Loc.T(read.FromPoa ? "GroupStats.FromPoa" : "GroupStats.FromCentres") };
        if (u == GroupUnit.Mil) notes.Add(Loc.T("GroupStats.InMil"));
        if (u == GroupUnit.Px) notes.Add(Loc.T("GroupStats.InPx"));
        if (read.LeftOut > 0) notes.Add(Loc.F("GroupStats.LeftOut", read.LeftOut));
        if (read.Rows.Any(x => !(x.ChargeKg > 0))) notes.Add(Loc.T("GroupStats.NoCharge"));
        if (bands.Count > 0) notes.Add(Loc.T("FlatSpots.LadderNote"));
        LadderNote = string.Join(" ", notes);
        LadderSpread = read.SdX is { } sx && read.SdY is { } sy
            ? Loc.F("GroupStats.LadderPooled", Len(sx, u, d, false), Len(sy, u, d, false), read.Df)
            : Loc.T("GroupStats.LadderNoPooled");
    }
}
