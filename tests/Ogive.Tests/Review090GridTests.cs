using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Ladder;

namespace Ogive.Tests;

/// <summary>two-input grid: a range longer than the grid holds is never cut short without a word
/// (I6), and the grid's cells stay GMP's runs.</summary>
public sealed class Review090GridTests
{
    static string Load(int i) => GmpLoads.Path_(GmpLoads.Examples[i]);

    static double Num(RangeValue r) => double.Parse(r.Text, Loc.Culture);

    static XDocument With(XDocument xml, params (FieldDef Field, double Value)[] edits)
    {
        var doc = new LoadDocument(new XDocument(xml));
        foreach (var (field, value) in edits) LoadEdit.SetBase(doc, field, value);
        return doc.Snapshot();
    }

    /// <summary>A load at −40 °F (−40 °C) or −30 °C is outside the default temperature range, which widens to take it
    /// in: the grid still reaches the range's hot end, the To box and the rows agree, and the step shown is the gap
    /// between the rows.</summary>
    [Theory]
    [InlineData(true, -40.0)]
    [InlineData(false, -30.0)]
    [InlineData(true, -60.0)]
    public void A_load_outside_the_default_temperature_range_still_gets_the_hot_end(bool imperial, double loadC)
    {
        using var s = LoadSession.Open(Load(0));
        s.SetBase(Fields.Temperature, loadC);
        var grid = new LadderGridViewModel { Post = Grids.Dropped };
        grid.Attach(s, imperial ? UnitSet.Imperial : UnitSet.Metric);
        grid.SetPair(GridAcross.Charge, GridDown.Temperature);
        grid.RefreshNow();
        var g = grid.Grid!;
        var unit = Format.UnitOf(Fields.Temperature, imperial ? UnitSet.Imperial : UnitSet.Metric);

        Assert.InRange(g.Downs.Count, 2, LadderGrid.MaxRows);
        double to = Num(grid.DownTo), from = Num(grid.DownFrom), step = Num(grid.DownStep);
        Assert.True(to >= (imperial ? 120 : 50), $"To {to}");
        // the last row is the To box, the first the From box, and the rows are the step apart
        Assert.Equal(to, unit.FromBase(g.Downs[^1]), 6);
        Assert.Equal(from, unit.FromBase(g.Downs[0]), 6);
        for (int r = 1; r < g.Downs.Count; r++) Assert.Equal(step, unit.FromBase(g.Downs[r]) - unit.FromBase(g.Downs[r - 1]), 6);
        // the load's own temperature is a row
        Assert.Contains(g.Downs, d => Math.Abs(d - loadC) < 1e-6);
        Assert.True(grid.Chart.LoadCell >= 0);

        // the hot end is GMP's ladder step of the load at that temperature
        var xml = s.Doc.Snapshot();
        for (int c = 0; c < g.Across.Count; c += g.Across.Count - 1)
        {
            var gmp = LadderDriver.RunAt(With(xml, (Fields.Temperature, g.Downs[^1])), new Settings(), g.Across[c]);
            Assert.Equal(gmp.MaxPressure, g.Cell(g.Downs.Count - 1, c)!.PressureBar);
            Assert.Equal(gmp.MuzzleVelocity, g.Cell(g.Downs.Count - 1, c)!.VelocityMs);
        }
    }

    /// <summary>A typed range with more rows than the grid holds keeps its From and To: the step widens to fit and the
    /// status line says so.</summary>
    [Fact]
    public void A_typed_range_too_long_for_the_grid_widens_the_step_and_says_so()
    {
        using var s = LoadSession.Open(Load(0));
        var said = new List<string>();
        var grid = new LadderGridViewModel { Post = Grids.Dropped, Say = said.Add };
        grid.Attach(s, UnitSet.Metric);
        grid.SetPair(GridAcross.Charge, GridDown.Temperature);
        grid.DownTo.Commit("60");
        grid.DownFrom.Commit("-40");
        said.Clear();
        grid.DownStep.Commit("5");   // 21 rows at 5 °C
        grid.RefreshNow();
        var g = grid.Grid!;

        Assert.InRange(g.Downs.Count, 2, LadderGrid.MaxRows);
        Assert.Equal(-40, g.Downs[0], 6);
        Assert.Equal(60, g.Downs[^1], 6);
        Assert.Equal(60, Num(grid.DownTo));
        Assert.Equal(10, Num(grid.DownStep));
        Assert.Contains(said, t => t.Contains("10", StringComparison.Ordinal));
    }

    /// <summary>A big charge's default range across (6 % under to 3 % over) has more columns than the grid holds: the
    /// step widens and the range's top is a column.</summary>
    [Fact]
    public void A_big_charges_default_range_across_fits_the_grid()
    {
        using var s = LoadSession.Open(Load(0));
        s.SetBase(Fields.Charge, 0.0064799);   // 100 gr
        var grid = new LadderGridViewModel { Post = Grids.Dropped };
        grid.Attach(s, UnitSet.Imperial);
        grid.RefreshNow();
        var g = grid.Grid!;
        var unit = Format.ChargeUnit(UnitSet.Imperial);

        Assert.InRange(g.Across.Count, 2, LadderGrid.MaxColumns);
        Assert.Equal(Num(grid.AcrossTo), unit.FromBase(g.Across[^1]), 6);
        Assert.True(Num(grid.AcrossTo) >= 102.9, $"To {Num(grid.AcrossTo)}");   // 3 % over, on the 0.3 gr steps
        Assert.Equal(Num(grid.AcrossStep), unit.FromBase(g.Across[1]) - unit.FromBase(g.Across[0]), 6);
    }

