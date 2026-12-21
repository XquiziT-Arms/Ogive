using Grt.Core;
using Grt.Core.Import;
using Ogive.Core;
using Ogive.Features.Measure;
using Xunit;

namespace Ogive.Tests;

/// <summary>How sure the measured numbers are. The shown n, mean, SD and ES are GMP's
/// (<see cref="ChargeStats"/>), byte for byte; the SD interval, the standard error and the flat-spot rule are Ogive's own
/// (GMP has none), checked against textbook tables and examples worked by hand.</summary>
[Collection("Language")]
public sealed class Round13StatsTests
{
    // ── distributions against textbook tables (lower-tail quantiles, 3 to 4 significant figures as printed) ──

    public static TheoryData<double, int, double> ChiSquareTable => new()
    {
        { 0.05, 1, 0.003932 }, { 0.95, 1, 3.841 }, { 0.05, 4, 0.711 }, { 0.95, 4, 9.488 }, { 0.05, 9, 3.325 },
        { 0.95, 9, 16.919 }, { 0.05, 19, 10.117 }, { 0.95, 19, 30.144 }, { 0.025, 10, 3.247 }, { 0.975, 10, 20.483 },
    };

    [Theory, MemberData(nameof(ChiSquareTable))]
    public void Chi_square_quantiles_match_the_printed_table(double p, int k, double table)
    {
        double q = ShotStats.ChiSquareQuantile(p, k);
        Assert.True(Math.Abs(q - table) <= 0.0006 * Math.Max(1, table), $"χ²({p}; {k}) = {q}, table {table}");
        Assert.Equal(p, ShotStats.ChiSquareCdf(q, k), 9);
    }

    public static TheoryData<double, int, double> TTable => new()
    {
        { 0.95, 1, 6.314 }, { 0.95, 6, 1.943 }, { 0.975, 6, 2.447 }, { 0.95, 8, 1.860 }, { 0.975, 10, 2.228 }, { 0.95, 30, 1.697 },
    };

    [Theory, MemberData(nameof(TTable))]
    public void Student_t_quantiles_match_the_printed_table(double p, int df, double table)
    {
        Assert.Equal(table, ShotStats.StudentTQuantile(p, df), 3);
        Assert.Equal(-ShotStats.StudentTQuantile(p, df), ShotStats.StudentTQuantile(1 - p, df), 12);
    }

    [Fact]
    public void Gamma_and_the_cdfs_hit_known_values()
    {
        Assert.Equal(Math.Log(24), ShotStats.LogGamma(5), 12);                       // Γ(5) = 4!
        Assert.Equal(0.5 * Math.Log(Math.PI), ShotStats.LogGamma(0.5), 12);           // Γ(½) = √π
        Assert.Equal(1 - Math.Exp(-1), ShotStats.ChiSquareCdf(2, 2), 12);             // χ²₂ is exponential, mean 2
        Assert.Equal(0.75, ShotStats.StudentTCdf(1, 1), 12);                          // t₁ is Cauchy: ½ + atan(1)/π
        Assert.Equal(0.5, ShotStats.StudentTCdf(0, 7), 12);
    }

    // ── the SD's 90 % interval ──

    [Fact]
    public void The_SD_interval_is_the_chi_square_one_worked_by_hand()
    {
        // n = 10, s = 10: 10·√(9/16.919) … 10·√(9/3.325)
        var (lo, hi) = ShotStats.SdInterval(10, 10);
        Assert.Equal(7.293, lo!.Value, 2);
        Assert.Equal(16.452, hi!.Value, 2);
        // n = 5, s = 12: 12·√(4/9.488) … 12·√(4/0.711)
        (lo, hi) = ShotStats.SdInterval(12, 5);
        Assert.Equal(7.792, lo!.Value, 2);
        Assert.Equal(28.468, hi!.Value, 2);
        // under 2 shots there is no SD and so no interval
        Assert.Equal((null, null), ShotStats.SdInterval(5, 1));
        // the interval always holds the SD, and narrows as shots are added
        for (int n = 2; n < 40; n++)
        {
            var (a, b) = ShotStats.SdInterval(1, n);
            var (a2, b2) = ShotStats.SdInterval(1, n + 1);
            Assert.True(a < 1 && b > 1 && b2 - a2 < b - a, $"n {n}");
        }
    }

