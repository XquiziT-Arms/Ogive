using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Downrange;
using Xunit;
using Ext = Grt.Engine.Exterior;

namespace Ogive.Tests;

/// <summary>The trajectory solver checked against a published point-mass solver's numbers, with
/// the standard G1 and G7 drag tables.
/// Source: py-ballisticcalc (github.com/o-murphy/py-ballisticcalc), file tests/test_trajectory.py, tests test_zero1,
/// test_zero2, test_path_g1 and test_path_g7. py-ballisticcalc is a point-mass solver descended from JBM's C code through
/// gehtsoft's C# port. Its own tolerances are used here, as it states them: velocity 5 fps, Mach 0.005, energy 5 ft·lbf,
/// time of flight 0.06 s; path 0.5 in under 500 yd, 1 in from 500 yd, 4 in from 800 yd; hold 0.5 (MOA or mil, as the
/// case gives it); windage 0.5 in under 500 yd, 1 in from 500 yd, 1.5 in from 800 yd; zero angle 1e-4 rad.
/// Both path cases fly a fixed bore angle (no zeroing), which <see cref="Downrange.Fly"/> does with GMP's own integrator
/// and GMP's Solver's row sampling. test_path_g7 also has a 12 in twist, so its windage carries spin drift, which a point
/// mass leaves out: only its vertical numbers, speed, energy and time are compared. A fifth case is the Applied Ballistics
/// number GMP's own solver tests use (GMP tests/Grt.Engine.Tests/Exterior/SolverTests.cs).</summary>
public class Round17DownrangeReferenceTests
{
    const double Yd = 0.9144, In = 0.0254, Fps = 0.3048, Gr = 0.00006479891, FtLb = 1.3558179483314004, Mph = 0.44704;

    static Ext.PointMassIntegrator Integ(Ext.IDragModel drag, Ext.Vec3 wind) =>
        new(drag, Ext.Atmosphere.Standard, wind, null, new Ext.Vec3(0, -9.80665, 0), 1.0, 0.0005);

    static readonly double[] Yards = [100, 500, 1000];

    /// <summary>py-ballisticcalc test_zero1 and test_zero2 (ICAO air, zero at 100 yd): the bore angle in radians, ±1e-4.</summary>
    [Theory]
    [InlineData("G1", 0.365, 2600, 3.2, 0.0016514)]
    [InlineData("G7", 0.223, 2750, 2.0, 0.0012286)]
    public void The_zero_angle_matches_the_published_one(string table, double bc, double fps, double sightIn, double published)
    {
        var drag = table == "G7" ? Ext.StandardDrag.G7(bc) : Ext.StandardDrag.G1(bc);
        var solution = new Ext.Solver().Solve(new Ext.ShotInputs
        {
            DragModel = drag, MuzzleVelocity = fps * Fps, SightHeight = sightIn * In, ZeroRange = 100 * Yd, MassKg = 69 * Gr,
            Ranges = [100 * Yd], Atmosphere = Ext.Atmosphere.Standard, EnableSpinDrift = false, EnableAeroJump = false, EnableCoriolis = false,
        });
        Assert.InRange(solution.ZeroAngleRad, published - 1e-4, published + 1e-4);
    }

