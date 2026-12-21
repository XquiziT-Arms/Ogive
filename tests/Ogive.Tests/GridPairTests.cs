using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Ladder;

namespace Ogive.Tests;

/// <summary>0.9's new pairs for the two-input ladder against GMP: charge × powder temperature, charge × barrel
/// length, seating depth × powder temperature and seating depth × barrel length. Every cell is GMP's own run of the
/// load with both inputs written the way the canvas writes them; the temperature is the load's own <c>pt</c>, which
/// GMP's engine reads for every model (and the 1-D ladder runs with).</summary>
public sealed class GridPairTests
{
    static XDocument Xml(string name) => GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static Settings Bnp1()
    {
        var store = Bnp1PowderStore.Load(Path.Combine(TestHome.NewFolder("gmp-store"), "bnp1-powders.json"));
        return new Settings { Model = InteriorModel.Bnp1, Bnp1Powder = store.Resolve, Bnp1HeatLoss = 1, Bnp1Covolume = true };
    }

    static XDocument With(XDocument xml, params (FieldDef Field, double Value)[] edits)
    {
        var doc = new LoadDocument(new XDocument(xml));
        foreach (var (field, value) in edits) LoadEdit.SetBase(doc, field, value);
        return doc.Snapshot();
    }

    static double[] Downs(XDocument xml, GridDown down)
    {
        double own = LoadEdit.GetBase(new LoadDocument(new XDocument(xml)), LadderGrid.Field(down));
        return down == GridDown.Temperature ? [-20, own, 45] : [own - 0.0254, own, own + 0.0254];
    }

    public static IEnumerable<TheoryDataRow<string, GridDown>> ChargeCases()
    {
        foreach (var name in GmpLoads.Examples)
        {
            yield return new(name, GridDown.Temperature);
            yield return new(name, GridDown.BarrelLength);
        }
    }

    [Theory]
    [MemberData(nameof(ChargeCases))]
    public void Charge_across_every_cell_is_GMPs_ladder_step_for_the_load_with_the_row_written_in(string name, GridDown down)
    {
        var xml = Xml(name);
        double mc = LoadEdit.GetBase(new LoadDocument(new XDocument(xml)), Fields.Charge);
        double[] charges = [mc * 0.95, mc, mc * 1.03];
        var downs = Downs(xml, down);
        var grid = LadderGrid.Run(xml, new Settings(), GridAcross.Charge, down, charges, downs, null, Ct);

        Assert.True(grid.Complete);
        Assert.Equal(downs[1], grid.LoadDown);
        for (int r = 0; r < downs.Length; r++)
        {
            var rowLoad = With(xml, (LadderGrid.Field(down), downs[r]));
            for (int c = 0; c < charges.Length; c++)
            {
                var gmp = LadderDriver.RunAt(rowLoad, new Settings(), charges[c]);
                var cell = grid.Cell(r, c)!;
                Assert.Equal(charges[c], cell.ChargeKg);
                Assert.Equal(gmp.MuzzleVelocity, cell.VelocityMs);
                Assert.Equal(gmp.MaxPressure, cell.PressureBar);
                Assert.Equal(gmp.MuzzleTime, cell.Sim.Result.MuzzleTime);
                Assert.Equal(gmp.LoadRatio, cell.Sim.Result.LoadRatio);
            }
        }
        // the rows are different loads: a colder powder or a shorter barrel gives less
        Assert.True(grid.Cell(0, 1)!.VelocityMs < grid.Cell(2, 1)!.VelocityMs);
        // the load's own row is GMP's charge ladder steps of the load as it is
        for (int c = 0; c < charges.Length; c++) Assert.Equal(LadderDriver.RunAt(xml, new Settings(), charges[c]).MaxPressure, grid.Cell(1, c)!.PressureBar, 9);
    }

