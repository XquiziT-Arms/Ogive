using System.Xml.Linq;
using Grt.Core;
using Ext = Grt.Engine.Exterior;

namespace Ogive.Core;

/// <summary>Which of GMP's standard drag tables a BC is for, or <see cref="Shape"/>: no BC, the bullet's own drag
/// curve worked out from its shape (<see cref="ShapeDrag"/>).</summary>
public enum DragKind { G1, G7, Shape }

/// <summary>The bullet's ballistic coefficients as the load has them: GMP's projectile g1bc and g7bc (lb/in²), read as GMP's
/// ballistic calculator reads them (LoadDocument.GetNumber). 0 when not set.</summary>
public sealed record LoadBc(double G1, double G7)
{
    public static LoadBc Of(XDocument load)
    {
        var ld = new LoadDocument(load);
        return new(Clean(ld.GetNumber("projectile", "g1bc")), Clean(ld.GetNumber("projectile", "g7bc")));
    }

    static double Clean(double v) => double.IsFinite(v) && v > 0 ? v : 0;

    /// <summary>GMP's calculator's own choice: the G7 BC when the load has one, else the G1.</summary>
    public DragKind Auto => G7 > 0 ? DragKind.G7 : DragKind.G1;
    public double Of(DragKind kind) => kind == DragKind.G7 ? G7 : G1;
}

/// <summary>One shot to fly: the conditions (GMP's own <see cref="BallisticCalcState"/>: sight height, zero, rows, air,
/// wind, and the aerodynamic jump and twist hand), the drag table and BC, the muzzle velocity (m/s), the bullet's mass
/// (kg) and the bullet and twist GMP's aerodynamic jump needs (null: the load has none, or the jump is off).
/// With <see cref="DragKind.Shape"/> the shot flies <paramref name="Shape"/> and its BC is not used.
/// <paramref name="DragScale"/> scales the drag (GMP's ShotInputs.DragScale): a shape curve trued from measured
/// speeds or drops; 1, the default, leaves the flight exactly as before.</summary>
public sealed record DownrangeShot(BallisticCalcState Conditions, DragKind Kind, double Bc, double MuzzleVelocity, double MassKg,
    DownrangeSpin? Spin = null, ShapeDrag? Shape = null, double DragScale = 1.0);

/// <summary>What GMP's ballistic calculator gives its exterior solver for the bullet's spin, from the
/// load as its boxes default to it: the bullet's diameter (GMP's dbul), the barrel's twist (one turn in twistlen) and the
/// bullet's length (glen; when the load has none, GMP's own estimate from the weight and diameter,
/// <see cref="Ext.BulletLength.EstimateM"/>, and <see cref="LengthEstimated"/> says so). All in m.</summary>
public sealed record DownrangeSpin(double DiameterM, double LengthM, double TwistM, bool LengthEstimated);

/// <summary>One point of a flight at a fixed bore angle, interpolated at a range exactly as GMP's Solver interpolates its
/// rows (linear between the two integrator steps around it). Height and side are from the bore line's origin (m).</summary>
public readonly record struct FlownPoint(double RangeM, double Y, double Z, double Speed, double Time);

/// <summary>Where the bullet slows through the transonic band: the first range (m) at which its speed falls under 1.2 and
/// under 1.0 times the speed of sound (GMP's Mach, the ground speed over the air's speed of sound); null when it does not
/// within GMP's flight time limit.</summary>
public sealed record TransonicPoint(double? TransonicM, double? SubsonicM);

/// <summary>A trajectory: GMP's solution and the transonic point.</summary>
public sealed record DownrangeResult(DownrangeShot Shot, Ext.TrajectorySolution Solution, TransonicPoint Transonic, double SpeedOfSound,
    int Requested);

