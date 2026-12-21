using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Tests;

/// <summary>The jump planner's numbers are GMP's to the last digit. Each step is GMP's own run of
/// the load with the bullet seated at that depth (the canvas's link moves the overall length and the CBTO with it), and the
/// load's own step is the very run the open load shows.</summary>
public class BulletsParityTests
{
    static XDocument Xml(string name) => GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();

    static bool Bits(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);

    static SeatingPlan PlanOf(XDocument xml, int count = 7, double? landsM = null, string landsAs = SeatingTools.Overall, double? bbto = null)
    {
        var s = Seating.Read(xml);
        Assert.True(s.Linked);
        var oals = Seating.Lengths(s.OalM - 0.001, s.OalM + 0.0005, count);
        return Seating.Plan(xml, new Settings(), oals, new SeatingTools { LandsAs = landsAs, MagazineM = s.OalM + 0.0002 }, landsM, bbto);
    }

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void The_loads_own_step_is_GMPs_Interior_Run_and_the_open_loads_result(string name)
    {
        var xml = Xml(name);
        var plan = PlanOf(xml);
        var own = Assert.Single(plan.Steps, s => s.Own);
        Assert.True(own.Valid);
        var gmp = Interior.Run(Xml(name), new Settings());
        EngineParityTests.Same(gmp, own.Point.Sim.Result);
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        EngineParityTests.Same(session.RunNow().Result, own.Point.Sim.Result);
        Assert.True(Bits(gmp.MaxPressure, own.PressureBar));
        Assert.True(Bits(gmp.MuzzleVelocity, own.VelocityMs));
        Assert.True(Bits(gmp.MuzzleTime, own.BarrelTimeMs));
        // the own step's lengths are the load's, as GMP reads them
        var (w, _) = GrtLoad.Parse(xml);
        Assert.True(Bits(w.gdepth, own.DepthM));
        Assert.Equal(w.oal, own.OalM, 12);
    }

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void Every_step_is_GMPs_Interior_Run_of_the_load_seated_at_that_depth(string name)
    {
        var xml = Xml(name);
        var plan = PlanOf(xml);
        Assert.True(plan.Steps.Count >= 7);
        foreach (var step in plan.Steps.Where(s => !s.Own))
        {
            var stepped = LadderSweep.At(xml, LadderAxis.SeatingDepth, step.Point.Value);
            var gmp = Interior.Run(stepped, new Settings());
            EngineParityTests.Same(gmp, step.Point.Sim.Result, $"Step {step.OalM}");
            Assert.True(Bits(gmp.MaxPressure, step.PressureBar));
            Assert.True(Bits(gmp.MuzzleVelocity, step.VelocityMs));
            Assert.True(Bits(gmp.MuzzleTime, step.BarrelTimeMs));
            // the step's overall length is what the canvas's link wrote into the stepped load, and GMP reads the same depth
            var (w, _) = GrtLoad.Parse(stepped);
            Assert.True(Bits(w.gdepth, step.DepthM));
            Assert.True(Bits(LoadEdit.GetBase(new LoadDocument(stepped), Fields.Oal), step.OalM));
            Assert.Equal(w.oal, step.OalM, 12);
            Assert.Equal(w.gLen + w.caselen - w.gdepth, step.OalM, 12);
        }
        // shorter cartridge, deeper bullet: the steps are in order of length and of depth
        for (int i = 1; i < plan.Steps.Count; i++)
        {
            Assert.True(plan.Steps[i].OalM > plan.Steps[i - 1].OalM);
            Assert.True(plan.Steps[i].DepthM < plan.Steps[i - 1].DepthM);
        }
    }

    [Fact]
    public void The_cbto_is_GMPs_case_length_less_depth_plus_bbto_and_the_jump_is_the_lands_less_it()
    {
        string name = GmpLoads.Examples[0];
        var xml = Xml(name);
        var (w, _) = GrtLoad.Parse(xml);
        double bbto = w.gLen * 0.6, lands = w.oal + 0.0004;
        var plan = PlanOf(xml, 5, lands, SeatingTools.Overall, bbto);
        foreach (var step in plan.Steps)
        {
            var (ws, _) = GrtLoad.Parse(LadderSweep.At(xml, LadderAxis.SeatingDepth, step.Point.Value));
            Assert.NotNull(step.CbtoM);
            Assert.True(Bits(ws.caselen - step.DepthM + bbto, step.CbtoM!.Value));
            Assert.True(Bits(lands - step.OalM, step.JumpM!.Value));
            Assert.True(Bits(w.oal + 0.0002 - step.OalM, step.Magazine!.RoomM));
        }
        // measured on the comparator: the jump is the lands less the CBTO
        double landsCbto = w.caselen - w.gdepth + bbto + 0.0003;
        var onTool = PlanOf(xml, 5, landsCbto, SeatingTools.Comparator, bbto);
        foreach (var step in onTool.Steps) Assert.True(Bits(landsCbto - step.CbtoM!.Value, step.JumpM!.Value));
    }

    [Fact]
    public void A_plan_leaves_the_load_it_was_given_as_it_was_and_marks_only_the_loads_own_step()
    {
        var xml = Xml(GmpLoads.Examples[1]);
        string before = xml.ToString(SaveOptions.DisableFormatting);
        var plan = PlanOf(xml, 9);
        Assert.Equal(before, xml.ToString(SaveOptions.DisableFormatting));
        Assert.Single(plan.Steps, s => s.Own);
    }
}