    [Theory]
    [MemberData(nameof(ChargeCases))]
    public void Seating_depth_across_every_cell_is_GMPs_run_of_the_load_with_both_inputs_written_in(string name, GridDown down)
    {
        var xml = Xml(name);
        double own = LoadEdit.GetBase(new LoadDocument(new XDocument(xml)), Fields.SeatingDepth);
        double[] depths = [own - 0.000254, own, own + 0.000254];
        var downs = Downs(xml, down);
        var grid = LadderGrid.Run(xml, new Settings(), GridAcross.SeatingDepth, down, depths, downs, null, Ct);

        Assert.True(grid.Complete);
        Assert.Equal(own, grid.LoadAcross);
        for (int r = 0; r < downs.Length; r++)
            for (int c = 0; c < depths.Length; c++)
            {
                // the row's input first, then the seating depth (with its OAL link), as the grid writes them
                var edited = With(xml, (LadderGrid.Field(down), downs[r]), (Fields.SeatingDepth, depths[c]));
                var gmp = Interior.Run(edited, new Settings());
                var cell = grid.Cell(r, c)!;
                Assert.Equal(depths[c], cell.Value);
                Assert.Equal(gmp.MuzzleVelocity, cell.VelocityMs);
                Assert.Equal(gmp.MaxPressure, cell.PressureBar);
                Assert.Equal(gmp.MuzzleTime, cell.Sim.Result.MuzzleTime);
            }
        // deeper seating gives more pressure
        Assert.True(grid.Cell(1, 2)!.PressureBar > grid.Cell(1, 0)!.PressureBar);
        // the load's own row is GMP's seating-depth ladder of the load as it is
        var plain = LadderSweep.Run(LadderAxis.SeatingDepth, xml, new Settings(), depths[0], depths[^1], 3, Ct);
        for (int c = 0; c < depths.Length; c++) Assert.Equal(plain.Points[c].PressureBar, grid.Cell(1, c)!.PressureBar, 9);
    }

    [Fact]
    public void A_temperature_row_at_the_loads_charge_is_the_sensitivitys_temperature_sweep()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        double mc = LoadEdit.GetBase(new LoadDocument(new XDocument(xml)), Fields.Charge);
        double[] temps = [-20, 0, 21, 45];
        var grid = LadderGrid.Run(xml, new Settings(), GridAcross.Charge, GridDown.Temperature, [mc], temps, null, Ct);
        var sense = Sensitivity.Of(xml, Simulation.Run(xml, new Settings()), new Settings(), temps, Ct);
        for (int r = 0; r < temps.Length; r++)
        {
            Assert.Equal(sense.Temperature[r].PressureBar, grid.Cell(r, 0)!.PressureBar, 6);
            Assert.Equal(sense.Temperature[r].VelocityMs, grid.Cell(r, 0)!.VelocityMs, 6);
        }
        Assert.True(sense.TemperatureMatters);
    }

    [Theory]
    [InlineData(GridAcross.Charge, GridDown.Temperature)]
    [InlineData(GridAcross.SeatingDepth, GridDown.Temperature)]
    [InlineData(GridAcross.SeatingDepth, GridDown.BarrelLength)]
    public void In_BNP1_mode_a_new_pair_uses_the_loads_own_burn_rate_and_equals_GMPs_runs(GridAcross across, GridDown down)
    {
        var xml = Xml(GmpLoads.Examples[0]);
        var settings = Bnp1();
        var doc = new LoadDocument(new XDocument(xml));
        double first = LoadEdit.GetBase(doc, LadderGrid.Field(across));
        double[] values = across == GridAcross.Charge ? [first * 0.98, first] : [first, first + 0.000254];
        var downs = Downs(xml, down);
        double[] rows = [downs[0], downs[2]];
        var grid = LadderGrid.Run(xml, settings, across, down, values, rows, null, Ct);
        for (int r = 0; r < rows.Length; r++)
            for (int c = 0; c < values.Length; c++)
            {
                var rowLoad = With(xml, (LadderGrid.Field(down), rows[r]));
                var gmp = across == GridAcross.Charge
                    ? LadderDriver.RunAt(rowLoad, settings, values[c])
                    : Interior.Run(With(rowLoad, (Fields.SeatingDepth, values[c])), settings);
                Assert.True(gmp.MaxPressure > 0);
                Assert.Equal(gmp.MaxPressure, grid.Cell(r, c)!.PressureBar);
                Assert.Equal(gmp.MuzzleVelocity, grid.Cell(r, c)!.VelocityMs);
            }
    }

    [Fact]
    public void Seating_depth_cannot_go_across_and_down_at_once()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        Assert.False(LadderGrid.Allowed(GridAcross.SeatingDepth, GridDown.SeatingDepth));
        Assert.False(LadderGrid.Allowed(GridAcross.SeatingDepth, GridDown.Oal));
        Assert.True(LadderGrid.Allowed(GridAcross.SeatingDepth, GridDown.Temperature));
        Assert.True(LadderGrid.Allowed(GridAcross.Charge, GridDown.Oal));
        Assert.Throws<ArgumentException>(() => LadderGrid.Plan(xml, GridAcross.SeatingDepth, GridDown.Oal, [0.008], [0.07]));
    }
}

/// <summary>0.9's pairs on the two-input ladder screen: picking a pair, the ranges each takes, and applying a cell
/// of a new pair as one undo step.</summary>
public sealed class GridPairScreenTests
{
    static string Load(int i) => GmpLoads.Path_(GmpLoads.Examples[i]);

