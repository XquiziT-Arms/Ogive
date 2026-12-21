using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;

namespace Ogive.Tests;

/// <summary>0.8's ladder additions against GMP: the two-input ladder's cells, the barrel-time nodes on a ladder, and
/// the sensitivity's barrel-time bars and pairs. Every number is GMP's own run of the same load.</summary>
public sealed class LadderGridTests
{
    static XDocument Xml(string name) => GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static Settings Bnp1()
    {
        var store = Bnp1PowderStore.Load(Path.Combine(TestHome.NewFolder("gmp-store"), "bnp1-powders.json"));
        return new Settings { Model = InteriorModel.Bnp1, Bnp1Powder = store.Resolve, Bnp1HeatLoss = 1, Bnp1Covolume = true };
    }

    public static IEnumerable<TheoryDataRow<string, GridDown>> GridCases()
    {
        foreach (var name in GmpLoads.Examples)
        {
            yield return new(name, GridDown.SeatingDepth);
            yield return new(name, GridDown.Oal);
        }
    }

    [Theory]
    [MemberData(nameof(GridCases))]
    public void Every_cell_equals_GMPs_ladder_step_for_the_load_edited_on_the_canvas(string name, GridDown down)
    {
        var xml = Xml(name);
        var field = LadderGrid.Field(down);
        var doc = new LoadDocument(new XDocument(xml));
        double mc = LoadEdit.GetBase(doc, Fields.Charge), own = LoadEdit.GetBase(doc, field);
        double[] charges = [mc * 0.94, mc * 0.97, mc, mc * 1.03];
        double[] downs = down == GridDown.Oal ? [own - 0.0005, own, own + 0.0005] : [own * 0.85, own, own * 1.15];
        var heard = new List<int>();
        var grid = LadderGrid.Run(xml, new Settings(), down, charges, downs, heard.Add, Ct);

        Assert.True(grid.Complete);
        Assert.Equal([0, 1, 2], heard);
        Assert.Equal(own, grid.LoadDown);
        for (int r = 0; r < downs.Length; r++)
        {
            var edited = new LoadDocument(new XDocument(xml));
            LoadEdit.SetBase(edited, field, downs[r]);   // the canvas's own write, with the depth/OAL link
            // the load's own row is the load as it is, nothing written back (writing the OAL back
            // relinks the seating depth, which the file may hold a hair off glen + case length − OAL)
            var rowLoad = downs[r] == own ? xml : edited.Snapshot();
            for (int c = 0; c < charges.Length; c++)
            {
                var gmp = LadderDriver.RunAt(rowLoad, new Settings(), charges[c]);
                var cell = grid.Cell(r, c)!;
                Assert.Equal(charges[c], cell.ChargeKg);
                Assert.Equal(gmp.MuzzleVelocity, cell.VelocityMs);
                Assert.Equal(gmp.MaxPressure, cell.PressureBar);
                Assert.Equal(gmp.MuzzleTime, cell.Sim.Result.MuzzleTime);
                Assert.Equal(gmp.LoadRatio, cell.Sim.Result.LoadRatio);
                Assert.Equal(gmp.MuzzleTime, LadderGrid.Value(cell, GridShow.BarrelTime));
                Assert.Equal(gmp.LoadRatio, LadderGrid.Value(cell, GridShow.Fill));
            }
        }
        // the load's own row is the charge ladder of the load itself
        var plain = LadderSweep.Run(xml, new Settings(), charges[0], charges[^1], 4, Ct);
        for (int c = 0; c < charges.Length; c++) Assert.Equal(plain.Points[c].PressureBar, grid.Cell(1, c)!.PressureBar, 9);
        // the rows are different loads
        Assert.NotEqual(grid.Cell(0, 2)!.PressureBar, grid.Cell(2, 2)!.PressureBar);
    }

    [Fact]
    public void In_BNP1_mode_every_cell_uses_the_loads_own_burn_rate_and_the_load_row_equals_GMPs_ladder()
    {
        var name = GmpLoads.Examples[0];
        var xml = Xml(name);
        var settings = Bnp1();
        var doc = new LoadDocument(new XDocument(xml));
        double mc = LoadEdit.GetBase(doc, Fields.Charge), own = LoadEdit.GetBase(doc, Fields.SeatingDepth);
        double[] charges = [mc * 0.97, mc, mc * 1.02];
        var grid = LadderGrid.Run(xml, settings, GridDown.SeatingDepth, charges, [own], null, Ct);
        for (int c = 0; c < charges.Length; c++)
        {
            var gmp = LadderDriver.RunAt(xml, settings, charges[c]);
            Assert.Equal(gmp.MaxPressure, grid.Cell(0, c)!.PressureBar);
            Assert.Equal(gmp.MuzzleVelocity, grid.Cell(0, c)!.VelocityMs);
        }
    }

