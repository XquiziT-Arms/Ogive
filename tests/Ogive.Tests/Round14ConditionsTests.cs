using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Conditions;
using Xunit;

namespace Ogive.Tests;

/// <summary>Range days in range-days.json, and "Run at these conditions": the open load run at a
/// day's powder temperature by GMP's own recipe (its ballistic calculator's BallisticViewModel.PowderTempDelta: a copy
/// with "pt" set by LoadDocument.Set, run by ObtTool.Run), against the load as it is. The load is never changed.</summary>
public sealed class Round14ConditionsTests
{
    static readonly DateOnly Day = new(2026, 12, 5);
    static XDocument Xml(string name) => GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();

    static Settings Bnp1()
    {
        var store = Bnp1PowderStore.Load(Path.Combine(TestHome.NewFolder("cond-bnp1"), "bnp1-powders.json"));
        return new Settings { Model = InteriorModel.Bnp1, Bnp1Powder = store.Resolve, Bnp1HeatLoss = 1, Bnp1Covolume = true };
    }

    /// <summary>The muzzle speed of GMP's own step at another powder temperature: its BallisticViewModel.PowderTempDelta,
    /// compiled from GMP's source and run (<see cref="GmpCalculator"/>). Null: GMP has no result.</summary>
    static double? GmpSpeedAt(XDocument load, Settings s, double tempC) =>
        GmpCalculator.Open(new LoadDocument(new XDocument(load)), s, rawSpeed: true).Delta(tempC);

    static XDocument WithCoefficients(XDocument load, double tcc, double tch)
    {
        var doc = new LoadDocument(new XDocument(load));
        doc.Set("propellant", "tcc", LoadDocument.Format(tcc), "", "decimal");
        doc.Set("propellant", "tch", LoadDocument.Format(tch), "", "decimal");
        return doc.Xml;
    }

    // ── parity with GMP ────────────────────────────────────────────────────────────────────────────────────────────

    public static IEnumerable<TheoryDataRow<string, double>> ParityCases()
    {
        foreach (var name in GmpLoads.Examples)
            foreach (double t in new[] { -10.0, 4.5, 38.0 })
                yield return new(name, t);
    }

