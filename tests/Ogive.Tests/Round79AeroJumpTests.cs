using System.Text.Json;
using System.Xml.Linq;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Card;
using Ogive.Features.Downrange;
using Xunit;
using Ext = Grt.Engine.Exterior;

namespace Ogive.Tests;

/// <summary>GMP's aerodynamic jump on the Downrange sheet. GMP fixed the jump's sign (commit d0b6bc38); the sheet now has
/// GMP's calculator's "Aerodynamic jump" switch (off by default, kept in downrange.json) and its twist hand, and turns on
/// GMP's own EnableAeroJump with the load's bullet and twist as GMP's calculator passes them. The jump is GMP's to the last
/// bit; Ogive only shows it (its own column, the summary's Sg, the dope card).</summary>
[Collection("Language")]
public class Round79AeroJumpTests
{
    static int _copies;

    /// <summary>A 6.5 mm, 144 gr bullet 35.97 mm long from an 8 in twist (all in m).</summary>
    static readonly DownrangeSpin Bullet = new(0.00671, 0.03597, 0.2032, false);
    const double Mass = 0.00933;

    static BallisticCalcState Air(double windMs = 4, double windFrom = 90, bool jump = true, bool right = true) =>
        DownrangeStore.ToState(DownrangeStore.FromState(DownrangeStore.Defaults(false)), false) with
        {
            TemperatureC = 8, PressurePa = 92000, HumidityPct = 40, WindSpeedMs = windMs, WindDirectionDeg = windFrom,
            SightHeightM = 0.045, ZeroRangeM = 200, RangeStartM = 0, RangeStepM = 50, RangeMaxM = 1200,
            AeroJump = jump, TwistRightHand = right,
        };

    static DownrangeResult Fly(BallisticCalcState s, DownrangeSpin? spin = null, DragKind kind = DragKind.G7, double bc = 0.33, double mv = 830) =>
        Downrange.Solve(new DownrangeShot(s, kind, bc, mv, Mass, spin ?? Bullet), Downrange.Ranges(s)!)!;

    // ── the sign: GMP's fix, as Litz has it ───────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(90.0, true, 1)]     // right twist, wind from the right: high
    [InlineData(270.0, true, -1)]   // right twist, wind from the left: low
    [InlineData(90.0, false, -1)]   // left twist, wind from the right: low
    [InlineData(270.0, false, 1)]   // left twist, wind from the left: high
    [InlineData(60.0, true, 1)]     // a quartering wind from the right still throws a right twist high
    [InlineData(300.0, true, -1)]
    public void The_jump_throws_the_bullet_high_or_low_as_the_twist_and_the_crosswind_say(double windFrom, bool right, int sign)
    {
        var on = Fly(Air(5, windFrom, right: right));
        var off = Fly(Air(5, windFrom, jump: false, right: right));
        Assert.Equal(off.Solution.ZeroAngleRad, on.Solution.ZeroAngleRad);   // the zero is a calm-air one: the jump does not move it
        Assert.Equal(off.Solution.Rows.Count, on.Solution.Rows.Count);
        for (int i = 0; i < on.Solution.Rows.Count; i++)
        {
            var (a, b) = (on.Solution.Rows[i], off.Solution.Rows[i]);
            Assert.Equal(0.0, b.AeroJumpM);
            if (a.RangeM == 0) { Assert.Equal(0.0, a.AeroJumpM); continue; }
            Assert.Equal(sign, Math.Sign(a.AeroJumpM));
            Assert.Equal(b.DropM + a.AeroJumpM, a.DropM);   // the jump is added to the drop and nothing else moves
            Assert.Equal(sign, Math.Sign(a.DropM - b.DropM));
            Assert.Equal(b.WindM, a.WindM);
            Assert.Equal(b.Velocity, a.Velocity);
            Assert.Equal(b.TimeOfFlight, a.TimeOfFlight);
        }
        // the elevation to dial is the other way round: a bullet thrown high needs less come-up
        var far = (on.Solution.Rows[^1], off.Solution.Rows[^1]);
        Assert.Equal(-sign, Math.Sign(far.Item1.ElevationMil - far.Item2.ElevationMil));
    }