    // ── GMP's numbers stay GMP's ──

    static Charge Of(double kg, params double[] ms) => new("", kg, "", false, ms.Select(v => new Shot("", v, 0, "")).ToList());

    [Fact]
    public void GMPs_own_ChargeStats_example_reads_the_same_here()
    {
        // GMP's ChargeStatsTests: 2650.3, 2647.3, 2655.2 fps → avg 2650.9, SD 4.0, ES 7.9 (fps, one decimal)
        var c = Of(0.003, 2650.3 * 0.3048, 2647.3 * 0.3048, 2655.2 * 0.3048);
        var s = ShotStats.Of(c);
        var g = ChargeStats.For(c, null)!.Velocity;
        Assert.Equal(g.Avg, s.MeanMs);
        Assert.Equal(g.Sd, s.SdMs);
        Assert.Equal(g.Es, s.EsMs);
        var fps = UnitSet.Imperial.Result(Quantity.Velocity);
        Assert.Equal("2,650.9", Format.In(s.MeanMs!.Value, fps, 1).Replace(" ", ",").Replace(" ", ","));
        Assert.Equal(4.0, Math.Round(fps.FromBase(s.SdMs!.Value), 1));
        Assert.Equal(7.9, Math.Round(fps.FromBase(s.EsMs!.Value), 1));
        Assert.Equal(s.SdMs!.Value / Math.Sqrt(3), s.SeMs!.Value, 12);
        Assert.True(s.Few);
    }

    [Fact]
    public void On_every_GMP_example_load_the_shown_numbers_are_GMPs_exactly()
    {
        int seen = 0;
        foreach (var file in Directory.GetFiles(GmpLoads.Folder, "*.grtload").Order(StringComparer.Ordinal))
            foreach (var c in Measurements.Sheets(GrtLoadFile.Open(file)).SelectMany(t => t.Charges))
            {
                var s = ShotStats.Of(c);
                var g = ChargeStats.For(c, null);
                var v = ShotStats.Velocities(c);
                Assert.Equal(v.Count, s.Shots);
                if (s.Shots == 0) { Assert.Null(s.MeanMs); continue; }
                seen++;
                Assert.Equal(g!.Velocity.Avg, s.MeanMs);
                Assert.Equal(s.Shots > 1 ? g.Velocity.Sd : null, s.SdMs);
                Assert.Equal(s.Shots > 1 ? g.Velocity.Es : null, s.EsMs);
                Assert.Equal(g.Velocity.Max - g.Velocity.Min, v.Max() - v.Min());
            }
        Assert.True(seen > 0, "GMP's example loads carry measured charges");
    }

    // ── the trend: examples worked by hand ──

    static TrendCharge T(double c, int n, double mean, double ss) => new(c, n, mean, ss);

    [Fact]
    public void Example_A_a_straight_ladder_has_no_flat_spot()
    {
        var t = ShotStats.Read([T(1, 3, 100, 2), T(2, 3, 110, 2), T(3, 3, 120, 2)]);
        Assert.Equal(6, t.Df);
        Assert.Equal(1, t.PooledSdMs!.Value, 12);
        Assert.Equal(10, t.Slope!.Value, 12);
        Assert.Equal(10 - 1.943 / Math.Sqrt(6), t.SlopeLow!.Value, 3);       // t(0.95; 6) = 1.943
        Assert.Equal(10 + 1.943 / Math.Sqrt(6), t.SlopeHigh!.Value, 3);
        double half = 2.447 * Math.Sqrt(2.0 / 3);                              // Bonferroni over 2 steps: t(0.975; 6)
        Assert.All(t.Steps, st => Assert.Equal(half, st.High - st.Slope, 3));
        Assert.Equal(TrendVerdict.NoFlatSpot, t.Verdict);
        Assert.Empty(t.Flats);
    }

