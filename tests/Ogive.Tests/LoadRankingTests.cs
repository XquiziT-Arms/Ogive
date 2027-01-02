using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.GroupStats;
using Xunit;
using Stats = Ogive.Core.GroupStats;

namespace Ogive.Tests;

/// <summary>The load ranking on Group statistics: one length at the target distance, root-sum-square of the mean radius,
/// the SD up and down and the vertical the velocity SD adds; ranges from the chi-square intervals; loads whose ranges
/// overlap the first are not told apart; weights set by hand scale each figure 0 to 1 and have no range; kept per load.</summary>
[Collection("Language")]
public class LoadRankingTests
{
    const double Grain = 64.79891e-6;

    // ten hits spread about their centre, in mm
    static readonly (double X, double Y)[] Pattern =
        [(0, 0), (3, 1), (-2, 2), (1, -3), (-1, -1), (2, 3), (-3, -2), (4, -1), (-2, 4), (1, 2)];

    static GroupShots G(string name, double scale, double distanceM = 100, bool hasScale = true, double dx = 0) =>
        new("S", name, Pattern.Select(p => (p.X * scale + dx, p.Y * scale)).ToList(), null, hasScale, distanceM);

    static RankLoad L(string label, double chargeGr, double scale, IReadOnlyList<double>? v = null, bool? flat = null, int groups = 2) =>
        new(label, chargeGr * Grain, Enumerable.Range(0, groups).Select(i => G(label + i, scale, dx: 100 * i)).ToList(), v ?? [], flat);

    [Fact]
    public void The_score_is_the_root_sum_square_of_the_lengths_at_the_target()
    {
        var a = L("a", 40.0, 1);
        var b = L("b", 40.5, 1.5);
        var r = LoadRanking.Of([b, a], 100, null)!;
        Assert.False(r.VelocityUsed);
        Assert.False(r.ByWeights);
        Assert.Equal(["a", "b"], r.Rows.Select(x => x.Load.Label));
        var sp = Stats.Of(a.Groups)!;
        double mr = sp.MeanRadius / 1000, sdy = sp.SdY.Value / 1000;   // mm at 100 m, as m at 100 m
        Assert.Equal(Math.Sqrt(mr * mr + sdy * sdy), r.Rows[0].Score.Value, 12);
        Assert.Equal(20, r.Rows[0].Shots);
        Assert.Equal(2, r.Rows[0].Groups);
        Assert.False(r.Rows[0].Few);
        // carried as an angle: twice the distance, twice the score; the same at 300 m shot at 300 m
        var far = LoadRanking.Of([a, b], 200, null)!;
        Assert.Equal(2 * r.Rows[0].Score.Value, far.Rows[0].Score.Value, 12);
        var shotFar = new RankLoad("a", a.ChargeKg, a.Groups.Select(g => g with { DistanceM = 300, Hits = g.Hits.Select(h => (h.X * 3, h.Y * 3)).ToList() }).ToList(), [], null);
        Assert.Equal(r.Rows[0].Score.Value, LoadRanking.Of([shotFar, b], 100, null)!.Rows[0].Score.Value, 12);
        // the range: every part at its low end, then at its high end
        Assert.True(r.Rows[0].Score.Low < r.Rows[0].Score.Value && r.Rows[0].Score.Value < r.Rows[0].Score.High);
        Assert.Equal(r.Rows[0].Score.High - r.Rows[0].Score.Low, r.Rows[0].Width);
    }

    [Fact]
    public void Overlapping_ranges_are_not_told_apart_and_no_load_is_named()
    {
        var close = LoadRanking.Of([L("a", 40.0, 1), L("b", 40.5, 1.1), L("c", 41.0, 30)], 100, null)!;
        Assert.Null(close.Steadiest);
        Assert.Equal(RankStanding.CantTellApart, close.Rows[0].Standing);
        Assert.Equal(RankStanding.CantTellApart, close.Rows[1].Standing);
        Assert.Equal(RankStanding.LessSteady, close.Rows[2].Standing);

        var apart = LoadRanking.Of([L("wide", 40.0, 30), L("tight", 40.5, 1)], 100, null)!;
        Assert.Equal("tight", apart.Steadiest!.Load.Label);
        Assert.Equal(RankStanding.Steadiest, apart.Rows[0].Standing);
        Assert.Equal(RankStanding.LessSteady, apart.Rows[1].Standing);
        Assert.True(apart.Rows[0].Score.High < apart.Rows[1].Score.Low);

        // few shots: wide ranges, said so
        var few = LoadRanking.Of([L("a", 40, 1, groups: 1) with { Groups = [G("a", 1) with { Hits = Pattern[..3] }] }, L("b", 41, 2)], 100, null)!;
        Assert.True(few.Rows.Single(x => x.Load.Label == "a").Few);
    }