    /// <summary>With GMP's aerodynamic jump on in a crosswind, the published zero angles still hold: the
    /// jump rides on a calm-air zero (as in Litz's method), so the bore angle is the one above to the last bit.</summary>
    [Theory]
    [InlineData("G1", 0.365, 2600, 3.2, 0.0016514)]
    [InlineData("G7", 0.223, 2750, 2.0, 0.0012286)]
    public void With_the_aerodynamic_jump_on_the_zero_angle_still_matches_the_published_one(string table, double bc, double fps, double sightIn,
        double published)
    {
        var drag = table == "G7" ? Ext.StandardDrag.G7(bc) : Ext.StandardDrag.G1(bc);
        Ext.ShotInputs Shot(bool jump) => new()
        {
            DragModel = drag, MuzzleVelocity = fps * Fps, SightHeight = sightIn * In, ZeroRange = 100 * Yd, MassKg = 69 * Gr,
            Ranges = [100 * Yd, 500 * Yd], Atmosphere = Ext.Atmosphere.Standard, Wind = new Ext.Vec3(0, 0, -10 * Mph),
            BulletDiameterM = 0.224 * In, BulletLengthM = 0.9 * In, TwistRateMPerTurn = 8 * In, TwistRightHand = true,
            EnableSpinDrift = false, EnableAeroJump = jump, EnableCoriolis = false,
        };
        var on = new Ext.Solver().Solve(Shot(true));
        var off = new Ext.Solver().Solve(Shot(false));
        Assert.Equal(off.ZeroAngleRad, on.ZeroAngleRad);
        Assert.InRange(on.ZeroAngleRad, published - 1e-4, published + 1e-4);
        Assert.True(on.Rows[^1].AeroJumpM > 0, "right twist, wind from the right: high");
    }

    /// <summary>GMP's jump is Litz's published rule (Applied Ballistics for Long Range Shooting): (0.01·Sg −
    /// 0.0024·L + 0.032) MOA per mph of crosswind, L the length in calibers; a right twist goes up in wind from the right and
    /// down in wind from the left, and a left twist the other way. Sg 1.5 and 4 calibers in 10 mph: 0.374 MOA.</summary>
    [Theory]
    [InlineData(1.5, 4.0, -10.0, true, 0.374)]
    [InlineData(1.5, 4.0, 10.0, true, -0.374)]
    [InlineData(1.5, 4.0, -10.0, false, -0.374)]
    [InlineData(2.0, 5.0, 5.0, false, 0.200)]
    public void The_jump_is_Litzs_published_rule(double sg, double calibers, double crosswindMph, bool right, double moa) =>
        Assert.Equal(moa, Ext.Units.RadToMoa(Ext.AeroJump.AngleRad(sg, calibers, crosswindMph * Mph, right)), 9);

    /// <summary>py-ballisticcalc test_path_g1: G1 BC 0.223, 168 gr, 2750 fps, sight 2 in, bore angle 0.001228 rad, ICAO air,
    /// wind 5 mph from 10.5 o'clock in its convention (from behind the shooter, on the right: it drifts the bullet left).
    /// Published rows (yd: fps, Mach, ft·lbf, path in, hold MOA, windage in, windage MOA, s):
    /// 100: 2351.2, 2.106, 2061, 0, 0, −0.6, −0.6, 0.118; 500: 1169.1, 1.047, 509.8, −87.9, −16.8, −19.5, −3.7, 0.857;
    /// 1000: 776.4, 0.695, 224.9, −823.9, −78.7, −87.5, −8.4, 2.495.</summary>
    [Fact]
    public void A_G1_path_matches_the_published_one()
    {
        double ws = 5 * Mph;
        // 10.5 o'clock from behind: the wind blows down range and to the left (GMP's +Z is right)
        var wind = new Ext.Vec3(ws * Math.Cos(Math.PI / 4), 0, -ws * Math.Sin(Math.PI / 4));
        var expected = new (double V, double Mach, double E, double Path, double HoldMoa, double Wind, double WindMoa, double T)[]
        {
            (2351.2, 2.106, 2061, 0, 0, -0.6, -0.6, 0.118),
            (1169.1, 1.047, 509.8, -87.9, -16.8, -19.5, -3.7, 0.857),
            (776.4, 0.695, 224.9, -823.9, -78.7, -87.5, -8.4, 2.495),
        };
        Check(Ext.StandardDrag.G1(0.223), wind, 0.001228, 2.0, expected, moa: true, windage: true);
    }

