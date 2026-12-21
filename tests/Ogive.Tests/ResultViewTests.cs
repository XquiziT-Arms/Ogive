using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Canvas;

namespace Ogive.Tests;

/// <summary>The extra result views show GMP's own numbers: the engine's points for the burn and travel curves, and
/// GMP's node code for barrel time.</summary>
public class ResultViewTests
{
    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void Burn_and_travel_curves_are_the_engines_points(string name)
    {
        var load = GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
        var gmp = Interior.Run(load, new Settings());
        var sim = Simulation.Run(load, new Settings());
        Assert.True(sim.HasNumbers);
        Assert.Equal(gmp.Points.Select(p => p.z), sim.Burnt);
        Assert.Equal(gmp.Points.Select(p => p.xp), sim.TravelM);
        Assert.Equal(gmp.Points.Select(p => p.pressure), sim.PressureBar);
    }

    public static IEnumerable<TheoryDataRow<string, bool>> NodeRows() =>
        GmpLoads.Examples.SelectMany(e => new[] { new TheoryDataRow<string, bool>(e, false), new TheoryDataRow<string, bool>(e, true) });

    [Theory]
    [MemberData(nameof(NodeRows))]
    public void Barrel_time_nodes_are_GMPs(string name, bool halfNodes)
    {
        var load = GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
        var settings = new Settings { HalfNodes = halfNodes };
        var gmp = Interior.Run(load, settings);
        var timing = BarrelTiming.Of(Simulation.Run(load, settings), halfNodes);

        var (listed, nearest) = ObtTool.Listed(Obt.Nodes(GrtLoad.Parse(load).W.xe, gmp.BulletLeadTime10Pmax, halfNodes));
        Assert.NotEmpty(listed);
        Assert.Equal(gmp.BulletLeadTime10Pmax, timing.LeadMs);
        Assert.Equal(listed, timing.Nodes.Select(n => n.Node));
        Assert.Equal(nearest, timing.Nearest?.Node);
        Assert.Equal(listed.Select(n => ObtTool.DeviationText(n.Deviation)), timing.Nodes.Select(n => n.Deviation));
        Assert.Equal(listed.Select(ObtTool.Level), timing.Nodes.Select(n => n.Level));
        // the engine's own pick is the same node whenever it is one of the listed ones (node 1 and up)
        if (nearest != null && gmp.OptimalBarrelTimeNode == nearest.Name) Assert.Equal(gmp.OptimalBarrelTime, timing.Nearest!.TimeMs);
        Assert.Equal(ObtTool.ShotStartTooHigh(load, gmp), timing.ShotStartTooHigh);
    }

    [Fact]
    public void A_load_without_a_result_has_no_timing()
    {
        using var session = LoadSession.New();
        var sim = session.RunNow();
        Assert.False(sim.HasNumbers);
        Assert.Same(BarrelTiming.None, BarrelTiming.Of(sim));
    }

    [Fact]
    public void The_canvas_fills_every_view()
    {
        using var session = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        var canvas = new CanvasViewModel();
        canvas.Attach(session, UnitSet.Metric);
        var sim = session.RunNow();
        canvas.Show(sim);

        Assert.Equal(ResultView.Curves, canvas.View);
        Assert.Equal(sim.Burnt.Select(z => z * 100), canvas.BurnChart.Y);
        Assert.Equal(100, canvas.BurnChart.YMax);
        Assert.Equal(sim.PressureBar, canvas.TravelChart.Y);          // metric: bar, as the engine gives it
        Assert.Equal(sim.TravelM.Length, canvas.TravelChart.X.Length);
        Assert.Contains(canvas.BurnChart.Marks, m => m.Label == "Peak pressure" && m.X == sim.TimeMs[sim.Result.PointIdxPmax]);
        Assert.True(canvas.HasTiming);
        Assert.Single(canvas.TimingRows, r => r.Nearest);
        Assert.Equal(BarrelTiming.Of(sim).Nodes.Select(n => n.Name), canvas.TimingRows.Select(r => r.Name));
        canvas.ShowTimingCommand.Execute(null);
        Assert.True(canvas.IsTiming);
        Assert.False(canvas.IsCurves);
    }
}