    [Fact]
    public void The_velocity_SD_adds_its_vertical_when_every_load_has_velocities()
    {
        double[] va = [800, 802, 799, 801, 803], vb = [800, 810, 790, 805, 795];
        var a = L("a", 40, 1, va);
        var b = L("b", 41, 1, vb);
        var r = LoadRanking.Of([a, b], 100, _ => 0.01)!;
        Assert.True(r.VelocityUsed);
        var row = r.Rows.Single(x => x.Load.Label == "b");
        double sd = Math.Sqrt(vb.Sum(x => (x - vb.Average()) * (x - vb.Average())) / 4);
        Assert.Equal(sd, row.VelocitySdMs!.Value.Value, 12);
        Assert.Equal(sd * 0.01, row.FromVelocityM!.Value.Value, 12);
        Assert.Equal(Math.Sqrt(Math.Pow(row.MeanRadiusM.Value, 2) + Math.Pow(row.VerticalM.Value, 2) + Math.Pow(sd * 0.01, 2)), row.Score.Value, 12);
        Assert.Equal("a", r.Rows[0].Load.Label);   // the same groups: the steadier velocity ranks first
        Assert.Equal(5, row.VelocityShots);
        // one load without two velocities, or no dh/dv: the figure is left out for all
        Assert.False(LoadRanking.Of([a, L("b", 41, 1, [800])], 100, _ => 0.01)!.VelocityUsed);
        Assert.False(LoadRanking.Of([a, b], 100, null)!.VelocityUsed);
        Assert.False(LoadRanking.Of([a, b], 100, _ => null)!.VelocityUsed);
    }

    [Fact]
    public void Drop_per_velocity_is_from_the_solver_and_grows_with_the_distance()
    {
        var air = DownrangeStore.ToState(DownrangeStore.FromState(DownrangeStore.Defaults(false)), false) with { AeroJump = false, ZeroRangeM = 100 };
        var shot = new DownrangeShot(air, DragKind.G7, 0.3, 0, 0.0113);
        double k300 = LoadRanking.DropPerVelocity(shot, 300, 850)!.Value;
        double k600 = LoadRanking.DropPerVelocity(shot, 600, 850)!.Value;
        double k1000 = LoadRanking.DropPerVelocity(shot, 1000, 850)!.Value;
        Assert.True(k300 > 0 && k300 < k600 && k600 < k1000, $"{k300} {k600} {k1000}");
        // some 8 cm per 10 m/s at 600 m for such a bullet (about 3.5 m of drop, 0.86 s of flight)
        Assert.InRange(k600 * 10, 0.05, 0.12);
        Assert.Null(LoadRanking.DropPerVelocity(shot, 0, 850));
        Assert.Null(LoadRanking.DropPerVelocity(shot, LoadRanking.MaxTargetM + 1, 850));
        Assert.Null(LoadRanking.DropPerVelocity(shot, 300, 1));
    }