    /// <summary>py-ballisticcalc test_path_g7: G7 BC 0.223, 168 gr, 2750 fps, sight 2 in, bore angle 4.221 MOA, its default
    /// air (ICAO). Published rows (yd: fps, Mach, ft·lbf, path in, hold mil, windage in, windage mil, s):
    /// 100: 2545, 2.28, 2416, 0.0, 0.0, −0.2, −0.06, 0.113; 500: 1814, 1.62, 1227, −56.2, −3.2, −6.3, −0.36, 0.672;
    /// 1000: 1086, 0.97, 440, −399.9, −11.3, −31.6, −0.90, 1.748. Windage not compared (spin drift, see the class).</summary>
    [Fact]
    public void A_G7_path_matches_the_published_one()
    {
        double ws = 5 * Mph;
        var wind = new Ext.Vec3(ws * Math.Cos(Math.PI / 4), 0, -ws * Math.Sin(Math.PI / 4));
        var expected = new (double V, double Mach, double E, double Path, double HoldMoa, double Wind, double WindMoa, double T)[]
        {
            (2545, 2.28, 2416, 0.0, 0.0, -0.2, -0.06, 0.113),
            (1814, 1.62, 1227, -56.2, -3.2, -6.3, -0.36, 0.672),
            (1086, 0.97, 440, -399.9, -11.3, -31.6, -0.90, 1.748),
        };
        Check(Ext.StandardDrag.G7(0.223), wind, 4.221 / Ext.Units.RadToMoa(1), 2.0, expected, moa: false, windage: false);
    }

    static void Check(Ext.IDragModel drag, Ext.Vec3 wind, double theta, double sightIn,
        (double V, double Mach, double E, double Path, double Hold, double Wind, double WindAngle, double T)[] expected, bool moa, bool windage) =>
        Check(Downrange.Fly(Integ(drag, wind), 2750 * Fps, theta, Yards.Select(y => y * Yd).ToArray()), sightIn, expected, moa, windage);

    static void Check(List<FlownPoint> points, double sightIn,
        (double V, double Mach, double E, double Path, double Hold, double Wind, double WindAngle, double T)[] expected, bool moa, bool windage)
    {
        Assert.Equal(3, points.Count);
        double sos = Ext.Atmosphere.Standard.SpeedOfSound;
        for (int i = 0; i < 3; i++)
        {
            var (p, e, yd) = (points[i], expected[i], Yards[i]);
            double path = (p.Y - sightIn * In) / In, side = p.Z / In;
            double hold = Math.Atan2(p.Y - sightIn * In, p.RangeM), windAngle = Math.Atan2(p.Z, p.RangeM);
            Within(e.V, p.Speed / Fps, 5, $"{yd} yd velocity");
            Within(e.Mach, p.Speed / sos, 0.005, $"{yd} yd Mach");
            Within(e.E, 0.5 * 168 * Gr * p.Speed * p.Speed / FtLb, 5, $"{yd} yd energy");
            Within(e.T, p.Time, 0.06, $"{yd} yd time");
            Within(e.Path, path, yd >= 800 ? 4 : yd >= 500 ? 1 : 0.5, $"{yd} yd path");
            Within(e.Hold, moa ? Ext.Units.RadToMoa(hold) : Ext.Units.RadToMil(hold), 0.5, $"{yd} yd hold");
            if (!windage) continue;
            Within(e.Wind, side, yd >= 800 ? 1.5 : yd >= 500 ? 1 : 0.5, $"{yd} yd windage");
            Within(e.WindAngle, moa ? Ext.Units.RadToMoa(windAngle) : Ext.Units.RadToMil(windAngle), 0.5, $"{yd} yd windage angle");
        }
    }

    static readonly (double V, double Mach, double E, double Path, double Hold, double Wind, double WindAngle, double T)[] PublishedG1 =
    [
        (2351.2, 2.106, 2061, 0, 0, -0.6, -0.6, 0.118),
        (1169.1, 1.047, 509.8, -87.9, -16.8, -19.5, -3.7, 0.857),
        (776.4, 0.695, 224.9, -823.9, -78.7, -87.5, -8.4, 2.495),
    ];