/// <summary>The vertical spread at one range: the height (m, relative to the line of sight) each sample's muzzle velocity
/// gives, flown at the zero angle of the load's own velocity. SD n−1, the 5th and 95th percentiles (R's type 7, as the
/// Monte Carlo's), and the extent (highest − lowest). <see cref="Count"/> samples reached the range.</summary>
/// <summary>The muzzle velocity the trajectory flies from (m/s; null when GMP's engine gives none): the load as it is, or at
/// a range day's powder temperature (<see cref="RangeRun.At"/>). <see cref="Outcome"/> is null for the load as it
/// is; <see cref="OwnTempC"/> is the load's own powder temperature.</summary>
public sealed record DownrangeMv(double? Velocity, double OwnTempC, double? DayTempC, RangeOutcome? Outcome);

public sealed record VerticalSpreadRow(double RangeM, double SdM, double P5M, double P95M, double ExtentM, double MeanM, int Count);

/// <summary>The downrange trajectory, through GMP's own exterior ballistics (Grt.Engine.Exterior). The shot is
/// built exactly as GMP's ballistic calculator builds it (its BallisticViewModel.Recalc: GMP's G1 or G7 table with the BC,
/// GMP's Atmosphere from the temperature, station pressure and humidity, and its wind vector), as a plain point mass: no spin
/// drift, Coriolis or incline. GMP's aerodynamic jump when the conditions turn it on, with the bullet and twist
/// passed as GMP's calculator passes them. GMP's Solver zeroes the rifle and samples the rows; nothing is solved here. All
/// numbers are model estimates.</summary>
public static class Downrange
{
    /// <summary>GMP's ballistic calculator's row limit.</summary>
    public const int MaxRows = 1000;
    /// <summary>The flight time GMP's Solver flies for at most (its ShotInputs.MaxTime default), s.</summary>
    public const double MaxTime = 12.0;
    /// <summary>The Mach number where the transonic band begins (the usual 1.2).</summary>
    public const double TransonicMach = 1.2;

    /// <summary>The rows' ranges as GMP's calculator lays them out (start, start + step, … up to max); null when max is below
    /// start or there would be more than <see cref="MaxRows"/>.</summary>
    public static List<double>? Ranges(double start, double step, double max)
    {
        if (max < start || !(step > 0)) return null;
        double count = Math.Floor((max - start) / step + 1e-9) + 1;
        if (!(count <= MaxRows)) return null;
        var ranges = new List<double>((int)count);
        for (int i = 0; i < (int)count; i++) ranges.Add(start + i * step);
        return ranges;
    }

    public static List<double>? Ranges(BallisticCalcState s) => Ranges(s.RangeStartM, s.RangeStepM, s.RangeMaxM);

    /// <summary>GMP's calculator's air: its Atmosphere from the temperature, the station pressure and the humidity.</summary>
    public static Ext.Atmosphere Air(BallisticCalcState s) =>
        new(Ext.Units.CelsiusToKelvin(s.TemperatureC), s.StationPressurePa, s.HumidityPct / 100);

    /// <summary>GMP's calculator's wind vector: the wind comes from WindDirectionDeg, clockwise from 12 o'clock.</summary>
    public static Ext.Vec3 Wind(BallisticCalcState s)
    {
        double dir = s.WindDirectionDeg * Math.PI / 180;
        return new Ext.Vec3(-s.WindSpeedMs * Math.Cos(dir), 0, -s.WindSpeedMs * Math.Sin(dir));
    }

    public static Ext.IDragModel Drag(DragKind kind, double bc) => kind == DragKind.G7 ? Ext.StandardDrag.G7(bc) : Ext.StandardDrag.G1(bc);

    /// <summary>The drag the shot flies: its shape curve for <see cref="DragKind.Shape"/>, else GMP's G1 or G7
    /// table with its BC.</summary>
    public static Ext.IDragModel Drag(DownrangeShot shot) =>
        shot.Kind == DragKind.Shape ? shot.Shape ?? throw new ArgumentException("a shape shot needs its shape curve", nameof(shot)) : Drag(shot.Kind, shot.Bc);

    /// <summary>Whether the shot has a drag to fly: a shape curve for <see cref="DragKind.Shape"/>, else a BC above 0.</summary>
    public static bool HasDrag(DownrangeShot shot) => shot.Kind == DragKind.Shape ? shot.Shape != null : shot.Bc > 0;

