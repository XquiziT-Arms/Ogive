using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.GroupStats;
using Xunit;
using Stats = Ogive.Core.GroupStats;

namespace Ogive.Tests;

/// <summary>The Group statistics sheet. Its hits are GMP's own (ShotGroupStats.Of, in GMP's
/// millimetres per pixel), its figures are the core's, lengths are written in GMP's shot-group format, the choices are
/// kept per load in group-stats.json (one undo step each), and the ladder reads each step's point of impact.</summary>
[Collection("Language")]
public class Round42GroupsTests
{
    const double Grain = 64.79891e-6;
    static int _copies;

    static LoadSession OpenCopy()
    {
        string path = Path.Combine(TestHome.NewFolder("groupstats-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        return LoadSession.Open(path);
    }

    /// <summary>A sheet on the plain target with the named groups, each with its hits (mm right, mm up) and, when given,
    /// a point of aim and a flyer.</summary>
    static ShotGroupSheet Sheet(string title, double distanceM, params (string Name, (double R, double U)? Poa, (double R, double U)[] Hits)[] groups)
    {
        var sheet = ShotGroups.NewSheet(title, groups[0].Name, distanceM);
        var list = new List<ShotGroup>();
        foreach (var (name, poa, hits) in groups)
        {
            var g = new ShotGroup(name);
            foreach (var (r, u) in hits) g = g with { Points = [.. g.Points, ShotGroups.FromMm(sheet, g, r, u)!] };
            if (poa is { } p) g = g with { Points = [.. g.Points, ShotGroups.FromMm(sheet, g, p.R, p.U)! with { PointOfAim = true }] };
            g = g with { Points = [.. g.Points, ShotGroups.FromMm(sheet, g, 60, 60)! with { Flyer = true }] };
            list.Add(g);
        }
        return sheet with { Groups = list };
    }

    static readonly (double, double)[] Box = [(0, 0), (4, 0), (0, 3), (4, 3)];

    sealed class Fixture : IDisposable
    {
        public readonly LoadSession Load = OpenCopy();
        public readonly SideStore Store = new(TestHome.NewFolder("groupstats-store"));
        public readonly GroupStatsViewModel Vm = new();
        public readonly List<string> Problems = [];
        public Fixture(Action<LoadSession>? before = null, UnitSet? units = null)
        {
            Loc.Use("en");
            before?.Invoke(Load);
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.Open(units ?? UnitSet.Metric);
        }
        public GroupItem Item(string group) => Vm.Groups.Single(g => g.Group == group);
        public LoadGroupStats? Record => GroupStatsStore.LoadOf(Store.Read(GroupStatsStore.Kind).Data, LoadLinks.For(Load)!);
        public void Dispose() => Load.Dispose();
    }

    static void TwoSheets(LoadSession s)
    {
        ShotGroups.Add(s.Doc, Sheet("W41 one", 100, ("A", null, Box), ("B", null, [(100, 100), (102, 100), (101, 103)])));
        ShotGroups.Add(s.Doc, Sheet("W41 far", 200, ("C", null, Box)));
    }

    [Fact]
    public void The_hits_are_GMPs_own_in_its_millimetres_per_pixel_without_flyers_or_the_point_of_aim()
    {
        var sheet = Sheet("S", 91.44, ("G", (2, 1), Box));
        var g = sheet.Groups[0];
        var st = ShotGroupStats.Of(sheet, g)!;
        var shots = Stats.ShotsOf("S", sheet, g)!;
        Assert.Equal(4, st.Hits.Count);
        Assert.Equal(st.Hits.Count, shots.Count);
        Assert.Equal(sheet.MmPerPixelOf(g), st.MmPerPixel, 12);
        Assert.True(shots.HasScale);
        Assert.Equal(91.44, shots.DistanceM);
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(st.Hits[i].X * st.MmPerPixel, shots.Hits[i].X, 9);
            Assert.Equal(-st.Hits[i].Y * st.MmPerPixel, shots.Hits[i].Y, 9);   // up is up
        }
        // the hits as typed, give or take where the picture's centre lies
        var (x0, y0) = shots.Hits[0];
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(Box[i].Item1, shots.Hits[i].X - x0, 9);
            Assert.Equal(Box[i].Item2, shots.Hits[i].Y - y0, 9);
        }
        Assert.Equal(2.0, shots.Poa!.Value.X - x0, 9);
        Assert.Equal(1.0, shots.Poa!.Value.Y - y0, 9);
        // no hit, no group
        Assert.Null(Stats.ShotsOf("S", sheet, new ShotGroup("empty")));
    }