    [Fact]
    public void Example_B_ten_shot_strings_show_a_flat_spot_between_the_middle_charges()
    {
        var t = ShotStats.Read([T(1, 10, 100, 9), T(2, 10, 110, 9), T(3, 10, 110.5, 9), T(4, 10, 121, 9)]);
        Assert.Equal(36, t.Df);
        Assert.Equal(1, t.PooledSdMs!.Value, 12);
        Assert.Equal(6.35, t.Slope!.Value, 12);                                // Σn(c−c̄)(x̄−v̄)/Σn(c−c̄)² = 317.5/50
        Assert.True(t.SlopeLow > 0);
        var mid = t.Steps[1];
        Assert.Equal(0.5, mid.Slope, 12);
        double half = ShotStats.StudentTQuantile(1 - 0.10 / 6, 36) * Math.Sqrt(0.2);
        Assert.Equal(half, mid.High - mid.Slope, 12);
        Assert.InRange(half, 0.97, 1.0);
        Assert.True(mid.Flat);
        Assert.False(t.Steps[0].Flat);
        Assert.False(t.Steps[2].Flat);
        Assert.Equal(TrendVerdict.FlatSpot, t.Verdict);
        Assert.Equal([(2.0, 3.0)], t.Flats);
    }

    [Fact]
    public void Example_C_a_step_the_shots_cannot_tell_from_the_ladder_is_not_a_flat_spot()
    {
        // 3 shots, SD 10: every step's interval holds zero, but each also reaches above the ladder's slope (9.2), so the
        // shots cannot tell these steps from the ladder itself: no flat spot
        var t = ShotStats.Read([T(1, 3, 100, 200), T(2, 3, 110, 200), T(3, 3, 112, 200), T(4, 3, 130, 200)]);
        Assert.Equal(9.2, t.Slope!.Value, 12);
        Assert.True(t.SlopeLow > 0);
        Assert.All(t.Steps, st => Assert.True(st.Low < 0 && st.High > t.Slope));
        Assert.Equal(TrendVerdict.NoFlatSpot, t.Verdict);
    }

    [Fact]
    public void Example_D_a_ladder_that_does_not_clearly_rise_marks_nothing()
    {
        var t = ShotStats.Read([T(1, 3, 100, 50), T(2, 3, 101, 50), T(3, 3, 99, 50)]);
        Assert.Equal(-0.5, t.Slope!.Value, 12);
        Assert.Equal(TrendVerdict.NotRising, t.Verdict);
        Assert.All(t.Steps, st => Assert.False(st.Flat));
    }

    [Fact]
    public void Two_charges_are_too_few_and_single_shots_and_massless_charges_are_left_out()
    {
        Assert.Equal(TrendVerdict.TooFew, ShotStats.Read([T(1, 5, 100, 4), T(2, 5, 110, 4)]).Verdict);
        var t = ShotStats.TrendOf([Of(0.002, 800, 802), Of(0.0021, 820, 822), Of(0.0022, 841), Of(0, 850, 852), Of(0.0023)]);
        Assert.Equal(2, t.LeftOut);                       // one shot; no mass (the empty charge is not counted)
        Assert.Equal(TrendVerdict.TooFew, t.Verdict);
        // charges of one mass are pooled into one
        t = ShotStats.TrendOf([Of(0.002, 800, 802), Of(0.002, 804, 806), Of(0.0021, 820, 822), Of(0.0022, 840, 842)]);
        Assert.Equal(3, t.Charges.Count);
        Assert.Equal(4, t.Charges[0].Shots);
        Assert.Equal(803, t.Charges[0].MeanMs, 12);
        Assert.Equal(20, t.Charges[0].SumSquares, 9);     // (−3)² + (−1)² + 1² + 3²
    }

    // ── the page ──