    /// <summary>GMP's ShotInputs for the shot, as its calculator fills them, with spin drift, Coriolis and incline off. With
    /// the aerodynamic jump on the bullet, twist and hand go in as GMP's calculator puts them in
    /// (BulletDiameterM, BulletLengthM, TwistRateMPerTurn, TwistRightHand, EnableAeroJump); off, nothing changes from
    /// the shot. Throws GMP's ArgumentOutOfRangeException for an input it does not take.</summary>
    public static Ext.ShotInputs Inputs(DownrangeShot shot, IReadOnlyList<double> ranges)
    {
        var s = shot.Conditions;
        var inputs = new Ext.ShotInputs
        {
            DragModel = Drag(shot),
            MuzzleVelocity = shot.MuzzleVelocity,
            SightHeight = s.SightHeightM,
            ZeroRange = s.ZeroRangeM,
            MassKg = shot.MassKg,
            Ranges = ranges,
            Atmosphere = Air(s),
            Wind = Wind(s),
            InclinationDeg = 0,
            EnableSpinDrift = false,
            EnableAeroJump = false,
            EnableCoriolis = false,
        };
        if (shot.DragScale != 1.0) inputs = inputs with { DragScale = inputs.DragScale * shot.DragScale };
        if (!s.AeroJump) return inputs;
        return inputs with
        {
            BulletDiameterM = shot.Spin?.DiameterM,
            BulletLengthM = shot.Spin?.LengthM,
            TwistRateMPerTurn = shot.Spin?.TwistM,
            TwistRightHand = s.TwistRightHand,
            EnableAeroJump = true,
        };
    }

    /// <summary>The bullet and twist for GMP's aerodynamic jump from the load (a snapshot), as GMP's calculator's
    /// boxes default to them (BallisticViewModel: Diameter = dbul, Twist = twistlen / 1000, Length = glen, else GMP's
    /// estimate from the weight and diameter when there are a diameter and a twist). Null when the load has no bullet
    /// diameter or no twist: GMP then has no Sg, and its jump is nothing.</summary>
    public static DownrangeSpin? Spin(XDocument load)
    {
        var (w, _) = Grt.Engine.GrtLoad.Parse(load);
        static bool Pos(double v) => double.IsFinite(v) && v > 0;
        if (!Pos(w.Dbul) || !Pos(w.twistlen / 1000)) return null;
        if (Pos(w.gLen)) return new(w.Dbul, w.gLen, w.twistlen / 1000, false);
        double mass = Pos(w.mp) ? w.mp : 0;
        double len = Ext.BulletLength.EstimateM(mass, w.Dbul);
        return Pos(len) ? new(w.Dbul, len, w.twistlen / 1000, true) : null;
    }

    /// <summary>Integrator 13.2 (c): <paramref name="si"/> as GMP's ballistic calculator's box holds it before it solves. The
    /// Weight, Diameter, Length and Twist boxes show the load's value at the unit's decimals ("0.##", BallisticViewModel.Show)
    /// and the solver reads the box back (<c>_mass.ToBase(Weight.Value)</c> …), so it flies the rounded value. 0 when GMP's
    /// box would be empty or refused (not above 0).</summary>
    public static double AsGmpBox(double si, UnitDef unit)
    {
        if (!(si > 0) || !double.IsFinite(si)) return 0;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string text = unit.FromBase(si).ToString(unit.Decimals <= 0 ? "0" : "0." + new string('#', unit.Decimals), inv);
        double shown = double.Parse(text, System.Globalization.NumberStyles.Float, inv);
        return shown > 0 ? unit.ToBase(shown) : 0;
    }

    /// <summary>Integrator 13.2 (c): the bullet's mass as GMP's calculator flies it in <paramref name="units"/> (its Weight box,
    /// units["mp"], at that unit's decimals); 0 when none.</summary>
    public static double MassKg(XDocument load, UnitSet units) => AsGmpBox(MassKg(load), units["mp", Quantity.Mass]);