    [Fact]
    public void The_sheet_shows_the_cores_figures_in_GMPs_shot_group_format()
    {
        using var f = new Fixture(TwoSheets);
        Assert.Equal(3, f.Vm.Groups.Count);
        Assert.True(f.Vm.HasGroups);
        Assert.Equal("", f.Vm.LoadNote);
        Assert.Equal("A", f.Vm.Selected!.Group);
        var sp = f.Vm.Spread!;
        var core = Stats.Of([f.Item("A").Shots])!;
        Assert.Equal(core, sp);
        Assert.Equal(Math.Sqrt(25.0 / 6), sp.Sigma.Value, 9);
        Assert.Equal(f.Vm.Len(sp.SdX.Value, GroupUnit.Mm, 100), f.Vm.StatLines.Single(l => l.Figure == Loc.T("GroupStats.FigSdX")).Value);
        Assert.Equal(ShotGroupText.Length(2.5, false) + " · " + ShotGroupText.Moa(2.5, 100) + " · " + ShotGroupText.Mil(2.5, 100),
            f.Vm.StatLines.Single(l => l.Figure == Loc.T("GroupStats.FigMeanRadius")).Value);
        Assert.Equal(Loc.F("GroupStats.Few", ShotStats.FewShots), f.Vm.FewNote);
        // the default size rows, and they are the core's
        Assert.Equal([3, 5, 10], f.Vm.Sizes.Select(z => z.Shots));
        Assert.Equal(Stats.Expected(sp.Sigma.Value, sp.Df, 5), f.Vm.Sizes[1]);
        Assert.Equal(3, f.Vm.SizeLines.Count);
        // imperial: inches
        f.Vm.SetUnits(UnitSet.Imperial);
        Assert.Equal(ShotGroupText.Length(2.5, true) + " · " + ShotGroupText.Moa(2.5, 100) + " · " + ShotGroupText.Mil(2.5, 100),
            f.Vm.StatLines.Single(l => l.Figure == Loc.T("GroupStats.FigMeanRadius")).Value);
    }

    [Fact]
    public void The_group_shown_and_the_groups_together_are_kept_per_load_one_undo_step_each()
    {
        using var f = new Fixture(TwoSheets);
        f.Vm.Selected = f.Item("B");
        Assert.Equal(("W41 one", "B"), (f.Record!.Shown.Sheet, f.Record.Shown.Group));
        f.Vm.ShowTogetherCommand.Execute(null);
        Assert.Null(f.Vm.Spread);
        Assert.Equal(Loc.T("GroupStats.PickTogether"), f.Vm.SpreadNote);
        var a = f.Item("A");
        a.On = true;
        Assert.Same(a, f.Item("A"));   // the box just ticked stays (and keeps the keyboard focus)
        f.Item("B").On = true;
        Assert.Equal(2, f.Record!.Together.Count);
        Assert.Equal(Stats.Of([f.Item("A").Shots, f.Item("B").Shots]), f.Vm.Spread);
        Assert.Equal(10, f.Vm.Spread!.Df);
        // C was shot at 200 m: taken with them, everything is in mil
        f.Item("C").On = true;
        Assert.Equal(GroupUnit.Mil, f.Vm.Spread!.Unit);
        Assert.Contains(Loc.T("GroupStats.InMil"), f.Vm.SpreadNote);
        f.Vm.Undo();
        Assert.Equal(2, f.Record!.Together.Count);
        Assert.False(f.Item("C").On);
        Assert.Equal(GroupUnit.Mm, f.Vm.Spread!.Unit);
        f.Vm.Redo();
        Assert.True(f.Item("C").On);
        // opened again, the choices are back
        var again = new GroupStatsViewModel { Store = () => f.Store, CurrentLoad = () => f.Load };
        again.Open(UnitSet.Metric);
        Assert.Equal("B", again.Selected!.Group);
        Assert.Equal(3, again.Groups.Count(g => g.On));
    }

