using System.Diagnostics;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;

namespace Ogive.Tests;

/// <summary>Ogive's numbers are GMP's: every value Ogive shows for a load equals what GMP's own
/// <c>Interior.Run</c> / <c>LadderDriver</c> gives for the same file, bit for bit.</summary>
public class EngineParityTests
{
    static XDocument Xml(string name) => GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();

    /// <summary>Every public field of GMP's <c>Result</c>, each data point and each leak, to the bit (by reflection, so
    /// a field GMP adds is never left out).</summary>
    internal static void Same(object gmp, object ours, string path = "Result")
    {
        Assert.Equal(gmp.GetType(), ours.GetType());
        foreach (var f in gmp.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            object? a = f.GetValue(gmp), b = f.GetValue(ours);
            string at = path + "." + f.Name;
            if (a is System.Collections.IList la && b is System.Collections.IList lb)
            {
                Assert.True(la.Count == lb.Count, at + ": counts differ");
                for (int i = 0; i < la.Count; i++) Same(la[i]!, lb[i]!, $"{at}[{i}]");
            }
            else if (a is double da && b is double db) Assert.True(BitConverter.DoubleToInt64Bits(da) == BitConverter.DoubleToInt64Bits(db), at + " differs");
            else if (a is null || a.GetType().IsPrimitive || a is string || a.GetType().IsEnum) Assert.True(Equals(a, b), at + " differs");
            else Same(a, b!, at);
        }
    }

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void Session_result_equals_GMPs_Interior_Run(string name)
    {
        var gmp = Interior.Run(Xml(name), new Settings());
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        var ogive = session.RunNow();

        Assert.True(ogive.HasNumbers);
        Assert.True(gmp.MuzzleVelocity > 100 && gmp.MaxPressure > 500);   // a real result, not zeros
        Same(gmp, ogive.Result);
        Assert.Equal(gmp.MuzzleVelocity, ogive.Result.MuzzleVelocity);
        Assert.Equal(gmp.MaxPressure, ogive.Result.MaxPressure);
        Assert.Equal(gmp.MuzzlePressure, ogive.Result.MuzzlePressure);
        Assert.Equal(gmp.MuzzleEnergy, ogive.Result.MuzzleEnergy);
        Assert.Equal(gmp.MuzzleTime, ogive.Result.MuzzleTime);
        Assert.Equal(gmp.LoadRatio, ogive.Result.LoadRatio);
        Assert.Equal(gmp.z, ogive.Result.z);
        Assert.Equal(gmp.Efficiency, ogive.Result.Efficiency);
        Assert.Equal(gmp.Points.Count, ogive.Result.Points.Count);
        for (int i = 0; i < gmp.Points.Count; i++)
        {
            Assert.Equal(gmp.Points[i].pressure, ogive.PressureBar[i]);
            Assert.Equal(gmp.Points[i].velocity, ogive.VelocityMs[i]);
            Assert.Equal(gmp.Points[i].time, ogive.TimeMs[i]);
            Assert.Equal(gmp.Points[i].xp, ogive.TravelM[i]);
        }
    }

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public async Task Live_recompute_after_an_edit_equals_GMP_for_the_edited_load(string name)
    {
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        var done = new TaskCompletionSource<Simulation>();
        double kg = session.GetBase(Fields.Charge) * 0.97;
        session.Simulated += s => { if (s.ChargeKg != 0 && Math.Abs(s.ChargeKg - kg) < 1e-12) done.TrySetResult(s); };
        session.SetBase(Fields.Charge, kg);
        var ogive = await done.Task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        var gmp = Interior.Run(session.Doc.Snapshot(), new Settings());
        Same(gmp, ogive.Result);
        Assert.Equal(gmp.MuzzleVelocity, ogive.Result.MuzzleVelocity);
        Assert.Equal(gmp.MaxPressure, ogive.Result.MaxPressure);
        Assert.Equal(gmp.MuzzleTime, ogive.Result.MuzzleTime);
    }

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void Ladder_points_equal_GMPs_ladder_steps(string name)
    {
        var xml = Xml(name);
        var (_, p) = GrtLoad.Parse(xml);
        var sweep = LadderSweep.Run(xml, new Settings(), p.mc * 0.9, p.mc * 1.05, 7, TestContext.Current.CancellationToken);
        Assert.Equal(7, sweep.Points.Count);
        foreach (var point in sweep.Points)
        {
            var gmp = LadderDriver.RunAt(xml, new Settings(), point.ChargeKg);
            Assert.Equal(gmp.MuzzleVelocity, point.VelocityMs);
            Assert.Equal(gmp.MaxPressure, point.PressureBar);
        }
        // more powder, more pressure: the sweep is in order
        var valid = sweep.Points.Where(x => x.Valid).ToList();
        Assert.True(valid.Count >= 5);
        for (int i = 1; i < valid.Count; i++) Assert.True(valid[i].PressureBar > valid[i - 1].PressureBar);
    }

