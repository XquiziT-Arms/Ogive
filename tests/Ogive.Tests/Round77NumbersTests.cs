using System.Globalization;
using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.DbChange;
using Ogive.Features.GroupStats;
using Ogive.Features.Paper;
using Ogive.Features.Season;
using Ogive.Features.Stock;
using Xunit;
using Stats = Ogive.Core.GroupStats;

namespace Ogive.Tests;

/// <summary>Numbers: every number shown matches what it claims and what GMP would show a veteran. The
/// Rifles chart's load names, Database change's choice velocity, Group statistics' two mean radii and its
/// MIL, the Costs ladder's rounding note, Season's group distance and the small ammo label's
/// profile line.</summary>
[Collection("Language")]
public sealed class Round77NumbersTests
{
    static readonly string[] NewKeys =
    [
        "Numbers.GroupStats.FigWindowMeanRadius", "Numbers.GroupStats.CentreNote", "Numbers.GroupStats.CentreGap0",
    ];

    static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Ogive.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Ogive.sln");
    }

    // ── The Rifles chart's load names ─────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("6.5 CM 144 H4350", "/loads/6.5 CM 144 H4350.grtload", "6.5 CM 144 H4350")]
    [InlineData(".308 168 Varget", "/loads/.308 168 Varget.grtload", ".308 168 Varget")]
    [InlineData("6.5x55 140 v2.1", "/loads/6.5x55 140 v2.1.grtload", "6.5x55 140 v2.1")]
    [InlineData("", "/loads/6.5 CM 147 H4350.grtload", "6.5 CM 147 H4350")]   // no file name kept: only the load extension goes
    [InlineData("", "/loads/7.62x39 123.5 gr", "7.62x39 123.5 gr")]            // a path without a load extension keeps its dots
    [InlineData("  ", "", "6.5 Creedmoor Maker B 140")]                        // nothing: the caliber and bullet
    public void GA03_a_load_name_with_dots_and_digits_keeps_them(string fileName, string path, string expected)
    {
        var link = new LoadLink { FileName = fileName, Path = path, Caliber = "6.5 Creedmoor", Bullet = "Maker B 140" };
        Assert.Equal(expected, BarrelVelocity.LoadName(link));
    }

    [Fact]
    public void GA03_two_loads_of_one_caliber_keep_two_names_on_the_chart_as_insights_names_them()
    {
        var a = new LoadLink { FileName = "6.5 CM 140 H4350", Path = "/l/6.5 CM 140 H4350.grtload" };
        var b = new LoadLink { FileName = "6.5 CM 147 H4350", Path = "/l/6.5 CM 147 H4350.grtload" };
        Assert.NotEqual(BarrelVelocity.LoadName(a), BarrelVelocity.LoadName(b));
        Assert.Equal(Insights.NameOf(a), BarrelVelocity.LoadName(a));
        Assert.Equal(Insights.NameOf(b), BarrelVelocity.LoadName(b));
    }

    // ── Database change's choice list ─────────────────────────────────────────────────────────────────────

    [Fact]
    public void GA04_a_choice_shows_its_simulated_velocities_with_GMPs_one_decimal()
    {
        Loc.Use("en");
        var store = new SideStore(TestHome.NewFolder("r77-dbchoice"));
        var file = new DbChangeFile();
        file.Choices.Add(new DbChoice
        {
            Id = "c1", Choice = DbChoice.Accepted, Made = "2026-12-07T12:00:00Z",
            Load = new LoadLink { Path = "/l/6.5 CM 144 H4350.grtload", FileName = "6.5 CM 144 H4350" },
            OldVelocityMs = 856.97, NewVelocityMs = 862.43, OldPressureBar = 3900, NewPressureBar = 3990,
        });
        store.Write(DbChanges.Kind, file);
        foreach (var units in new[] { UnitSet.Metric, UnitSet.Imperial })
        {
            var vm = new DbChangeViewModel { Store = () => store };
            vm.Open(units);
            var row = Assert.Single(vm.Choices);
            string label = Format.Label(units.Result(Quantity.Velocity));
            Assert.Contains(Format.MuzzleVelocity(856.97, units) + " " + label, row.Results);
            Assert.Contains(Format.MuzzleVelocity(862.43, units) + " " + label, row.Results);
            Assert.Equal("6.5 CM 144 H4350", row.Title);
        }
        var metric = new DbChangeViewModel { Store = () => store };
        metric.Open(UnitSet.Metric);
        Assert.Contains("857.0 m/s", metric.Choices[0].Results);
        Assert.Contains("862.4 m/s", metric.Choices[0].Results);
    }

    // ── Group statistics ──────────────────────────────────────────────────────────────────────────

    /// <summary>The audit's group: four touching hits and one wide one (px (500,500), (510,500), (500,510), (510,510),
    /// (580,440) at 0.2 mm/px), in mm right and up from the first, at 100 m.</summary>
    static readonly (double R, double U)[] TightPlusOneWide = [(0, 0), (2, 0), (0, -2), (2, -2), (16, 12)];

    static ShotGroupSheet AuditSheet()
    {
        var sheet = ShotGroups.NewSheet("Audit", "Tight plus one wide", 100);
        var g = new ShotGroup("Tight plus one wide");
        foreach (var (r, u) in TightPlusOneWide) g = g with { Points = [.. g.Points, ShotGroups.FromMm(sheet, g, r, u)!] };
        return sheet with { Groups = [g] };
    }

    sealed class GroupSheet : IDisposable
    {
        static int _copies;
        public readonly LoadSession Load;
        public readonly GroupStatsViewModel Vm = new();
        public GroupSheet(ShotGroupSheet sheet, UnitSet units)
        {
            Loc.Use("en");
            string path = Path.Combine(TestHome.NewFolder("r77-groupstats"), $"load {Interlocked.Increment(ref _copies)}.grtload");
            File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
            Load = LoadSession.Open(path);
            ShotGroups.Add(Load.Doc, sheet);
            var store = new SideStore(TestHome.NewFolder("r77-groupstats-store"));
            Vm.Store = () => store;
            Vm.CurrentLoad = () => Load;
            Vm.Open(units);
        }
        public string Value(string key) => Vm.StatLines.Single(l => l.Figure == Loc.T(key)).Value;
        public void Dispose() => Load.Dispose();
    }

    [Fact]
    public void V01_the_core_keeps_GMPs_weighted_mean_radius_beside_the_measured_one()
    {
        var sheet = AuditSheet();
        var shots = Stats.ShotsOf("Audit", sheet, sheet.Groups[0])!;
        var gmp = ShotGroups.Figures(sheet, sheet.Groups[0])!;
        Assert.Equal(gmp.MeanRadiusMm, shots.WindowMeanRadius, 9);   // the Group sheet's, Season's and the card's figure
        Assert.Equal(5.0615, shots.WindowMeanRadius, 3);
        Assert.Equal(6.4497, Stats.Of([shots])!.MeanRadius, 3);
        // a group built by hand has none
        Assert.True(double.IsNaN(new GroupShots("S", "G", [(0, 0), (1, 1)], null, true, 100).WindowMeanRadius));
    }

    [Fact]
    public void V01_one_group_shows_both_mean_radii_each_named_and_a_note_that_gives_the_gap()
    {
        using var f = new GroupSheet(AuditSheet(), UnitSet.Metric);
        Assert.StartsWith("6.45 mm", f.Value("GroupStats.FigMeanRadius"));
        Assert.StartsWith("5.06 mm", f.Value("Numbers.GroupStats.FigWindowMeanRadius"));
        Assert.Equal("Mean radius (shot-group sheet)", Loc.T("Numbers.GroupStats.FigWindowMeanRadius"));   // The sheet that shows it
        Assert.Equal(Loc.T("Numbers.GroupStats.CentreNote") + " " + Loc.F("Numbers.GroupStats.CentreGap0", "27 %"), f.Vm.CentreNote);
        Assert.DoesNotContain("a little", f.Vm.CentreNote);
        Assert.Contains("much smaller", f.Vm.CentreNote);
        // the view binds the new note, not the old key
        string view = File.ReadAllText(Path.Combine(Root(), "src", "Ogive", "Features", "GroupStats", "GroupStatsView.axaml"));
        Assert.Contains("{Binding CentreNote}", view);
        Assert.DoesNotContain("GroupStats.CentreNote}", view);
        // imperial: the same two, in inches
        f.Vm.SetUnits(UnitSet.Imperial);
        Assert.StartsWith("0.254 in", f.Value("GroupStats.FigMeanRadius"));
        Assert.StartsWith("0.199 in", f.Value("Numbers.GroupStats.FigWindowMeanRadius"));
    }

    [Fact]
    public void V01_groups_taken_together_have_no_window_figure_and_the_note_has_no_gap()
    {
        var sheet = AuditSheet();
        var g2 = new ShotGroup("Round");
        foreach (var (r, u) in new[] { (0.0, 0.0), (4.0, 0.0), (0.0, 3.0), (4.0, 3.0) }) g2 = g2 with { Points = [.. g2.Points, ShotGroups.FromMm(sheet, g2, r, u)!] };
        using var f = new GroupSheet(sheet with { Groups = [sheet.Groups[0], g2] }, UnitSet.Metric);
        f.Vm.ShowTogetherCommand.Execute(null);
        foreach (var item in f.Vm.Groups) item.On = true;
        Assert.NotNull(f.Vm.Spread);
        Assert.DoesNotContain(f.Vm.StatLines, l => l.Figure == Loc.T("Numbers.GroupStats.FigWindowMeanRadius"));
        Assert.Equal(Loc.T("Numbers.GroupStats.CentreNote"), f.Vm.CentreNote);
    }

    [Theory]
    [InlineData(6.4497, 5.0615, "27 %")]
    [InlineData(4.94, 5.0, "1 %")]
    public void V01_the_gap_is_against_GMPs_figure_either_way(double measured, double window, string gap)
    {
        Loc.Use("en");
        Assert.EndsWith(Loc.F("Numbers.GroupStats.CentreGap0", gap), GroupStatsViewModel.CentreNoteOf(measured, window));
        Assert.Equal(Loc.T("Numbers.GroupStats.CentreNote"), GroupStatsViewModel.CentreNoteOf(measured, double.NaN));
    }

    [Fact]
    public void V03_group_statistics_in_mm_gives_MOA_and_MIL_as_the_Group_sheet_does()
    {
        using var f = new GroupSheet(AuditSheet(), UnitSet.Metric);
        double es = f.Vm.Spread!.LargestEs;
        Assert.Equal(ShotGroupText.Length(es, false) + " · " + ShotGroupText.Moa(es, 100) + " · " + ShotGroupText.Mil(es, 100), f.Value("GroupStats.FigEs"));
        Assert.Contains(" MIL", f.Value("GroupStats.FigMeanRadius"));
        Assert.Contains(" MIL", f.Value("Numbers.GroupStats.FigWindowMeanRadius"));
        // the range column stays the length alone
        var sd = f.Vm.StatLines.Single(l => l.Figure == Loc.T("GroupStats.FigSdX"));
        Assert.DoesNotContain("MIL", sd.Range);
        Assert.DoesNotContain("MOA", sd.Range);
    }

    // ── The Costs ladder ───────────────────────────────────────────────────────────────────────────────────

    static LadderCost Ladder(decimal perRound, int steps, int perStep) =>
        new(Enumerable.Range(0, steps).Select(i => new LadderStepCost(0.0025 + i * 1e-5,
            new RoundCost([new PartCost(StockPart.Powder, perRound, CostMissing.None)]), perStep)).ToList());

    [Fact]
    public void V04_a_ladder_whose_rows_do_not_add_up_says_it_is_rounded()
    {
        var us = CultureInfo.GetCultureInfo("en-US");
        // the audit's ladder: $0.8332 a round, 7 steps of 5: each row $0.83 and $4.17 (0.83 × 5 = 4.15), total $29.16
        var audit = Ladder(0.8332m, 7, 5);
        Assert.Equal("$4.17", Money.Show(audit.Steps[0].Total!.Value, us));
        Assert.Equal("$29.16", Money.Show(audit.Total!.Value, us));
        Assert.True(StockViewModel.LadderRounded(audit, us));
        // whole cents add up: no note
        Assert.False(StockViewModel.LadderRounded(Ladder(0.85m, 7, 5), us));
        // the rows' totals add up but a row's price times its rounds does not
        Assert.True(StockViewModel.LadderRounded(Ladder(0.834m, 1, 5), us));   // $0.83 × 5 against $4.17
        // nothing priced: nothing to say
        var none = new LadderCost([new LadderStepCost(0.0025, new RoundCost([new PartCost(StockPart.Powder, null, CostMissing.NoPrice)]), 5)]);
        Assert.False(StockViewModel.LadderRounded(none, us));
    }

    [Fact]
    public void V04_the_costs_page_puts_the_rounding_note_under_a_ladder_that_does_not_add_up()
    {
        Loc.Use("en");
        var us = CultureInfo.GetCultureInfo("en-US");
        Money.Override = us;
        Money.Chosen = null;
        try
        {
            static double Gr(double grains) => UnitCatalog.Grain.ToBase(grains);
            var store = new SideStore(TestHome.NewFolder("r77-cost"));
            string path = Path.Combine(TestHome.NewFolder("r77-cost-load"), "6.5 CM 144 H4350.grtload");
            using (var s = LoadSession.New())
            {
                s.Doc.Set("caliber", "CaliberName", "6.5 Test");
                s.Doc.Set("projectile", "mname", "Maker");
                s.Doc.Set("projectile", "pname", "B 140");
                s.Doc.Set("propellant", "mname", "Maker");
                s.Doc.Set("propellant", "pname", "P 1");
                s.Doc.Set("propellant", "primer", "Primer LR");
                s.SetBase(Fields.Charge, Gr(43.5));
                s.Save(path);
            }
            using var load = LoadSession.Open(path);
            IReadOnlyList<double>? ladder = null;
            var vm = new StockViewModel
            {
                Store = () => store, Today = () => new DateOnly(2026, 12, 9), CurrentLoad = () => load,
                BrassData = () => new BrassFile(), LadderCharges = () => ladder,
            };
            vm.Open(UnitSet.Imperial);
            void Type(string onHand, string price, string size) { vm.OnHandText = onHand; vm.PriceText = price; vm.SizeText = size; vm.Commit(); }
            vm.NewPrimer(); Type("1000", "833.20", "1000");   // $0.8332 a round, as the audit's
            ladder = [Gr(42), Gr(42.3), Gr(42.6), Gr(42.9), Gr(43.2), Gr(43.5), Gr(43.8)];
            vm.SelectId(StockViewModel.CostsId);
            vm.PerStepText = "5";
            Assert.Equal(7, vm.StepRows.Count);
            Assert.Equal("$29.16", vm.LadderTotalText);
            Assert.Contains(Loc.T("Stock.RoundedNote"), vm.LadderNote);
            // whole cents: the rows add up and the note is not there
            vm.SelectId(vm.Data!.Items.Single().Id);
            vm.PriceText = "850"; vm.Commit();
            vm.SelectId(StockViewModel.CostsId);
            Assert.Equal("$29.75", vm.LadderTotalText);
            Assert.DoesNotContain(Loc.T("Stock.RoundedNote"), vm.LadderNote);
        }
        finally { Money.Override = null; Money.Chosen = null; }
    }

    // ── Season's group distance ────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(100, true, "109.4")]
    [InlineData(91.44, false, "91.4")]
    [InlineData(100, false, "100")]
    [InlineData(91.44, true, "100")]
    [InlineData(300, true, "328.1")]
    public void V05_season_writes_the_group_distance_to_a_tenth_as_GMP_does(double m, bool yards, string expected)
    {
        Loc.Use("en");
        Assert.Equal(expected, SeasonViewModel.Distance(m, yards ? SeasonViewModel.Yard : SeasonViewModel.Metre));
        // GMP's own: "0.#" of the same value
        double gmp = yards ? m / Grt.Engine.Units.Yard : m;
        Assert.Equal(gmp.ToString("0.#", CultureInfo.InvariantCulture), expected);
        Loc.Use("de");
        Assert.Equal(expected.Replace('.', ','), SeasonViewModel.Distance(m, yards ? SeasonViewModel.Yard : SeasonViewModel.Metre));
        Loc.Use("en");
    }

    // ── The small label's profile line ────────────────────────────────────────────────────────────────────

    [Fact]
    public void GB12_on_a_small_label_the_profile_line_gives_way_and_never_the_labels_own_last_line()
    {
        Loc.Use("en");
        var format = LabelFormats.Find("letter-30")!;   // the smallest sheet label, 1 in high
        // as many typed lines as fit without a profile
        LabelSheet Of(int n) => new("t", format, new LabelContent("6.5 CM 144 H4350",
            Enumerable.Range(1, n).Select(i => i == n ? $"Lot 2026-12 last {i}" : $"Line {i}").ToList(), [], false), 1, 0);
        int fits = 1;
        while (fits < 30 && LabelsPdf.FitOf(Of(fits + 1)).Lines == fits + 2) fits++;
        var label = Of(fits);
        Assert.Equal(fits + 1, LabelsPdf.FitOf(label).Lines);
        string last = $"Lot 2026-12 last {fits}";
        Assert.Contains(last, LabelsPdf.PageTexts(label, 0).Texts);

        using (Ogive.Core.Profiles.ProfileStamp.Scope("Ann"))
        {
            var texts = LabelsPdf.PageTexts(label, 0).Texts;
            Assert.Contains(last, texts);                       // the label's own last line stays
            Assert.Contains("6.5 CM 144 H4350", texts);
            Assert.DoesNotContain("Profile: Ann", texts);       // the profile line is the one left off
            Assert.Equal(fits + 1, LabelsPdf.FitOf(label).Lines);
        }
        // with room, the profile line is printed, after the label's own lines
        var roomy = new LabelSheet("t", LabelFormats.Find("a4-8")!, new LabelContent("6.5 CM 144 H4350", ["Powder 41.5 gr", "Lot 7"], [], false), 1, 0);
        using (Ogive.Core.Profiles.ProfileStamp.Scope("Ann"))
        {
            var texts = LabelsPdf.PageTexts(roomy, 0).Texts;
            Assert.True(texts.IndexOf("Profile: Ann") > texts.IndexOf("Lot 7"), string.Join(" | ", texts));
        }
    }

    // ── the words ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_new_keys_are_in_every_language_as_one_block_found_by_its_first_key()
    {
        var files = Directory.GetFiles(Path.Combine(Root(), "src", "Ogive", "Lang"), "*.json");
        Assert.Equal(27, files.Length);
        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(files.Single(f => Path.GetFileName(f) == "en.json")))!;
        foreach (var f in files)
        {
            var keys = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(f))!;
            var order = keys.Keys.ToList();
            int at = order.IndexOf(NewKeys[0]);
            Assert.True(at >= 0, $"{Path.GetFileName(f)} has no {NewKeys[0]}");
            Assert.Equal(NewKeys, order.Skip(at).Take(NewKeys.Length));
            foreach (var k in NewKeys)
            {
                Assert.False(string.IsNullOrWhiteSpace(keys[k]), $"{Path.GetFileName(f)}: {k}");
                Assert.DoesNotMatch(@"\bGRT\b|\bCUP\b", keys[k]);
                if (Path.GetFileName(f) != "en.json") Assert.NotEqual(en[k], keys[k]);
            }
            Assert.Contains("{0}", keys["Numbers.GroupStats.CentreGap0"]);
        }
    }
}