    static (MeasureViewModel Page, LoadSession S, long Id) Page(UnitSet units)
    {
        var s = new LoadSession(GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])), live: false);
        var page = new MeasureViewModel { Post = a => a() };
        page.Attach(s, units);
        page.Shown = true;
        var before = Measurements.Sheets(s.Doc).Select(t => t.Id).ToHashSet();
        page.NewSheetCommand.Execute(null);
        long id = Measurements.Sheets(s.Doc).Single(t => !before.Contains(t.Id)).Id;
        return (page, s, id);
    }

    static void Charge(LoadSession s, long id, int c, double kg, params double[] ms)
    {
        if (c > 0) Measurements.AddCharge(s.Doc, id);
        Measurements.SetChargeMass(s.Doc, id, c, kg);
        Measurements.AddShots(s.Doc, id, c, ms.Select(v => (v, (double?)null)).ToList());
    }

    [Fact]
    public void The_page_shows_the_SD_interval_the_warning_under_5_shots_and_the_ES_note()
    {
        Loc.Use("en");
        var (page, s, id) = Page(UnitSet.Metric);
        Charge(s, id, 0, 0.0020, 800, 803, 806);
        Charge(s, id, 1, 0.0021, 820, 821, 822, 824, 819, 823);
        Charge(s, id, 2, 0.0022, 840, 842, 838, 841, 839, 843);
        page.Refresh();
        page.Selected = 0;
        var spread = ShotStats.Of(Measurements.Sheets(s.Doc).Single(t => t.Id == id).Charges[0]);
        var ms = UnitSet.Metric.Result(Quantity.Velocity);
        Assert.Equal(Loc.F("Measure.Stats.SdInterval", Format.In(spread.SdLowMs!.Value, ms, 1), Format.In(spread.SdHighMs!.Value, ms, 1), Format.Label(ms)),
            page.SdRangeText);
        Assert.Contains("(3)", page.FewText);
        // the card's AVG / SD / ES stay GMP's numbers, rounded as GMP rounds them
        Assert.Equal(Format.In(spread.MeanMs!.Value, ms, 1), page.AvgText);
        page.Selected = 1;
        Assert.Equal("", page.FewText);

        var st = page.Stats;
        Assert.Equal(3, st.Rows.Count);
        Assert.True(st.Rows[0].Few);
        Assert.False(st.Rows[1].Few);
        Assert.Equal(Loc.F("Measure.Stats.EsMixed", 3, 6), st.EsNote);
        Assert.Equal(Loc.F("Measure.Stats.FewCharges", 1, 3), st.FewNote);
        Assert.StartsWith(Format.In(spread.MeanMs!.Value, ms, 1) + " ± ", st.Rows[0].AvgSe);
        Assert.Equal(3, st.Chart.Points.Count);
        Assert.NotEqual(TrendVerdict.TooFew, st.Outcome);
        Assert.NotEqual("", st.TrendText);
        Assert.NotEqual("", st.Verdict);

        // the lower card switches between Chrono vs Sim and the statistics
        Assert.False(page.ShowStats);
        page.ShowStatsViewCommand.Execute(null);
        Assert.True(page.ShowStats);
        page.ShowChronoViewCommand.Execute(null);
        Assert.False(page.ShowStats);
    }

    [Fact]
    public void Strings_of_one_size_get_the_plain_ES_note_and_too_few_charges_say_so()
    {
        Loc.Use("en");
        var (page, s, id) = Page(UnitSet.Imperial);
        Charge(s, id, 0, 0.0020, 800, 803, 806, 801, 805);
        Charge(s, id, 1, 0.0021, 820, 821, 822, 824, 819);
        page.Refresh();
        Assert.Equal(Loc.T("Measure.Stats.EsSame"), page.Stats.EsNote);
        Assert.Equal("", page.Stats.FewNote);
        Assert.Equal(TrendVerdict.TooFew, page.Stats.Outcome);
        Assert.Equal(Loc.T("Measure.Stats.TooFew"), page.Stats.Verdict);
        Assert.Equal("", page.Stats.TrendText);
    }

    [Fact]
    public void A_flat_spot_on_the_page_is_named_by_its_charges_and_shaded_on_the_chart()
    {
        Loc.Use("en");
        var (page, s, id) = Page(UnitSet.Metric);
        double[] Ten(double mean) => Enumerable.Range(0, 10).Select(i => mean + (i % 2 == 0 ? -1 : 1)).ToArray();
        Charge(s, id, 0, 0.0020, Ten(800));
        Charge(s, id, 1, 0.0021, Ten(820));
        Charge(s, id, 2, 0.0022, Ten(821));
        Charge(s, id, 3, 0.0023, Ten(842));
        page.Refresh();
        var st = page.Stats;
        Assert.Equal(TrendVerdict.FlatSpot, st.Outcome);
        Assert.True(st.IsFlat);
        Assert.Equal(Loc.F("Measure.Stats.FlatSpot", Format.Charge(0.0021, UnitSet.Metric), Format.Charge(0.0022, UnitSet.Metric),
            Format.Label(Format.ChargeUnit(UnitSet.Metric))), st.Verdict);
        var flat = Assert.Single(st.Chart.Flats);
        var cu = Format.ChargeUnit(UnitSet.Metric);
        Assert.Equal(cu.FromBase(0.0021), flat.From, 9);
        Assert.Equal(cu.FromBase(0.0022), flat.To, 9);
    }

    [Fact]
    public void Statistics_text_is_records_only_never_advice()
    {
        // the brief: records and uncertainty only. No text of the statistics tells the user what to load or pick.
        string[] advice = ["should", "recommend", "best", "choose", "pick", "use this", "load this", "accurate", "node"];
        foreach (var (key, text) in Loc.Texts("en").Where(kv => kv.Key.StartsWith("Measure.Stats.", StringComparison.Ordinal)))
            foreach (var word in advice)
                Assert.False(text.Contains(word, StringComparison.OrdinalIgnoreCase), $"{key}: \"{word}\"");
    }

    /// <summary><see cref="ShotStats.Velocities"/> is a copy of GMP's private one (GMP's is private),
    /// pinned here against what GMP's own <see cref="ChargeStats.For"/> computes from it: skipped shots, shots with a
    /// pressure only, a zero velocity and a menu column some shots lack all fall out the same way.</summary>
    [Fact]
    public void The_velocities_that_count_are_the_ones_GMPs_charge_stats_use()
    {
        Charge plain = new("", 0.003, "", false,
        [
            new Shot("1", 800, 3000, ""), new Shot("2", 805, 0, ""), new Shot("3", 0, 3100, ""),   // pressure only
            new Shot("4", 900, 2900, "", Excluded: true), new Shot("5", 798, 0, ""), new Shot("6", -1, 0, ""),
        ]);
        Charge menu = plain with
        {
            Menu = ["V0", "V50"], MenuValue = "V50",
            Shots = [.. plain.Shots.Select((s, i) => i is not (1 or 5) ? s with { Values = new Dictionary<string, double> { ["V50"] = s.VelocityMs - 20 } } : s)],
        };
        foreach (var c in new[] { plain, menu })
        {
            var mine = ShotStats.Velocities(c);
            var gmp = ChargeStats.For(c, null)!.Velocity;
            Assert.True(mine.Count >= 2);
            Assert.Equal(gmp.Avg, mine.Average(), 9);
            Assert.Equal(gmp.Min, mine.Min(), 9);
            Assert.Equal(gmp.Max, mine.Max(), 9);
            Assert.Equal(gmp.Sd!.Value, Math.Sqrt(mine.Sum(x => (x - mine.Average()) * (x - mine.Average())) / (mine.Count - 1)), 9);
        }
        Assert.Equal([800, 805, 798], ShotStats.Velocities(plain));
        Assert.Equal([780, 778], ShotStats.Velocities(menu));   // shot 2 has no V50 value, shot 3's is below zero
    }
}
