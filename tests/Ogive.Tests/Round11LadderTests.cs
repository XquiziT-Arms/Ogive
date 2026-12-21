using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Ladder;

namespace Ogive.Tests;

/// <summary>The ladder starts from the load's own saved ladder, step for step GMP's
/// <c>LadderDriver.Compute</c>, and "the load as it is" is always a real step with the canvas's numbers.</summary>
public sealed class Round11LadderTests
{
    const string Brux = "003 Brux-01 284 Shehane 180 RL16-Lapua 8.5T.grtload";   // laddercnt 5, even steps
    const string Custom = "083 6Step.grtload";                                     // laddercnt 6, own <laddersteps>
    const string NoLadder = "000 6.5 CM 144 H4350.grtload";                        // laddercnt 1

    static XDocument Xml(string name) => GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();

    static void Same(Result gmp, Result ours)
    {
        Assert.Equal(gmp.MuzzleVelocity, ours.MuzzleVelocity);
        Assert.Equal(gmp.MaxPressure, ours.MaxPressure);
        Assert.Equal(gmp.MuzzleTime, ours.MuzzleTime);
        Assert.Equal(gmp.BulletLeadTime10Pmax, ours.BulletLeadTime10Pmax);
        Assert.Equal(gmp.LoadRatio, ours.LoadRatio);
        Assert.Equal(gmp.z, ours.z);
    }

    [Theory]
    [InlineData(Brux)]
    [InlineData(Custom)]
    public void The_saved_ladder_is_GMPs_ladder_step_for_step(string name)
    {
        var xml = Xml(name);
        var gmp = LadderDriver.Compute(xml, new Settings());
        Assert.NotEmpty(gmp.Steps);

        var charges = LadderSweep.SavedCharges(xml);
        Assert.NotNull(charges);
        Assert.Equal(gmp.Steps.Count + 1, charges!.Count);
        var sweep = LadderSweep.Run(xml, new Settings(), charges, TestContext.Current.CancellationToken);

        // lowest first, then the load's own charge on top, as GMP runs it
        for (int i = 0; i < gmp.Steps.Count; i++)
        {
            var step = gmp.Steps[gmp.Steps.Count - 1 - i];
            Assert.Equal(step.ChargeKg, sweep.Points[i].Value);
            Same(step.Result, sweep.Points[i].Sim.Result);
        }
        Assert.Equal(gmp.MainChargeKg, sweep.Points[^1].Value);
        Same(gmp.Main, sweep.Points[^1].Sim.Result);
        Assert.Equal(sweep.Points.Count - 1, sweep.LoadIndex);
    }

    [Fact]
    public void A_load_without_a_ladder_or_with_a_wrong_one_has_no_saved_ladder()
    {
        Assert.Null(LadderSweep.SavedCharges(Xml(NoLadder)));

        // a ladder whose steps reach the charge has a step at or below 0: the engine cannot run it, Ogive's own range is used
        var xml = Xml(Brux);
        var p = xml.Descendants("propellant").First();
        var mc = p.Elements("input").First(e => (string?)e.Attribute("name") == "mc");
        var lmc = p.Elements("input").First(e => (string?)e.Attribute("name") == "laddermc");
        lmc.SetAttributeValue("value", mc.Attribute("value")!.Value);
        Assert.True(LadderDriver.LadderError(GrtLoad.Parse(xml).P, GrtLoad.LadderSteps(xml)));
        Assert.Null(LadderSweep.SavedCharges(xml));
    }