    [Theory]
    [InlineData(90.0), InlineData(270.0), InlineData(45.0), InlineData(200.0)]
    public void A_left_twist_mirrors_the_right_twists_jump_exactly(double windFrom)
    {
        var right = Fly(Air(6, windFrom, right: true));
        var left = Fly(Air(6, windFrom, right: false));
        Assert.Equal(right.Solution.ZeroAngleRad, left.Solution.ZeroAngleRad);
        for (int i = 0; i < right.Solution.Rows.Count; i++)
        {
            Assert.Equal(-right.Solution.Rows[i].AeroJumpM, left.Solution.Rows[i].AeroJumpM);
            Assert.Equal(right.Solution.Rows[i].WindM, left.Solution.Rows[i].WindM);
        }
    }

    [Theory]
    [InlineData(0.0), InlineData(180.0)]
    public void A_head_or_tail_wind_and_a_calm_day_give_no_jump(double windFrom)
    {
        foreach (var s in new[] { Air(7, windFrom), Air(0, 90) })
            Assert.All(Fly(s).Solution.Rows, r => Assert.True(Math.Abs(r.AeroJumpM) < 1e-12, $"{r.RangeM}: {r.AeroJumpM}"));
    }

    // ── off is the shot, bit for bit ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void Off_the_shot_is_round_17s_even_with_the_loads_bullet_and_twist_at_hand()
    {
        var s = Air(5, 90, jump: false);
        var ranges = Downrange.Ranges(s)!;
        var bare = new DownrangeShot(s, DragKind.G1, 0.5, 850, Mass);
        var with = bare with { Spin = Bullet };
        var (x, y) = (Downrange.Inputs(bare, ranges), Downrange.Inputs(with, ranges));
        Assert.Equal(x, y with { DragModel = x.DragModel, Ranges = x.Ranges, Atmosphere = x.Atmosphere });   // the objects are new each time
        var i = Downrange.Inputs(with, ranges);
        Assert.False(i.EnableAeroJump);
        Assert.Null(i.BulletDiameterM);
        Assert.Null(i.TwistRateMPerTurn);
        Assert.False(Downrange.Jumps(with));
        Assert.Equal(Downrange.Solve(bare, ranges)!.Solution.Rows, Downrange.Solve(with, ranges)!.Solution.Rows);
    }

    [Fact]
    public void On_without_the_loads_bullet_or_twist_GMP_has_no_Sg_and_the_rows_are_without_a_jump()
    {
        var s = Air(5, 90);
        var ranges = Downrange.Ranges(s)!;
        var shot = new DownrangeShot(s, DragKind.G1, 0.5, 850, Mass);
        Assert.True(Downrange.Inputs(shot, ranges).EnableAeroJump);
        Assert.False(Downrange.Jumps(shot));
        Assert.Null(Downrange.Sg(shot));
        Assert.Equal(Downrange.Solve(shot with { Conditions = s with { AeroJump = false } }, ranges)!.Solution.Rows,
            Downrange.Solve(shot, ranges)!.Solution.Rows);
    }

    // ── the bullet and twist from the load, as GMP's calculator's boxes default to them ─────────────────────────

    static XDocument Example() => XDocument.Load(GmpLoads.Path_(GmpLoads.Examples[0]));

    static XDocument Without(XDocument load, params string[] names)
    {
        var copy = new XDocument(load);
        foreach (var e in copy.Descendants().Where(e => names.Contains((string?)e.Attribute("name"), StringComparer.OrdinalIgnoreCase)).ToList())
            e.Remove();
        return copy;
    }

    [Fact]
    public void The_bullet_and_twist_come_from_the_load_and_a_missing_length_is_GMPs_estimate()
    {
        var load = Example();
        var (w, _) = Grt.Engine.GrtLoad.Parse(load);
        var spin = Downrange.Spin(load)!;
        Assert.Equal(new DownrangeSpin(w.Dbul, w.gLen, w.twistlen / 1000, false), spin);
        var noLength = Downrange.Spin(Without(load, "glen"))!;
        Assert.True(noLength.LengthEstimated);
        Assert.Equal(Ext.BulletLength.EstimateM(w.mp, w.Dbul), noLength.LengthM);
        Assert.Equal((w.Dbul, w.twistlen / 1000), (noLength.DiameterM, noLength.TwistM));
        Assert.Null(Downrange.Spin(Without(load, "twistlen")));
        Assert.Null(Downrange.Spin(Without(load, "dbul")));
        // GMP's Sg (Miller) at the muzzle velocity, in the shot's air
        var s = Air();
        var shot = new DownrangeShot(s, DragKind.G7, 0.3, 840, w.mp, spin);
        var air = new Ext.Atmosphere(Ext.Units.CelsiusToKelvin(s.TemperatureC), s.StationPressurePa, s.HumidityPct / 100);
        Assert.Equal(Ext.Stability.MillerSg(w.mp, w.Dbul, w.gLen, w.twistlen / 1000, 840, air), Downrange.Sg(shot));
        Assert.Equal(load.ToString(), Example().ToString());   // the load is never changed
    }