    /// <summary>The shot of py-ballisticcalc's test_path_g1 as the Downrange sheet builds it: the sheet's
    /// record (downrange.json) in imperial units, through <see cref="DownrangeStore.ToState"/> (GMP's calculator state, its
    /// ranges checked) and the sheet's drag choice (<see cref="DownrangeViewModel.DragOf"/>, a typed G1 BC), so the mapping
    /// of units, air, wind direction and drag table is the code the sheet runs. The wind: 5 mph from py-ballisticcalc's
    /// 10.5 o'clock, whose 0 is from behind the shooter, is GMP's 135° (4.5 o'clock: from behind and the right, as GMP's
    /// WindDirectionDeg counts from 12 o'clock, a head wind, clockwise).</summary>
    static DownrangeShot SheetShotG1()
    {
        var r = DownrangeStore.FromState(DownrangeStore.Defaults(imperial: true));
        (r.SightHeightM, r.ZeroRangeM, r.RangeStartM, r.RangeStepM, r.RangeMaxM) = (2 * In, 100 * Yd, 100 * Yd, 100 * Yd, 1000 * Yd);
        (r.TemperatureC, r.UseAltitude, r.PressurePa, r.HumidityPct) = (15, false, 101325, 0);
        (r.WindSpeedMs, r.WindFromDeg) = (5 * Mph, 135);
        (r.Drag, r.Bc) = (DownrangeStore.G1, 0.223);
        var state = DownrangeStore.ToState(r, imperial: true);
        var (kind, bc) = DownrangeViewModel.DragOf(r, new LoadBc(0, 0));
        return new DownrangeShot(state, kind, bc, 2750 * Fps, 168 * Gr);
    }

    /// <summary>The published G1 path, flown at its own bore angle (0.001228 rad) with the sheet's integrator
    /// (<see cref="Downrange.Integrator"/> of the sheet's shot), within py-ballisticcalc's own tolerances.</summary>
    [Fact]
    public void The_published_G1_path_comes_out_of_the_sheets_integrator()
    {
        var shot = SheetShotG1();
        Check(Downrange.Fly(Downrange.Integrator(shot), shot.MuzzleVelocity, 0.001228, Yards.Select(y => y * Yd).ToArray()), 2.0,
            PublishedG1, moa: true, windage: true);
    }

    /// <summary>The same case through <see cref="Downrange.Solve"/>, as the sheet runs it: GMP zeroes the rifle at 100 yd
    /// (py-ballisticcalc's path is 0 there) to the published bore angle within its 1e-4 rad, and GMP's rows at 100, 500 and
    /// 1000 yd are within py-ballisticcalc's tolerances.</summary>
    [Fact]
    public void The_published_G1_path_comes_out_of_the_sheets_solve()
    {
        var shot = SheetShotG1();
        var result = Downrange.Solve(shot, Downrange.Ranges(shot.Conditions)!)!;
        Assert.InRange(result.Solution.ZeroAngleRad, 0.001228 - 1e-4, 0.001228 + 1e-4);
        for (int i = 0; i < 3; i++)
        {
            var (e, yd) = (PublishedG1[i], Yards[i]);
            var row = result.Solution.Rows.Single(x => Math.Abs(x.RangeM - yd * Yd) < 1e-6);
            Within(e.V, row.Velocity / Fps, 5, $"{yd} yd velocity");
            Within(e.Mach, row.Mach, 0.005, $"{yd} yd Mach");
            Within(e.E, row.EnergyJ / FtLb, 5, $"{yd} yd energy");
            Within(e.T, row.TimeOfFlight, 0.06, $"{yd} yd time");
            Within(e.Path, row.DropM / In, yd >= 800 ? 4 : yd >= 500 ? 1 : 0.5, $"{yd} yd path");
            // GMP's elevation and windage are the dial corrections, the mirror of the published hold and windage angle
            Within(e.Hold, -row.ElevationMoa, 0.5, $"{yd} yd hold");
            Within(e.Wind, row.WindM / In, yd >= 800 ? 1.5 : yd >= 500 ? 1 : 0.5, $"{yd} yd windage");
            Within(e.WindAngle, -row.WindageMoa, 0.5, $"{yd} yd windage angle");
        }
    }