    /// <summary>Integrator 13.2 (c): <see cref="Spin(XDocument)"/> as GMP's calculator's boxes hold it in <paramref name="units"/>
    /// (Diameter units["Dbul"], Length units["glen"], Twist units["twistlen"], each at its unit's decimals); with no length,
    /// GMP's estimate from the rounded weight and diameter. Null when GMP's Diameter or Twist box would be empty.</summary>
    public static DownrangeSpin? Spin(XDocument load, UnitSet units)
    {
        var (w, _) = Grt.Engine.GrtLoad.Parse(load);
        double dia = AsGmpBox(w.Dbul, units["Dbul", Quantity.Length]), twist = AsGmpBox(w.twistlen / 1000, units["twistlen", Quantity.Length]);
        if (!(dia > 0) || !(twist > 0)) return null;
        double len = AsGmpBox(w.gLen, units["glen", Quantity.Length]);
        if (len > 0) return new(dia, len, twist, false);
        len = Ext.BulletLength.EstimateM(MassKg(load, units), dia);
        return len > 0 && double.IsFinite(len) ? new(dia, len, twist, true) : null;
    }

    /// <summary>GMP's Miller Sg for the shot (<see cref="Ext.Stability.MillerSg"/>, at the muzzle velocity and in the
    /// shot's air), as GMP's calculator puts it in its summary; null with no bullet and twist.</summary>
    public static double? Sg(DownrangeShot shot) => shot.Spin is { } p
        ? Ext.Stability.MillerSg(shot.MassKg, p.DiameterM, p.LengthM, p.TwistM, shot.MuzzleVelocity, Air(shot.Conditions)) : null;

    /// <summary>The aerodynamic jump is in the rows (it is on, and the load gives GMP a bullet and twist).</summary>
    public static bool Jumps(DownrangeShot shot) => shot.Conditions.AeroJump && shot.Spin != null;

    /// <summary>The trajectory through GMP's Solver; null when GMP finds no solution (its calculator's "no solution": an
    /// input it refuses, or no zero angle).</summary>
    public static DownrangeResult? Solve(DownrangeShot shot, IReadOnlyList<double> ranges)
    {
        try
        {
            if (!HasDrag(shot) || !(shot.MuzzleVelocity > 0) || !(shot.MassKg > 0)) return null;
            var inputs = Inputs(shot, ranges);
            var solution = new Ext.Solver().Solve(inputs);
            var integ = Integrator(shot);
            return new DownrangeResult(shot, solution, Transonic(integ, shot.MuzzleVelocity, solution.ZeroAngleRad, inputs.Atmosphere.SpeedOfSound),
                inputs.Atmosphere.SpeedOfSound, ranges.Count);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; }
    }

    /// <summary>GMP's ShotInputs with nothing but its own defaults (the required values are placeholders, never flown): where
    /// <see cref="Integrator"/> reads the drag scale and time step, so a change of GMP's defaults carries over.</summary>
    static readonly Ext.ShotInputs GmpDefaults = new()
    {
        DragModel = Ext.StandardDrag.G1(1), MuzzleVelocity = 1, SightHeight = 0, ZeroRange = 1, MassKg = 1, Ranges = [],
    };

    /// <summary>GMP's integrator for the shot, built as its Solver builds it for level fire: GMP's drag table, air and wind,
    /// level gravity, no Coriolis, and GMP's ShotInputs' default drag scale (times the shot's own) and time step.</summary>
    public static Ext.PointMassIntegrator Integrator(DownrangeShot shot) =>
        new(Drag(shot), Air(shot.Conditions), Wind(shot.Conditions), null, new Ext.Vec3(0.0, -9.80665, 0.0),
            GmpDefaults.DragScale * shot.DragScale, GmpDefaults.TimeStep);

