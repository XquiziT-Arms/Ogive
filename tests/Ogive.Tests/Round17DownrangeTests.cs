using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Card;
using Ogive.Features.Downrange;
using Xunit;
using Ext = Grt.Engine.Exterior;
using SpreadStore = Ogive.Core.Store.Spreads;

namespace Ogive.Tests;

/// <summary>The Downrange sheet. The trajectory is GMP's own exterior ballistics (its Solver, as
/// its ballistic calculator fills it) to the last digit, the muzzle velocity is GMP's engine run as the Range days sheet
/// runs it, the vertical spread follows the muzzle-velocity spread, the inputs are kept per load in downrange.json (one
/// undo step each), and the dope card fits A4 and Letter.</summary>
[Collection("Language")]
public class Round17DownrangeTests
{
    static int _copies;

    /// <summary>A scratch copy of the first GMP example whose bullet has a BC.</summary>
    static LoadSession OpenCopy()
    {
        string example = GmpLoads.Examples.First(e => LoadBc.Of(XDocument.Load(GmpLoads.Path_(e))) is { } b && (b.G1 > 0 || b.G7 > 0));
        string path = Path.Combine(TestHome.NewFolder("downrange-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example), path);
        return LoadSession.Open(path);
    }

    static BallisticCalcState Air(double windMs = 4, double windFrom = 90) =>
        DownrangeStore.ToState(DownrangeStore.FromState(DownrangeStore.Defaults(false)), false) with
        {
            TemperatureC = 8, PressurePa = 92000, HumidityPct = 40, WindSpeedMs = windMs, WindDirectionDeg = windFrom,
            SightHeightM = 0.045, ZeroRangeM = 200, RangeStartM = 0, RangeStepM = 50, RangeMaxM = 1200,
        };

    // ── GMP first: the solver, the integrator and the muzzle velocity are GMP's own ─────────────────────────────

    [Theory]
    [InlineData("G1", 0.505, 860.0, 0.0097)]
    [InlineData("G7", 0.315, 790.0, 0.0127)]
    public void The_rows_are_GMPs_own_solver_as_its_calculator_fills_it_to_the_last_digit(string table, double bc, double mv, double mass)
    {
        var s = Air();
        var kind = table == "G7" ? DragKind.G7 : DragKind.G1;
        var ranges = Downrange.Ranges(s)!;
        var ours = Downrange.Solve(new DownrangeShot(s, kind, bc, mv, mass), ranges)!;
        // GMP's ballistic calculator's own recipe (Grt.App BallisticViewModel), written out
        double dir = s.WindDirectionDeg * Math.PI / 180;
        var gmp = new Ext.Solver().Solve(new Ext.ShotInputs
        {
            DragModel = table == "G7" ? Ext.StandardDrag.G7(bc) : Ext.StandardDrag.G1(bc),
            MuzzleVelocity = mv, SightHeight = s.SightHeightM, ZeroRange = s.ZeroRangeM, MassKg = mass, Ranges = ranges,
            Atmosphere = new Ext.Atmosphere(Ext.Units.CelsiusToKelvin(s.TemperatureC), s.StationPressurePa, s.HumidityPct / 100),
            Wind = new Ext.Vec3(-s.WindSpeedMs * Math.Cos(dir), 0, -s.WindSpeedMs * Math.Sin(dir)),
            InclinationDeg = 0, EnableSpinDrift = false, EnableAeroJump = false, EnableCoriolis = false,
        });
        Assert.Equal(gmp.ZeroAngleRad, ours.Solution.ZeroAngleRad);
        Assert.Equal(gmp.Rows.Count, ours.Solution.Rows.Count);
        for (int i = 0; i < gmp.Rows.Count; i++) Assert.Equal(gmp.Rows[i], ours.Solution.Rows[i]);   // a record: every field bit for bit
        Assert.Equal(25, ours.Solution.Rows.Count);
        Assert.True(ours.Solution.Rows[^1].DropM < 0);
        Assert.True(ours.Solution.Rows[^1].WindM < 0, "GMP's wind from 90°: the air moves toward -z and the bullet drifts with it");
    }

    /// <summary>With the aerodynamic jump on, the rows are still GMP's own solver as its calculator fills
    /// it (its Diameter, Length and Twist boxes, its twist hand and its "Aerodynamic jump"), to the last digit. The off case
    /// above is unchanged.</summary>
    [Theory]
    [InlineData("G1", 0.505, 860.0, 0.0097, 90.0, true)]
    [InlineData("G7", 0.315, 790.0, 0.0127, 270.0, true)]
    [InlineData("G7", 0.315, 790.0, 0.0127, 90.0, false)]
    [InlineData("G1", 0.505, 860.0, 0.0097, 45.0, false)]
    public void With_the_aerodynamic_jump_on_the_rows_are_GMPs_own_solver_as_its_calculator_fills_it(string table, double bc, double mv,
        double mass, double windFrom, bool right)
    {
        var s = Air(5, windFrom) with { AeroJump = true, TwistRightHand = right };
        var kind = table == "G7" ? DragKind.G7 : DragKind.G1;
        var ranges = Downrange.Ranges(s)!;
        var spin = new DownrangeSpin(0.00782, 0.0338, 0.254, false);
        var ours = Downrange.Solve(new DownrangeShot(s, kind, bc, mv, mass, spin), ranges)!;
        double dir = s.WindDirectionDeg * Math.PI / 180;
        var gmp = new Ext.Solver().Solve(new Ext.ShotInputs
        {
            DragModel = table == "G7" ? Ext.StandardDrag.G7(bc) : Ext.StandardDrag.G1(bc),
            MuzzleVelocity = mv, SightHeight = s.SightHeightM, ZeroRange = s.ZeroRangeM, MassKg = mass, Ranges = ranges,
            Atmosphere = new Ext.Atmosphere(Ext.Units.CelsiusToKelvin(s.TemperatureC), s.StationPressurePa, s.HumidityPct / 100),
            Wind = new Ext.Vec3(-s.WindSpeedMs * Math.Cos(dir), 0, -s.WindSpeedMs * Math.Sin(dir)),
            BulletDiameterM = 0.00782, BulletLengthM = 0.0338, TwistRateMPerTurn = 0.254, TwistRightHand = right,
            InclinationDeg = 0, EnableSpinDrift = false, EnableAeroJump = true, EnableCoriolis = false,
        });
        Assert.Equal(gmp.ZeroAngleRad, ours.Solution.ZeroAngleRad);
        Assert.Equal(gmp.Rows.Count, ours.Solution.Rows.Count);
        for (int i = 0; i < gmp.Rows.Count; i++) Assert.Equal(gmp.Rows[i], ours.Solution.Rows[i]);   // every field bit for bit
        Assert.Contains(ours.Solution.Rows, r => r.AeroJumpM != 0);
    }

    [Fact]
    public void Ogives_recipe_is_still_the_one_GMPs_calculator_uses()
    {
        string vm = File.ReadAllText(Path.Combine(GmpLoads.Root, "src", "Grt.App", "ViewModels", "BallisticViewModel.cs"));
        // GMP's calculator builds its air in Air(s) (the same three numbers as before) and its shot in Shot(...), which
        // its BC truing flies too
        Assert.Contains("static Ext.Atmosphere Air(BallisticCalcState s) =>", vm);
        Assert.Contains("new(Ext.Units.CelsiusToKelvin(s.TemperatureC), s.StationPressurePa, s.HumidityPct / 100);", vm);
        Assert.Contains("air = Air(s);", vm);
        Assert.Contains("Wind = new Ext.Vec3(-s.WindSpeedMs * Math.Cos(dir), 0, -s.WindSpeedMs * Math.Sin(dir))", vm);
        Assert.Contains("double dir = s.WindDirectionDeg * Math.PI / 180;", vm);
        Assert.Contains("UseG7 ? Ext.StandardDrag.G7(bc.Value.Value) : Ext.StandardDrag.G1(bc.Value.Value)", vm);
        // How GMP's calculator turns the aerodynamic jump on, and the sign it has had
        Assert.Contains("EnableAeroJump = AeroJump,", vm);
        Assert.Contains("TwistRightHand = TwistRightHand,", vm);
        Assert.Contains("BulletDiameterM = dia,", vm);
        Assert.Contains("TwistRateMPerTurn = twist,", vm);
        Assert.Contains("double? len = Length.Value is { } lv ? U(KeyLength).ToBase(lv) : dia is { } d0 && twist != null ? Ext.BulletLength.EstimateM(massKg, d0) : null;", vm);
        Assert.Contains("Ext.Stability.MillerSg(massKg, d1, l1, t1, mv, air)", vm);
        string jump = File.ReadAllText(Path.Combine(GmpLoads.Root, "src", "Grt.Engine", "Exterior", "Corrections", "AeroJump.cs"));
        Assert.Contains("double moa = -twistSign * moaPerMph * crosswindMph;", jump);
        string solver = File.ReadAllText(Path.Combine(GmpLoads.Root, "src", "Grt.Engine", "Exterior", "Solver.cs"));
        Assert.Contains("const double gAccel = 9.80665;", solver);
        Assert.Contains("inputs.DragScale, inputs.TimeStep", solver);
        string inputs = File.ReadAllText(Path.Combine(GmpLoads.Root, "src", "Grt.Engine", "Exterior", "ShotInputs.cs"));
        Assert.Contains("_timeStep = 0.0005, _maxTime = 12.0", inputs);
        Assert.Contains("DragScale { get; init; } = 1.0", inputs);
        Assert.Equal(12.0, Downrange.MaxTime);
    }

    [Fact]
    public void Flying_at_the_zero_angle_with_GMPs_integrator_gives_the_solvers_rows_exactly()
    {
        var s = Air(6, 300) with { RangeMaxM = 2500 };   // far enough to go subsonic
        var shot = new DownrangeShot(s, DragKind.G7, 0.29, 830, 0.0113);
        var ranges = Downrange.Ranges(s)!;
        var result = Downrange.Solve(shot, ranges)!;
        var points = Downrange.Fly(Downrange.Integrator(shot), shot.MuzzleVelocity, result.Solution.ZeroAngleRad, ranges);
        Assert.Equal(result.Solution.Rows.Count, points.Count);
        for (int i = 0; i < points.Count; i++)
        {
            var row = result.Solution.Rows[i];
            Assert.Equal(row.RangeM, points[i].RangeM);
            Assert.Equal(row.DropM, points[i].Y - s.SightHeightM);
            Assert.Equal(row.WindM, points[i].Z);
            Assert.Equal(row.Velocity, points[i].Speed);
            Assert.Equal(row.TimeOfFlight, points[i].Time);
        }
        // the transonic points lie where the rows cross Mach 1.2 and 1
        var tp = result.Transonic;
        Assert.NotNull(tp.TransonicM);
        Assert.NotNull(tp.SubsonicM);
        Assert.True(tp.TransonicM < tp.SubsonicM);
        var rows = result.Solution.Rows;
        Assert.True(rows.Last(r => r.RangeM <= tp.TransonicM!.Value).Mach >= 1.2 - 1e-9);
        Assert.True(rows.First(r => r.RangeM >= tp.SubsonicM!.Value).Mach <= 1.0 + 1e-9);
        Assert.Equal(rows.First(r => !r.Supersonic).RangeM, rows.First(r => r.RangeM >= tp.SubsonicM!.Value).RangeM);
    }

    [Fact]
    public void The_muzzle_velocity_is_GMPs_engine_run_as_the_range_days_sheet_runs_it()
    {
        using var s = OpenCopy();
        var snapshot = s.Doc.Snapshot();
        var own = Downrange.MuzzleVelocity(snapshot, s.Settings, null);
        Assert.Equal(RangeRun.RunAsIs(snapshot, s.Settings).Result.MuzzleVelocity, own.Velocity);
        Assert.Equal(Simulation.Run(snapshot, s.Settings).Result.MuzzleVelocity, own.Velocity);
        Assert.Null(own.Outcome);
        var at = RangeRun.At(snapshot, s.Settings, own.OwnTempC - 20);
        var cold = Downrange.MuzzleVelocity(snapshot, s.Settings, own.OwnTempC - 20);
        Assert.Equal(own.OwnTempC - 20, cold.DayTempC);
        Assert.Equal(at.Outcome, cold.Outcome);
        if (at.Outcome == RangeOutcome.Ran) Assert.Equal(at.Day!.Result.MuzzleVelocity, cold.Velocity);
        else Assert.Equal(own.Velocity, cold.Velocity);
        Assert.Equal(Grt.Engine.GrtLoad.Parse(snapshot).Item1.mp, Downrange.MassKg(snapshot));
        Assert.Equal(snapshot.ToString(), s.Doc.Snapshot().ToString());   // the load is never changed
    }

    // ── the vertical spread ──────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_vertical_spread_is_the_velocity_spread_times_the_drops_slope()
    {
        var s = Air(0, 0);
        var shot = new DownrangeShot(s, DragKind.G1, 0.48, 850, 0.0097);
        var result = Downrange.Solve(shot, Downrange.Ranges(s)!)!;
        // 401 velocities, a normal spread of SD 5 m/s laid out evenly by quantiles (deterministic)
        var v = Enumerable.Range(0, 401).Select(i => shot.MuzzleVelocity + 5 * Probit((i + 0.5) / 401)).ToArray();
        double sdV = Sd(v);
        var rows = Downrange.Spread(result, v, TestContext.Current.CancellationToken);
        Assert.Equal(result.Solution.Rows.Count - 1, rows.Count(r => r.RangeM > 0));
        var integ = Downrange.Integrator(shot);
        double theta = result.Solution.ZeroAngleRad;
        var ranges = rows.Select(r => r.RangeM).ToArray();
        var hi = Downrange.Fly(integ, shot.MuzzleVelocity + 1, theta, ranges);
        var lo = Downrange.Fly(integ, shot.MuzzleVelocity - 1, theta, ranges);
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].RangeM < 100) continue;
            double slope = Math.Abs(hi[i].Y - lo[i].Y) / 2;
            Assert.InRange(rows[i].SdM / (slope * sdV), 0.97, 1.03);
            Assert.True(rows[i].P5M < rows[i].MeanM && rows[i].MeanM < rows[i].P95M);
            Assert.Equal(401, rows[i].Count);
        }
        Assert.True(rows[^1].SdM > rows[rows.Count / 2].SdM, "the spread grows with the range");
        // the load's own velocity alone has no spread; the mean lies on the row's drop
        var one = Downrange.Spread(result, [shot.MuzzleVelocity, shot.MuzzleVelocity], TestContext.Current.CancellationToken);
        foreach (var r in one) Assert.Equal(0, r.SdM);
        for (int i = 0; i < one.Count; i++) Assert.Equal(result.Solution.Rows[i].DropM, one[i].MeanM, 12);
    }

    static double Sd(IReadOnlyList<double> x) { double m = x.Average(); return Math.Sqrt(x.Sum(a => (a - m) * (a - m)) / (x.Count - 1)); }

    /// <summary>The standard normal quantile (Acklam's approximation, ample for the test).</summary>
    static double Probit(double p)
    {
        double[] a = [-3.969683028665376e+01, 2.209460984245205e+02, -2.759285104469687e+02, 1.383577518672690e+02, -3.066479806614716e+01, 2.506628277459239e+00];
        double[] b = [-5.447609879822406e+01, 1.615858368580409e+02, -1.556989798598866e+02, 6.680131188771972e+01, -1.328068155288572e+01];
        double[] c = [-7.784894002430293e-03, -3.223964580411365e-01, -2.400758277161838e+00, -2.549732539343734e+00, 4.374664141464968e+00, 2.938163982698783e+00];
        double[] d = [7.784695709041462e-03, 3.224671290700398e-01, 2.445134137142996e+00, 3.754408661907416e+00];
        if (p < 0.02425) { double q = Math.Sqrt(-2 * Math.Log(p)); return (((((c[0] * q + c[1]) * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) / ((((d[0] * q + d[1]) * q + d[2]) * q + d[3]) * q + 1); }
        if (p > 1 - 0.02425) return -Probit(1 - p);
        double r0 = p - 0.5, r = r0 * r0;
        return (((((a[0] * r + a[1]) * r + a[2]) * r + a[3]) * r + a[4]) * r + a[5]) * r0 / (((((b[0] * r + b[1]) * r + b[2]) * r + b[3]) * r + b[4]) * r + 1);
    }

    // ── the sheet ────────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet : IDisposable
    {
        public readonly DownrangeViewModel Vm = new();
        public readonly SideStore Store;
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Load;
        public Sheet(LoadSession? load, UnitSet? units = null, SideStore? store = null, Action<SideStore, LoadSession?>? before = null)
        {
            Loc.Use("en");
            Load = load;
            Store = store ?? new SideStore(TestHome.NewFolder("downrange-sheet"));
            before?.Invoke(Store, load);
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.RunWork = work => Task.FromResult(work());
            Vm.Open(units ?? UnitSet.Metric);
        }
        public LoadDownrange? Stored => SideStore.ReadOne(DownrangeStore.Kind, Store.PathOf(DownrangeStore.Name)) is { } f && Load != null && LoadLinks.For(Load) is { } link
            ? DownrangeStore.LoadOf(f, link) : null;
        public void Dispose() { Vm.Close(); Load?.Dispose(); }
    }

    static void AddDay(SideStore store, LoadSession? load, string id, double ammoC, double? pressurePa = 86000, string? kind = null) =>
        RangeDays.Open(store).Change(f => f.Days.Add(new RangeDay
        {
            Id = id, Date = "2026-11-28", Place = "Test range", AirTempC = 3, PressurePa = pressurePa, PressureKind = kind ?? RangeDay.Station,
            HumidityPct = 70, WindSpeedMs = 2.5, WindFromDeg = 45, AmmoTemp = RangeDay.Measured, AmmoTempC = ammoC,
            Load = load != null ? LoadLinks.For(load) : null,
        }), out _);

    [Fact]
    public void A_new_load_flies_from_the_defaults_and_the_rows_are_the_core_ones()
    {
        using var sheet = new Sheet(OpenCopy(), UnitSet.Imperial);
        var vm = sheet.Vm;
        Assert.True(vm.IsOpen);
        Assert.True(vm.HasResult, vm.ResultNote);
        Assert.Equal("yd", vm.RangeUnit);
        Assert.Equal("in", vm.DropUnit);
        Assert.Equal("100", vm.Zero.Text);
        Assert.Equal(10, vm.Lines.Count);   // 100 to 1000 every 100
        Assert.Equal(11, vm.Headers.Count);
        Assert.Contains("Model estimate", vm.Lines[3].Spoken);
        var r = vm.Result!;
        var direct = Downrange.Solve(r.Shot, Downrange.Ranges(r.Shot.Conditions)!)!;
        Assert.Equal(direct.Solution.Rows, r.Solution.Rows);
        Assert.Equal(vm.Velocity!.Velocity, r.Shot.MuzzleVelocity);
        Assert.Equal("0.0", vm.Lines[0].Drop);   // the zero range (100 yd): GMP's "-0.0" shows as "0.0"
        Assert.Matches(@"^\d", vm.VelocityText);
        Assert.Contains("model estimate", vm.VelocityText);
        Assert.Null(sheet.Stored);   // nothing is written until a box is changed
        Assert.False(vm.HasDraft);
    }

    [Fact]
    public void Negative_numbers_carry_a_real_minus_and_the_energy_unit_does_not_break_on_screen_or_paper()
    {
        // 2.0 access (U7): the table's minus is U+2212, the digits untouched
        Assert.Equal("\u22121.5", DownrangeViewModel.F(-1.5, 1));
        Assert.Equal("1.5", DownrangeViewModel.F(1.5, 1));
        Assert.Equal("0.0", DownrangeViewModel.F(-0.0, 1));
        // U12: "ft-lb" holds together on screen (a word joiner after the hyphen), and the paper card carries no joiner
        Assert.Equal("ft-\u2060lb", DownrangeViewModel.Whole("ft-lb"));
        Assert.Equal("J", DownrangeViewModel.Whole("J"));
        using var sheet = new Sheet(OpenCopy(), UnitSet.Imperial);
        var vm = sheet.Vm;
        Assert.True(vm.HasResult, vm.ResultNote);
        Assert.Contains(vm.Headers, h => h.Contains(DownrangeViewModel.Whole(vm.EnergyUnit), StringComparison.Ordinal));
        Assert.All(vm.Lines.Select(l => l.Drop), d => Assert.DoesNotContain("-", d));
        var paper = vm.Sheet()!;
        // ordinal: a culture compare ignores the zero-width joiner and finds it everywhere
        Assert.All(paper.Heads, h => Assert.DoesNotContain("\u2060", h, StringComparison.Ordinal));
        Assert.Contains(paper.Heads, h => h.Contains(vm.EnergyUnit));
    }

    [Fact]
    public void A_typed_box_is_kept_in_the_base_unit_with_one_undo_step_and_flies_again()
    {
        using var sheet = new Sheet(OpenCopy(), UnitSet.Imperial);
        var vm = sheet.Vm;
        var before = vm.Result!.Solution.ZeroAngleRad;
        vm.Zero.Text = "200";
        vm.Wind.Text = "10";
        Assert.True(vm.HasDraft);
        Assert.True(vm.Commit());
        Assert.False(vm.HasDraft);
        var kept = sheet.Stored!;
        Assert.Equal(200 * Grt.Engine.Units.Yard, kept.ZeroRangeM, 12);
        Assert.Equal(RangeDays.WindUnit(UnitSet.Imperial).ToBase(10), kept.WindSpeedMs, 12);
        Assert.NotEqual(before, vm.Result!.Solution.ZeroAngleRad);
        Assert.Equal(200 * Grt.Engine.Units.Yard, vm.Result.Shot.Conditions.ZeroRangeM, 12);
        vm.SetUnits(UnitSet.Metric);
        Assert.Equal("183", vm.Zero.Text);
        Assert.True(vm.CanUndo);
        vm.Undo();   // both boxes were one step
        Assert.Equal("100", vm.Zero.Text);
        Assert.Null(sheet.Stored);   // back to no record: the defaults of the units shown, as for a new load
        Assert.Equal(100, vm.Result!.Shot.Conditions.ZeroRangeM, 9);
        Assert.Equal(0, vm.Result.Shot.Conditions.WindSpeedMs);
        vm.Redo();
        Assert.Equal("183", vm.Zero.Text);
    }

    [Fact]
    public void A_box_that_does_not_read_keeps_the_sheet_open_and_is_not_written()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        vm.Step.Text = "0";
        Assert.True(vm.Step.Bad);
        Assert.False(vm.Commit());
        vm.Close();
        Assert.True(vm.IsOpen);
        Assert.Null(sheet.Stored);
        vm.Step.Text = "25";
        vm.Max.Text = "100000";   // 4001 rows: more than the table takes
        Assert.True(vm.Commit());
        Assert.False(vm.HasResult);
        Assert.Contains("1,000", vm.ResultNote);
        vm.Max.Text = "300";
        Assert.True(vm.Commit());
        Assert.True(vm.HasResult);
        Assert.Equal(9, vm.Lines.Count);   // 100 to 300 every 25
        vm.Bc.Text = "11";   // more than any bullet has
        Assert.True(vm.Bc.Bad);
        Assert.False(vm.Commit());
        vm.Bc.Text = "";
        Assert.True(vm.Commit());
    }

    [Fact]
    public void The_drag_table_and_a_typed_BC_change_what_flies_and_the_load_is_never_changed()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        string load = sheet.Load!.Doc.Snapshot().ToString();
        var bcs = LoadBc.Of(sheet.Load.Doc.Snapshot());
        Assert.Equal(bcs.Auto, vm.Result!.Shot.Kind);
        Assert.Equal(bcs.Of(bcs.Auto), vm.Result.Shot.Bc);
        vm.Bc.Text = "0.412";
        Assert.True(vm.Commit());
        Assert.Equal(0.412, vm.Result!.Shot.Bc);
        vm.ChooseDrag(vm.DragChoices.Single(c => c.Id == DownrangeViewModel.G1));
        Assert.Equal(DragKind.G1, vm.Result!.Shot.Kind);
        Assert.Equal(0.412, vm.Result.Shot.Bc);
        vm.ChooseDrag(vm.DragChoices.Single(c => c.Id == DownrangeViewModel.G7));
        Assert.Equal(DragKind.G7, vm.Result!.Shot.Kind);
        Assert.Equal(DownrangeStore.G7, sheet.Stored!.Drag);
        vm.Bc.Text = "";
        Assert.True(vm.Commit());
        if (bcs.G7 > 0) Assert.Equal(bcs.G7, vm.Result!.Shot.Bc);
        else { Assert.False(vm.HasResult); Assert.Contains("G7", vm.ResultNote); }
        Assert.Equal(load, sheet.Load.Doc.Snapshot().ToString());
    }

    [Fact]
    public void A_linked_range_day_runs_the_muzzle_velocity_at_its_powder_temperature_and_its_air_can_be_taken()
    {
        using var sheet = new Sheet(OpenCopy(), before: (store, load) =>
        {
            AddDay(store, load, "cold", -15);
            AddDay(store, null, "other", 30);   // not this load's
        });
        var vm = sheet.Vm;
        Assert.True(vm.HasDays);
        Assert.Equal(2, vm.DayChoices.Count);
        var own = vm.Velocity!;
        Assert.False(vm.CanTakeDay);
        vm.ChooseDay(vm.DayChoices.Single(c => c.Id == "cold"));
        Assert.Equal("cold", sheet.Stored!.Day);
        var snapshot = sheet.Load!.Doc.Snapshot();
        var expected = Downrange.MuzzleVelocity(snapshot, sheet.Load.Settings, -15);
        Assert.Equal(expected.Velocity, vm.Velocity!.Velocity);
        Assert.Equal(expected.Velocity, vm.Result!.Shot.MuzzleVelocity);
        if (expected.Outcome == RangeOutcome.Ran) { Assert.NotEqual(own.Velocity, expected.Velocity); Assert.Contains("range day", vm.VelocityText); }
        Assert.True(vm.CanTakeDay);
        vm.TakeDay();
        var kept = sheet.Stored!;
        Assert.Equal(3, kept.TemperatureC);
        Assert.Equal(86000, kept.PressurePa);
        Assert.Equal(70, kept.HumidityPct);
        Assert.Equal(2.5, kept.WindSpeedMs);
        Assert.Equal(45, kept.WindFromDeg);
        Assert.Contains("Took the range day's air and wind.", sheet.Said);
        Assert.Equal(3, vm.Result!.Shot.Conditions.TemperatureC);
        vm.Undo();
        Assert.NotEqual(3, sheet.Stored!.TemperatureC);
        Assert.Equal("cold", sheet.Stored.Day);
        vm.ChooseDay(vm.DayChoices[0]);
        Assert.Equal(own.Velocity, vm.Velocity!.Velocity);
    }

    [Fact]
    public void A_sea_level_pressure_is_not_taken_over_and_a_day_gone_falls_back_to_the_loads_own()
    {
        using var sheet = new Sheet(OpenCopy(), before: (store, load) => AddDay(store, load, "sea", 5, 101800, RangeDay.SeaLevel));
        var vm = sheet.Vm;
        vm.ChooseDay(vm.DayChoices.Single(c => c.Id == "sea"));
        Assert.Contains("sea-level", vm.DayNote);
        double pressure = sheet.Stored!.PressurePa;
        vm.TakeDay();
        Assert.Equal(pressure, sheet.Stored!.PressurePa);
        Assert.Equal(3, sheet.Stored.TemperatureC);
        Assert.Contains("Took the range day's air and wind; its sea-level pressure was left out.", sheet.Said);
        vm.Close();
        RangeDays.Open(sheet.Store).Change(f => f.Days.Clear(), out _);
        vm.Open(UnitSet.Metric);
        Assert.False(vm.HasDays);
        Assert.Equal(Loc.T("Downrange.DayGone"), vm.DayNote);
        Assert.Null(vm.Velocity!.DayTempC);
    }

    [Fact]
    public void An_unsaved_load_keeps_its_inputs_in_memory_only()
    {
        using var sheet = new Sheet(LoadSession.New());
        var vm = sheet.Vm;
        Assert.Equal(Loc.T("Downrange.NotSaved"), vm.LoadNote);
        vm.Zero.Text = "300";
        Assert.True(vm.Commit());
        Assert.Equal("300", vm.Zero.Text);
        Assert.Equal("300", vm.Zero.Stored);
        Assert.False(File.Exists(sheet.Store.PathOf(DownrangeStore.Name)));
        Assert.False(vm.CanUndo);
        Assert.False(vm.CanRunSpread);
        Assert.Equal(Loc.T("Downrange.SpreadNeedsSave"), vm.SpreadSetup);
    }

    [Fact]
    public void With_no_load_the_sheet_says_so_and_a_typed_box_goes_back()
    {
        using var sheet = new Sheet(null);
        var vm = sheet.Vm;
        Assert.Equal(Loc.T("Downrange.NoLoad"), vm.LoadNote);
        Assert.False(vm.HasResult);
        vm.Zero.Text = "50";
        Assert.True(vm.Commit());
        Assert.Equal(vm.Zero.Stored, vm.Zero.Text);
        Assert.Null(vm.Sheet());
    }

    [Fact]
    public async Task The_spread_runs_the_loads_spreads_and_a_change_clears_it()
    {
        using var sheet = new Sheet(OpenCopy(), before: (store, load) =>
            SpreadStore.Open(store).Change(f =>
            {
                var l = SpreadStore.For(f, LoadLinks.For(load!)!, () => 99);
                l.Charge = new() { On = true, Sd = 0.1 * 64.79891e-6 };
                l.Temperature = new() { On = true, Sd = 2 };
                l.Samples = 200;
                l.Seed = 99;
            }, out _));
        var vm = sheet.Vm;
        Assert.True(vm.CanRunSpread, vm.SpreadSetup);
        Assert.Contains("200", vm.SpreadSetup);
        await vm.RunSpread();
        Assert.True(vm.HasSpread, vm.SpreadNote);
        Assert.Equal(vm.Lines.Count, vm.SpreadLines.Count);   // a spread row for every row of the table
        Assert.Contains("of 200;", vm.SpreadSummary);   // "Samples run: n of 200; ..."
        Assert.Equal(5, vm.SpreadHeaders.Count);
        Assert.Contains("Model estimate", vm.SpreadLines[^1].Spoken);
        // the same seed: the core numbers again
        var rec = SpreadStore.LoadOf(SideStore.ReadOne(SpreadStore.Kind, sheet.Store.PathOf(SpreadStore.Name))!, LoadLinks.For(sheet.Load!)!)!;
        var mc = MonteCarlo.Run(sheet.Load!.Doc.Snapshot(), sheet.Load.Settings, SpreadStore.ToCore(rec), new McOptions(rec.Samples, rec.Seed, null), null, TestContext.Current.CancellationToken);
        var rows = Downrange.Spread(vm.Result!, Downrange.RanVelocities(mc), TestContext.Current.CancellationToken);
        Assert.Equal(DownrangeViewModel.F(UnitCatalog.Millimetre.FromBase(rows[^1].SdM), 1), vm.SpreadLines[^1].Sd);
        Assert.Equal(vm.SpreadLines.Count, vm.Sheet()!.SpreadRows.Count);   // the dope card carries it
        vm.Zero.Text = "150";
        Assert.True(vm.Commit());
        Assert.False(vm.HasSpread);
        Assert.True(vm.CanRunSpread);
    }

    [Fact]
    public void Without_spreads_the_section_says_where_to_set_them()
    {
        using var sheet = new Sheet(OpenCopy());
        Assert.False(sheet.Vm.CanRunSpread);
        Assert.Equal(Loc.T("Downrange.SpreadNeedsSpreads"), sheet.Vm.SpreadSetup);
    }

    // ── the dope card ────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_dope_card_carries_the_table_and_fits_A4_and_Letter_over_as_many_pages_as_it_needs()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        foreach (var (step, max) in new[] { (100, 1000), (10, 1500), (5, 2000) })
        {
            vm.Step.Text = step.ToString(Loc.Culture);
            vm.Max.Text = max.ToString(Loc.Culture);
            Assert.True(vm.Commit());
            var card = vm.Sheet()!;
            Assert.Equal((max - 100) / step + 1, card.Rows.Count);   // from 100 m
            foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
            {
                var (bottoms, height) = DownrangePdf.PageFit(card, paper);
                foreach (var b in bottoms) Assert.True(b <= height - DownrangePdf.FooterRoom + 1e-6, $"{paper} {step}: {b} of {height}");
                if (step == 100) Assert.Single(bottoms);
                if (step == 5) Assert.True(bottoms.Count >= 3, $"{paper}: {bottoms.Count} pages");
                var texts = DownrangePdf.PageTexts(card, paper);
                Assert.Contains(texts, t => t.Contains("Dope card", StringComparison.OrdinalIgnoreCase));   // the heading is in capitals
                Assert.True(texts.Any(t => t.Contains(vm.Lines[^1].Drop)), $"{paper} {step}: {vm.Lines[^1].Drop} not in " + string.Join(" | ", texts.TakeLast(40)));
                Assert.Contains(texts, t => t.Contains("model estimate", StringComparison.OrdinalIgnoreCase));
                Assert.Contains(texts, t => t.Contains(Loc.T("Downrange.NotAdvice")[..20]));
                Assert.DoesNotContain(texts, t => t.Contains("GRT"));
                var pdf = DownrangePdf.ToBytes(card, paper);
                Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
            }
        }
        var lines = vm.Sheet()!.Conditions;
        Assert.Equal(3, lines.Count);   // the density altitude of a station pressure
        Assert.Contains("station pressure", lines[1]);
        Assert.Contains("Density altitude", lines[2]);
    }

    [Fact]
    public async Task The_dope_card_saves_where_the_user_picks_and_the_paper_is_the_cards()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        string folder = TestHome.NewFolder("downrange-pdf");
        CardPaper? chosen = null;
        vm.PaperChosen = p => chosen = p;
        vm.UseLetterCommand.Execute(null);
        Assert.Equal(CardPaper.Letter, chosen);
        Assert.True(vm.IsLetter);
        string? name = null;
        vm.PickSave = (_, n, _) => { name = n; return Task.FromResult<string?>(Path.Combine(folder, n)); };
        await vm.SavePdf();
        Assert.EndsWith("dope card.pdf", name);
        Assert.True(File.Exists(Path.Combine(folder, name!)));
        Assert.Contains(sheet.Said, s => s.Contains(name!));
        vm.PickSave = (_, _, _) => Task.FromResult<string?>(null);   // cancelled: nothing said, nothing written
        int said = sheet.Said.Count;
        await vm.SavePdf();
        Assert.Equal(said, sheet.Said.Count);
    }

    // ── the words ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_downrange_words_give_no_advice_in_any_language_and_say_model_estimate()
    {
        var banned = new Regex(@"\b(safe|best|recommend\w*|optimal|ideal|better|good)\b", RegexOptions.IgnoreCase);
        string dir = Path.Combine(SourceLang());
        var en = Lang(Path.Combine(dir, "en.json"));
        foreach (var (k, v) in en.Where(e => e.Key.StartsWith("Downrange.")))
        {
            Assert.False(banned.IsMatch(v), $"{k}: {v}");
            Assert.DoesNotContain("CUP", v);
            Assert.DoesNotContain("hold", v.Replace("where to hold", ""), StringComparison.OrdinalIgnoreCase);
        }
        Assert.Contains("model estimate", en["Downrange.ModelNote"]);
        Assert.Contains("not load data", en["Downrange.NotAdvice"]);
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var t = Lang(file);
            foreach (var (k, v) in t.Where(e => e.Key.StartsWith("Downrange.")))
            {
                Assert.DoesNotContain("GRT", v);
                foreach (var keep in new[] { "G1", "G7", "MOA", "mil", "Mach" })
                    if (en[k].Contains(keep) && !(keep == "Mach" && Regex.IsMatch(v, @"[\p{IsCJKUnifiedIdeographs}\p{IsHiragana}\p{IsKatakana}\p{IsHangulSyllables}\p{IsCyrillic}]"))) Assert.True(v.Contains(keep), $"{Path.GetFileName(file)} {k}: {keep}");
            }
            Assert.True(t.ContainsKey("Store.Kind.downrange"), file);
        }
    }

    static string SourceLang([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive", "Lang"));

    static Dictionary<string, string> Lang(string path) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
}