    [Fact]
    public void Weights_set_by_hand_scale_each_figure_and_name_no_load()
    {
        var a = L("a", 40, 1, [800, 801, 802], flat: true);
        var b = L("b", 41, 2, [800, 810, 820], flat: false);
        var c = L("c", 42, 3, [800, 805, 810], flat: false);
        var mrOnly = LoadRanking.Of([c, b, a], 100, null, new RankWeights(1, 0, 0, 0))!;
        Assert.True(mrOnly.ByWeights);
        Assert.True(mrOnly.FlatUsed);
        Assert.True(mrOnly.VelocityUsed);
        Assert.Null(mrOnly.Steadiest);
        Assert.All(mrOnly.Rows, x => Assert.Equal(RankStanding.NoRange, x.Standing));
        Assert.All(mrOnly.Rows, x => Assert.Null(x.Width));
        Assert.Equal([0.0, 0.5, 1.0], mrOnly.Rows.Select(x => Math.Round(x.Score.Value, 9)));
        // the velocity SD alone: a (SD 1) first, c (SD 5) then b (SD 10)
        var vOnly = LoadRanking.Of([a, b, c], 100, null, new RankWeights(0, 0, 1, 0))!;
        Assert.Equal(["a", "c", "b"], vOnly.Rows.Select(x => x.Load.Label));
        Assert.Equal(1.0, vOnly.Rows[2].Score.Value, 12);
        // the flat stretch alone: in one counts 0, out of one 1
        var flat = LoadRanking.Of([b, a, c], 100, null, new RankWeights(0, 0, 0, 1))!;
        Assert.Equal("a", flat.Rows[0].Load.Label);
        Assert.Equal([0.0, 1.0, 1.0], flat.Rows.Select(x => x.Score.Value));
        // mixed: Σ wᵢ·mᵢ / Σ wᵢ
        var even = LoadRanking.Of([a, b, c], 100, null, RankWeights.Even)!;
        Assert.Equal((1.0 + 1.0 + 4.0 / 9 + 1.0) / 4, even.Rows.Single(x => x.Load.Label == "c").Score.Value, 9);
        // no flat read for one load: the flat figure is left out (its weight counts for nothing)
        var noFlat = LoadRanking.Of([a, b with { InFlatStretch = null }], 100, null, new RankWeights(1, 0, 0, 1))!;
        Assert.False(noFlat.FlatUsed);
        Assert.Equal([0.0, 1.0], noFlat.Rows.Select(x => x.Score.Value));
        // weights that don't work
        Assert.Null(LoadRanking.Of([a, b], 100, null, new RankWeights(0, 0, 0, 0)));
        Assert.Null(LoadRanking.Of([a, b], 100, null, new RankWeights(-1, 1, 1, 1)));
        Assert.Null(LoadRanking.Of([a, b], 100, null, new RankWeights(0, 0, 0, 1) with { Flat = 0 }));
    }

    [Fact]
    public void Loads_that_cant_be_ranked_are_left_out_and_counted()
    {
        var a = L("a", 40, 1);
        var px = new RankLoad("px", 41 * Grain, [G("p", 1, hasScale: false)], [], null);
        var one = new RankLoad("one", 42 * Grain, [G("o", 1) with { Hits = [(0, 0)] }], [], null);
        Assert.Null(LoadRanking.Of([a, px, one], 100, null));   // one load left: no ranking
        var r = LoadRanking.Of([a, L("b", 43, 2), px, one], 100, null, noCharge: 3)!;
        Assert.Equal(2, r.Rows.Count);
        Assert.Equal(2, r.LeftOut);
        Assert.Equal(3, r.NoCharge);
        // groups shot at different distances pool as angles (mil) and rank the same
        var mixed = new RankLoad("a", a.ChargeKg, [G("a0", 1), G("a1", 2, distanceM: 200)], [], null);
        Assert.Equal(GroupUnit.Mil, Stats.Of(mixed.Groups)!.Unit);
        Assert.Equal(LoadRanking.Of([a, L("b", 43, 2)], 300, null)!.Rows[0].Score.Value,
            LoadRanking.Of([mixed, L("b", 43, 2)], 300, null)!.Rows[0].Score.Value, 12);
        Assert.Null(LoadRanking.Of([a], 100, null));
        Assert.Null(LoadRanking.Of([a, L("b", 43, 2)], 0, null));
        Assert.Null(LoadRanking.Of([a, L("b", 43, 2)], LoadRanking.MaxTargetM * 2, null));
    }

    [Fact]
    public void The_ladder_steps_pool_by_charge_and_steps_without_one_are_counted()
    {
        var steps = new List<GroupStep>
        {
            new(41 * Grain, G("x", 1)), new(40 * Grain, G("y", 1)), new(41 * Grain * (1 + 1e-9), G("z", 1)), new(0, G("w", 1)), new(double.NaN, G("v", 1)),
        };
        var (loads, none) = LoadRanking.Pool(steps);
        Assert.Equal(2, none);
        Assert.Equal(2, loads.Count);
        Assert.Equal(40 * Grain, loads[0].ChargeKg, 12);
        Assert.Equal(["x", "z"], loads[1].Groups.Select(g => g.Group));
        Assert.True(LoadRanking.SameCharge(41 * Grain, 41 * Grain * 1.0005));
        Assert.False(LoadRanking.SameCharge(41 * Grain, 41.1 * Grain));
        Assert.False(LoadRanking.SameCharge(0, 0));
    }