    [Fact]
    public void A_cancelled_grid_stops_between_cells()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => LadderGrid.Run(xml, new Settings(), GridDown.SeatingDepth, [0.003], [0.008], null, cancel.Token));
    }

    // ── barrel-time nodes along a ladder ───────────────────────────────────────────────────────────

    public static IEnumerable<TheoryDataRow<string, bool>> NodeCases()
    {
        foreach (var name in GmpLoads.Examples)
        {
            yield return new(name, true);
            yield return new(name, false);
        }
    }

    [Theory]
    [MemberData(nameof(NodeCases))]
    public void Nodes_on_a_charge_ladder_are_GMPs_node_times_at_the_charge_GMPs_OBT_search_finds(string name, bool half)
    {
        var xml = Xml(name);
        var settings = new Settings();   // GMP's engine settings never carry the half nodes (I3)
        double mc = LoadEdit.GetBase(new LoadDocument(new XDocument(xml)), Fields.Charge);
        // a wide ladder, so it passes at least one node
        var sweep = LadderSweep.Run(xml, settings, mc * 0.8, mc * 1.1, 31, Ct);
        var nodes = LadderNodes.Of(sweep, half);
        Assert.NotEmpty(nodes);
        double barrel = sweep.Points.First(p => p.Valid).Sim.BarrelLengthM;
        var gmpNodes = Obt.Nodes(barrel, 1, half);
        foreach (var node in nodes)
        {
            Assert.True(node.Node.Number >= ObtTool.FirstListedNode);
            // the node's time is GMP's, for this barrel
            var gmp = gmpNodes.Single(n => n.Number == node.Node.Number);
            Assert.Equal(gmp.Time, node.TimeMs, 12);
            Assert.Equal(ObtTool.Level(gmp), node.Level);
            // and the charge is where GMP's own search (the OBT window's "adjust charge") lands, to its 0.01 gr grid
            var found = ObtTool.AdjustCharge(xml, settings, gmp.Time, Ct);
            Assert.False(found.Failed);
            Assert.InRange(node.Value, found.ChargeKg - ChargeSearch.StepKg - Units.Grain * 0.02, found.ChargeKg + Units.Grain * 0.02);
        }
        // in order along the ladder, and half nodes only when listed
        Assert.Equal(nodes.OrderBy(n => n.Value).Select(n => n.Value), nodes.Select(n => n.Value));
        if (half)
        {
            // GMP lists a half node between every two full ones, so a ladder that passes two full nodes passes a half one
            var fulls = nodes.Where(n => !n.Node.IsHalf).ToList();
            if (fulls.Count >= 2) Assert.Contains(nodes, n => n.Node.IsHalf && n.Value > fulls[0].Value && n.Value < fulls[^1].Value);
        }
        else Assert.DoesNotContain(nodes, n => n.Node.IsHalf);
    }

    /// <summary>Since GMP's app puts its OBT "Include half-nodes" in the engine's settings, on unless
    /// saved off, so the result's optimal barrel time follows it. Ogive's choice goes there too, and to the ladder's
    /// node marks; changing it runs the open loads again.</summary>
    [Fact]
    public void Half_nodes_go_from_the_setting_to_the_ladders_node_marks_and_to_the_engine_as_in_GMP()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.Canvas.HalfNodes);                 // GMP's default for its barrel-time window
        Assert.True(shell.Ladder.HalfNodes);
        Assert.True(shell.Settings.HalfNodes);               // GMP's app: on unless saved off (Bnp1Startup.HalfNodes)
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        var settings = shell.Session!.Settings;
        Assert.True(settings.HalfNodes);
        shell.Canvas.UseFullNodesCommand.Execute(null);
        Assert.False(shell.Ladder.HalfNodes);
        Assert.False(shell.Prefs.HalfNodes);
        Assert.NotSame(settings, shell.Session!.Settings);   // the engine runs again with the choice
        Assert.All(shell.Tabs, t => Assert.False(t.Session.Settings.HalfNodes));
        shell.Canvas.UseHalfNodesCommand.Execute(null);
        Assert.True(shell.Ladder.HalfNodes);
        Assert.True(shell.Prefs.HalfNodes);
        Assert.All(shell.Tabs, t => Assert.True(t.Session.Settings.HalfNodes));
    }

    [Fact]
    public void Nodes_on_a_barrel_ladder_use_each_steps_own_barrel()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        var settings = new Settings();
        double own = LoadEdit.GetBase(new LoadDocument(new XDocument(xml)), Fields.BarrelLength);
        var sweep = LadderSweep.Run(LadderAxis.BarrelLength, xml, settings, own * 0.6, own * 1.3, 15, Ct);
        foreach (var node in LadderNodes.Of(sweep))
        {
            // at the marked barrel length, GMP's node time for that barrel matches the interpolated time closely
            var gmp = Obt.Nodes(node.Value, 1, true).Single(n => n.Number == node.Node.Number);
            Assert.Equal(gmp.Time, node.TimeMs, 6);
        }
    }

    // ── sensitivity: barrel time, and two inputs together ─────────────────────────────────────────

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void Barrel_time_bars_are_GMPs_barrel_time_with_the_input_one_percent_off(string name)
    {
        var xml = Xml(name);
        var settings = new Settings();
        var now = Simulation.Run(xml, settings);
        var e = Sensitivity.Of(xml, now, settings, [], Ct);
        Assert.Contains(e.Rows, r => r.BarrelTime > 0);
        foreach (var row in e.Rows)
        {
            double v = LoadEdit.GetBase(new LoadDocument(new XDocument(xml)), row.Field);
            double Gmp(double factor)
            {
                var d = new LoadDocument(new XDocument(xml));
                LoadEdit.SetBase(d, row.Field, v * factor);
                return Interior.Run(d.Snapshot(), settings).MuzzleTime / now.Result.MuzzleTime - 1;
            }
            Assert.Equal(Gmp(1 + Sensitivity.Step), row.BarrelTimeUp, 12);
            Assert.Equal(Gmp(1 - Sensitivity.Step), row.BarrelTimeDown, 12);
        }
        // more powder: the bullet leaves sooner
        var charge = e.Rows.Single(r => r.Field == Fields.Charge);
        Assert.True(charge.BarrelTimeUp < 0 && charge.BarrelTimeDown > 0);
    }

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void A_pair_of_inputs_changed_together_is_GMPs_run_of_the_load_with_both_changed(string name)
    {
        var xml = Xml(name);
        var settings = new Settings();
        var now = Simulation.Run(xml, settings);
        var pair = Sensitivity.Pair(xml, now, settings, Fields.Charge, Fields.SeatingDepth, Ct)!;
        Assert.NotNull(pair);
        var doc = new LoadDocument(new XDocument(xml));
        double mc = LoadEdit.GetBase(doc, Fields.Charge), depth = LoadEdit.GetBase(doc, Fields.SeatingDepth);
        for (int i = 0; i < pair.Steps.Count; i++)
            for (int j = 0; j < pair.Steps.Count; j++)
            {
                var d = new LoadDocument(new XDocument(xml));
                LoadEdit.SetBase(d, Fields.Charge, mc * (1 + pair.Steps[i]));
                LoadEdit.SetBase(d, Fields.SeatingDepth, depth * (1 + pair.Steps[j]));
                var gmp = Interior.Run(d.Snapshot(), settings);
                Assert.Equal(gmp.MaxPressure / now.Result.MaxPressure - 1, pair.Change(i, j, SenseQuantity.Pressure)!.Value, 12);
                Assert.Equal(gmp.MuzzleVelocity / now.Result.MuzzleVelocity - 1, pair.Change(i, j, SenseQuantity.Velocity)!.Value, 12);
                Assert.Equal(gmp.MuzzleTime / now.Result.MuzzleTime - 1, pair.Change(i, j, SenseQuantity.BarrelTime)!.Value, 12);
            }
        // the middle is the load itself
        Assert.Equal(0, pair.Change(2, 2, SenseQuantity.Pressure)!.Value, 12);
        // the same input twice is no pair
        Assert.Null(Sensitivity.Pair(xml, now, settings, Fields.Charge, Fields.Charge, Ct));
    }
}