    /// <summary>I1: GMP runs a saved ladder it marks as wrong (LadderDriver.Compute never asks
    /// LadderError: laddermc × laddercnt reaching the charge is only a note), so Ogive runs the same steps and says so.</summary>
    [Fact]
    public void A_ladder_GMP_marks_as_wrong_still_runs_GMPs_steps()
    {
        var xml = Xml(Brux);
        var p = xml.Descendants("propellant").First();
        var mc = p.Elements("input").First(e => (string?)e.Attribute("name") == "mc");
        var lmc = p.Elements("input").First(e => (string?)e.Attribute("name") == "laddermc");
        double charge = double.Parse(mc.Attribute("value")!.Value, System.Globalization.CultureInfo.InvariantCulture);
        lmc.SetAttributeValue("value", (charge / 4.5).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        var (_, prop) = GrtLoad.Parse(xml);
        Assert.Equal(5, prop.laddercnt);
        Assert.True(LadderDriver.LadderError(prop, GrtLoad.LadderSteps(xml)));
        Assert.True(LadderSweep.SavedLadderWrong(xml));

        var gmp = LadderDriver.Compute(xml, new Settings());
        Assert.Equal(4, gmp.Steps.Count);
        Assert.All(gmp.Steps, st => Assert.True(st.ChargeKg > 0));
        var charges = LadderSweep.SavedCharges(xml);
        Assert.NotNull(charges);
        Assert.Equal(gmp.Steps.Select(st => st.ChargeKg).Reverse().Append(gmp.MainChargeKg), charges!);
        Assert.False(LadderSweep.SavedLadderWrong(Xml(Brux)));
    }

    [Fact]
    public async Task The_ladder_screen_opens_on_the_saved_ladder_and_leaves_it_when_the_range_changes()
    {
        using var session = LoadSession.Open(GmpLoads.Path_(Brux));
        var posted = new List<Action>();
        var ladder = new LadderViewModel { Post = a => { lock (posted) posted.Add(a); } };
        ladder.Attach(session, UnitSet.Metric);
        ladder.RefreshNow();

        var gmp = LadderDriver.Compute(session.Doc.Snapshot(), session.Settings);
        Assert.True(ladder.Sweep!.Saved);
        Assert.Equal(gmp.Steps.Count + 1, ladder.Rows.Count);
        Assert.Equal(Loc.F("Ladder.SavedStepCount", ladder.Rows.Count), ladder.CountText);
        var load = Assert.Single(ladder.Rows, r => r.IsLoad);
        Assert.Equal(ladder.Rows.Count - 1, load.Index);
        Assert.Equal(load.Index, ladder.Selected);

        // a range of the user's own: the even range, the load still a step of it
        ladder.Step.Nudge(1);
        ladder.RefreshNow();
        Assert.False(ladder.Sweep!.Saved);
        Assert.Equal(Loc.F("Ladder.StepCount", ladder.Rows.Count), ladder.CountText);
        Assert.Single(ladder.Rows, r => r.IsLoad);
        await Task.CompletedTask;
    }

    /// <summary>The saved ladder is GMP's own also when the load asks for more steps than GMP
    /// runs (laddercnt 20) and when it has fewer saved gaps than steps asked for (laddercnt 10 on a 6-step ladder).</summary>
    [Theory]
    [InlineData(Brux, 20)]
    [InlineData(Custom, 10)]
    [InlineData(Custom, 3)]
    public void An_odd_step_count_still_gives_GMPs_steps(string name, int count)
    {
        var xml = Xml(name);
        var p = xml.Descendants("propellant").First();
        p.Elements("input").First(e => (string?)e.Attribute("name") == "laddercnt").SetAttributeValue("value", count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var gmp = LadderDriver.Compute(xml, new Settings());
        var charges = LadderSweep.SavedCharges(xml);
        if (gmp.Steps.Count == 0 || gmp.Steps.Any(st => !(st.ChargeKg > 0))) { Assert.Null(charges); return; }
        Assert.NotNull(charges);
        Assert.Equal(gmp.Steps.Select(st => st.ChargeKg).Reverse().Append(gmp.MainChargeKg), charges!);
    }

    /// <summary>In grains: a saved step goes into the load as GMP's own charge, to the
    /// last bit, and the range boxes hold the saved range on their 0.1 gr grid, so the user's first nudge gives a grid
    /// of whole tenths.</summary>
    [Fact]
    public void A_saved_step_applies_exactly_and_the_range_leaves_it_on_the_grid()
    {
        using var session = LoadSession.Open(GmpLoads.Path_(Brux));
        var ladder = new LadderViewModel { Post = a => a() };
        ladder.Attach(session, UnitSet.Imperial);
        ladder.RefreshNow();
        Assert.True(ladder.Sweep!.Saved);
        double gmpStep = ladder.Sweep.Points[0].Value;
        ladder.Select(0);
        Assert.True(ladder.ApplySelected());
        Assert.Equal(gmpStep, session.GetBase(Fields.Charge));

        using var other = LoadSession.Open(GmpLoads.Path_(Brux));
        var fresh = new LadderViewModel { Post = a => a() };
        fresh.Attach(other, UnitSet.Imperial);
        fresh.RefreshNow();
        Assert.True(fresh.Sweep!.Saved);
        fresh.Step.Nudge(1);
        fresh.RefreshNow();
        Assert.False(fresh.Sweep!.Saved);
        var grains = LadderExport.AxisUnit(LadderAxis.Charge, UnitSet.Imperial);
        foreach (var pt in fresh.Sweep.Points.Where((_, i) => i != fresh.Sweep.LoadIndex))
        {
            double gr = grains.FromBase(pt.Value) * 10;
            Assert.True(Math.Abs(gr - Math.Round(gr)) < 1e-6, $"{grains.FromBase(pt.Value)} gr is off the 0.1 gr grid");
        }
    }

    public static IEnumerable<TheoryDataRow<string, LadderAxis>> Axes()
    {
        foreach (var name in GmpLoads.Examples)
            foreach (var axis in new[] { LadderAxis.Charge, LadderAxis.SeatingDepth, LadderAxis.BarrelLength })
                yield return new(name, axis);
    }

    /// <summary>U4: the step marked as the load is the load itself, with the canvas's numbers to the last bit, even
    /// when the load's value is off the range's grid (41.30 gr against steps of 0.3 gr, a 24 in barrel against 25 mm).</summary>
    [Theory]
    [MemberData(nameof(Axes))]
    public void The_load_row_is_the_load_as_it_is(string name, LadderAxis axis)
    {
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        var ladder = new LadderViewModel { Axis = axis, Post = a => a() };
        ladder.Attach(session, UnitSet.Metric);
        ladder.Step.Nudge(1);   // the user's own range, so never the saved ladder: an even grid around the load
        ladder.RefreshNow();

        var sweep = ladder.Sweep!;
        Assert.False(sweep.Saved);
        int i = sweep.LoadIndex;
        Assert.True(i >= 0);
        // the value the engine reads from the file (the charge as GMP parses it), within a hair of the field's
        Assert.Equal(LadderSweep.OwnValue(session.Doc.Snapshot(), axis), sweep.Points[i].Value);
        Assert.Equal(session.GetBase(LadderSweep.Field(axis)), sweep.Points[i].Value, 1e-12);
        var canvas = Simulation.Run(session.Doc.Snapshot(), session.Settings);
        Same(canvas.Result, sweep.Points[i].Sim.Result);
        Assert.Single(ladder.Rows, r => r.IsLoad);
        Assert.True(ladder.Rows[i].IsLoad);
    }

    [Fact]
    public void The_load_value_joins_the_steps_once_and_in_order()
    {
        double[] grid = [1.0, 1.3, 1.6, 1.9];
        Assert.Equal([1.0, 1.3, 1.45, 1.6, 1.9], LadderSweep.WithLoad(grid, 1.45));
        // a step a hair from the load becomes the load: no near-twin rows
        Assert.Equal([1.0, 1.3, 1.6 + 1e-9, 1.9], LadderSweep.WithLoad(grid, 1.6 + 1e-9));
        // outside the range, or no value: the steps stay as they are
        Assert.Same(grid, LadderSweep.WithLoad(grid, 2.5));
        Assert.Same(grid, LadderSweep.WithLoad(grid, 0));
    }
}