    static void Bits(double expected, double actual) =>
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));

    /// <summary>Ogive's run of <paramref name="doc"/> at <paramref name="tempC"/> against GMP's own calculator step on the same
    /// document (GMP's code, compiled from its source): the same load temperature, the same usable-run rule, the same
    /// same-temperature rule, the same no-result cases, and the same muzzle speed and change, bit for bit.</summary>
    static RangeRun SameAsGmp(LoadDocument doc, Settings s, double tempC)
    {
        var run = RangeRun.At(doc.Snapshot(), s, tempC);
        var gmp = GmpCalculator.Open(doc, s);
        var raw = GmpCalculator.Open(doc, s, rawSpeed: true);
        double? delta = gmp.Delta(tempC), speed = raw.Delta(tempC);
        Bits(gmp.LoadPtC, run.OwnTempC);
        Assert.Equal(tempC, run.DayTempC);
        // the load's own run, usable by GMP's rule (its _simMs)
        Assert.Equal(gmp.SimMs != null, RangeRun.Valid(run.Own));
        if (gmp.SimMs is not { } ownMs)
        {
            // GMP has no change to give at another temperature; Ogive shows nothing (at the load's own temperature GMP's
            // calculator says 0, but with no simulated speed there is nothing for Ogive's columns either)
            if (gmp.Ran(tempC)) Assert.Null(delta);
            Assert.Equal(RangeOutcome.NoResult, run.Outcome);
            Assert.Null(run.Shown);
            return run;
        }
        Bits(ownMs, run.Own.Result.MuzzleVelocity);
        // GMP's same-temperature rule: it runs nothing and says 0
        Assert.Equal(!gmp.Ran(tempC), run.Outcome == RangeOutcome.SameTemperature);
        Assert.Equal(gmp.Ran(tempC), run.Day != null);
        switch (run.Outcome)
        {
            case RangeOutcome.SameTemperature:
                Assert.Equal(0.0, delta);
                Assert.Same(run.Own, run.Shown);
                break;
            case RangeOutcome.NoResult:   // GMP's run at the day's temperature has no result
                Assert.Null(delta);
                Assert.Null(speed);
                Assert.Null(run.Shown);
                break;
            default:
                Assert.NotNull(delta);
                Bits(speed!.Value, run.Day!.Result.MuzzleVelocity);
                Bits(delta!.Value, run.Day.Result.MuzzleVelocity - run.Own.Result.MuzzleVelocity);
                if (run.Outcome == RangeOutcome.NoChange) Assert.Equal(0.0, delta);
                else Assert.Same(run.Day, run.Shown);
                break;
        }
        return run;
    }

    [Theory, MemberData(nameof(ParityCases))]
    public void At_three_temperatures_the_run_is_GMPs_own_calculator_step_to_the_last_bit(string name, double tempC)
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(name));
        var s = new Settings();
        var run = SameAsGmp(doc, s, tempC);
        Assert.Equal(RangeOutcome.Ran, run.Outcome);
        // peak pressure (which GMP's calculator does not show) is GMP's engine run of the edited copy
        Bits(ObtTool.Run(RangeRun.AtTemperature(doc.Snapshot(), tempC), s).MaxPressure, run.Day!.Result.MaxPressure);
        Bits(ObtTool.Run(doc.Snapshot(), s).MaxPressure, run.Own.Result.MaxPressure);
        // colder is slower and lower, warmer faster and higher (the standard coefficients of these loads)
        double pt = run.OwnTempC;
        Assert.Equal(tempC > pt, run.Day.Result.MuzzleVelocity > run.Own.Result.MuzzleVelocity);
        Assert.Equal(tempC > pt, run.Day.Result.MaxPressure > run.Own.Result.MaxPressure);
    }

    [Theory]
    [InlineData(-20.0)]
    [InlineData(10.0)]
    [InlineData(45.0)]
    public void In_BNP1_the_run_is_GMPs_own_calculator_step_too(double tempC)
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        var s = Bnp1();
        var run = SameAsGmp(doc, s, tempC);
        Assert.Contains(run.Outcome, new[] { RangeOutcome.Ran, RangeOutcome.NoResult });
        if (run.Day is { } day) Bits(ObtTool.Run(RangeRun.AtTemperature(doc.Snapshot(), tempC), s).MaxPressure, day.Result.MaxPressure);
    }

    [Fact]
    public void GMPs_same_temperature_rule_and_its_no_result_cases_are_Ogives()
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[1]));
        var s = new Settings();
        double pt = GrtLoad.Parse(doc.Snapshot()).P.pt;
        // inside GMP's 1e-9 nothing more is run; just outside it, the engine is
        Assert.Equal(RangeOutcome.SameTemperature, SameAsGmp(doc, s, pt).Outcome);
        Assert.Equal(RangeOutcome.SameTemperature, SameAsGmp(doc, s, pt + 5e-10).Outcome);
        Assert.Equal(RangeOutcome.SameTemperature, SameAsGmp(doc, s, pt - 5e-10).Outcome);
        Assert.NotEqual(RangeOutcome.SameTemperature, SameAsGmp(doc, s, pt + 2e-9).Outcome);
        Assert.NotEqual(RangeOutcome.SameTemperature, SameAsGmp(doc, s, pt - 2e-9).Outcome);

        // a charge low enough that, at GMP's coldest powder temperature, its run has no result (peak pressure under twice
        // the shot-start pressure) while the load's own still has one: GMP's step says no result, and so does Ogive
        double mc = GrtLoad.Parse(doc.Snapshot()).P.mc;
        LoadDocument? low = null;
        for (double f = 1.0; f > 0.2 && low == null; f -= 0.01)
        {
            var d = new LoadDocument(ObtTool.WithCharge(doc.Snapshot(), mc * f));
            if (RangeRun.Valid(RangeRun.RunAsIs(d.Snapshot(), s)) && !RangeRun.Valid(RangeRun.RunAsIs(RangeRun.AtTemperature(d.Snapshot(), -60), s))) low = d;
        }
        Assert.NotNull(low);
        Assert.Equal(RangeOutcome.NoResult, SameAsGmp(low, s, -60).Outcome);
        Assert.Equal(RangeOutcome.Ran, SameAsGmp(low, s, 30).Outcome);

        // a load whose own run has no result: GMP has no simulated speed and no change; Ogive shows nothing
        LoadDocument? none = null;
        for (double f = 0.5; f > 0.01 && none == null; f *= 0.8)
        {
            var d = new LoadDocument(ObtTool.WithCharge(doc.Snapshot(), mc * f));
            if (!RangeRun.Valid(RangeRun.RunAsIs(d.Snapshot(), s))) none = d;
        }
        Assert.NotNull(none);
        Assert.Equal(RangeOutcome.NoResult, SameAsGmp(none, s, 5).Outcome);
        Assert.Equal(RangeOutcome.NoResult, SameAsGmp(none, s, 40).Outcome);
    }

    [Fact]
    public void GMPs_calculator_step_still_reads_as_Ogive_follows_it()
    {
        // a supplement to the harness above: the three lines of GMP's step Ogive's RangeRun follows, as GMP writes them
        var gmp = File.ReadAllText(GmpCalculator.BallisticSource);
        Assert.Contains("doc.Set(\"propellant\", \"pt\", LoadDocument.Format(tempC), \"Cel\", \"decimal\");", gmp, StringComparison.Ordinal);
        Assert.Contains("var r = ObtTool.Run(doc.Xml, _settings);", gmp, StringComparison.Ordinal);
        Assert.Contains("if (Math.Abs(tempC - _loadPtC) < 1e-9) return 0;", gmp, StringComparison.Ordinal);
        Assert.Contains("if (ResultView.HasNumbers(r) && r.MuzzleVelocity > 0)", gmp, StringComparison.Ordinal);
    }

    [Fact]
    public void The_load_as_it_is_is_GMPs_calculator_run_and_GMPs_ladder_step()
    {
        var xml = Xml(GmpLoads.Examples[1]);
        var s = new Settings();
        var own = RangeRun.RunAsIs(xml, s);
        var p = GrtLoad.Parse(xml).P;
        Assert.Equal(ObtTool.Run(xml, s).MuzzleVelocity, own.Result.MuzzleVelocity);
        Assert.Equal(LadderDriver.RunAt(xml, s, p.mc).MaxPressure, own.Result.MaxPressure);
    }

    [Fact]
    public void The_copy_is_GMPs_write_of_pt_and_the_load_itself_is_not_changed()
    {
        string path = GmpLoads.Path_(GmpLoads.Examples[2]);
        byte[] before = File.ReadAllBytes(path);
        var xml = Xml(GmpLoads.Examples[2]);
        string snapshot = xml.ToString(SaveOptions.DisableFormatting);
        var copy = RangeRun.AtTemperature(xml, -7.25);
        Assert.Equal(-7.25, GrtLoad.Parse(copy).P.pt);
        var pt = copy.Descendants("input").Single(e => (string?)e.Attribute("name") == "pt" && e.Parent?.Name.LocalName == "propellant");
        Assert.Equal("Cel", (string?)pt.Attribute("unit"));
        _ = RangeRun.At(xml, new Settings(), -7.25);
        Assert.Equal(snapshot, xml.ToString(SaveOptions.DisableFormatting));
        Assert.Equal(before, File.ReadAllBytes(path));
        // only pt differs between the copy and the load
        var a = xml.Descendants("input").Select(e => e.ToString()).ToList();
        var b = copy.Descendants("input").Select(e => e.ToString()).ToList();
        Assert.Equal(a.Count, b.Count);
        Assert.Single(a.Zip(b), x => x.First != x.Second);
    }

    [Fact]
    public void At_the_loads_own_temperature_nothing_more_is_run_and_the_difference_is_0()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        double pt = GrtLoad.Parse(xml).P.pt;
        var run = RangeRun.At(xml, new Settings(), pt);
        Assert.Equal(RangeOutcome.SameTemperature, run.Outcome);
        Assert.Same(run.Own, run.Shown);
        Assert.Null(run.Day);
    }

    // ── a powder that does not answer to temperature, and the coefficients ────────────────────────────────────────

    [Fact]
    public async Task A_powder_without_temperature_sensitivity_shows_nothing_made_up()
    {
        // coefficients so small that GMP's BaPt leaves the burn rate the same to the last bit
        var xml = WithCoefficients(Xml(GmpLoads.Examples[0]), -1e-300, 1e-300);
        foreach (double t in new[] { -30.0, 50.0 })
        {
            var run = RangeRun.At(xml, new Settings(), t);
            Assert.Equal(run.Own.Result.MuzzleVelocity, GmpSpeedAt(xml, new Settings(), t));   // GMP's own step agrees: no change
            Assert.Equal(RangeOutcome.NoChange, run.Outcome);
            Assert.Null(run.Shown);
        }
        var sheet = new Sheet { Load = OpenCopy(xml) };
        sheet.Vm.NewDay();
        sheet.Vm.AirText = "-30";
        sheet.Vm.Commit();
        await sheet.Vm.Run();
        Assert.False(sheet.Vm.HasResult);
        Assert.Equal(Loc.T("RangeDay.NoChange"), sheet.Vm.RunNote);
        Assert.Equal("", sheet.Vm.DaySpeed);
        Assert.Equal("", sheet.Vm.DiffSpeed);
        Assert.Equal("", sheet.Vm.CoefficientNote);
    }

    [Fact]
    public async Task Standard_coefficients_are_said_and_a_powders_own_are_used()
    {
        var xml = Xml(GmpLoads.Examples[0]);   // tcc = tch = 0: GMP's standard pair
        var std = RangeRun.At(xml, new Settings(), 0);
        Assert.False(std.OwnCold || std.OwnHot);
        var own = WithCoefficients(xml, -0.05, 0.08);
        var mine = RangeRun.At(own, new Settings(), 0);
        Assert.True(mine.OwnCold && mine.OwnHot);
        Assert.Equal(GmpSpeedAt(own, new Settings(), 0), mine.Day!.Result.MuzzleVelocity);
        Assert.NotEqual(std.Day!.Result.MuzzleVelocity, mine.Day.Result.MuzzleVelocity);
        // warm side only: the cold coefficient is the standard one, as GMP takes each on its own
        var hotOnly = WithCoefficients(xml, 0, 0.08);
        var warmRun = RangeRun.At(hotOnly, new Settings(), 35);
        var coldRun = RangeRun.At(hotOnly, new Settings(), 0);
        Assert.True(warmRun.OwnHot && !warmRun.OwnCold);
        Assert.Equal(std.Day.Result.MuzzleVelocity, coldRun.Day!.Result.MuzzleVelocity);

        var sheet = new Sheet { Load = OpenCopy(xml) };
        sheet.Vm.NewDay();
        sheet.Vm.AirText = "0";
        sheet.Vm.Commit();
        await sheet.Vm.Run();
        Assert.Equal(Loc.F("RangeDay.StandardBoth", Format.Number(Solver.DefaultTcc, 4), Format.Number(Solver.DefaultTch, 4)), sheet.Vm.CoefficientNote);
        sheet.Load = OpenCopy(hotOnly);
        await sheet.Vm.Run();
        Assert.Equal(Loc.F("RangeDay.StandardCold", Format.Number(Solver.DefaultTcc, 4)), sheet.Vm.CoefficientNote);
        sheet.Load = OpenCopy(own);
        await sheet.Vm.Run();
        Assert.Equal("", sheet.Vm.CoefficientNote);
    }

    // ── the sheet ──────────────────────────────────────────────────────────────────────────────────────────────────

    static int _copies;
    static LoadSession OpenCopy(XDocument xml)
    {
        string path = Path.Combine(TestHome.NewFolder("cond-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        xml.Save(path);
        return LoadSession.Open(path);
    }

    sealed class Sheet
    {
        public readonly ConditionsViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("cond-sheet"));
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Load;
        public List<RangePlanChoice> Plans = [];
        public Sheet(UnitSet? units = null)
        {
            Vm.Store = () => Store;
            Vm.Today = () => Day;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.PickFolder = _ => Task.FromResult<string?>(null);
            Vm.Plans = _ => Plans;
            Vm.PlanTitle = id => Plans.FirstOrDefault(p => p.Id == id)?.Title;
            Vm.Open(units ?? UnitSet.Metric);
        }
        public RangeDay Selected => RangeDays.Find(Vm.Data!, Vm.SelectedId)!;
    }

    [Fact]
    public async Task Same_as_air_runs_at_the_air_temperature_and_measured_at_the_ammunitions()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        var sheet = new Sheet { Load = OpenCopy(xml) };
        var vm = sheet.Vm;
        vm.NewDay();
        Assert.Equal(RangeDay.SameAsAir, sheet.Selected.AmmoTemp);
        Assert.False(vm.CanRun);
        Assert.Equal(Loc.T("RangeDay.TypeAirTemp"), vm.RunNote);
        vm.AirText = "5";
        vm.AmmoText = "";
        vm.Commit();
        Assert.Equal(5, RangeDays.PowderTempC(sheet.Selected));
        Assert.Equal(Loc.F("RangeDay.PowderAtAir", "5.0", "°C"), vm.PowderTempText);
        Assert.True(vm.CanRun);
        await vm.Run();
        Assert.True(vm.HasResult);
        var air = vm.Result!;
        Assert.Equal(5, air.DayTempC);
        Assert.Equal(GmpSpeedAt(xml, new Settings(), 5), air.Day!.Result.MuzzleVelocity);
        string airSpeed = vm.DaySpeed;
        Assert.Equal(Format.Velocity(air.Day.Result.MuzzleVelocity, UnitSet.Metric), airSpeed);
        Assert.Equal(ConditionsViewModel.Difference(vm.DaySpeed, vm.OwnSpeed), vm.DiffSpeed);
        Assert.StartsWith("−", vm.DiffSpeed);   // colder than the load's own 21.1 °C: slower

        // measured, the same value: the same run; the air temperature is then not used
        vm.ChooseAmmoTemp(vm.AmmoTemps.First(c => c.Value == RangeDay.Measured));
        Assert.True(vm.AmmoMeasured);
        Assert.False(vm.HasResult);   // the result no longer fits the day
        Assert.Equal(Loc.T("RangeDay.TypeAmmoTemp"), vm.RunNote);
        vm.AmmoText = "5";
        vm.Commit();
        await vm.Run();
        Assert.Equal(airSpeed, vm.DaySpeed);
        Assert.Equal(air.Day.Result.MaxPressure, vm.Result!.Day!.Result.MaxPressure);
        vm.AirText = "30";
        vm.Commit();
        Assert.True(vm.HasResult);    // still 5 °C
        vm.AmmoText = "12.5";
        vm.Commit();
        Assert.False(vm.HasResult);
        await vm.Run();
        Assert.Equal(12.5, vm.Result!.DayTempC);
        Assert.Equal(Loc.F("RangeDay.PowderAtMeasured", "12.5", "°C"), vm.PowderTempText);
    }

    [Fact]
    public async Task Out_of_GMPs_range_or_without_a_load_nothing_is_run()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewDay();
        vm.AirText = "20";
        vm.Commit();
        Assert.False(vm.CanRun);
        Assert.Equal(Loc.T("RangeDay.OpenALoad"), vm.RunNote);
        sheet.Load = OpenCopy(Xml(GmpLoads.Examples[0]));
        vm.Open(UnitSet.Metric);
        Assert.True(vm.CanRun);
        vm.AirText = "90";   // an air temperature GMP takes, a powder temperature it does not
        vm.Commit();
        Assert.Equal(90, sheet.Selected.AirTempC);
        Assert.False(vm.CanRun);
        Assert.Equal(Loc.F("RangeDay.OutOfRange", "-60.0", "80.0", "°C"), vm.RunNote);
        await vm.Run();
        Assert.False(vm.HasResult);
        Assert.Null(vm.Result);
        // a measured temperature out of range is not written and stays marked
        vm.ChooseAmmoTemp(vm.AmmoTemps.First(c => c.Value == RangeDay.Measured));
        vm.AmmoText = "81";
        Assert.True(vm.AmmoBad);
        vm.Commit();
        Assert.Null(sheet.Selected.AmmoTempC);
        Assert.Equal("81", vm.AmmoText);
    }

    [Fact]
    public void Boxes_commit_as_one_undo_step_through_GMPs_units_and_untouched_values_do_not_drift()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewDay();
        Assert.Equal("2026-12-05", sheet.Selected.Date);
        Assert.Equal("hPa", vm.PressureUnit);
        Assert.Equal("m/s", vm.WindUnit);
        vm.Place = "Krieger range";
        vm.AirText = "18.4";
        vm.PressureText = "1013.2";
        vm.HumidityText = "55";
        vm.WindText = "3.5";
        vm.FromText = "90";
        vm.NotesText = "gusty\r\nafter noon";
        Assert.True(vm.HasDraft);
        vm.Commit();
        Assert.False(vm.HasDraft);
        var d = sheet.Selected;
        Assert.Equal(("Krieger range", 18.4, 101320.0, 55.0, 3.5, 90.0, "gusty\nafter noon"),
            (d.Place, d.AirTempC!.Value, d.PressurePa!.Value, d.HumidityPct!.Value, d.WindSpeedMs!.Value, d.WindFromDeg!.Value, d.Notes));
        Assert.Equal(RangeDay.Station, d.PressureKind);
        vm.ChoosePressureKind(vm.PressureKinds.First(c => c.Value == RangeDay.SeaLevel));
        Assert.Equal(RangeDay.SeaLevel, sheet.Selected.PressureKind);
        vm.Undo();
        Assert.Equal(RangeDay.Station, sheet.Selected.PressureKind);
        vm.Undo();
        Assert.Null(sheet.Selected.AirTempC);   // the boxes were one step
        Assert.Equal("", sheet.Selected.Place);
        vm.Redo();
        Assert.Equal(101320.0, sheet.Selected.PressurePa);

        // imperial: GMP's calculator's inHg and mph; a value not touched keeps every digit
        vm.SetUnits(UnitSet.Imperial);
        Assert.Equal("inHg", vm.PressureUnit);
        Assert.Equal("mph", vm.WindUnit);
        Assert.Equal(Format.In(101320, RangeDays.InHg), vm.PressureText);
        Assert.Equal(Format.In(18.4, RangeDays.TemperatureUnit(UnitSet.Imperial), 1), vm.AirText);
        vm.WindText = "10";
        vm.Commit();
        Assert.Equal(101320.0, sheet.Selected.PressurePa);
        Assert.Equal(18.4, sheet.Selected.AirTempC);
        Assert.Equal(RangeDays.Mph.ToBase(10), sheet.Selected.WindSpeedMs);
        // an emptied box clears; a box that does not read is not written
        vm.HumidityText = "";
        vm.FromText = "400";
        Assert.True(vm.FromBad);
        vm.Commit();
        Assert.Null(sheet.Selected.HumidityPct);
        Assert.Equal(90.0, sheet.Selected.WindFromDeg);
        Assert.Equal("400", vm.FromText);
        // what is on disk reads back the same
        var back = sheet.Store.Read(RangeDays.Kind);
        Assert.Equal(SideProblem.None, back.Problem);
        Assert.Equal(sheet.Selected.WindSpeedMs, back.Data.Days.Single().WindSpeedMs);
    }

    [Fact]
    public async Task A_new_result_is_taken_away_when_the_day_the_temperature_or_the_load_changes()
    {
        var xml = Xml(GmpLoads.Examples[1]);
        var sheet = new Sheet { Load = OpenCopy(xml) };
        var vm = sheet.Vm;
        vm.NewDay();
        vm.AirText = "30";
        vm.Commit();
        await vm.Run();
        Assert.True(vm.HasResult);
        Assert.StartsWith("+", vm.DiffSpeed);
        Assert.Equal(Status.Of(vm.Result!.Day!).Text, vm.DayLimit);
        Assert.Contains(sheet.Said, s => s.Contains(vm.DaySpeed, StringComparison.Ordinal));
        // the load's inputs change: the result goes
        sheet.Load!.Doc.Set("propellant", "pt", "15", "Cel", "decimal");
        vm.Open(UnitSet.Metric);
        Assert.False(vm.HasResult);
        await vm.Run();
        Assert.True(vm.HasResult);
        // another day: the result goes
        vm.NewDay();
        Assert.False(vm.HasResult);
    }

    [Fact]
    public async Task A_run_that_lands_after_the_temperature_or_the_day_changed_is_dropped()
    {
        // The run is held in RunWork while the user changes the day under it
        var xml = Xml(GmpLoads.Examples[1]);
        var sheet = new Sheet { Load = OpenCopy(xml) };
        var vm = sheet.Vm;
        TaskCompletionSource<RangeRun>? held = null;
        Func<RangeRun>? work = null;
        vm.RunWork = w => { work = w; held = new(); return held.Task; };
        vm.NewDay();
        vm.AirText = "30";
        vm.Commit();

        // the temperature changes while it runs: the result for 30 degrees is not shown
        var pending = vm.Run();
        Assert.True(vm.Running);
        vm.AirText = "10";
        vm.Commit();
        held!.SetResult(work!());
        await pending;
        Assert.False(vm.HasResult);
        Assert.Null(vm.Result);
        Assert.Equal("", vm.DaySpeed);
        Assert.True(vm.CanRun);

        // another day is picked while it runs: the result for the first day is not shown on the second
        pending = vm.Run();
        vm.NewDay();
        held.SetResult(work!());
        await pending;
        Assert.False(vm.HasResult);
        Assert.Null(vm.Result);

        // and once nothing changes under it, the same run is shown
        vm.AirText = "10";
        vm.Commit();
        pending = vm.Run();
        held.SetResult(work!());
        await pending;
        Assert.True(vm.HasResult);
        Assert.Equal(10, vm.Result!.DayTempC);
        Assert.DoesNotContain(sheet.Said, x => x.Length == 0);
    }

    [Fact]
    public void A_reload_does_not_open_an_unchanged_load_again_and_a_changed_one_is_checked_again()
    {
        // The sheet fills again on every edit; the day's link must not parse its load file each time
        var xml = Xml(GmpLoads.Examples[0]);
        var sheet = new Sheet { Load = OpenCopy(xml) };
        var vm = sheet.Vm;
        int reads = 0;
        vm.Links.Reader = p => { reads++; return LoadLinks.Read(p); };
        vm.NewDay();   // takes the open load
        string path = sheet.Load.Path!;
        Assert.Equal(Loc.T("RangeDay.LoadFound"), vm.LoadStateText);
        Assert.Equal(1, reads);
        vm.Place = "range 2";
        vm.Commit();
        vm.AirText = "12";
        vm.Commit();
        vm.Open(UnitSet.Metric);
        vm.SetUnits(UnitSet.Imperial);
        vm.Relocalize();
        Assert.Equal(Loc.T("RangeDay.LoadFound"), vm.LoadStateText);
        Assert.Equal(1, reads);   // the same file: not read again

        // the load saved again with another powder: read again, and Changed
        sheet.Load.Dispose();
        sheet.Load = null;
        var doc = new LoadDocument(new XDocument(xml));
        doc.Set("propellant", "pname", "Other powder");
        doc.Xml.Save(path);
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddSeconds(2));
        vm.Open(UnitSet.Metric);
        Assert.Equal(2, reads);
        Assert.Equal(Loc.T("RangeDay.LoadChanged"), vm.LoadStateText);
        // gone: Moved, without a read
        File.Delete(path);
        vm.Open(UnitSet.Metric);
        Assert.Equal(Loc.T("RangeDay.LoadMoved"), vm.LoadStateText);
        Assert.Equal(2, reads);
    }

    [Fact]
    public void A_box_that_does_not_read_keeps_the_sheet_open_on_Close_and_Escape()
    {
        // Closing would lose what was typed, so the sheet stays open with the box marked
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewDay();
        vm.Place = "kept";
        vm.AirText = "warm";
        Assert.False(vm.Commit());
        vm.Close();
        Assert.True(vm.IsOpen);
        Assert.Equal("warm", vm.AirText);
        Assert.Equal("kept", sheet.Selected.Place);   // what did read is written
        vm.AirText = "21";
        Assert.True(vm.Commit());
        Assert.True(vm.Commit());   // nothing left to write
        vm.Close();
        Assert.False(vm.IsOpen);
        Assert.Equal(21, sheet.Selected.AirTempC);

        var shell = TestHome.Shell();
        shell.Conditions.Store = () => new SideStore(TestHome.NewFolder("shell-cond-bad"));
        shell.OpenConditions();
        shell.Conditions.NewDay();
        shell.Conditions.DateText = "not a date";
        Assert.True(shell.Escape());
        Assert.True(shell.Conditions.IsOpen);
        shell.Conditions.DateText = "";
        Assert.True(shell.Escape());
        Assert.False(shell.Conditions.IsOpen);
    }

    [Fact]
    public void A_day_links_the_open_load_and_a_plan_by_its_id_only()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        var sheet = new Sheet { Load = OpenCopy(xml) };
        byte[] before = File.ReadAllBytes(sheet.Load.Path!);
        var vm = sheet.Vm;
        vm.NewDay();
        Assert.Equal(Loc.T("RangeDay.NoPlan"), vm.PlanText);
        Assert.NotNull(sheet.Selected.Load);   // a new day takes the open load
        Assert.Equal(LinkState.Found, LoadLinks.Check(sheet.Selected.Load!));
        Assert.False(vm.CanLinkOpenLoad);
        vm.UnlinkLoad();
        Assert.Null(sheet.Selected.Load);
        Assert.True(vm.CanLinkOpenLoad);
        vm.LinkOpenLoad();
        Assert.Equal(sheet.Load!.Path, sheet.Selected.Load!.Path);

        sheet.Plans = [new("plan-7f3a", "Ladder 2026-12-05")];
        vm.Open(UnitSet.Metric);
        Assert.True(vm.HasPlanChoices);
        vm.LinkPlan(vm.PlanChoices[0]);
        Assert.Equal("plan-7f3a", sheet.Selected.Plan);
        Assert.Equal(Loc.F("RangeDay.PlanLinked", "Ladder 2026-12-05"), vm.PlanText);
        Assert.False(vm.HasPlanChoices);
        // the file holds the id string, nothing of the plan's own record
        var json = JsonNode.Parse(File.ReadAllText(sheet.Store.PathOf(RangeDays.Name)))!;
        Assert.Equal("plan-7f3a", (string?)json["days"]![0]!["plan"]);
        Assert.DoesNotContain("Ladder 2026", json.ToJsonString(), StringComparison.Ordinal);
        sheet.Plans = [];   // the plan is gone: the day says so (not its id) and keeps the link, which can be unlinked
        vm.Open(UnitSet.Metric);
        Assert.Equal(Loc.T("RangeDay.PlanGone"), vm.PlanText);
        Assert.True(vm.HasPlan);
        Assert.Equal("plan-7f3a", sheet.Selected.Plan);
        vm.UnlinkPlan();
        Assert.Equal("", sheet.Selected.Plan);
        // the load's file was never written
        Assert.Equal(before, File.ReadAllBytes(sheet.Load.Path!));
    }

    [Fact]
    public void The_difference_is_of_the_numbers_shown()
    {
        Assert.Equal("+12", ConditionsViewModel.Difference("2,812", "2,800"));
        Assert.Equal("−12", ConditionsViewModel.Difference("2,788", "2,800"));
        Assert.Equal("0", ConditionsViewModel.Difference("3,950", "3,950"));
        Assert.Equal("", ConditionsViewModel.Difference("", "3,950"));
    }

    [Fact]
    public async Task At_the_loads_own_temperature_both_columns_are_the_same_run()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        var doc = new LoadDocument(new XDocument(xml));
        doc.Set("propellant", "pt", "20", "Cel", "decimal");
        var sheet = new Sheet { Load = OpenCopy(doc.Xml) };
        sheet.Vm.NewDay();
        sheet.Vm.AirText = "20";
        sheet.Vm.Commit();
        await sheet.Vm.Run();
        Assert.True(sheet.Vm.HasResult);
        Assert.Equal(sheet.Vm.OwnSpeed, sheet.Vm.DaySpeed);
        Assert.Equal("0", sheet.Vm.DiffSpeed);
        Assert.Equal("0", sheet.Vm.DiffPressure);
        Assert.Equal(Loc.T("RangeDay.SameTemperature"), sheet.Vm.RunNote);
    }

    // ── the file ───────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_file_round_trips_keeps_unknown_fields_and_is_tidied_on_read()
    {
        var store = new SideStore(TestHome.NewFolder("cond-file"));
        string file = store.PathOf(RangeDays.Name);
        File.WriteAllText(file, """
            { "schema": 1, "newer": { "x": 1 },
              "days": [
                { "id": "a", "date": "2026-11-30", "place": "P", "airTempC": 12.5, "pressurePa": 95000, "pressureKind": "sea-level",
                  "humidityPct": 40, "windSpeedMs": 2, "windFromDeg": -45, "ammoTemp": "measured", "ammoTempC": 9,
                  "notes": "n", "plan": "p1", "shotsFiled": [1, 2],
                  "load": { "path": "/x/y.grtload", "caliber": "c", "bullet": "b", "powder": "p", "fileName": "y", "fingerprint": "f" } },
                { "id": "a", "pressureKind": "bar", "ammoTemp": "guess", "airTempC": 150, "humidityPct": 101, "pressurePa": 0.5,
                  "windSpeedMs": -1, "windFromDeg": 400, "ammoTempC": -61, "load": { "path": "" } },
                null
              ] }
            """);
        var book = RangeDays.Open(store);
        Assert.Equal(SideProblem.None, book.Problem);
        var f = book.Data;
        Assert.Equal(2, f.Days.Count);
        var a = f.Days[0];
        Assert.Equal((12.5, 95000.0, RangeDay.SeaLevel, 40.0, 2.0, -45.0, RangeDay.Measured, 9.0, "p1"),
            (a.AirTempC!.Value, a.PressurePa!.Value, a.PressureKind, a.HumidityPct!.Value, a.WindSpeedMs!.Value, a.WindFromDeg!.Value, a.AmmoTemp, a.AmmoTempC!.Value, a.Plan));
        Assert.Equal("/x/y.grtload", a.Load!.Path);
        var b = f.Days[1];
        Assert.NotEqual("a", b.Id);
        Assert.Equal((RangeDay.Station, RangeDay.SameAsAir), (b.PressureKind, b.AmmoTemp));
        Assert.True(b.AirTempC is null && b.HumidityPct is null && b.PressurePa is null && b.WindSpeedMs is null && b.WindFromDeg is null && b.AmmoTempC is null);
        Assert.Null(b.Load);
        Assert.Equal(9.0, RangeDays.PowderTempC(a));
        Assert.Null(RangeDays.PowderTempC(b));
        // a change writes the unknown fields back, at both levels
        Assert.True(book.Change(x => x.Days[0].Place = "Q", out _));
        var json = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.Equal(1, (int)json["newer"]!["x"]!);
        Assert.Equal(2, json["days"]![0]!["shotsFiled"]!.AsArray().Count);
        Assert.Equal("Q", (string?)json["days"]![0]!["place"]);
        Assert.True(File.Exists(SideStore.BakOf(file)));
        // a number never typed is not written
        Assert.Null(json["days"]![1]!["airTempC"]);
    }

    [Fact]
    public void Days_are_newest_first_and_a_text_date_is_kept_as_typed()
    {
        var f = new RangeDayFile();
        f.Days.Add(new RangeDay { Id = "1", Date = "2026-10-01" });
        f.Days.Add(new RangeDay { Id = "2", Date = "last spring" });
        f.Days.Add(new RangeDay { Id = "3", Date = "2026-11-01" });
        Assert.Equal(["3", "1", "2"], RangeDays.Ordered(f).Select(d => d.Id));
        var sheet = new Sheet();
        sheet.Vm.NewDay();
        sheet.Vm.DateText = "not a date";
        Assert.True(sheet.Vm.DateBad);
        sheet.Vm.Commit();
        Assert.Equal("2026-12-05", sheet.Selected.Date);
        sheet.Vm.DateText = EntryDates.Show("2026-07-04", Loc.Culture);
        sheet.Vm.Commit();
        Assert.Equal("2026-07-04", sheet.Selected.Date);
    }

    [Fact]
    public void Deleting_a_day_is_one_undo_step()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewDay();
        vm.Place = "one";
        vm.NewDay();   // commits the first day's box
        Assert.Equal(2, vm.Days.Count);
        vm.DeleteDay();
        Assert.Single(vm.Days);
        Assert.Contains(Loc.T("RangeDay.Deleted"), sheet.Said);
        vm.Undo();
        Assert.Equal(2, vm.Days.Count);
        Assert.Contains(vm.Data!.Days, d => d.Place == "one");
    }

    // ── the shell ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Range_days_open_from_the_search_box_close_with_Escape_and_a_draft_asks_before_quitting()
    {
        var shell = TestHome.Shell();
        shell.Conditions.Store = () => new SideStore(TestHome.NewFolder("shell-cond"));
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("RangeDay.NewDayAction");
        shell.Palette.Items.First(i => i.Title == Loc.T("RangeDay.NewDayAction")).Run();
        Assert.True(shell.Conditions.IsOpen);
        Assert.True(shell.Conditions.HasSelected);
        Assert.True(shell.SheetHoldsLoad);
        shell.Conditions.Place = "typed, not left";
        Assert.True(shell.MustAskToQuit);
        Assert.True(shell.Escape());
        Assert.False(shell.Conditions.IsOpen);
        Assert.Equal("typed, not left", shell.Conditions.Data!.Days[0].Place);
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("RangeDay.Title");
        Assert.Contains(shell.Palette.Items, i => i.Title == Loc.T("RangeDay.Title"));
    }

    [Fact]
    public void A_range_day_links_to_a_test_plan_of_its_own_load_and_shows_its_title()
    {
        // integration: the shell hands the Range days sheet the Test plan sheet's plans
        var folder = TestHome.NewFolder("shell-cond-plan");
        var shell = TestHome.Shell();
        shell.Plan.Store = () => new SideStore(folder);
        shell.Conditions.Store = () => new SideStore(folder);
        var xml = Xml(GmpLoads.Examples[0]);
        var load = OpenCopy(xml);
        var other = OpenCopy(xml);   // another file of the same load data: another load to its links
        var mine = LoadLinks.For(load)!;
        var theirs = LoadLinks.For(other)!;
        RangePlans.Open(new SideStore(folder)).Change(f =>
        {
            f.Plans.Add(new RangePlan { Id = "a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1", Name = "Ladder, cold barrel", Created = "2026-12-01", Load = mine, Charges = [new() { MassKg = 0.0029 }, new() { MassKg = 0.0030 }] });
            f.Plans.Add(new RangePlan { Id = "b2b2b2b2b2b2b2b2b2b2b2b2b2b2b2b2", Name = "Being made", Created = "2026-12-02", Load = mine });   // no charges: not offered
            f.Plans.Add(new RangePlan { Id = "c3c3c3c3c3c3c3c3c3c3c3c3c3c3c3c3", Name = "Other load", Created = "2026-12-03", Load = theirs, Charges = [new() { MassKg = 0.0029 }] });
            f.Plans.Add(new RangePlan { Id = "d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4", Name = "", Created = "2026-12-04", Load = mine, Charges = [new() { MassKg = 0.0031 }] });
        });
        Assert.True(shell.OpenPath(load.Path!, quiet: true));
        byte[] before = File.ReadAllBytes(load.Path!);
        shell.OpenConditions();
        var vm = shell.Conditions;
        vm.NewDay();   // takes the open load
        Assert.Equal(["Ladder, cold barrel", Loc.T("Plan.Unnamed")], vm.PlanChoices.Select(c => c.Title));
        Assert.Equal(["a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1", "d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4"], vm.PlanChoices.Select(c => c.Id));
        Assert.Equal(Loc.T("RangeDay.PlanPick"), vm.PlanText);
        vm.LinkPlan(vm.PlanChoices[0]);
        Assert.Equal(Loc.F("RangeDay.PlanLinked", "Ladder, cold barrel"), vm.PlanText);
        // the day holds the id string only; the plan's own record stays in range-plans.json
        var store = new SideStore(folder);
        var json = JsonNode.Parse(File.ReadAllText(store.PathOf(RangeDays.Name)))!;
        Assert.Equal("a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1", (string?)json["days"]![0]!["plan"]);
        Assert.DoesNotContain("Ladder, cold", json.ToJsonString(), StringComparison.Ordinal);
        // the plan renamed on the Test plan sheet: the day shows the new title
        shell.Conditions.Close();
        shell.OpenPlan();
        shell.Plan.SelectCommand.Execute(shell.Plan.Plans.First(r => r.Id == "a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1"));
        shell.Plan.Name = "Ladder, warm barrel";
        shell.Plan.Commit();
        shell.Plan.Close();
        shell.OpenConditions();
        Assert.Equal(Loc.F("RangeDay.PlanLinked", "Ladder, warm barrel"), shell.Conditions.PlanText);
        // the plan deleted: the day keeps its link, so Undo on Test plan finds it again, and says the plan
        // was deleted instead of showing a 32-digit id; Unlink stays
        shell.Conditions.Close();
        RangePlans.Open(new SideStore(folder)).Change(f => RangePlans.Delete(f, "a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1"));
        var fresh = TestHome.Shell();
        fresh.Plan.Store = () => new SideStore(folder);
        fresh.Conditions.Store = () => new SideStore(folder);
        Assert.True(fresh.OpenPath(load.Path!, quiet: true));
        fresh.OpenConditions();
        Assert.Equal(Loc.T("RangeDay.PlanGone"), fresh.Conditions.PlanText);
        Assert.DoesNotContain("a1a1", fresh.Conditions.PlanText, StringComparison.Ordinal);
        Assert.True(fresh.Conditions.HasPlan);
        Assert.False(fresh.Conditions.HasPlanChoices);
        Assert.Equal("a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1", (string?)JsonNode.Parse(File.ReadAllText(store.PathOf(RangeDays.Name)))!["days"]![0]!["plan"]);
        // unlinked, the day is offered its load's plans again; a day of the other load is offered only that load's plan
        fresh.Conditions.UnlinkPlan();
        Assert.Equal(["d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4"], fresh.Conditions.PlanChoices.Select(c => c.Id));
        fresh.Conditions.Close();
        Assert.True(fresh.OpenPath(other.Path!, quiet: true));
        fresh.OpenConditions();
        fresh.Conditions.NewDay();
        Assert.Equal(["c3c3c3c3c3c3c3c3c3c3c3c3c3c3c3c3"], fresh.Conditions.PlanChoices.Select(c => c.Id));
        // neither load file was written
        Assert.Equal(before, File.ReadAllBytes(load.Path!));
    }

    [Fact]
    public void Every_key_made_from_a_name_exists_and_a_damaged_file_is_said()
    {
        Assert.True(Loc.Has("Store.Kind." + RangeDays.Name));
        foreach (var k in new[] { "Station", "SeaLevel", "SameAsAir", "Measured", "PowderAtAir", "PowderAtMeasured", "TypeAirTemp", "TypeAmmoTemp" })
            Assert.True(Loc.Has("RangeDay." + k), k);
        foreach (var p in Enum.GetValues<SideProblem>().Where(p => p != SideProblem.None))
            Assert.False(string.IsNullOrWhiteSpace(SideBook<RangeDayFile>.NoticeFor(RangeDays.Name, p, "x.damaged")));
        var store = new SideStore(TestHome.NewFolder("cond-damaged"));
        File.WriteAllText(store.PathOf(RangeDays.Name), "{ \"days\": [ {\"id\": ");
        var problems = new List<string>();
        var vm = new ConditionsViewModel { Store = () => store, SayProblem = (t, _) => problems.Add(t) };
        vm.Open(UnitSet.Metric);
        Assert.Single(problems);
        Assert.Equal(problems[0], vm.FileNote);
        Assert.Single(Directory.GetFiles(store.Folder, "*.damaged-*"));
    }

    [Fact]
    public void The_ballistic_calculators_units_are_GMPs_own_definitions()
    {
        // the digits GMP's ballistic calculator shows (its BallisticViewModel's hPa, inHg, m/s, mph)
        Assert.Equal((100.0, 1), (RangeDays.HectoPascal.Factor, RangeDays.HectoPascal.Decimals));
        Assert.Equal((3386.389, 2), (RangeDays.InHg.Factor, RangeDays.InHg.Decimals));
        Assert.Equal((0.44704, 1), (RangeDays.Mph.Factor, RangeDays.Mph.Decimals));
        var gmp = File.ReadAllText(Path.Combine(GmpLoads.Root, "src", "Grt.App", "ViewModels", "BallisticViewModel.cs"));
        Assert.Contains("\"hPa\", 100, 1", gmp, StringComparison.Ordinal);
        Assert.Contains("\"inHg\", 3386.389, 2", gmp, StringComparison.Ordinal);
        Assert.Contains("\"mph\", 0.44704, 1", gmp, StringComparison.Ordinal);
        Assert.Contains("\"m/s\", 1, 1", gmp, StringComparison.Ordinal);
        Assert.Same(UnitSet.Metric["pt", Quantity.Temperature], RangeDays.TemperatureUnit(UnitSet.Metric));
    }
}