    [Fact]
    public void The_shots_box_adds_a_size_row_and_refuses_what_it_cannot_draw()
    {
        using var f = new Fixture(TwoSheets);
        f.Vm.ShotsText = "7";
        Assert.True(f.Vm.HasDraft);
        Assert.True(f.Vm.Commit());
        Assert.False(f.Vm.HasDraft);
        Assert.Equal(7, f.Record!.Shots);
        Assert.Equal([3, 5, 7, 10], f.Vm.Sizes.Select(z => z.Shots));
        foreach (var bad in new[] { "1", "51", "4.5", "x" })
        {
            f.Vm.ShotsText = bad;
            Assert.False(f.Vm.Commit(), bad);
            Assert.True(f.Vm.ShotsBad, bad);
            Assert.Equal(7, f.Record!.Shots);
        }
        f.Vm.ShotsText = "";
        Assert.True(f.Vm.Commit());
        Assert.Equal(0, f.Record!.Shots);
        Assert.Equal([3, 5, 10], f.Vm.Sizes.Select(z => z.Shots));
        Assert.Equal(0, GroupStatsViewModel.ReadShots(" "));
        Assert.Equal(50, GroupStatsViewModel.ReadShots("50"));
    }

    [Fact]
    public void The_ladder_reads_each_steps_point_of_impact_from_its_point_of_aim_by_charge()
    {
        double loadGr = 0;
        using var f = new Fixture(s =>
        {
            loadGr = LoadEdit.GetBase(s.Doc, Fields.Charge) / Grain;
            string N(double d) => (loadGr + d).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " gr";
            // the names say the charge; the steps climb 3 mm a step, the low one is shot last
            ShotGroups.Add(s.Doc, Sheet("W41 ladder", 100,
                (N(1.0), (0, 0), [(0, 6), (2, 6), (0, 8), (2, 8)]),
                (N(-1.0), (0, 0), [(0, 0), (2, 0), (0, 2), (2, 2)]),
                (N(0.0), (0, 0), [(0, 3), (2, 3), (0, 5), (2, 5)])));
            ShotGroups.Add(s.Doc, Sheet("W41 one", 100, ("A", null, Box)));
        }, UnitSet.Imperial);
        Assert.True(loadGr > 0);
        f.Vm.ShowLadderCommand.Execute(null);
        Assert.True(f.Vm.IsLadder);
        Assert.Equal("W41 ladder", f.Vm.LadderSheet!.Sheet);   // the sheet with the most groups
        Assert.Equal(3, f.Vm.Charges.Count);
        Assert.All(f.Vm.Charges, b => Assert.NotEqual("", b.Placeholder));
        Assert.True(f.Vm.HasLadder);
        var read = f.Vm.LadderResult!;
        Assert.True(read.FromPoa);
        Assert.Equal(GroupUnit.Mm, read.Unit);
        Assert.Equal([1.0, 4.0, 7.0], read.Rows.Select(r => Math.Round(r.Up, 9)));
        Assert.All(read.Rows, r => Assert.Equal(1.0, r.Right, 9));
        Assert.Equal([3.0, 3.0], read.Rows.Skip(1).Select(r => Math.Round(r.Shift!.Value, 9)));
        Assert.Equal(read.Rows.Select(r => r.ChargeKg).Order(), read.Rows.Select(r => r.ChargeKg));
        Assert.Equal(Math.Round(loadGr - 1, 1, MidpointRounding.AwayFromZero) * Grain, read.Rows[0].ChargeKg, 6);   // as the name says it
        Assert.Equal(3, f.Vm.LadderLines.Count);
        Assert.Equal(3, f.Vm.LadderChart.Points.Count);
        Assert.Equal("in", f.Vm.LadderChart.LengthUnit);
        Assert.Equal(7 / 25.4, f.Vm.LadderChart.Points[2].Up, 9);
        Assert.Equal(Math.Round(loadGr + 1, 1), f.Vm.LadderChart.Points[2].Charge, 6);
        Assert.Equal(Loc.T("GroupStats.FromPoa"), f.Vm.LadderNote);
        Assert.Equal(9, read.Df);
        Assert.DoesNotContain("–", f.Vm.LadderLines[1].Shift);

        // a typed charge wins over the name's and moves the step; one undo step
        var box = f.Vm.Charges.Single(b => b.Group == read.Rows[0].Group);
        box.Text = (loadGr + 2).ToString("0.0", Loc.Culture);
        Assert.True(f.Vm.Commit());
        Assert.Equal(Math.Round(loadGr + 2, 1, MidpointRounding.AwayFromZero) * Grain, GroupStatsStore.ChargeOf(f.Record!, "W41 ladder", box.Group)!.Value, 6);
        Assert.Equal(box.Group, f.Vm.LadderResult!.Rows[^1].Group);
        f.Vm.Undo();   // the record may go with it: it was the first choice kept for this load
        Assert.Null(f.Record is { } kept ? GroupStatsStore.ChargeOf(kept, "W41 ladder", box.Group) : null);
        Assert.Equal(box.Group, f.Vm.LadderResult!.Rows[0].Group);
        // a charge that does not read stays as typed, marked, and nothing is written
        box.Text = "lots";
        Assert.False(f.Vm.Commit());
        Assert.True(box.Bad);
        Assert.True(f.Vm.HasDraft);
        box.Text = "";
        Assert.True(f.Vm.Commit());
        // the other sheet: one group is no ladder
        f.Vm.LadderSheet = f.Vm.Sheets.Single(c => c.Sheet == "W41 one");
        Assert.False(f.Vm.HasLadder);
        Assert.Equal(Loc.T("GroupStats.LadderNeeds"), f.Vm.LadderNote);
        Assert.Equal("W41 one", f.Record!.LadderSheet);
    }