    public static IEnumerable<TheoryDataRow<GridAcross, GridDown, bool>> NewPairs()
    {
        foreach (var (across, down) in LadderGridViewModel.Pairs.Where(p => p.Down is GridDown.Temperature or GridDown.BarrelLength))
        {
            yield return new(across, down, true);
            yield return new(across, down, false);
        }
    }

    [Theory]
    [MemberData(nameof(NewPairs))]
    public void Applying_a_cell_of_a_new_pair_sets_both_inputs_as_one_undo_step(GridAcross across, GridDown down, bool imperial)
    {
        using var s = LoadSession.Open(Load(0));
        var grid = new LadderGridViewModel { Post = Grids.Dropped };
        grid.Attach(s, imperial ? UnitSet.Imperial : UnitSet.Metric);
        grid.SetPair(across, down);
        grid.RefreshNow();
        Assert.True(grid.HasCells);
        var g = grid.Grid!;
        Assert.Equal((across, down), (g.AcrossBy, g.Down));
        FieldDef af = LadderGrid.Field(across), df = LadderGrid.Field(down);
        double ownAcross = s.GetBase(af), ownDown = s.GetBase(df);
        string before = s.Doc.Snapshot().ToString();

        int index = Enumerable.Range(0, g.Downs.Count * g.Across.Count)
            .First(i => g.Cell(i / g.Across.Count, i % g.Across.Count) is { Valid: true } p && p.Sim.Level != PressureLevel.Over
                && Math.Abs(g.Across[i % g.Across.Count] - ownAcross) > 1e-7 && Math.Abs(g.Downs[i / g.Across.Count] - ownDown) > 1e-6);
        grid.Select(index);
        var step = grid.Picked()!;
        Assert.True(grid.Apply(step));
        Assert.Equal(step.AcrossValue, s.GetBase(af), 7);
        Assert.Equal(step.DownValue, s.GetBase(df), 7);
        // the cell is the load now: GMP's run of it gives the cell's numbers
        var gmp = Interior.Run(s.Doc.Snapshot(), s.Settings);
        Assert.Equal(g.Cell(step.Row, step.Column)!.PressureBar, gmp.MaxPressure, 6);
        Assert.Equal(g.Cell(step.Row, step.Column)!.VelocityMs, gmp.MuzzleVelocity, 6);
        s.Undo();
        Assert.Equal(before, s.Doc.Snapshot().ToString());

        // a stale step (the grid ran again) applies nothing
        grid.RefreshNow();
        string now = s.Doc.Snapshot().ToString();
        Assert.False(grid.Apply(step));
        Assert.Equal(now, s.Doc.Snapshot().ToString());
    }

    [Fact]
    public void Seating_depth_across_takes_the_temperature_down_and_seating_down_puts_the_charge_back()
    {
        using var s = LoadSession.Open(Load(0));
        var grid = new LadderGridViewModel { Post = Grids.Dropped };
        grid.Attach(s, UnitSet.Metric);
        Assert.Equal((GridAcross.Charge, GridDown.SeatingDepth), (grid.Across, grid.Down));
        grid.Across = GridAcross.SeatingDepth;
        Assert.Equal((GridAcross.SeatingDepth, GridDown.Temperature), (grid.Across, grid.Down));
        grid.Down = GridDown.BarrelLength;
        Assert.Equal((GridAcross.SeatingDepth, GridDown.BarrelLength), (grid.Across, grid.Down));
        grid.Down = GridDown.Oal;
        Assert.Equal((GridAcross.Charge, GridDown.Oal), (grid.Across, grid.Down));
        // the titles follow, one per pair
        Assert.Equal(LadderGridViewModel.Pairs.Count, LadderGridViewModel.Pairs.Select(p => LadderExport.GridTitle(p.Across, p.Down)).Distinct().Count());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_temperature_range_goes_below_zero_but_not_below_GMPs_lowest(bool imperial)
    {
        using var s = LoadSession.Open(Load(0));
        var grid = new LadderGridViewModel { Post = Grids.Dropped };
        grid.Attach(s, imperial ? UnitSet.Imperial : UnitSet.Metric);
        grid.Down = GridDown.Temperature;
        double from = double.Parse(grid.DownFrom.Text, Loc.Culture);
        Assert.Equal(imperial ? 0 : -20, from);
        grid.DownFrom.Nudge(-1000);
        double lowest = double.Parse(grid.DownFrom.Text, Loc.Culture);
        Assert.Equal(imperial ? -76 : -60, lowest);
        grid.RefreshNow();
        Assert.Equal(Fields.Temperature.Min, grid.Grid!.Downs[0], 1);
        Assert.All(grid.Grid.Rows, r => Assert.NotNull(r));
    }
}
