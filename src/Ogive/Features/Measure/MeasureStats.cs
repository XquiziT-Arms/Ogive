using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;

namespace Ogive.Features.Measure;

/// <summary>A measured charge in the "Spread and trend" table, as text in the user's units: n, the mean ± its standard
/// error and the SD's 90 % interval. Few: under 5 shots.</summary>
public sealed record StatsRow(string Charge, string Shots, string AvgSe, string SdRange, bool Few)
{
    /// <summary>The row in words, for a screen reader.</summary>
    public string Spoken { get; init; } = "";
    public override string ToString() => Spoken;
}

/// <summary>"Spread and trend" on the Measured page: how sure each charge's numbers are (<see cref="ShotStats.Of"/>) and
/// the sheet's ladder read for a trend (<see cref="ShotStats.TrendOf"/>). Records and uncertainty only: nothing here names
/// a charge to load. The numbers GMP shows (n, mean, SD, ES) are GMP's, shown as the table above shows them.</summary>
public sealed partial class MeasureStats : ObservableObject
{
    UnitSet _units = UnitSet.Imperial;

    public ObservableCollection<StatsRow> Rows { get; } = [];

    [ObservableProperty] bool _hasRows;
    [ObservableProperty] SpreadChartModel _chart = SpreadChartModel.Empty;
    [ObservableProperty] string _fewNote = "";
    [ObservableProperty] string _esNote = "";
    [ObservableProperty] string _trendText = "";
    [ObservableProperty] string _verdict = "";
    [ObservableProperty] string _leftOut = "";
    [ObservableProperty] bool _isFlat;
    /// <summary>The trend as a result: one of <see cref="TrendVerdict"/> (tests).</summary>
    public TrendVerdict Outcome { get; private set; } = TrendVerdict.TooFew;

    UnitDef VelocityUnit => _units.Result(Quantity.Velocity);
    UnitDef ChargeUnit => Format.ChargeUnit(_units);
    string Speed(double ms) => Format.In(ms, VelocityUnit, 1);
    public string SeLegend => Loc.F("Measure.Stats.SeLegend", Format.Label(VelocityUnit));

    /// <summary>Reads the sheet's charges again, in <paramref name="units"/>.</summary>
    public void Show(IReadOnlyList<Charge> charges, UnitSet units)
    {
        _units = units;
        OnPropertyChanged(nameof(SeLegend));
        Rows.Clear();
        string vu = Format.Label(VelocityUnit), cu = Format.Label(ChargeUnit);
        var points = new List<SpreadPoint>();
        var spreads = new List<ChargeSpread>();
        for (int i = 0; i < charges.Count; i++)
        {
            var c = charges[i];
            var s = ShotStats.Of(c);
            if (s.MeanMs is not { } mean) continue;   // no shot that counts: nothing to say
            spreads.Add(s);
            string charge = c.MassKg > 0 ? Format.Charge(c.MassKg, _units) : Measurements.ChargeName(c, i);
            string avg = Speed(mean) + (s.SeMs is { } se ? " ± " + Speed(se) : "");
            string range = s.SdLowMs is { } lo && s.SdHighMs is { } hi ? Speed(lo) + " – " + Speed(hi) : "–";
            Rows.Add(new(charge, s.Shots.ToString(Loc.Culture), avg, range, s.Few)
            {
                Spoken = Loc.F("Measure.Stats.RowSpoken", c.MassKg > 0 ? charge + " " + cu : charge, s.Shots.ToString(Loc.Culture),
                    avg + " " + vu, range == "–" ? "–" : range + " " + vu),
            });
            if (c.MassKg > 0)
                points.Add(new(ChargeUnit.FromBase(c.MassKg), VelocityUnit.FromBase(mean), s.SeMs is { } e ? VelocityUnit.FromBase(e) : null,
                    s.Shots, s.Shots >= 2));
        }
        HasRows = Rows.Count > 0;

        int few = spreads.Count(x => x.Few);
        FewNote = few == 0 ? "" : Loc.F("Measure.Stats.FewCharges", few, spreads.Count);
        var sizes = spreads.Where(x => x.Shots >= 2).Select(x => x.Shots).Distinct().ToList();
        EsNote = sizes.Count > 1 ? Loc.F("Measure.Stats.EsMixed", sizes.Min(), sizes.Max())
            : sizes.Count == 1 ? Loc.T("Measure.Stats.EsSame") : "";

        var trend = ShotStats.TrendOf(charges);
        Outcome = trend.Verdict;
        IsFlat = trend.Verdict == TrendVerdict.FlatSpot;
        // the ladder's slope in the units shown: velocity per one unit of charge
        double PerUnit(double msPerKg) => VelocityUnit.FromBase(msPerKg) / ChargeUnit.FromBase(1);
        string Slope(double msPerKg) => Format.Signed(Format.Number(PerUnit(msPerKg), 1));
        TrendText = trend is { Slope: { } b, SlopeLow: { } blo, SlopeHigh: { } bhi }
            ? Loc.F("Measure.Stats.Trend", Slope(b), vu, cu, Slope(blo), Slope(bhi)) : "";
        Verdict = trend.Verdict switch
        {
            TrendVerdict.FlatSpot => string.Join("\n", trend.Flats.Select(f =>
                Loc.F("Measure.Stats.FlatSpot", Format.Charge(f.FromKg, _units), Format.Charge(f.ToKg, _units), cu))),
            TrendVerdict.NoFlatSpot => Loc.T("Measure.Stats.NoFlatSpot"),
            TrendVerdict.NotRising => Loc.T("Measure.Stats.NotRising"),
            _ => Loc.T("Measure.Stats.TooFew"),
        };
        LeftOut = trend.LeftOut > 0 ? Loc.F("Measure.Stats.LeftOut", trend.LeftOut) : "";

        Chart = points.Count == 0 ? SpreadChartModel.Empty : new(points, cu, vu)
        {
            Flats = trend.Flats.Select(f => (ChargeUnit.FromBase(f.FromKg), ChargeUnit.FromBase(f.ToKg))).ToList(),
            AxisName = Loc.T("Ladder.Charge"),
            FlatName = Loc.T("Measure.Stats.Flat"),
            ShotsLabel = n => Loc.F("Measure.Stats.ShotsN", n),
        };
    }
}