    [Fact]
    public void The_store_keeps_the_target_and_weights_and_drops_ones_out_of_range()
    {
        var f = new GroupStatsFile { Schema = GroupStatsStore.Schema };
        var link = LoadLinks.Of("/loads/a.grtload", new LoadIdentity("C", "B", "P", "a"));
        var r = GroupStatsStore.For(f, link, _ => true);
        r.RankTargetM = 550;
        r.RankWeights = new RankWeightSet { MeanRadius = 2, Vertical = 1, VelocitySd = 0, Flat = 0.5 };
        var copy = GroupStatsStore.Copy(r);
        Assert.Equal(550, copy.RankTargetM);
        Assert.NotSame(r.RankWeights, copy.RankWeights);
        Assert.Equal((2.0, 1.0, 0.0, 0.5), (copy.RankWeights!.MeanRadius, copy.RankWeights.Vertical, copy.RankWeights.VelocitySd, copy.RankWeights.Flat));
        GroupStatsStore.Tidy(f);
        Assert.Equal(550, f.Loads[0].RankTargetM);
        Assert.NotNull(f.Loads[0].RankWeights);
        f.Loads[0].RankTargetM = -3;
        f.Loads[0].RankWeights = new RankWeightSet { MeanRadius = 101 };
        GroupStatsStore.Tidy(f);
        Assert.Null(f.Loads[0].RankTargetM);
        Assert.Null(f.Loads[0].RankWeights);
        f.Loads[0].RankWeights = new RankWeightSet();   // all 0
        GroupStatsStore.Tidy(f);
        Assert.Null(f.Loads[0].RankWeights);

        // written and read back; an older record without them reads as before, and none are written for it
        var store = new SideStore(TestHome.NewFolder("rank-store"));
        var book = GroupStatsStore.Open(store);
        Assert.True(book.Change(x => GroupStatsStore.For(x, link).Shots = 5, out var p), p?.Message);
        Assert.DoesNotContain("rank", File.ReadAllText(store.PathOf(GroupStatsStore.Name)));
        Assert.True(book.Change(x => { var y = GroupStatsStore.For(x, link); y.RankTargetM = 800; y.RankWeights = new RankWeightSet { Vertical = 3 }; }, out p), p?.Message);
        var back = store.Read(GroupStatsStore.Kind).Data.Loads[0];
        Assert.Equal((800.0, 3.0), (back.RankTargetM!.Value, back.RankWeights!.Vertical));
        string text = File.ReadAllText(store.PathOf(GroupStatsStore.Name));
        Assert.Contains("\"rankTargetM\"", text);
        Assert.Contains("\"rankWeights\"", text);
        // a broken weight set: the rest of the record is kept
        string broken = System.Text.RegularExpressions.Regex.Replace(text, "\"vertical\":\\s*3", "\"vertical\": \"x\"");
        Assert.NotEqual(text, broken);
        using var doc = JsonDocument.Parse(broken);
        var salvaged = GroupStatsStore.Kind.Salvage!(doc.RootElement)!.Loads.Single();
        Assert.Equal(800, salvaged.RankTargetM);
        Assert.Equal(5, salvaged.Shots);
        Assert.Null(salvaged.RankWeights);
    }