    /// <summary>Flies <paramref name="mv"/> at the fixed bore angle <paramref name="thetaRad"/> with GMP's integrator and
    /// samples each range (ascending) as GMP's Solver samples its rows. Ranges not reached within <paramref name="maxTime"/>
    /// are left out, as GMP leaves them out. The one loop Ogive copies from GMP's exterior code: GMP's Solver
    /// (src/Grt.Engine/Exterior/Solver.cs) flies only at its own zero angle, so its start state, step loop, linear
    /// interpolation and handling of ranges at or below 0 are repeated here; a test holds this to its rows bit for bit.</summary>
    public static List<FlownPoint> Fly(Ext.PointMassIntegrator integ, double mv, double thetaRad, IReadOnlyList<double> ranges,
        double maxTime = MaxTime)
    {
        var points = new List<FlownPoint>(ranges.Count);
        var s = new Ext.State(Ext.Vec3.Zero, new Ext.Vec3(mv * Math.Cos(thetaRad), mv * Math.Sin(thetaRad), 0.0), 0.0);
        var prev = s;
        int idx = 0;

        void Emit(double range, Ext.State a, Ext.State b)
        {
            double dx = b.Position.X - a.Position.X;
            double t = dx > 0.0 ? (range - a.Position.X) / dx : 0.0;
            double Lerp(double p, double q) => p + t * (q - p);
            var vel = new Ext.Vec3(Lerp(a.Velocity.X, b.Velocity.X), Lerp(a.Velocity.Y, b.Velocity.Y), Lerp(a.Velocity.Z, b.Velocity.Z));
            points.Add(new FlownPoint(range, Lerp(a.Position.Y, b.Position.Y), Lerp(a.Position.Z, b.Position.Z), vel.Magnitude, Lerp(a.Time, b.Time)));
        }

        while (idx < ranges.Count && ranges[idx] <= 0.0) { Emit(ranges[idx], s, s); idx++; }
        while (idx < ranges.Count && s.Time < maxTime)
        {
            prev = s;
            s = integ.Step(s);
            while (idx < ranges.Count && s.Position.X >= ranges[idx]) { Emit(ranges[idx], prev, s); idx++; }
        }
        return points;
    }

    /// <summary>The first ranges at which the speed falls under 1.2 and 1.0 times <paramref name="speedOfSound"/>, flown with
    /// GMP's integrator at the zero angle and interpolated linearly between its steps.</summary>
    public static TransonicPoint Transonic(Ext.PointMassIntegrator integ, double mv, double thetaRad, double speedOfSound, double maxTime = MaxTime)
    {
        double? trans = null, sub = null;
        var s = new Ext.State(Ext.Vec3.Zero, new Ext.Vec3(mv * Math.Cos(thetaRad), mv * Math.Sin(thetaRad), 0.0), 0.0);
        double At(Ext.State a, Ext.State b, double mach)
        {
            double va = a.Velocity.Magnitude / speedOfSound, vb = b.Velocity.Magnitude / speedOfSound;
            double t = va != vb ? (va - mach) / (va - vb) : 0;
            return a.Position.X + Math.Clamp(t, 0, 1) * (b.Position.X - a.Position.X);
        }
        if (mv / speedOfSound < TransonicMach) trans = 0;
        if (mv / speedOfSound < 1.0) sub = 0;
        while ((trans == null || sub == null) && s.Time < maxTime)
        {
            var prev = s;
            s = integ.Step(s);
            double m = s.Velocity.Magnitude / speedOfSound;
            if (trans == null && m < TransonicMach) trans = At(prev, s, TransonicMach);
            if (sub == null && m < 1.0) sub = At(prev, s, 1.0);
        }
        return new TransonicPoint(trans, sub);
    }