    /// <summary>The sheet's integrator takes GMP's ShotInputs defaults (drag scale, time step), so it is the
    /// integrator GMP's Solver builds from <see cref="Downrange.Inputs"/>: one step from the same state lands on the same
    /// state, and the step is GMP's default time step.</summary>
    [Fact]
    public void The_sheets_integrator_is_the_one_GMPs_solver_builds_from_its_inputs()
    {
        var shot = SheetShotG1();
        var inputs = Downrange.Inputs(shot, Downrange.Ranges(shot.Conditions)!);
        var gmp = new Ext.PointMassIntegrator(inputs.DragModel, inputs.Atmosphere, inputs.Wind, null, new Ext.Vec3(0.0, -9.80665, 0.0),
            inputs.DragScale, inputs.TimeStep);
        var s0 = new Ext.State(Ext.Vec3.Zero, new Ext.Vec3(shot.MuzzleVelocity, 1, 0), 0.0);
        var (a, b) = (Downrange.Integrator(shot).Step(s0), gmp.Step(s0));
        Assert.Equal(inputs.TimeStep, a.Time);
        Assert.Equal(b.Position, a.Position);
        Assert.Equal(b.Velocity, a.Velocity);
    }

    static void Within(double expected, double actual, double tolerance, string what) =>
        Assert.True(Math.Abs(expected - actual) < tolerance, $"{what}: published {expected}, GMP {actual:0.###} (tolerance {tolerance})");

    /// <summary>GMP's own reference (tests/Grt.Engine.Tests/Exterior/SolverTests.cs, Applied Ballistics): .308 175 gr SMK,
    /// G7 0.243, 2650 fps, 1.5 in sight, 100 yd zero, ICAO air: 11.4 mil of elevation at 1000 yd, ±0.5 mil. Here through
    /// Ogive's own shot (<see cref="Downrange.Solve"/>), as the sheet makes it.</summary>
    [Fact]
    public void The_applied_ballistics_number_GMP_tests_comes_out_of_the_sheets_shot()
    {
        var air = BallisticCalcState.Default(imperial: true) with { RangeStartM = 1000 * Yd, RangeStepM = 100 * Yd, RangeMaxM = 1000 * Yd, WindSpeedMs = 0 };
        var shot = new DownrangeShot(air, DragKind.G7, 0.243, 2650 * Fps, 175 * Gr);
        var result = Downrange.Solve(shot, Downrange.Ranges(air)!)!;
        var row = Assert.Single(result.Solution.Rows);
        Within(11.4, row.ElevationMil, 0.5, "1000 yd elevation (mil)");
    }

    /// <summary>The transonic point lies where GMP's own rows cross Mach 1.2 and 1.0.</summary>
    [Fact]
    public void The_transonic_point_lies_between_the_rows_that_cross_it()
    {
        var air = BallisticCalcState.Default(imperial: false) with { RangeStartM = 0, RangeStepM = 5, RangeMaxM = 2000 };
        var shot = new DownrangeShot(air, DragKind.G1, 0.45, 820, 168 * Gr);
        var result = Downrange.Solve(shot, Downrange.Ranges(air)!)!;
        var rows = result.Solution.Rows;
        double trans = result.Transonic.TransonicM!.Value, sub = result.Transonic.SubsonicM!.Value;
        Assert.True(trans < sub);
        var lastAbove = rows.Last(r => r.Mach >= 1.2);
        var firstBelow = rows.First(r => r.Mach < 1.2);
        Assert.InRange(trans, lastAbove.RangeM, firstBelow.RangeM);
        Assert.InRange(sub, rows.Last(r => r.Supersonic).RangeM, rows.First(r => !r.Supersonic).RangeM);
    }
}