    static LadderGridViewModel Opened(LoadSession s, UnitSet units, GridAcross across, GridDown down, List<string>? said = null)
    {
        var grid = new LadderGridViewModel { Post = Grids.Dropped };
        if (said != null) grid.Say = said.Add;
        grid.Attach(s, units);
        grid.SetPair(across, down);
        grid.RefreshNow();
        return grid;
    }

    static int UnderLimitCell(LadderGrid g, Func<int, int, bool>? where = null) =>
        Enumerable.Range(0, g.Downs.Count * g.Across.Count).First(i =>
            g.Cell(i / g.Across.Count, i % g.Across.Count) is { Valid: true } p && p.Sim.Level != PressureLevel.Over
            && (where?.Invoke(i / g.Across.Count, i % g.Across.Count) ?? true));

    /// <summary>Nit 29: once the load changes, Apply is off at once (not live and silent until the grid runs again).</summary>
    [Fact]
    public void A_change_of_the_load_turns_Apply_off_until_the_grid_runs_again()
    {
        using var s = LoadSession.Open(Load(0));
        var grid = Opened(s, UnitSet.Metric, GridAcross.Charge, GridDown.SeatingDepth);
        int index = UnderLimitCell(grid.Grid!);
        grid.Select(index);
        Assert.True(grid.HasSelection);
        s.SetBase(Fields.Charge, s.GetBase(Fields.Charge) * 1.01);
        Assert.False(grid.HasSelection);
        grid.Select(index);
        Assert.False(grid.HasSelection);
        Assert.Null(grid.Picked());
        grid.RefreshNow();
        grid.Select(index);
        Assert.True(grid.HasSelection);
    }

    /// <summary>Nit 30: the temperature range stops at GMP's highest powder temperature, 80 °C (176 °F).</summary>
    [Theory]
    [InlineData(true, 176.0)]
    [InlineData(false, 80.0)]
    public void The_temperature_range_stops_at_GMPs_highest(bool imperial, double highest)
    {
        using var s = LoadSession.Open(Load(0));
        var grid = Opened(s, imperial ? UnitSet.Imperial : UnitSet.Metric, GridAcross.Charge, GridDown.Temperature);
        grid.DownTo.Commit("250");
        Assert.Equal(highest, Num(grid.DownTo));
        grid.DownTo.Nudge(1000);
        Assert.Equal(highest, Num(grid.DownTo));
        grid.RefreshNow();
        Assert.True(grid.Grid!.Downs[^1] <= 80 + 1e-9);
    }

    /// <summary>Nit 31: when the grid changes size, the chosen cell goes back to the load's own (a flat index would
    /// be another cell).</summary>
    [Fact]
    public void A_grid_of_another_size_chooses_the_loads_own_cell_again()
    {
        using var s = LoadSession.Open(Load(0));
        var grid = Opened(s, UnitSet.Imperial, GridAcross.Charge, GridDown.SeatingDepth);
        int cols = grid.Grid!.Across.Count;
        grid.Select(1 * cols + 3);
        grid.AcrossStep.Commit((Num(grid.AcrossStep) * 2).ToString(Loc.Culture));
        grid.RefreshNow();
        Assert.NotEqual(cols, grid.Grid!.Across.Count);
        Assert.Equal(grid.Chart.LoadCell, grid.Selected);
    }

    /// <summary>Nit 33: picking a pair while the page shows the one-input ladder runs nothing; showing the grid runs
    /// it once.</summary>
    [Fact]
    public async Task A_pair_picked_behind_the_one_input_ladder_waits_until_the_grid_is_shown()
    {
        using var s = LoadSession.Open(Load(0));
        var ladder = new LadderViewModel { Post = a => a() };
        ladder.Attach(s, UnitSet.Metric);
        ladder.TwoWay.SetPair(GridAcross.Charge, GridDown.Temperature);
        Assert.Null(ladder.TwoWay.Grid);
        ladder.TwoInputs = true;
        Assert.NotNull(ladder.TwoWay.Grid);
        Assert.Equal(GridDown.Temperature, ladder.TwoWay.Grid!.Down);
        await ladder.TwoWay.Running.WaitAsync(TestContext.Current.CancellationToken);
        ladder.TwoInputs = false;
    }

    /// <summary>Nit 34: a change of units runs the grid again, so its rows are the rounded boxes' values.</summary>
    [Fact]
    public async Task A_change_of_units_runs_the_grid_again_on_the_rounded_range()
    {
        using var s = LoadSession.Open(Load(0));
        var grid = Opened(s, UnitSet.Imperial, GridAcross.Charge, GridDown.Temperature);
        var before = grid.Grid;
        grid.SetUnits(UnitSet.Metric);
        await grid.Running.WaitAsync(TestContext.Current.CancellationToken);
        Assert.NotSame(before, grid.Grid);
        Assert.Equal(Num(grid.DownFrom), grid.Grid!.Downs[0], 6);
        Assert.Equal(Num(grid.DownStep), grid.Grid.Downs[1] - grid.Grid.Downs[0], 6);
    }

    /// <summary>Nit 36: applying a temperature cell says the temperature is the powder's own.</summary>
    [Fact]
    public void Applying_a_temperature_cell_says_it_is_the_powders_temperature()
    {
        using var s = LoadSession.Open(Load(0));
        var said = new List<string>();
        var grid = Opened(s, UnitSet.Metric, GridAcross.Charge, GridDown.Temperature, said);
        double own = s.GetBase(Fields.Temperature);
        grid.Select(UnderLimitCell(grid.Grid!, (r, _) => Math.Abs(grid.Grid!.Downs[r] - own) > 1));
        Assert.True(grid.Apply(grid.Picked()!));
        Assert.Contains(Loc.T("Ladder.GridPowderTemperature"), said[^1]);
    }
}
