using System.Text.Json;
using System.Text.RegularExpressions;
using Grt.Core;
using Grt.Core.Import;
using Grt.Engine;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.FlatSpots;
using Ogive.Features.GroupStats;
using Xunit;

namespace Ogive.Tests;

/// <summary>The Flat spots sheet. The model's velocities are GMP's own (its ladder step,
/// <c>LadderDriver.RunAt</c>, the run its Chrono vs Sim makes), to the last digit; the sheet reads a measured sheet, says
/// plainly when the shots are too few, and its stretches show on the ladder target view. Ladders here are MADE UP.</summary>
[Collection("Language")]
public sealed class Round71FlatTests
{
    const double Grain = 64.79891e-6;

    static readonly double[] Eight = [-4, -2, -1, 0, 0, 1, 2, 4];
    static readonly double[] Means = [800, 815, 830, 831, 832, 847];

    static int _copies;

    static LoadSession OpenCopy()
    {
        string path = Path.Combine(TestHome.NewFolder("flatspots-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        return LoadSession.Open(path);
    }

    /// <summary>A measured sheet of six charges around the load's own, 0.4 gr apart, eight shots each, with the means given
    /// (a flat stretch over the middle three by default). Returns the sheet's ID.</summary>
    static long AddLadder(LoadSession s, string title = "W71 ladder", double[]? means = null, double[]? offsets = null)
    {
        double loadKg = LoadEdit.GetBase(s.Doc, Fields.Charge);
        Assert.True(loadKg > 0);
        long id = Measurements.NewSheet(s.Doc, title);
        var m = means ?? Means;
        for (int i = 0; i < m.Length; i++)
        {
            int c = Measurements.AddCharge(s.Doc, id);
            Assert.True(Measurements.SetChargeMass(s.Doc, id, c, loadKg + (i - 2) * 0.4 * Grain));
            Assert.True(Measurements.AddShots(s.Doc, id, c, (offsets ?? Eight).Select(o => (m[i] + o, (double?)null)).ToList()));
        }
        return id;
    }

    static FlatSpotsViewModel Sheet(LoadSession s, UnitSet? units = null)
    {
        Loc.Use("en");
        var vm = new FlatSpotsViewModel { CurrentLoad = () => s, RunWork = w => Task.FromResult(w()) };
        vm.Open(units ?? UnitSet.Metric);
        return vm;
    }

    // ── GMP first ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>GMP's example loads that carry measured charges Chrono vs Sim can use.</summary>
    static string FirstMeasured() => Directory.GetFiles(GmpLoads.Folder, "*.grtload").Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)
        .First(n => ChronoVsSim.Usable(LoadAppendix.Read(GrtLoadFile.Open(GmpLoads.Path_(n!))).OfType<MeasurementTab>().SelectMany(t => t.Charges)))!;

    [Fact]
    public void The_model_curve_and_its_charges_are_GMPs_runs_to_the_last_digit()
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(FirstMeasured()));
        var settings = new Settings();
        var gmp = ChronoVsSim.Compute(doc.Snapshot(), settings, LoadAppendix.Read(doc).OfType<MeasurementTab>().SelectMany(t => t.Charges), TestContext.Current.CancellationToken);
        var kg = gmp.Rows.Select(r => r.ChargeKg).Distinct().ToList();
        Assert.NotEmpty(kg);
        var model = FlatSpotStats.Model(doc.Snapshot(), settings, kg, ct: TestContext.Current.CancellationToken);

        // each measured charge: the velocity GMP's Chrono vs Sim shows for it
        Assert.Equal(kg.Count, model.AtCharges.Count);
        for (int i = 0; i < kg.Count; i++)
            Assert.Equal(gmp.Rows.First(r => r.ChargeKg == kg[i]).SimMs, model.AtCharges[i]);
        Assert.Equal(gmp.ModelLabel, model.Label);