    sealed class Fixture : IDisposable
    {
        static int _copies;
        public readonly LoadSession Load;
        public readonly SideStore Store = new(TestHome.NewFolder("rank-vm-store"));
        public readonly GroupStatsViewModel Vm = new();
        public Fixture(Action<LoadSession> before)
        {
            Loc.Use("en");
            string path = Path.Combine(TestHome.NewFolder("rank-vm-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
            File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
            Load = LoadSession.Open(path);
            before(Load);
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.SayProblem = (_, _) => { };
            Vm.Open(UnitSet.Metric);
        }
        public LoadGroupStats? Record => GroupStatsStore.LoadOf(Store.Read(GroupStatsStore.Kind).Data, LoadLinks.For(Load)!);
        public void Dispose() => Load.Dispose();
    }

    static ShotGroupSheet Sheet(string title, double distanceM, params (string Name, (double R, double U)[] Hits)[] groups)
    {
        var sheet = ShotGroups.NewSheet(title, groups[0].Name, distanceM);
        var list = new List<ShotGroup>();
        foreach (var (name, hits) in groups)
        {
            var g = new ShotGroup(name);
            foreach (var (x, y) in hits) g = g with { Points = [.. g.Points, ShotGroups.FromMm(sheet, g, x, y)!] };
            list.Add(g);
        }
        return sheet with { Groups = list };
    }

    static void Ladder(LoadSession s)
    {
        double gr = LoadEdit.GetBase(s.Doc, Fields.Charge) / Grain;
        string N(double d) => (gr + d).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " gr";
        (double, double)[] P(double k, double up) => Pattern.Select(p => (50 + p.X * k, 50 + up + p.Y * k)).ToArray();
        ShotGroups.Add(s.Doc, Sheet("Rank ladder", 100, (N(-1), P(1, 0)), (N(0), P(8, 3)), (N(1), P(1.2, 6))));
    }

    [Fact]
    public void The_sheet_ranks_the_ladders_charges_and_keeps_its_target_and_weights()
    {
        using var f = new Fixture(Ladder);
        f.Vm.ShowLadderCommand.Execute(null);
        Assert.True(f.Vm.HasLadder);
        Assert.True(f.Vm.HasRanking);
        var r = f.Vm.RankResult!;
        Assert.Equal(3, r.Rows.Count);
        Assert.Equal(3, f.Vm.RankLines.Count);
        Assert.Equal(8, f.Vm.RankHeaders.Count);
        Assert.All(f.Vm.RankLines, l => Assert.Equal(8, l.Cells.Length));
        Assert.Equal("1", f.Vm.RankLines[0].Position);
        Assert.Equal(Math.Round(r.Rows[^1].Load.ChargeKg / Grain, 1), Math.Round((LoadEdit.GetBase(f.Load.Doc, Fields.Charge) / Grain), 1));   // the wide one last
        Assert.NotEqual("", f.Vm.RankVerdict);
        Assert.Contains(Loc.T("GroupStats.RankNoVelocity"), f.Vm.RankNote);   // the example has no chronograph sheet
        Assert.DoesNotContain("{", f.Vm.RankNote + f.Vm.RankVerdict + string.Concat(f.Vm.RankLines.Select(l => l.Spoken)));
        double target = r.TargetM;
        Assert.Equal(Format.Editable(Format.Number(target, 0)), f.Vm.TargetPlaceholder);

        // a target distance typed is kept for the load; one out of range is marked and not written
        f.Vm.TargetText = "300";
        Assert.True(f.Vm.HasDraft);
        Assert.True(f.Vm.Commit());
        Assert.Equal(300, f.Record!.RankTargetM);
        Assert.Equal(300, f.Vm.RankResult!.TargetM);
        Assert.Contains("300 m", f.Vm.RankNote);
        f.Vm.TargetText = "99999";
        Assert.False(f.Vm.Commit());
        Assert.True(f.Vm.TargetBad);
        Assert.Equal(300, f.Record!.RankTargetM);
        f.Vm.TargetText = "";
        Assert.True(f.Vm.Commit());
        Assert.Null(f.Record!.RankTargetM);

        // weights by hand, and back to the distance-based score
        Assert.True(f.Vm.ShowsDistanceScore);
        f.Vm.SetWeightsCommand.Execute(null);
        Assert.True(f.Vm.ByWeights);
        Assert.NotNull(f.Record!.RankWeights);
        Assert.True(f.Vm.RankResult!.ByWeights);
        Assert.Equal(Loc.T("GroupStats.RankWeightsNote"), f.Vm.RankVerdict);
        Assert.All(f.Vm.RankLines, l => Assert.Equal(Loc.T("GroupStats.RankNoRange"), l.Standing));
        f.Vm.WeightMrText = "0"; f.Vm.WeightVerticalText = "0"; f.Vm.WeightVelocityText = "0"; f.Vm.WeightFlatText = "0";
        Assert.False(f.Vm.Commit());
        Assert.True(f.Vm.WeightsBad);
        f.Vm.WeightVerticalText = "5";
        Assert.True(f.Vm.Commit());
        Assert.Equal(5, f.Record!.RankWeights!.Vertical);
        Assert.Equal(0, f.Record!.RankWeights!.MeanRadius);
        f.Vm.BackToDistanceCommand.Execute(null);
        Assert.False(f.Vm.ByWeights);
        Assert.Null(f.Record!.RankWeights);
        Assert.False(f.Vm.RankResult!.ByWeights);
        f.Vm.Undo();
        Assert.True(f.Vm.ByWeights);
    }

    [Fact]
    public void The_new_words_name_no_best_load_and_keep_their_placeholders()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        foreach (var file in Directory.GetFiles(Path.Combine(d!.FullName, "src", "Ogive", "Lang"), "*.json"))
        {
            var lang = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            var mine = lang.Where(kv => kv.Key.StartsWith("GroupStats.Rank", StringComparison.Ordinal) || kv.Key == "HelpR1339.atrange.Ranking").ToList();
            Assert.Equal(43, mine.Count);
            foreach (var (_, v) in mine)
                foreach (var word in new[] { "best load", "load to use", "GRT" })
                    Assert.DoesNotContain(word, v, StringComparison.OrdinalIgnoreCase);
        }
    }
}