    /// <summary>The vertical spread at each range: each muzzle velocity in <paramref name="velocities"/> flown at the zero
    /// angle of <paramref name="result"/> (the rifle zeroed for the load's own velocity) with GMP's integrator; heights
    /// relative to the line of sight, with the row's aerodynamic jump added when it is on. A range fewer than two
    /// samples reach is left out.</summary>
    public static List<VerticalSpreadRow> Spread(DownrangeResult result, IReadOnlyList<double> velocities, CancellationToken cancel = default,
        Action<int>? progress = null)
    {
        var ranges = result.Solution.Rows.Select(r => r.RangeM).ToArray();
        double sight = result.Shot.Conditions.SightHeightM, theta = result.Solution.ZeroAngleRad;
        // GMP's aerodynamic jump rides on a calm-air zero, as a fixed angle per range; each sample takes the row's
        // (at the load's own velocity), so the spread is unchanged and its mean lies on the row's drop
        var jump = Jumps(result.Shot) ? result.Solution.Rows.Select(r => r.AeroJumpM).ToArray() : new double[ranges.Length];
        var heights = new double[ranges.Length][];
        for (int i = 0; i < ranges.Length; i++) heights[i] = new double[velocities.Count];
        var reached = new int[velocities.Count];
        int done = 0;
        Parallel.For(0, velocities.Count, new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = Batch.DefaultWorkers },
            () => Integrator(result.Shot), (k, _, integ) =>
            {
                var points = Fly(integ, velocities[k], theta, ranges);
                for (int i = 0; i < points.Count; i++) heights[i][k] = points[i].Y - sight + jump[i];
                reached[k] = points.Count;
                int n = Interlocked.Increment(ref done);
                if (n % 50 == 0) progress?.Invoke(n);
                return integ;
            }, _ => { });
        cancel.ThrowIfCancellationRequested();
        var rows = new List<VerticalSpreadRow>(ranges.Length);
        for (int i = 0; i < ranges.Length; i++)
        {
            var h = new List<double>(velocities.Count);
            for (int k = 0; k < velocities.Count; k++) if (reached[k] > i) h.Add(heights[i][k]);
            if (h.Count < 2) continue;
            h.Sort();
            double mean = h.Average();
            double sd = Math.Sqrt(h.Sum(x => (x - mean) * (x - mean)) / (h.Count - 1));
            rows.Add(new VerticalSpreadRow(ranges[i], sd, MonteCarlo.Percentile(h, 5), MonteCarlo.Percentile(h, 95), h[^1] - h[0], mean, h.Count));
        }
        return rows;
    }

    /// <summary>The muzzle velocity of the load (a snapshot) as GMP's calculator takes it from the simulation (ObtTool.Run,
    /// <see cref="RangeRun.RunAsIs"/>), or at a range day's powder temperature as GMP corrects it (<see cref="RangeRun.At"/>):
    /// the day's run, or the load's own when the temperature is the load's or the powder does not answer to it in GMP's
    /// engine. The load is never changed.</summary>
    public static DownrangeMv MuzzleVelocity(XDocument load, Grt.Engine.Settings settings, double? dayTempC)
    {
        if (dayTempC is not { } t)
        {
            var own = RangeRun.RunAsIs(load, settings);
            var (_, p) = Grt.Engine.GrtLoad.Parse(load);
            return new(RangeRun.Valid(own) ? own.Result.MuzzleVelocity : null, p.pt, null, null);
        }
        var r = RangeRun.At(load, settings, t);
        double? v = r.Outcome switch
        {
            RangeOutcome.Ran => r.Day!.Result.MuzzleVelocity,
            RangeOutcome.SameTemperature or RangeOutcome.NoChange => r.Own.Result.MuzzleVelocity,
            _ => null,
        };
        return new(v, r.OwnTempC, t, r.Outcome);
    }

    /// <summary>The bullet's mass from the load (kg; GMP's "mp", as its calculator's weight box takes it); 0 when none.</summary>
    public static double MassKg(XDocument load)
    {
        var (w, _) = Grt.Engine.GrtLoad.Parse(load);
        return double.IsFinite(w.mp) && w.mp > 0 ? w.mp : 0;
    }

    /// <summary>The muzzle velocities of a Monte Carlo run's samples that ran.</summary>
    public static double[] RanVelocities(McResult r) =>
        Enumerable.Range(0, r.Samples).Where(i => r.Outcome[i] == McOutcome.Ran && double.IsFinite(r.Velocity[i]) && r.Velocity[i] > 0)
            .Select(i => r.Velocity[i]).ToArray();
}