        // each curve point: GMP's ladder step at that charge
        Assert.True(model.Curve.Count >= 2);
        foreach (var (c, v) in model.Curve)
            Assert.Equal(LadderDriver.RunAt(doc.Snapshot(), settings, c).MuzzleVelocity, v);
        Assert.True(model.Curve[0].ChargeKg < kg.Min() || kg.Count == 1);
        Assert.True(model.Curve[^1].ChargeKg > kg.Max());
        Assert.Equal(model.Curve.OrderBy(p => p.ChargeKg).ToList(), model.Curve);
    }

    [Fact]
    public void The_model_slope_of_a_stretch_is_least_squares_on_GMPs_velocities()
    {
        using var s = OpenCopy();
        AddLadder(s);
        var read = FlatSpotStats.Of(FlatSpotStats.SheetFor(s)!.Charges);
        var kg = read.Charges.Select(c => c.ChargeKg).ToList();
        var model = FlatSpotStats.Model(s.Doc.Snapshot(), s.Settings, kg, ct: TestContext.Current.CancellationToken);
        var w = read.Stretches.Single();
        var v = Enumerable.Range(w.From, w.To - w.From + 1).Select(i => (Kg: kg[i], N: read.Charges[i].Shots, V: LadderDriver.RunAt(s.Doc.Snapshot(), s.Settings, kg[i]).MuzzleVelocity)).ToList();
        double n = v.Sum(x => x.N), cBar = v.Sum(x => x.N * x.Kg) / n, vBar = v.Sum(x => x.N * x.V) / n;
        double slope = v.Sum(x => x.N * (x.Kg - cBar) * (x.V - vBar)) / v.Sum(x => x.N * (x.Kg - cBar) * (x.Kg - cBar));
        Assert.Equal(slope, FlatSpotStats.ModelSlope(read, model, w)!.Value, 6);
        Assert.Null(FlatSpotStats.ModelSlope(read, FlatModel.None, w));
    }

    // ── the sheet ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_sheet_reads_the_measured_ladder_and_marks_the_flat_stretch()
    {
        using var s = OpenCopy();
        AddLadder(s);
        AddLadder(s, "W71 thin", offsets: [-5, 5]);
        var vm = Sheet(s);
        await vm.Computing;
        Assert.True(vm.HasSheets);
        Assert.Equal(2, vm.Sheets.Count);
        Assert.Equal(Loc.F("FlatSpots.SheetTitle", "W71 ladder", 6), vm.Selected!.Title);   // the first of the two with the most charges
        Assert.True(vm.HasRead);
        Assert.True(vm.Found);
        Assert.False(vm.Thin);
        Assert.Equal(Loc.F("FlatSpots.Found", 1), vm.Verdict);
        Assert.Single(vm.StretchLines);
        Assert.Equal(6, vm.ChargeLines.Count);
        Assert.Equal(5, vm.StepLines.Count);
        Assert.Equal([false, false, true, true, false], vm.StepLines.Select(l => l.Told));
        Assert.All(vm.ChargeLines, l => Assert.NotEqual("–", l.Model));                   // GMP's engine ran for every charge
        Assert.All(vm.ChargeLines, l => Assert.Equal(5, l.Cells.Length));
        Assert.Equal(Loc.T("FlatSpots.ModelNote"), vm.ModelLine);
        Assert.False(vm.Running);
        Assert.Equal(6, vm.Chart.Points.Count);
        Assert.Single(vm.Chart.Stretches);
        Assert.NotEmpty(vm.Chart.Curve);
        Assert.Equal(Loc.F("FlatSpots.ChartSpoken", 6, 1), vm.Chart.Spoken);
        Assert.Equal("", vm.Notes);
        Assert.Contains(Loc.F("FlatSpots.Windows", 15), vm.SpreadLine);
        Assert.False(vm.CanShowOnLadder);                                                // nowhere to show it yet
        bool shown = false;
        vm.ShowOnLadder = () => shown = true;
        Assert.True(vm.CanShowOnLadder);
        vm.LadderCommand.Execute(null);
        Assert.True(shown);
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public async Task Few_shots_say_plainly_that_it_cant_be_told()
    {
        using var s = OpenCopy();
        long thin = AddLadder(s, "W71 thin", offsets: [-5, 5]);
        var vm = Sheet(s);
        await vm.Computing;
        Assert.True(vm.Thin);
        Assert.False(vm.Found);
        Assert.Empty(vm.StretchLines);
        Assert.True(vm.Verdict == Loc.T("FlatSpots.NotRising") || vm.Verdict.StartsWith(Loc.T("FlatSpots.CantTell").Split(':')[0], StringComparison.Ordinal), vm.Verdict);
        Assert.Equal(Loc.F("FlatSpots.FewShots", 6, ShotStats.FewShots), vm.Notes);
        Assert.False(vm.CanShowOnLadder);
        Assert.Empty(FlatSpotStats.StretchesFor(s));

        // a sheet with one charge, two shots each: too few charges
        long two = Measurements.NewSheet(s.Doc, "W71 two");
        int c = Measurements.AddCharge(s.Doc, two);
        Measurements.AddShots(s.Doc, two, c, [(800, null), (801, null)]);
        vm.Refresh();
        vm.Selected = vm.Sheets.Single(x => x.Id == two);
        await vm.Computing;
        Assert.Equal(Loc.T("FlatSpots.TooFew"), vm.Verdict);
        Assert.Equal(two, FlatSpotStats.SheetFor(s)!.Id);                                   // the choice is kept for the load
        vm.Selected = vm.Sheets.Single(x => x.Id == thin);
        Assert.Equal(thin, FlatSpotStats.SheetFor(s)!.Id);
    }

    [Fact]
    public async Task An_even_rise_says_no_stretch_rises_less()
    {
        using var s = OpenCopy();
        AddLadder(s, means: [800, 815, 830, 845, 860, 875]);
        var vm = Sheet(s);
        await vm.Computing;
        Assert.Equal(Loc.T("FlatSpots.NoneLess"), vm.Verdict);
        Assert.False(vm.Thin);
        Assert.Empty(vm.StretchLines);
    }

    [Fact]
    public async Task A_load_without_measured_shots_says_so_and_runs_nothing()
    {
        using var s = OpenCopy();
        int runs = 0;
        Loc.Use("en");
        var vm = new FlatSpotsViewModel { CurrentLoad = () => s, RunWork = w => { runs++; return Task.FromResult(w()); } };
        foreach (var sheet in Measurements.Sheets(s.Doc).ToList()) Measurements.RemoveSheet(s.Doc, sheet.Id);
        vm.Open(UnitSet.Metric);
        await vm.Computing;
        Assert.False(vm.HasSheets);
        Assert.False(vm.HasRead);
        Assert.Equal(0, runs);
        Assert.Equal(FlatChartModel.Empty, vm.Chart);
        Assert.Empty(FlatSpotStats.StretchesFor(s));
    }

    [Fact]
    public async Task Units_follow_without_running_the_model_again()
    {
        using var s = OpenCopy();
        AddLadder(s);
        int runs = 0;
        Loc.Use("en");
        var vm = new FlatSpotsViewModel { CurrentLoad = () => s, RunWork = w => { runs++; return Task.FromResult(w()); } };
        vm.Open(UnitSet.Metric);
        await vm.Computing;
        string metric = vm.StretchLines[0];
        vm.SetUnits(UnitSet.Imperial);
        Assert.Equal(1, runs);
        Assert.NotEqual(metric, vm.StretchLines[0]);
        // The headings keep the unit whole, a word joiner after its "/" (Format.Whole), so hu
        // "(ft/s)" never breaks after the "/"; the spoken texts keep the plain unit
        Assert.Contains("ft/\u2060s", vm.ChargeHeaders[2] + vm.StepHeaders[2], StringComparison.Ordinal);
        Assert.All(vm.ChargeHeaders.Concat(vm.StepHeaders), h => Assert.DoesNotContain("ft/s", h, StringComparison.Ordinal));
        Assert.Equal(Format.In(vm.Read!.Charges[0].MeanMs, UnitSet.Imperial.Result(Quantity.Velocity), 0), vm.ChargeLines[0].Mean);
        Assert.Equal(Loc.T("FlatSpots.ModelNote"), vm.ModelLine);
    }

    [Fact]
    public async Task A_failed_model_run_says_it_gave_no_numbers()
    {
        using var s = OpenCopy();
        AddLadder(s);
        Loc.Use("en");
        var vm = new FlatSpotsViewModel { CurrentLoad = () => s, RunWork = _ => Task.FromException<FlatModel>(new InvalidOperationException("W71 made-up failure")) };
        vm.Open(UnitSet.Metric);
        await vm.Computing;
        Assert.False(vm.Running);
        Assert.Equal(Loc.T("FlatSpots.ModelNone"), vm.ModelLine);
        Assert.True(vm.Found);                     // the measured read stands without the model
        Assert.All(vm.ChargeLines, l => Assert.Equal("–", l.Model));
    }

    // ── the ladder target view ──────────────────────────────────────────────────────────────────────────

    static ShotGroupSheet Groups(double loadGr)
    {
        string N(double d) => (loadGr + d).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " gr";
        var sheet = ShotGroups.NewSheet("W71 target", N(-0.8), 100);
        var list = new List<ShotGroup>();
        int k = 0;
        foreach (double d in new[] { -0.8, 0.0, 0.8 })
        {
            var g = new ShotGroup(N(d));
            foreach (var (r, u) in new[] { (0.0, 0.0), (2.0, 0.0), (0.0, 2.0), (2.0, 2.0) })
                g = g with { Points = [.. g.Points, ShotGroups.FromMm(sheet, g, r, u + 3 * k)!] };
            g = g with { Points = [.. g.Points, ShotGroups.FromMm(sheet, g, 0, 0)! with { PointOfAim = true }] };
            list.Add(g);
            k++;
        }
        return sheet with { Groups = list };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_ladder_target_view_shades_the_flat_stretches(bool flat)
    {
        using var s = OpenCopy();
        Loc.Use("en");
        double loadGr = LoadEdit.GetBase(s.Doc, Fields.Charge) / Grain;
        ShotGroups.Add(s.Doc, Groups(loadGr));
        AddLadder(s, means: flat ? Means : [800, 815, 830, 845, 860, 875]);
        var vm = new GroupStatsViewModel { Store = () => new SideStore(TestHome.NewFolder("flatspots-store")), CurrentLoad = () => s };
        vm.Open(UnitSet.Imperial);
        vm.ShowLadderCommand.Execute(null);
        Assert.True(vm.HasLadder);
        if (!flat)
        {
            Assert.Empty(vm.LadderChart.Bands);
            Assert.DoesNotContain(Loc.T("FlatSpots.LadderNote"), vm.LadderNote);
            return;
        }
        var band = Assert.Single(vm.LadderChart.Bands);
        var stretch = Assert.Single(FlatSpotStats.StretchesFor(s));
        Assert.Equal(stretch.FromKg / Grain, band.From, 9);       // in the chart's charge unit (grains here)
        Assert.Equal(stretch.ToKg / Grain, band.To, 9);
        Assert.Equal(loadGr, band.From, 6);                       // the middle three charges: the load's own to +0.8 gr
        Assert.Equal(loadGr + 0.8, band.To, 6);
        Assert.Equal(Loc.T("FlatSpots.LadderBand"), vm.LadderChart.BandName);
        Assert.EndsWith(Loc.F("FlatSpots.LadderBandSpoken", 1), vm.LadderChart.Spoken);
        Assert.EndsWith(Loc.T("FlatSpots.LadderNote"), vm.LadderNote);
    }

    // ── words ───────────────────────────────────────────────────────────────────────────────────────────────────

    static Dictionary<string, string> Lang(string code)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(d!.FullName, "src", "Ogive", "Lang", code + ".json")))
            ?? throw new InvalidOperationException();
    }

    static IEnumerable<string> Codes()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        return Directory.GetFiles(Path.Combine(d!.FullName, "src", "Ogive", "Lang"), "*.json").Select(Path.GetFileNameWithoutExtension)!;
    }

    [Fact]
    public void The_sheets_words_are_in_every_language_and_give_no_load_advice()
    {
        var en = Lang("en");
        var mine = en.Where(kv => kv.Key.StartsWith("FlatSpots.", StringComparison.Ordinal)).ToList();
        Assert.Equal(47, mine.Count);
        foreach (var (k, v) in mine)
            foreach (var word in new[] { "safe", "best", "recommend", "optimal", "GRT", "CUP" })
                Assert.DoesNotContain(word, v, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("model estimate", en["FlatSpots.Stretch"], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("can't tell", en["FlatSpots.CantTell"], StringComparison.OrdinalIgnoreCase);

        var codes = Codes().ToList();
        Assert.Equal(27, codes.Count);
        static string Holes(string s) => string.Join(",", Regex.Matches(s, @"\{\d\}").Select(m => m.Value).Order());
        foreach (string code in codes)
        {
            var d = Lang(code);
            foreach (var (k, v) in mine)
            {
                Assert.True(d.ContainsKey(k), $"{code}: {k}");
                Assert.Equal(Holes(v), Holes(d[k]));
                Assert.DoesNotMatch(@"\b(GRT|CUP)\b", d[k]);
                if (code != "en" && v.Length > 30) Assert.NotEqual(v, d[k]);   // short headers can be the same word ("Model")
            }
            foreach (var (k, n) in new[] { ("SheetTitle", 1), ("Found", 0), ("Windows", 0), ("FewShots", 0), ("ChartSpoken", 0), ("ChartSpoken", 1),
                         ("LadderBandSpoken", 0), ("Spread", 2) })
                Assert.Matches(@"[:：]\s*\{" + n + @"\}", d["FlatSpots." + k]);
        }
    }
}
