using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.BarrelPlanner;
using Xunit;

namespace Ogive.Tests;

/// <summary>The barrel length planner. Every point is one run of GMP's engine on a copy of the load with
/// the barrel length written as the canvas writes it, to the last digit; the load's own length gives the file's own numbers;
/// up to three powders; "what a shorter barrel costs" is plain arithmetic on the runs; a late result never writes into a
/// closed sheet or a changed load; the words are in all 27 languages, say "model estimate" and never suggest a length or a
/// charge.</summary>
[Collection("Language")]
public class Round33BarrelTests
{
    static int _copies;
    static LoadSession OpenCopy(string example = "")
    {
        string path = Path.Combine(TestHome.NewFolder("barrel-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example.Length > 0 ? example : GmpLoads.Examples[0]), path);
        return LoadSession.Open(path);
    }

    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static double Kg(XDocument load) => GrtLoad.Parse(load).P.mc;
    static double Own(XDocument load) => GrtLoad.Parse(load).W.xe;

    sealed class Sheet : IDisposable
    {
        public readonly BarrelViewModel Vm = new();
        public readonly List<string> Said = [];
        public LoadSession? Load;
        public PowderRow[] Powders;
        public Sheet(LoadSession? load, UnitSet? units = null)
        {
            Loc.Use("en");
            Load = load;
            Powders = load == null ? [] :
            [
                SynthSheetTests.Powder(load.Doc, "Slow", 0.85, maker: "Beta"),
                SynthSheetTests.Powder(load.Doc, "Quick", 1.15, maker: "Alpha"),
                SynthSheetTests.Powder(load.Doc, "Quicker", 1.3, maker: "Alpha"),
            ];
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.PowderRows = () => Powders;
            Vm.Open(units ?? UnitSet.Metric);
        }
        public void Dispose() => Load?.Dispose();
    }

    // ── parity ───────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void Each_length_is_one_run_of_GMPs_engine_to_the_last_digit(string name)
    {
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        var xml = session.Doc.Snapshot();
        double own = Own(xml), kg = Kg(xml);
        var other = SynthSheetTests.Powder(session.Doc, "Other", 1.1, maker: "Alpha");
        BarrelLine[] lines = [new(TradeLine.OfLoad(xml), kg), new(TradeLine.Of(other), kg * 0.97)];
        var lengths = BarrelPlan.Lengths(own * 0.4, own * 1.2, 5, own)!;
        Assert.Contains(own, lengths);
        var run = BarrelPlan.Run(xml, new Settings(), lines, lengths, 4000, ct: Ct);
        Assert.Equal(2, run.Points.Count);
        Assert.Equal(own, run.LengthsM[run.OwnIndex]);
        Assert.Equal(GrtLoad.Parse(xml).W.pMaxZul, run.LimitBar);
        for (int j = 0; j < lengths.Count; j++)
        {
            // the load's own powder: GMP's Interior.Run of the load with only the barrel length written, as the canvas writes it
            var mine = new LoadDocument(new XDocument(xml));
            if (lengths[j] != own) LoadEdit.SetBase(mine, Fields.BarrelLength, lengths[j]);
            Same(Interior.Run(mine.Snapshot(), new Settings()), run.Points[0][j], lengths[j]);
            // another powder: put in through GMP's database code, then the typed charge, then the length
            var copy = new LoadDocument(PowderSynthesis.WithPropellant(new XDocument(xml), other.Get));
            LoadEdit.SetBase(copy, Fields.Charge, kg * 0.97);
            if (lengths[j] != own) LoadEdit.SetBase(copy, Fields.BarrelLength, lengths[j]);
            Same(Interior.Run(copy.Snapshot(), new Settings()), run.Points[1][j], lengths[j]);
        }
        // the load's own length is the load itself: the file's own numbers, to the last digit
        var gmp = Interior.Run(xml, new Settings());
        var at = run.Points[0][run.OwnIndex];
        Assert.Equal(gmp.MuzzleVelocity, at.VelocityMs);
        Assert.Equal(gmp.MaxPressure, at.PressureBar);
        Assert.Equal(gmp.MuzzlePressure, at.MuzzlePressureBar);
        Assert.Equal(gmp.MuzzleEnergy, at.EnergyJ);
        // the load itself is not changed
        Assert.Equal(xml.ToString(), session.Doc.Snapshot().ToString());
    }

    static void Same(Result gmp, BarrelPoint p, double lengthM)
    {
        Assert.Equal(lengthM, p.LengthM);
        bool refused = gmp.invalidData || gmp.invalidPressure || gmp.invalidPropellant || !(gmp.MuzzleVelocity > 0);
        Assert.Equal(!refused, p.Ran);
        if (refused) { Assert.True(double.IsNaN(p.VelocityMs)); return; }
        Assert.Equal(gmp.MuzzleVelocity, p.VelocityMs);
        Assert.Equal(gmp.MaxPressure, p.PressureBar);
        Assert.Equal(gmp.MuzzlePressure, p.MuzzlePressureBar);
        Assert.Equal(gmp.MuzzleEnergy, p.EnergyJ);
        Assert.Equal(gmp.z, p.Burnt);
        Assert.Equal(gmp.BurnoutInBarrel, p.BurnoutInBarrel);
        if (gmp.BurnoutInBarrel) Assert.Equal(gmp.Points[gmp.PointIdxBurnout].xp, p.BurnoutM);
        else Assert.True(double.IsNaN(p.BurnoutM));
    }

    [Fact]
    public void Handgun_lengths_run_and_a_shorter_barrel_is_slower_in_the_model()
    {
        using var session = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        var xml = session.Doc.Snapshot();
        double own = Own(xml);
        var lengths = BarrelPlan.Lengths(0.0254 * 4, 0.0254 * 10, 4, own)!;   // 4 to 10 in, the load's own length left out
        Assert.Equal(4, lengths.Count);
        var run = BarrelPlan.Run(xml, new Settings(), [new(TradeLine.OfLoad(xml), Kg(xml))], lengths, ct: Ct);
        Assert.Equal(-1, run.OwnIndex);
        var ran = run.Points[0].Where(p => p.Ran).ToList();
        Assert.NotEmpty(ran);
        for (int i = 1; i < ran.Count; i++) Assert.True(ran[i].VelocityMs > ran[i - 1].VelocityMs);
        // a stub barrel is still burning at the muzzle and leaves more pressure there
        Assert.True(ran[0].MuzzlePressureBar > ran[^1].MuzzlePressureBar);
    }

    [Fact]
    public void A_line_whose_charge_GMPs_engine_cannot_take_gives_points_without_numbers()
    {
        using var session = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        var xml = session.Doc.Snapshot();
        var other = SynthSheetTests.Powder(session.Doc, "Other", 1.1, maker: "Alpha");
        Assert.Null(new BarrelLine(TradeLine.Of(other), 0).Copy(xml));
        Assert.Null(new BarrelLine(TradeLine.Of(other), double.NaN).Copy(xml));
        Assert.Same(xml, new BarrelLine(TradeLine.OfLoad(xml), Kg(xml)).Copy(xml));
        var run = BarrelPlan.Run(xml, new Settings(), [new(TradeLine.Of(other), 0)], [0.4, 0.5], ct: Ct);
        Assert.Equal(0, run.Ran);
        Assert.Equal(2, run.Refused);
        Assert.Throws<ArgumentException>(() => BarrelPlan.Run(xml, new Settings(),
            [.. Enumerable.Repeat(new BarrelLine(TradeLine.OfLoad(xml), Kg(xml)), 4)], [0.5], ct: Ct));
    }

    // ── the arithmetic ───────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_lengths_are_even_steps_with_the_loads_own_among_them_and_bad_ends_read_as_none()
    {
        var even = BarrelPlan.Lengths(0.6, 0.4, 3)!;   // the ends either way round
        Assert.Equal([0.4, 0.5, 0.6], even.Select(v => Math.Round(v, 12)));
        var with = BarrelPlan.Lengths(0.4, 0.6, 3, 0.55)!;
        Assert.Contains(0.55, with);
        Assert.Equal(4, with.Count);
        Assert.Equal(3, BarrelPlan.Lengths(0.4, 0.6, 3, 0.7)!.Count);   // outside the range: left out
        Assert.Equal(BarrelPlan.MaxSteps, BarrelPlan.Lengths(0.1, 0.9, 500)!.Count);
        Assert.Null(BarrelPlan.Lengths(0.5, 0.5, 3));
        Assert.Null(BarrelPlan.Lengths(0, 0.5, 3));
        Assert.Null(BarrelPlan.Lengths(double.NaN, 0.5, 3));
        Assert.Null(BarrelPlan.Lengths(-0.2, 0.5, 3));
    }

    static BarrelPoint P(double m, double v, double e, bool burnout = true) =>
        new(m, true, v, 3000, 500, e, burnout ? 1 : 0.95, burnout, burnout ? m * 0.8 : double.NaN);

    [Fact]
    public void What_a_stretch_of_barrel_costs_is_the_change_between_two_runs_and_its_average_per_metre()
    {
        var loss = BarrelPlan.Between(P(0.6, 900, 3000), P(0.5, 850, 2700));
        Assert.Equal(-50, loss.VelocityMs, 9);
        Assert.Equal(-300, loss.EnergyJ, 9);
        Assert.Equal(500, loss.VelocityPerM, 6);   // 50 m/s over 0.1 m
        Assert.Equal(3000, loss.EnergyPerM, 6);
        // the stretches between neighbours, shortest first, a refused length stepped over
        var steps = BarrelPlan.Steps([P(0.6, 900, 3000), BarrelPoint.Refused(0.55), P(0.4, 800, 2400), P(0.5, 850, 2700)]);
        Assert.Equal(2, steps.Count);
        Assert.Equal((0.4, 0.5), (steps[0].FromM, steps[0].ToM));
        Assert.Equal((0.5, 0.6), (steps[1].FromM, steps[1].ToM));
        Assert.All(steps, s => Assert.True(s.VelocityMs > 0));
    }

    [Fact]
    public void The_powder_burns_out_from_the_shortest_length_with_every_longer_one_burning_out_too()
    {
        Assert.Equal(0.5, BarrelPlan.BurntOutFrom([P(0.4, 1, 1, false), P(0.5, 1, 1), P(0.6, 1, 1)]));
        Assert.Equal(0.6, BarrelPlan.BurntOutFrom([P(0.4, 1, 1), P(0.5, 1, 1, false), P(0.6, 1, 1)]));
        Assert.Null(BarrelPlan.BurntOutFrom([P(0.4, 1, 1), P(0.5, 1, 1), P(0.6, 1, 1, false)]));
        Assert.Equal(0.4, BarrelPlan.BurntOutFrom([P(0.4, 1, 1), BarrelPoint.Refused(0.5), P(0.6, 1, 1)]));
        Assert.Null(BarrelPlan.BurntOutFrom([BarrelPoint.Refused(0.5)]));
    }

    // ── the sheet ────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_sheet_opens_on_the_loads_powder_and_charge_with_a_range_round_its_barrel_and_nothing_run()
    {
        using var sheet = new Sheet(OpenCopy(), UnitSet.Imperial);
        var vm = sheet.Vm;
        var xml = sheet.Load!.Doc.Snapshot();
        Assert.Single(vm.Lines);
        Assert.True(vm.Lines[0].Own);
        Assert.False(vm.Lines[0].CanType);
        Assert.Equal("in", vm.LengthUnit);
        // the unit labels follow the units the sheet opened in (a screen bound before shows them again)
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.Open(UnitSet.Metric);
        Assert.Contains(nameof(BarrelViewModel.LengthUnit), changed);
        Assert.Contains(nameof(BarrelViewModel.ChargeUnit), changed);
        Assert.Equal("mm", vm.LengthUnit);
        vm.Open(UnitSet.Imperial);
        double ownIn = Own(xml) / 0.0254;
        double from = double.Parse(vm.FromText, Loc.Culture), to = double.Parse(vm.ToText, Loc.Culture);
        Assert.True(from <= ownIn * 0.5 && from > ownIn * 0.5 - 1, $"{from} {ownIn}");
        Assert.True(to >= ownIn * 1.25 && to < ownIn * 1.25 + 1, $"{to} {ownIn}");
        Assert.Equal(0, from % 1);
        Assert.Equal((int)(to - from) + 1, int.Parse(vm.StepsText, Loc.Culture));
        Assert.False(vm.HasResult);
        Assert.True(vm.CanRun);
        Assert.False(vm.CanAddOwn);
        Assert.Equal(xml.ToString(), sheet.Load.Doc.Snapshot().ToString());
    }

    [Fact]
    public async Task A_run_draws_every_powder_and_the_table_with_the_loads_barrel_marked_and_every_number_a_model_estimate()
    {
        using var sheet = new Sheet(OpenCopy(), UnitSet.Imperial);
        var vm = sheet.Vm;
        vm.TypedPowder = "Slow Beta";
        vm.AddTypedCommand.Execute(null);
        Assert.Equal(2, vm.Lines.Count);
        Assert.Equal("", vm.TypedPowder);
        vm.Lines[1].ChargeText = vm.Lines[0].ChargeText;   // the user types the second powder's charge
        vm.StepsText = "5";
        await vm.RunPlan();
        Assert.True(vm.HasResult, vm.RunNote + vm.RangeNote);
        var run = vm.Run!;
        Assert.Equal(6, run.LengthsM.Count);   // five steps and the load's own length
        Assert.Equal(2, vm.Chart.Lines.Count);
        Assert.Equal(2, vm.Summaries.Count);
        Assert.All(vm.Summaries, s => Assert.Contains("Model estimate", s.Text, StringComparison.Ordinal));
        Assert.Contains("shorter", vm.Summaries[0].Text, StringComparison.Ordinal);
        // the chart shows each run's own number in the shown units, and every readout says model estimate
        var vu = UnitSet.Imperial.Result(Quantity.Velocity);
        for (int j = 0; j < run.LengthsM.Count; j++)
        {
            var point = vm.Chart.Lines[0].Points[j];
            Assert.Equal(run.LengthsM[j] / 0.0254, point.X, 9);
            Assert.Equal(vu.FromBase(run.Points[0][j].VelocityMs), point.Y);
            Assert.EndsWith("Model estimate", point.Readout, StringComparison.Ordinal);
        }
        // the table: one row per length, longest first, the load's own barrel marked once, ten cells a row
        Assert.Equal(run.LengthsM.Count, vm.Rows.Count);
        Assert.Equal(10, vm.Headers.Count);
        Assert.Single(vm.Rows, r => r.IsLoad);
        Assert.All(vm.Rows, r => Assert.Equal(10, r.Cells.Count));
        Assert.All(vm.Rows, r => Assert.EndsWith("Model estimate", r.Spoken, StringComparison.Ordinal));
        var lengths = vm.Rows.Select(r => double.Parse(r.Cells[0], Loc.Culture)).ToList();
        Assert.Equal(lengths.OrderByDescending(v => v), lengths);
        Assert.Equal("–", vm.Rows[^1].Cells[3]);   // the shortest has no shorter length to lose to
        Assert.StartsWith("−", vm.Rows[0].Cells[3]);   // going shorter loses velocity
        Assert.Equal("0", vm.Rows.Single(r => r.IsLoad).Cells[2]);
        // the second powder's table
        vm.TablePick = vm.TableChoices[1];
        Assert.Equal(run.LengthsM.Count, vm.Rows.Count);
        // another axis, and a second one
        vm.AxisPick = vm.AxisChoices.Single(c => c.Axis == BarrelAxis.Burnt);
        Assert.Equal("%", vm.Chart.YUnit);
        vm.Axis2Pick = vm.Axis2Choices.Single(c => c.Axis == BarrelAxis.Pressure);
        Assert.Equal(2, vm.Chart.CeilingAxis);
        Assert.Contains("Pmax", vm.Chart.CeilingLabel, StringComparison.Ordinal);
        Assert.NotEqual("", vm.AxisKey);
        // the load is not changed
        Assert.Contains(sheet.Said, s => s.StartsWith("Chart run", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_sheet_holds_three_powders_at_most_each_once_and_another_powder_runs_only_at_the_charge_typed()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        Assert.False(vm.AddLine(TradeLine.OfLoad(sheet.Load!.Doc.Snapshot())));
        Assert.Contains("already", vm.LineNote, StringComparison.Ordinal);
        Assert.True(vm.AddLine(TradeLine.Of(sheet.Powders[0])));
        Assert.True(vm.AddLine(TradeLine.Of(sheet.Powders[1])));
        Assert.False(vm.CanAdd);
        Assert.False(vm.AddLine(TradeLine.Of(sheet.Powders[2])));
        Assert.Contains("3", vm.LineNote, StringComparison.Ordinal);
        Assert.Equal([0, 1, 2], vm.Lines.Select(l => l.Ink));
        // Another powder starts with its charge box empty (Ogive fills in no charge, not even the load's own
        // mass); the box is not marked until Run is refused for it, and Run refuses, saying which powder needs a charge
        Assert.NotEqual("", vm.Lines[0].ChargeText);
        Assert.All(vm.Lines.Skip(1), l => Assert.Equal("", l.ChargeText));
        Assert.All(vm.Lines.Skip(1), l => Assert.False(l.Bad));
        Assert.True(vm.CanRun);
        vm.StepsText = "2";
        await vm.RunPlan();
        Assert.False(vm.HasResult);
        Assert.Null(vm.Run);
        Assert.Equal(Loc.F("BarrelPlan.ChargeBad", vm.Lines[1].Name), vm.RunNote);
        Assert.Contains(vm.RunNote, sheet.Said);
        Assert.True(vm.Lines[1].Bad);
        Assert.Equal("", vm.Lines[1].ChargeText);
        // the third powder is refused the same way once the second has a charge
        var cu0 = Format.ChargeUnit(vm.Units);
        vm.Lines[1].ChargeText = cu0.FromBase(Kg(sheet.Load.Doc.Snapshot()) * 0.9).ToString("0.000", Loc.Culture);
        Assert.False(vm.Lines[1].Bad);
        await vm.RunPlan();
        Assert.False(vm.HasResult);
        Assert.Equal(Loc.F("BarrelPlan.ChargeBad", vm.Lines[2].Name), vm.RunNote);
        vm.Lines[2].ChargeText = vm.Lines[1].ChargeText;
        // a charge that does not read stops the run too
        vm.Lines[1].ChargeText = "abc";
        Assert.True(vm.Lines[1].Bad);
        await vm.RunPlan();
        Assert.False(vm.HasResult);
        Assert.Equal(Loc.F("BarrelPlan.ChargeBad", vm.Lines[1].Name), vm.RunNote);
        // a typed charge is what the line runs at
        var cu = Format.ChargeUnit(vm.Units);
        double kg = Kg(sheet.Load.Doc.Snapshot()) * 0.9;
        vm.Lines[1].ChargeText = cu.FromBase(kg).ToString("0.000", Loc.Culture);
        await vm.RunPlan();
        Assert.True(vm.HasResult);
        Assert.Equal(Math.Round(cu.FromBase(kg), 3), cu.FromBase(vm.Run!.Lines[1].ChargeKg), 9);
        // remove one: it leaves the chart, and its colour is the next one added's
        vm.Lines[1].RemoveCommand.Execute(null);
        Assert.Equal(2, vm.Chart.Lines.Count);
        Assert.True(vm.AddLine(TradeLine.Of(sheet.Powders[2])));
        Assert.Equal(1, vm.Lines[^1].Ink);
        Assert.Contains(vm.Legend, l => l.Note == Loc.T("BarrelPlan.NotRunYet"));
        // a typed name with no match, or many, says so
        vm.Lines[^1].RemoveCommand.Execute(null);
        vm.TypedPowder = "Nothing like it";
        vm.AddTypedCommand.Execute(null);
        Assert.Equal(Loc.F("BarrelPlan.NoMatch", "Nothing like it"), vm.LineNote);
        vm.TypedPowder = "Alpha";
        vm.AddTypedCommand.Execute(null);
        Assert.StartsWith("Powders matching", vm.LineNote, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_range_that_does_not_read_runs_nothing_and_says_why()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        vm.FromText = "x";
        await vm.RunPlan();
        Assert.Equal(Loc.T("BarrelPlan.RangeBad"), vm.RangeNote);
        Assert.False(vm.HasResult);
        vm.FromText = vm.ToText;
        await vm.RunPlan();
        Assert.Equal(Loc.T("BarrelPlan.RangeBad"), vm.RangeNote);
        vm.FromText = "300";
        vm.StepsText = "1";
        await vm.RunPlan();
        Assert.Equal(Loc.F("BarrelPlan.StepsBad", 2, 61), vm.RangeNote);
        vm.StepsText = "62";
        await vm.RunPlan();
        Assert.False(vm.HasResult);
        vm.StepsText = "3";
        await vm.RunPlan();
        Assert.True(vm.HasResult);
        Assert.Equal("", vm.RangeNote);
    }

    [Fact]
    public async Task A_result_after_the_sheet_closed_or_the_load_changed_is_dropped_and_cancel_shows_nothing()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        vm.StepsText = "3";
        var xml = sheet.Load!.Doc.Snapshot();
        var lengths = vm.Lengths(xml)!;
        BarrelRun Late() => BarrelPlan.Run(xml, new Settings(), [new(TradeLine.OfLoad(xml), Kg(xml))], lengths, 0, ct: Ct);

        // closed while it ran
        var go = new TaskCompletionSource<BarrelRun>();
        vm.RunWork = _ => go.Task;
        var run = vm.RunPlan();
        Assert.True(vm.Running);
        Assert.False(vm.CanRun);
        Assert.False(vm.CanAdd);
        vm.Close();
        go.SetResult(Late());
        await run;
        Assert.False(vm.HasResult);
        Assert.Null(vm.Run);
        Assert.False(vm.Running);
        Assert.DoesNotContain(sheet.Said, s => s.StartsWith("Chart run", StringComparison.Ordinal));
        vm.Open(UnitSet.Metric);
        Assert.False(vm.HasResult);
        Assert.True(vm.CanRun);

        // the load edited while it ran
        vm.StepsText = "3";
        go = new TaskCompletionSource<BarrelRun>();
        vm.RunWork = _ => go.Task;
        run = vm.RunPlan();
        LoadEdit.SetBase(sheet.Load.Doc, Fields.Charge, Kg(xml) * 0.98);
        go.SetResult(Late());
        await run;
        Assert.False(vm.HasResult);
        Assert.Equal(Loc.T("BarrelPlan.Changed"), vm.RunNote);

        // cancelled
        go = new TaskCompletionSource<BarrelRun>();
        vm.RunWork = _ => go.Task;
        run = vm.RunPlan();
        vm.Cancel();
        go.SetResult(Late());
        await run;
        Assert.False(vm.HasResult);
        Assert.Equal(Loc.T("BarrelPlan.Cancelled"), vm.RunNote);
        Assert.True(vm.CanRun);

        // no load: nothing to run
        sheet.Load.Dispose();
        sheet.Load = null;
        vm.Open(UnitSet.Metric);
        Assert.Empty(vm.Lines);
        Assert.False(vm.CanRun);
        await vm.RunPlan();
        Assert.False(vm.HasResult);
    }

    [Fact]
    public async Task Other_units_show_the_range_charges_and_result_again_in_them()
    {
        using var sheet = new Sheet(OpenCopy(), UnitSet.Imperial);
        var vm = sheet.Vm;
        vm.TypedPowder = "Slow";
        vm.AddTypedCommand.Execute(null);
        double fromIn = double.Parse(vm.FromText, Loc.Culture);
        vm.Lines[1].ChargeText = "38.5";   // typed, in grains
        double chargeGr = double.Parse(vm.Lines[1].ChargeText, Loc.Culture);
        vm.StepsText = "3";
        await vm.RunPlan();
        Assert.True(vm.HasResult);
        vm.SetUnits(UnitSet.Metric);
        Assert.Equal("mm", vm.LengthUnit);
        Assert.Equal(fromIn * 25.4, double.Parse(vm.FromText, Loc.Culture), 0);
        Assert.Equal(Format.ChargeUnit(UnitSet.Imperial).ToBase(chargeGr),
            Format.ChargeUnit(UnitSet.Metric).ToBase(double.Parse(vm.Lines[1].ChargeText, Loc.Culture)), 4);
        Assert.Equal("mm", vm.Chart.XUnit);
        Assert.Contains(vm.Headers, h => h.Replace("\u2060", "").Contains("m/s", StringComparison.Ordinal));   // The unit is kept whole with a word joiner (Format.Whole)
    }

    [Fact]
    public async Task In_BNP1_mode_the_footnote_says_the_burn_rate_is_worked_out_once_and_in_Gordons_model_it_is_not_there()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        vm.StepsText = "2";
        await vm.RunPlan();
        Assert.False(vm.HasFootText);
        Assert.False(vm.Run!.Bnp1);
        sheet.Load!.Settings = new Settings { Model = InteriorModel.Bnp1 };
        await vm.RunPlan();
        Assert.True(vm.HasResult);
        Assert.True(vm.Run!.Bnp1);
        Assert.Equal(Loc.T("BarrelPlan.Bnp1Foot"), vm.FootText);
    }

    // ── the words ────────────────────────────────────────────────────────────────────────────────────────────

    static string LangDir()
    {
        DirectoryInfo? d = new(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        Assert.NotNull(d);
        return Path.Combine(d!.FullName, "src", "Ogive", "Lang");
    }

    [Fact]
    public void Every_language_has_the_planners_words_at_the_end_with_the_same_placeholders_and_no_CUP_or_GRT()
    {
        string dir = LangDir();
        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(dir, "en.json")))!;
        var keys = en.Keys.Where(k => k.StartsWith("BarrelPlan.", StringComparison.Ordinal)).ToList();
        Assert.True(keys.Count > 90);
        Assert.DoesNotContain(keys, k => Regex.IsMatch(en[k], @"\b(safe|best|recommended|optimal|ideal)\b", RegexOptions.IgnoreCase));
        Assert.Contains("never suggests a barrel length, a charge or a seating depth", en["BarrelPlan.NotAdvice"], StringComparison.Ordinal);
        var files = Directory.GetFiles(dir, "*.json");
        Assert.Equal(27, files.Length);
        foreach (var file in files)
        {
            var lang = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            // the block is one run in every file (the file's last on its branch; other blocks may follow it after a merge)
            var order = lang.Keys.ToList();
            int at = order.IndexOf(keys[0]);
            Assert.True(at >= 0, Path.GetFileName(file));
            Assert.Equal(keys, order.Skip(at).Take(keys.Count));
            foreach (var k in keys)
            {
                Assert.True(lang.TryGetValue(k, out var v) && v.Length > 0, $"{Path.GetFileName(file)} {k}");
                Assert.Equal(Regex.Matches(en[k], @"\{\d+\}").Select(m => m.Value).Order(), Regex.Matches(v!, @"\{\d+\}").Select(m => m.Value).Order());
                Assert.DoesNotMatch(@"\bCUP\b|\bGRT\b", v!);
            }
            Assert.Equal(lang["Explorer.ModelEstimate"], lang["BarrelPlan.ModelEstimate"]);
            if (!file.EndsWith("en.json", StringComparison.Ordinal))
                Assert.NotEqual(en["BarrelPlan.Intro"], lang["BarrelPlan.Intro"]);
        }
    }

    [Fact]
    public async Task The_sheets_own_words_never_point_at_a_length_or_a_charge()
    {
        using var sheet = new Sheet(OpenCopy(), UnitSet.Imperial);
        var vm = sheet.Vm;
        vm.StepsText = "4";
        await vm.RunPlan();
        var shown = vm.Summaries.Select(s => s.Text).Concat(vm.Legend.Select(l => l.Note)).Concat(vm.Rows.Select(r => r.Spoken))
            .Append(vm.ResultHeader).Append(vm.CountsText).ToList();
        Assert.DoesNotContain(shown, s => Regex.IsMatch(s, @"\b(safe|best|recommended|optimal|ideal|suggest\w*|should)\b", RegexOptions.IgnoreCase));
    }
}