    [Fact]
    public void Without_a_load_or_groups_the_sheet_says_so_and_an_unsaved_choice_stays_loose()
    {
        Loc.Use("en");
        var store = new SideStore(TestHome.NewFolder("groupstats-none"));
        var vm = new GroupStatsViewModel { Store = () => store, CurrentLoad = () => null };
        vm.Open(UnitSet.Metric);
        Assert.Equal(Loc.T("GroupStats.NoLoad"), vm.LoadNote);
        Assert.False(vm.HasGroups);
        vm.Close();
        using var f = new Fixture();
        Assert.Equal(Loc.T("GroupStats.NoGroups"), f.Vm.LoadNote);
        Assert.False(f.Vm.ShowsSpread);
        f.Vm.ShowLadderCommand.Execute(null);
        Assert.False(f.Vm.HasLadder);
        Assert.Equal("", f.Vm.LadderNote);
        f.Vm.Close();
        Assert.False(f.Vm.IsOpen);
    }

    [Fact]
    public void The_store_tidies_counts_charges_and_one_record_per_load()
    {
        var f = new GroupStatsFile { Schema = GroupStatsStore.Schema };
        var link = LoadLinks.Of("/loads/a.grtload", new LoadIdentity("C", "B", "P", "a"));
        var r = GroupStatsStore.For(f, link, _ => true);
        GroupStatsStore.SetCharge(r, "S", "G", 0.0027);
        GroupStatsStore.SetCharge(r, "S", "G", 0.0028);
        GroupStatsStore.SetCharge(r, "S", "H", 5);   // over a kilogram: refused
        GroupStatsStore.SetTogether(r, "S", "G", true);
        GroupStatsStore.SetTogether(r, "S", "G", true);
        r.Shots = 99;
        f.Loads.Add(GroupStatsStore.Copy(r));
        f.Loads[1].LadderSheet = "last";
        GroupStatsStore.Tidy(f);
        var only = Assert.Single(f.Loads);
        Assert.Equal("last", only.LadderSheet);
        Assert.Equal(0, only.Shots);
        Assert.Equal(0.0028, GroupStatsStore.ChargeOf(only, "S", "G"));
        Assert.Null(GroupStatsStore.ChargeOf(only, "S", "H"));
        Assert.Single(only.Together);
        GroupStatsStore.SetCharge(only, "S", "G", null);
        Assert.Null(GroupStatsStore.ChargeOf(only, "S", "G"));
        // a moved load's record follows it; written and read back
        var store = new SideStore(TestHome.NewFolder("groupstats-store-rt"));
        var book = GroupStatsStore.Open(store);
        Assert.True(book.Change(x => { var y = GroupStatsStore.For(x, link); y.Shots = 12; y.LadderSheet = "L"; }, out var p), p?.Message);
        var back = store.Read(GroupStatsStore.Kind).Data;
        Assert.Equal((12, "L"), (back.Loads[0].Shots, back.Loads[0].LadderSheet));
        Assert.Contains("\"ladderSheet\"", File.ReadAllText(store.PathOf(GroupStatsStore.Name)));
        Assert.DoesNotContain("NaN", JsonSerializer.Serialize(back, SideStore.Json));
    }

    [Fact]
    public void The_sheets_words_give_no_load_advice()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(d!.FullName, "src", "Ogive", "Lang", "en.json")))
            ?? throw new InvalidOperationException();
        var mine = en.Where(kv => kv.Key.StartsWith("GroupStats.", StringComparison.Ordinal)).ToList();
        Assert.True(mine.Count > 70);
        foreach (var (k, v) in mine)
        {
            foreach (var word in new[] { "safe", "best", "recommend", "optimal", "GRT", "CUP" })
                Assert.DoesNotContain(word, v, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Contains("model estimate", en["GroupStats.ModelEstimate"], StringComparison.OrdinalIgnoreCase);
    }
}