    /// <summary>The link is GMP's to the bit, held against GMP's canvas (<see cref="GmpCanvas"/>,
    /// GMP's <c>DocumentViewModel</c> links transcribed) rather than a formula with a tolerance.</summary>
    [Fact]
    public void Overall_length_and_seating_depth_move_together_as_in_GMP()
    {
        using var s = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        var gmp = new LoadDocument(new XDocument(s.Doc.Snapshot()));
        double glen = s.GetBase(Fields.BulletLength), caselen = s.GetBase(Fields.CaseLength);
        Assert.True(glen > 0 && caselen > 0);
        void SameAsGmp()
        {
            foreach (var (section, name) in new[] { ("caliber", "oal"), ("projectile", "gdepth"), ("projectile", "cbto") })
                Assert.Equal(gmp.Get(section, name), s.Doc.Get(section, name));
        }
        double oal = s.GetBase(Fields.Oal) + 0.0005;   // half a millimetre longer
        s.SetBase(Fields.Oal, oal);
        GmpCanvas.Type(gmp, "caliber", "oal", oal);
        SameAsGmp();
        string oalText = s.Doc.Get("caliber", "oal")!;
        double depth = s.GetBase(Fields.SeatingDepth) + 0.001;
        s.SetBase(Fields.SeatingDepth, depth);
        GmpCanvas.Type(gmp, "projectile", "gdepth", depth);
        SameAsGmp();
        s.Undo();   // one step: the depth and the length it moved
        Assert.Equal(oalText, s.Doc.Get("caliber", "oal"));
    }

    [Fact]
    public void Save_then_open_gives_the_same_result()
    {
        using var s = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        s.SetBase(Fields.Charge, s.GetBase(Fields.Charge) * 0.98);
        var before = s.RunNow();
        var tmp = Path.Combine(Path.GetTempPath(), "ogive-test-" + Guid.NewGuid().ToString("N") + ".grtload");
        try
        {
            s.Save(tmp);
            using var again = LoadSession.Open(tmp);
            var after = again.RunNow();
            Assert.Equal(before.Result.MuzzleVelocity, after.Result.MuzzleVelocity);
            Assert.Equal(before.Result.MaxPressure, after.Result.MaxPressure);
        }
        finally { File.Delete(tmp); }
    }

    [Fact]
    public void Units_come_from_GMPs_unit_code()
    {
        var imperial = Format.Units(true);
        Assert.Equal(UnitCatalog.Grain, Format.ChargeUnit(imperial));
        Assert.Equal(UnitCatalog.Psi, imperial.Result(Quantity.Pressure));
        Assert.Equal("2,650", Format.Velocity(2650 * 0.3048, imperial));
        Assert.Equal("4,000", Format.Pressure(4000, Format.Units(false)));
    }

    [Fact]
    public void One_run_is_fast_enough_for_live_scrubbing()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        Simulation.Run(xml, new Settings());
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 10; i++) Simulation.Run(xml, new Settings());
        var each = sw.Elapsed.TotalMilliseconds / 10;
        Assert.True(each < 250, $"one run took {each:0.0} ms");
        TestContext.Current.SendDiagnosticMessage($"one run: {each:0.00} ms");
    }
}