    // ── integrator 13.2 (c): the inputs as GMP's calculator's boxes hold them ───────────────────────────────────────

    /// <summary>GMP's BallisticViewModel, written out from its code: the Weight, Diameter, Length and Twist boxes show the
    /// load's value with <c>Show(u, si, u.Decimals, positive: true)</c> ("0.##" invariant) and Recalc reads the box back
    /// (<c>_mass.ToBase(Weight.Value)</c>, FieldViewModel.TryParse: invariant for these texts).</summary>
    static double? GmpBox(double si, UnitDef u)
    {
        if (!(si > 0)) return null;
        string text = u.FromBase(si).ToString(u.Decimals <= 0 ? "0" : "0." + new string('#', u.Decimals), System.Globalization.CultureInfo.InvariantCulture);
        double v = double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        return v > 0 ? u.ToBase(v) : null;
    }

    /// <summary>A load whose bullet and twist have more decimals than any box shows, so the rounding shows in the jump.</summary>
    static XDocument Odd(XDocument load)
    {
        foreach (var e in load.Descendants("input"))
        {
            string? name = (string?)e.Attribute("name");
            double k = name switch { "Dbul" => 1.000731, "glen" => 1.002917, "twistlen" => 1.003163, "mp" => 1.000419, _ => 0 };
            if (k == 0 || !double.TryParse((string?)e.Attribute("value"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)) continue;
            e.SetAttributeValue("value", (v * k).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        }
        return load;
    }

    public static IEnumerable<TheoryDataRow<bool, bool>> BoxCases() =>
        [new(false, false), new(true, false), new(false, true), new(true, true)];

    [Theory]
    [MemberData(nameof(BoxCases))]
    public void The_sheet_flies_the_weight_bullet_and_twist_as_GMPs_calculator_boxes_round_them_to_the_last_bit(bool imperial, bool noLength)
    {
        var units = imperial ? UnitSet.Imperial : UnitSet.Metric;
        using var sheet = new Sheet(OpenCopy(d => noLength ? Without(Odd(d), "glen") : Odd(d)), units);
        var vm = sheet.Vm;
        vm.Wind.Text = "10";
        vm.Direction.Text = "90";
        Assert.True(vm.Commit());
        vm.AeroJump = true;
        Assert.True(vm.HasJump, vm.JumpNote);
        var r = vm.Result!;
        var (w, _) = Grt.Engine.GrtLoad.Parse(sheet.Load.Doc.Snapshot());
        // GMP's Recalc: massKg, dia, twist from the boxes; len from its box, else BulletLength.EstimateM(massKg, dia)
        double massKg = GmpBox(w.mp, units["mp", Quantity.Mass])!.Value;
        double dia = GmpBox(w.Dbul, units["Dbul", Quantity.Length])!.Value;
        double twist = GmpBox(w.twistlen / 1000, units["twistlen", Quantity.Length])!.Value;
        double len = noLength ? Ext.BulletLength.EstimateM(massKg, dia) : GmpBox(w.gLen, units["glen", Quantity.Length])!.Value;
        Assert.Equal(massKg, r.Shot.MassKg);
        Assert.Equal(new DownrangeSpin(dia, len, twist, noLength), r.Shot.Spin);
        // the rounding is real here: the exact load values would fly another jump
        Assert.NotEqual(w.Dbul, dia);
        var exact = Downrange.Solve(r.Shot with { MassKg = w.mp, Spin = Downrange.Spin(sheet.Load.Doc.Snapshot()) }, Downrange.Ranges(r.Shot.Conditions)!)!;
        Assert.NotEqual(exact.Solution.Rows.Select(x => x.AeroJumpM), r.Solution.Rows.Select(x => x.AeroJumpM));
        // GMP's exterior solver on GMP's ShotInputs as its Recalc fills them (the sheet's switches): the rows to the last bit
        var s = r.Shot.Conditions;
        double dir = s.WindDirectionDeg * Math.PI / 180;
        var gmp = new Ext.Solver().Solve(new Ext.ShotInputs
        {
            DragModel = r.Shot.Kind == DragKind.G7 ? Ext.StandardDrag.G7(r.Shot.Bc) : Ext.StandardDrag.G1(r.Shot.Bc),
            MuzzleVelocity = r.Shot.MuzzleVelocity, SightHeight = s.SightHeightM, ZeroRange = s.ZeroRangeM, MassKg = massKg,
            Ranges = Downrange.Ranges(s)!,
            Atmosphere = new Ext.Atmosphere(Ext.Units.CelsiusToKelvin(s.TemperatureC), s.StationPressurePa, s.HumidityPct / 100),
            Wind = new Ext.Vec3(-s.WindSpeedMs * Math.Cos(dir), 0, -s.WindSpeedMs * Math.Sin(dir)),
            BulletDiameterM = dia, BulletLengthM = len, TwistRateMPerTurn = twist, TwistRightHand = s.TwistRightHand,
            InclinationDeg = 0, EnableSpinDrift = false, EnableCoriolis = false, EnableAeroJump = true,   // Ogive's sheet: spin drift, Coriolis and incline off
        });
        Assert.Equal(gmp.ZeroAngleRad, r.Solution.ZeroAngleRad);
        Assert.Equal(gmp.Rows, r.Solution.Rows);
        Assert.Equal(Ext.Stability.MillerSg(massKg, dia, len, twist, r.Shot.MuzzleVelocity,
            new Ext.Atmosphere(Ext.Units.CelsiusToKelvin(s.TemperatureC), s.StationPressurePa, s.HumidityPct / 100)), Downrange.Sg(r.Shot));
    }

    /// <summary>With the switch off the sheet flies the load's own weight, as 13.1 did, so energy (and
    /// every other column) is the to the last bit, in metric and imperial.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void With_the_switch_off_the_weight_is_the_loads_own_and_energy_is_unchanged_to_the_last_bit(bool imperial)
    {
        var units = imperial ? UnitSet.Imperial : UnitSet.Metric;
        using var sheet = new Sheet(OpenCopy(Odd), units);
        var vm = sheet.Vm;
        Assert.True(vm.Commit());
        Assert.False(vm.AeroJump);
        var r = vm.Result!;
        var snapshot = sheet.Load.Doc.Snapshot();
        double exact = Downrange.MassKg(snapshot);
        Assert.Equal(exact, r.Shot.MassKg);
        Assert.NotEqual(Downrange.MassKg(snapshot, units), exact);   // the rounding would have changed it
        Assert.Null(r.Shot.Spin);
        var ranges = Downrange.Ranges(r.Shot.Conditions)!;
        Assert.Equal(Downrange.Solve(r.Shot with { MassKg = exact }, ranges)!.Solution.Rows.Select(x => x.EnergyJ),
            r.Solution.Rows.Select(x => x.EnergyJ));
        Assert.Equal(new Ext.Solver().Solve(Downrange.Inputs(r.Shot with { MassKg = exact }, ranges)).Rows, r.Solution.Rows);
    }

    [Fact]
    public void A_box_that_would_show_nothing_or_zero_gives_nothing_as_in_GMP()
    {
        var mm = UnitSet.Metric["Dbul", Quantity.Length];
        Assert.Equal(0, Downrange.AsGmpBox(0, mm));
        Assert.Equal(0, Downrange.AsGmpBox(-1, mm));
        Assert.Equal(0, Downrange.AsGmpBox(double.NaN, mm));
        Assert.Equal(0, Downrange.AsGmpBox(1e-9, mm));   // shows "0", which GMP's box refuses
        Assert.Equal(GmpBox(0.0078234, mm), Downrange.AsGmpBox(0.0078234, mm));
    }

    // ── downrange.json ────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_switch_and_the_hand_are_kept_in_the_record_and_an_old_record_reads_as_off_and_right_hand()
    {
        var r = DownrangeStore.FromState(DownrangeStore.Defaults(false));
        Assert.False(r.AeroJump);
        Assert.False(r.LeftTwist);
        var s = DownrangeStore.ToState(r, false);
        Assert.False(s.AeroJump);
        Assert.True(s.TwistRightHand);
        r.AeroJump = true;
        r.LeftTwist = true;
        s = DownrangeStore.ToState(r, false);
        Assert.True(s.AeroJump);
        Assert.False(s.TwistRightHand);
        var back = DownrangeStore.FromState(s);
        Assert.Equal((true, true), (back.AeroJump, back.LeftTwist));
        var copy = DownrangeStore.Copy(r);
        Assert.Equal((true, true), (copy.AeroJump, copy.LeftTwist));
        string json = JsonSerializer.Serialize(r, SideStore.Json);
        Assert.Contains("\"aeroJump\":true", json.Replace(" ", ""));
        Assert.Contains("\"leftTwist\":true", json.Replace(" ", ""));

        // a file written in earlier versions
        var store = new SideStore(TestHome.NewFolder("aero-old"));
        File.WriteAllText(store.PathOf(DownrangeStore.Name), """
            {"schema":1,"loads":[{"load":{"path":"/old.grtload"},"zeroRangeM":300,"windSpeedMs":4,"windFromDeg":90}]}
            """);
        var old = DownrangeStore.Open(store).Data.Loads.Single();
        Assert.Equal((false, false), (old.AeroJump, old.LeftTwist));
        Assert.Equal(300, old.ZeroRangeM);
        Assert.Equal(DownrangeStore.Schema, 1);   // the schema stays: new fields with defaults that read as before
    }

    // ── the sheet ────────────────────────────────────────────────────────────────────────────────────────────────

    static LoadSession OpenCopy(Func<XDocument, XDocument>? change = null)
    {
        string example = GmpLoads.Examples.First(e => LoadBc.Of(XDocument.Load(GmpLoads.Path_(e))) is { } b && (b.G1 > 0 || b.G7 > 0));
        string path = Path.Combine(TestHome.NewFolder("aero-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        if (change == null) File.Copy(GmpLoads.Path_(example), path);
        else change(XDocument.Load(GmpLoads.Path_(example))).Save(path);
        return LoadSession.Open(path);
    }

    sealed class Sheet : IDisposable
    {
        public readonly DownrangeViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("aero-sheet"));
        public readonly List<string> Problems = [];
        public readonly LoadSession Load;
        public Sheet(LoadSession load, UnitSet? units = null)
        {
            Loc.Use("en");
            Load = load;
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.Say = _ => { };
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.RunWork = work => Task.FromResult(work());
            Vm.Open(units ?? UnitSet.Metric);
        }
        public LoadDownrange? Stored => SideStore.ReadOne(DownrangeStore.Kind, Store.PathOf(DownrangeStore.Name)) is { } f && LoadLinks.For(Load) is { } link
            ? DownrangeStore.LoadOf(f, link) : null;
        public void Dispose() { Vm.Close(); Load.Dispose(); }
    }

    [Fact]
    public void The_switch_is_off_by_default_one_undo_step_on_and_adds_the_jump_column_the_Sg_and_the_note()
    {
        using var sheet = new Sheet(OpenCopy(), UnitSet.Imperial);
        var vm = sheet.Vm;
        Assert.True(vm.HasResult, vm.ResultNote);
        Assert.False(vm.AeroJump);
        Assert.True(vm.RightHand);
        Assert.False(vm.HasJump);
        Assert.Equal(11, vm.Columns);
        Assert.Equal(11, vm.Headers.Count);
        Assert.All(vm.Lines, l => Assert.Null(l.Jump));
        Assert.Equal(Loc.T("Downrange.ModelNote"), vm.ModelNote);
        Assert.False(vm.HasJumpNote);
        var offRows = vm.Result!.Solution.Rows;

        vm.Wind.Text = "10";
        vm.Direction.Text = "90";
        Assert.True(vm.Commit());
        var windRows = vm.Result!.Solution.Rows;
        vm.AeroJump = true;   // one undo step
        Assert.True(sheet.Stored!.AeroJump);
        Assert.False(sheet.Stored!.LeftTwist);
        Assert.True(vm.HasJump);
        Assert.Equal(12, vm.Columns);
        Assert.Equal(12, vm.Headers.Count);
        Assert.Equal("Aero jump in", vm.Headers[2]);
        Assert.All(vm.Lines, l => Assert.Equal(12, l.Cells.Length));
        var r = vm.Result!;
        Assert.True(Downrange.Jumps(r.Shot));
        Assert.Equal(Downrange.Spin(sheet.Load.Doc.Snapshot(), UnitSet.Imperial), r.Shot.Spin);   // as GMP's boxes hold it
        Assert.Equal(windRows.Select(x => x.Unmoved()), r.Solution.Rows.Select(x => x.Unmoved()));
        // right twist, wind from the right: every row past the muzzle is thrown high, and the column says so with a +
        foreach (var (line, row) in vm.Lines.Zip(r.Solution.Rows))
        {
            Assert.True(row.AeroJumpM > 0, $"{row.RangeM}");
            Assert.Equal(DownrangeViewModel.Plus(Grt.Core.UnitCatalog.Inch.FromBase(row.AeroJumpM), 1), line.Jump);
            Assert.StartsWith("+", line.Jump);
            Assert.Contains("Aerodynamic jump in the drop: " + line.Jump + " in", line.Spoken);
        }
        Assert.Contains("Stability Sg ", vm.Summary);
        Assert.Contains("(Miller)", vm.Summary);
        Assert.Contains("model estimate", vm.Summary);
        Assert.Equal(Loc.T("Downrange.ModelNoteJump"), vm.ModelNote);
        Assert.StartsWith("Worked out from the load: twist 1 turn in", vm.JumpNote);

        vm.RightHand = false;   // a left twist: the same jump the other way
        Assert.True(sheet.Stored!.LeftTwist);
        Assert.All(vm.Result!.Solution.Rows.Zip(r.Solution.Rows), p => Assert.Equal(-p.Second.AeroJumpM, p.First.AeroJumpM));
        Assert.All(vm.Lines, l => Assert.StartsWith("−", l.Jump));

        vm.Undo();   // the hand
        Assert.True(vm.RightHand);
        vm.Undo();   // the switch
        Assert.False(vm.AeroJump);
        Assert.False(vm.HasJump);
        Assert.Equal(11, vm.Headers.Count);
        Assert.Equal(windRows, vm.Result!.Solution.Rows);
        vm.Undo();   // the wind
        Assert.Equal(offRows, vm.Result!.Solution.Rows);
        Assert.Null(sheet.Stored);
        vm.Redo();
        vm.Redo();
        Assert.True(vm.AeroJump);
        Assert.True(vm.HasJump);
        Assert.Empty(sheet.Problems);
    }

    [Fact]
    public void A_load_without_a_twist_says_the_jump_needs_one_and_a_load_without_a_length_says_it_is_estimated()
    {
        using (var sheet = new Sheet(OpenCopy(d => Without(d, "twistlen"))))
        {
            var vm = sheet.Vm;
            vm.AeroJump = true;
            Assert.True(vm.HasResult, vm.ResultNote);
            Assert.False(vm.HasJump);
            Assert.Equal(11, vm.Headers.Count);
            Assert.Equal(Loc.T("Downrange.AeroJumpNeeds"), vm.JumpNote);
            Assert.Equal(Loc.T("Downrange.ModelNote"), vm.ModelNote);
            Assert.DoesNotContain("Sg", vm.Summary);
        }
        using (var sheet = new Sheet(OpenCopy(d => Without(d, "glen"))))
        {
            var vm = sheet.Vm;
            vm.AeroJump = true;
            Assert.True(vm.HasJump);
            Assert.True(vm.Result!.Shot.Spin!.LengthEstimated);
            Assert.Contains("GMP's estimate from the weight", vm.JumpNote);
        }
    }

    [Fact]
    public void The_dope_card_carries_the_jump_column_the_condition_line_and_the_note_on_A4_and_Letter()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        vm.Wind.Text = "5";
        vm.Direction.Text = "270";
        Assert.True(vm.Commit());
        vm.AeroJump = true;
        var card = vm.Sheet()!;
        Assert.Equal(Loc.F("Downrange.ColJump", vm.DropUnit), card.Heads[2]);
        Assert.StartsWith("Aero jump ", card.Heads[2]);
        Assert.Contains(card.Conditions, c => c.StartsWith("Aerodynamic jump on · right-hand twist · Sg ", StringComparison.Ordinal));
        Assert.Contains(Loc.T("Downrange.ModelNoteJump"), card.Notes);
        Assert.All(card.Rows, row => Assert.Equal(card.Heads.Count, row.Length));
        Assert.All(vm.Lines, l => Assert.StartsWith("−", l.Jump));   // right twist, wind from the left: low
        foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
        {
            var texts = DownrangePdf.PageTexts(card, paper);
            Assert.Contains(texts, t => t.Contains("Aero jump"));
            Assert.Contains(texts, t => t.Contains(vm.Lines[^1].Jump!));
            var (bottoms, height) = DownrangePdf.PageFit(card, paper);
            foreach (var b in bottoms) Assert.True(b <= height - DownrangePdf.FooterRoom + 1e-6, $"{paper}: {b} of {height}");
        }
        vm.RightHand = false;
        Assert.Contains(vm.Sheet()!.Conditions, c => c.StartsWith("Aerodynamic jump on · left-hand twist · Sg ", StringComparison.Ordinal));
    }

    [Fact]
    public void The_vertical_spread_carries_the_rows_jump_and_keeps_its_width()
    {
        var on = Fly(Air(6, 90));
        var off = Fly(Air(6, 90, jump: false));
        double[] v = [825, 830, 835, 828, 833, 821, 839, 830];
        var a = Downrange.Spread(on, v, TestContext.Current.CancellationToken);
        var b = Downrange.Spread(off, v, TestContext.Current.CancellationToken);
        Assert.Equal(b.Count, a.Count);
        for (int i = 0; i < a.Count; i++)
        {
            double jump = on.Solution.Rows.Single(r => r.RangeM == a[i].RangeM).AeroJumpM;
            Assert.Equal(b[i].SdM, a[i].SdM, 12);
            Assert.Equal(b[i].ExtentM, a[i].ExtentM, 12);
            Assert.Equal(b[i].MeanM + jump, a[i].MeanM, 12);
            Assert.Equal(b[i].P5M + jump, a[i].P5M, 12);
        }
    }

    // ── the words ────────────────────────────────────────────────────────────────────────────────────────────────

    static readonly string[] Keys =
    [
        "Downrange.AeroJump", "Downrange.AeroJumpTip", "Downrange.RightHand", "Downrange.RightHandTip", "Downrange.AeroJumpNeeds",
        "Downrange.AeroJumpFrom", "Downrange.AeroJumpFromEstimate", "Downrange.ColJump", "Downrange.JumpSpoken", "Downrange.Stability",
        "Downrange.JumpInDrop", "Downrange.ModelNoteJump", "Downrange.CondJumpRight", "Downrange.CondJumpLeft",
    ];

    [Fact]
    public void Every_language_has_the_jumps_words_translated()
    {
        var en = Loc.Texts("en");
        Assert.Contains("model estimate", en["Downrange.ModelNoteJump"]);
        Assert.Contains("model estimate", en["Downrange.JumpInDrop"]);
        foreach (var (code, _) in Loc.Languages)
        {
            var t = Loc.Texts(code);
            foreach (var k in Keys)
            {
                Assert.True(t.TryGetValue(k, out var text) && text.Length > 0, $"{code} {k}");
                if (code != "en" && k is not ("Downrange.Stability" or "Downrange.CondJumpRight" or "Downrange.CondJumpLeft" or "Downrange.ColJump"))
                    Assert.True(text != en[k], $"{code} {k} is not translated");
                Assert.DoesNotContain("Classic", text);
            }
            Assert.NotEqual(t["Downrange.CondJumpRight"], t["Downrange.CondJumpLeft"]);
            Assert.NotEqual(t["Downrange.ModelNote"], t["Downrange.ModelNoteJump"]);
        }
    }
}

static class Round79Rows
{
    /// <summary>Everything of a row but the jump and what it moves (drop and elevation).</summary>
    public static (double, double, double, double, double) Unmoved(this Ext.TrajectoryRow r) => (r.RangeM, r.WindM, r.Velocity, r.TimeOfFlight, r.Mach);
}
