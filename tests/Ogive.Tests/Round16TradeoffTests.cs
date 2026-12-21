using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Card;
using Ogive.Features.Explorer;
using Xunit;

namespace Ogive.Tests;

/// <summary>The Explorer sheet's Trade-off region. Every point is one plain run of GMP's engine on a
/// changed copy of the load; the ceiling is drawn on the pressure axis and a point past it is kept (hollow), never dropped;
/// at most six lines; a late result never writes into a closed sheet or a changed load; the PDF is one page on A4 and
/// Letter; the CSV reads back in the system's number format.</summary>
[Collection("Language")]
public class Round16TradeoffTests
{
    static int _copies;
    static LoadSession OpenCopy(string example = "")
    {
        string path = Path.Combine(TestHome.NewFolder("trade-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example.Length > 0 ? example : GmpLoads.Examples[0]), path);
        return LoadSession.Open(path);
    }

    const string Brux = "003 Brux-01 284 Shehane 180 RL16-Lapua 8.5T.grtload";   // a saved ladder of five steps

    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static double Kg(XDocument load) => GrtLoad.Parse(load).P.mc;

    static PowderRow Broken(LoadDocument doc)
    {
        var good = SynthSheetTests.Powder(doc, "Broken", maker: "Zeta");
        return good with { Get = c => c == "Ba" ? "0" : good.Get(c) };
    }

    sealed class Sheet : IDisposable
    {
        public readonly ExplorerViewModel Vm = new();
        public readonly SideStore Store;
        public readonly List<string> Said = [], Problems = [];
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
                SynthSheetTests.Powder(load.Doc, "Slower", 0.75, maker: "Gamma"),
                SynthSheetTests.Powder(load.Doc, "Middle", 0.95, maker: "Gamma"),
                SynthSheetTests.Powder(load.Doc, "Extra", 1.05, maker: "Delta"),
            ];
            Store = new SideStore(TestHome.NewFolder("trade-sheet"));
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.PowderRows = () => Powders;
            Vm.Open(units ?? UnitSet.Metric);
        }
        public TradeoffViewModel T => Vm.Tradeoff;
        public void Dispose() => Load?.Dispose();
    }

    /// <summary>Five charges from 95 % to 102 % of the load's own, typed.</summary>
    static void TypeRange(Sheet sheet, int steps = 5)
    {
        var t = sheet.T;
        double kg = Kg(sheet.Load!.Doc.Snapshot());
        var cu = Format.ChargeUnit(sheet.Vm.Units);
        t.UseLadder = false;
        t.FromText = cu.FromBase(kg * 0.95).ToString("0.00", Loc.Culture);
        t.ToText = cu.FromBase(kg * 1.02).ToString("0.00", Loc.Culture);
        t.StepsText = steps.ToString(Loc.Culture);
    }

    // ── parity ───────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void Each_point_is_one_plain_run_of_GMPs_engine_to_the_last_digit(string name)
    {
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        var xml = session.Doc.Snapshot();
        double kg = Kg(xml);
        var other = SynthSheetTests.Powder(session.Doc, "Other", 1.1, maker: "Alpha");
        TradeLine[] lines = [TradeLine.OfLoad(xml), TradeLine.Of(other)];
        var charges = Tradeoff.Range(kg * 0.96, kg * 1.02, 4)!;
        var run = Tradeoff.Run(xml, new Settings(), lines, charges, 4000, ct: Ct);
        Assert.Equal(2, run.Rows.Count);
        for (int j = 0; j < charges.Count; j++)
        {
            // the load's own powder: GMP's Interior.Run of the load with only the charge written, as the canvas writes it
            var own = new LoadDocument(new XDocument(xml));
            LoadEdit.SetBase(own, Fields.Charge, charges[j]);
            Same(Interior.Run(own.Snapshot(), new Settings()), run.Rows[0][j], Kg(own.Snapshot()));
            // another powder: put in through GMP's database code, then the charge
            var copy = new LoadDocument(PowderSynthesis.WithPropellant(new XDocument(xml), other.Get));
            LoadEdit.SetBase(copy, Fields.Charge, charges[j]);
            Same(Interior.Run(copy.Snapshot(), new Settings()), run.Rows[1][j], Kg(copy.Snapshot()));
            Assert.Equal(charges[j], run.Rows[1][j].ChargeKg, 15);   // the charge asked for, as written to the copy
        }
        // the load's own charge in the range gives the file's own numbers (the charge written back as the canvas writes it,
        // so only its last binary digits may move)
        var at = Tradeoff.Run(xml, new Settings(), [lines[0]], [kg], 0, ct: Ct);
        var gmp = Interior.Run(xml, new Settings());
        Assert.Equal(gmp.MuzzleVelocity, at.Rows[0][0].VelocityMs, gmp.MuzzleVelocity * 1e-9);
        Assert.Equal(gmp.MaxPressure, at.Rows[0][0].PressureBar, gmp.MaxPressure * 1e-9);
        // the load itself is not changed
        Assert.Equal(xml.ToString(), session.Doc.Snapshot().ToString());
    }

    static void Same(Grt.Engine.Result gmp, BatchRow row, double kg)
    {
        Assert.True(row.Ran);
        Assert.Equal(kg, row.ChargeKg);   // the charge GMP reads back from the copy
        Assert.Equal(gmp.MuzzleVelocity, row.VelocityMs);
        Assert.Equal(gmp.MaxPressure, row.PressureBar);
        Assert.Equal(gmp.LoadRatio, row.LoadRatio);
        Assert.Equal(gmp.MuzzleTime, row.BarrelTimeMs);
        Assert.Equal(gmp.BulletLeadTime10Pmax, row.LeadTimeMs);   // the example loads start under 10 % of peak pressure
        Assert.Equal(gmp.BurnoutInBarrel, row.BurnoutInBarrel);
        if (gmp.BurnoutInBarrel) Assert.Equal(gmp.Points[gmp.PointIdxBurnout].xp, row.BurnoutM);
    }

    [Fact]
    public async Task The_chart_shows_each_runs_number_in_the_shown_units_and_every_readout_says_model_estimate()
    {
        using var sheet = new Sheet(OpenCopy(), UnitSet.Imperial);
        var t = sheet.T;
        Assert.Single(t.Lines);
        Assert.True(t.Lines[0].Line.Own);
        Assert.True(t.CanRun);
        sheet.T.FinderPick = null;
        t.TypedPowder = "Quick";
        t.AddTypedCommand.Execute(null);
        Assert.Equal(2, t.Lines.Count);
        TypeRange(sheet);
        await t.RunTradeoff();
        Assert.True(t.HasResult, t.RunNote + "|" + t.RangeNote + "|" + string.Join(";", sheet.Problems));
        var run = t.Run!;
        Assert.Equal(5, run.ChargesKg.Count);
        foreach (var axis in Enum.GetValues<TradeAxis>())
        {
            t.AxisPick = t.AxisChoices.Single(c => c.Axis == axis);
            var chart = t.Chart;
            Assert.Equal(Tradeoff.Unit(axis, UnitSet.Imperial), chart.YUnit);
            Assert.DoesNotContain("CUP", chart.YUnit);
            for (int i = 0; i < 2; i++)
                for (int j = 0; j < 5; j++)
                {
                    var r = run.Rows[i][j];
                    var p = chart.Lines[i].Points[j];
                    Assert.Equal(Format.ChargeUnit(UnitSet.Imperial).FromBase(r.ChargeKg), p.X);
                    double want = Tradeoff.Shown(r, axis, UnitSet.Imperial);
                    if (double.IsNaN(want)) Assert.False(p.HasY); else Assert.Equal(want, p.Y);
                    Assert.EndsWith(Loc.T("Explorer.ModelEstimate"), p.Readout);
                }
            Assert.Contains("model estimate", t.ChartName, StringComparison.OrdinalIgnoreCase);
            Assert.All(chart.Lines, l => Assert.Contains("model estimate", l.Spoken, StringComparison.OrdinalIgnoreCase));
        }
        // a second axis
        t.AxisPick = t.AxisChoices.Single(c => c.Axis == TradeAxis.Velocity);
        t.Axis2Pick = t.Axis2Choices.Single(c => c.Axis == TradeAxis.Fill);
        Assert.True(t.Chart.HasY2);
        Assert.Equal(run.Rows[1][2].LoadRatio * 100, t.Chart.Lines[1].Points[2].Y2);
        Assert.NotEqual("", t.AxisKey);
        // the same axis twice is one axis
        t.Axis2Pick = t.Axis2Choices.Single(c => c.Axis == TradeAxis.Velocity);
        Assert.False(t.Chart.HasY2);
        // the load was not changed
        Assert.False(sheet.Load!.Changed);
    }

    // ── the ceiling ──────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_ceiling_is_drawn_on_the_pressure_axis_and_a_point_past_it_is_hollow_not_hidden()
    {
        using var sheet = new Sheet(OpenCopy());
        var t = sheet.T;
        TypeRange(sheet, 7);
        await t.RunTradeoff();
        Assert.True(t.HasResult);
        var run = t.Run!;
        var pressures = run.Rows[0].Where(r => r.Ran).Select(r => r.PressureBar).OrderBy(p => p).ToList();
        // the cartridge's own max pressure first, and where it comes from
        double cip = sheet.Vm.Ceiling(out bool typed);
        Assert.False(typed);
        Assert.True(cip > 0);
        Assert.Contains(sheet.Vm.CeilingSourcePlain, t.CeilingText);
        t.AxisPick = t.AxisChoices.Single(c => c.Axis == TradeAxis.Pressure);
        Assert.Equal(1, t.Chart.CeilingAxis);
        Assert.Equal(cip, t.Chart.Ceiling, 9);
        Assert.True(t.Chart.HasCeiling);
        // a typed ceiling in the middle of the run's pressures: redrawn, no new run
        double mid = Math.Round((pressures[2] + pressures[4]) / 2);
        sheet.Vm.CeilingText = mid.ToString(CultureInfo.InvariantCulture);
        Assert.True(sheet.Vm.Commit());
        Assert.Same(run, t.Run);
        Assert.Equal(mid, t.Chart.Ceiling, 9);
        var points = t.Chart.Lines[0].Points;
        Assert.Equal(7, points.Count);   // none dropped
        for (int j = 0; j < 7; j++)
        {
            bool past = run.Rows[0][j].PressureBar > mid;
            Assert.Equal(past, points[j].Past);
            Assert.True(points[j].HasY);
            if (past) Assert.Contains(Loc.T("Explorer.Trade.PastCeiling"), points[j].Readout);
        }
        int pastCount = run.Rows[0].Count(r => r.PressureBar > mid);
        Assert.InRange(pastCount, 1, 6);
        Assert.Contains(Loc.F("Explorer.Trade.SomePast", pastCount), t.Legend[0].Note);
        Assert.Contains(pastCount.ToString(CultureInfo.InvariantCulture), t.CountsText);
        // on the second axis
        t.AxisPick = t.AxisChoices.Single(c => c.Axis == TradeAxis.Velocity);
        t.Axis2Pick = t.Axis2Choices.Single(c => c.Axis == TradeAxis.Pressure);
        Assert.Equal(2, t.Chart.CeilingAxis);
        Assert.True(TradeGeometry.YAxis(t.Chart, 2).Min + TradeGeometry.Rows * TradeGeometry.YAxis(t.Chart, 2).Step >= mid);
        // no pressure axis: not drawn, and it says so; the points past it are still marked
        t.Axis2Pick = t.Axis2Choices[0];
        Assert.Equal(0, t.Chart.CeilingAxis);
        Assert.False(t.Chart.HasCeiling);
        Assert.Contains(Loc.T("Explorer.Trade.CeilingNotDrawn"), t.CeilingText);
        Assert.Equal(pastCount, t.Chart.Lines[0].Points.Count(p => p.Past));
    }

    [Fact]
    public void Past_the_ceiling_is_only_a_run_with_numbers_over_a_ceiling_that_is_set()
    {
        var ran = new BatchRow(BatchOutcome.Ran, 0.003, 900, 4100, 0.9, 1, 1.2, true, 0.4, false);
        Assert.True(Tradeoff.IsPast(ran, 4000));
        Assert.True(Tradeoff.IsPast(ran, 4100));   // at it counts, as goal seek and the ladder count it (GMP's >=)
        Assert.False(Tradeoff.IsPast(ran, 4100.001));
        Assert.False(Tradeoff.IsPast(ran, 0));
        Assert.False(Tradeoff.IsPast(ran with { Outcome = BatchOutcome.Refused }, 4000));
        // a model with a NaN ceiling draws none
        var m = new TradeChartModel([]) { Ceiling = double.NaN, CeilingAxis = 1 };
        Assert.False(m.HasCeiling);
    }

    // ── lines ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_chart_holds_six_lines_at_most_and_a_line_is_there_once()
    {
        using var sheet = new Sheet(OpenCopy());
        var t = sheet.T;
        Assert.Single(t.Lines);
        Assert.False(t.AddLine(TradeLine.OfLoad(sheet.Load!.Doc.Snapshot())));
        Assert.Equal(Loc.F("Explorer.Trade.Already", t.Lines[0].Line.Text), t.LineNote);
        for (int i = 0; i < 5; i++) Assert.True(t.AddLine(TradeLine.Of(sheet.Powders[i])));
        Assert.Equal(Tradeoff.MaxLines, t.Lines.Count);
        Assert.False(t.CanAdd);
        Assert.False(t.AddLine(TradeLine.Of(sheet.Powders[5])));
        Assert.Equal(Loc.F("Explorer.Trade.AtLimit", 6), t.LineNote);
        Assert.Equal(6, t.Lines.Count);
        // six different inks; a removed line frees its ink for the next
        Assert.Equal(Enumerable.Range(0, 6), t.Lines.Select(l => l.Ink).Order());
        int freed = t.Lines[2].Ink;
        t.Lines[2].RemoveCommand.Execute(null);
        Assert.True(t.CanAdd);
        Assert.True(t.AddLine(TradeLine.Of(sheet.Powders[5])));
        Assert.Equal(freed, t.Lines[^1].Ink);
        // the runner refuses a seventh
        var xml = sheet.Load.Doc.Snapshot();
        var seven = sheet.Powders.Select(TradeLine.Of).Append(TradeLine.OfLoad(xml)).ToList();
        Assert.Throws<ArgumentException>(() => Tradeoff.Run(xml, new Settings(), seven, [Kg(xml)], 0, ct: Ct));
    }

    [Fact]
    public void A_typed_powder_is_found_by_its_name_or_all_its_words_and_says_when_none_or_many_match()
    {
        using var sheet = new Sheet(OpenCopy());
        var rows = sheet.Powders;
        Assert.Single(TradeoffViewModel.Match(rows, "quick"));   // the exact name wins over "Quicker"
        Assert.Equal(2, TradeoffViewModel.Match(rows, "alpha").Count);
        Assert.Empty(TradeoffViewModel.Match(rows, "nothing like it"));
        var t = sheet.T;
        t.TypedPowder = "alpha";
        t.AddTypedCommand.Execute(null);
        Assert.Equal(Loc.F("Explorer.Trade.ManyMatch", 2, "alpha"), t.LineNote);
        t.TypedPowder = "zzz";
        t.AddTypedCommand.Execute(null);
        Assert.Equal(Loc.F("Explorer.Trade.NoMatch", "zzz"), t.LineNote);
        Assert.Single(t.Lines);
        t.TypedPowder = "Gamma Middle";
        t.AddTypedCommand.Execute(null);
        Assert.Equal(2, t.Lines.Count);
        Assert.Equal("", t.TypedPowder);
    }

    [Fact]
    public async Task A_line_the_engine_refuses_says_so_in_its_legend_and_makes_up_nothing()
    {
        using var sheet = new Sheet(OpenCopy());
        var t = sheet.T;
        Assert.True(t.AddLine(TradeLine.Of(Broken(sheet.Load!.Doc))));
        TypeRange(sheet, 3);
        await t.RunTradeoff();
        Assert.True(t.HasResult);
        Assert.All(t.Run!.Rows[1], r => Assert.False(r.Ran));
        Assert.All(t.Chart.Lines[1].Points, p => { Assert.False(p.HasY); Assert.False(p.Past); });
        Assert.Equal(Loc.T("Explorer.Trade.AllRefused"), t.Legend[1].Note);
        Assert.Equal(Loc.F("Explorer.Trade.LineNoNumbers", t.Lines[1].Name), t.Chart.Lines[1].Spoken);
        Assert.Contains(Loc.T("Explorer.Trade.Refused"), t.Chart.Lines[1].Points[0].Readout);
        // removing a line after the run takes it off the chart and the CSV, with no new run
        var run = t.Run;
        t.Lines[1].RemoveCommand.Execute(null);
        Assert.Same(run, t.Run);
        Assert.Single(t.Chart.Lines);
        Assert.DoesNotContain("Broken", t.Csv());
    }

    [Fact]
    public async Task The_chart_draws_each_line_in_its_chip_colour_after_a_remove_and_an_add_and_marks_a_new_line_not_run_yet()
    {
        using var sheet = new Sheet(OpenCopy());
        var t = sheet.T;
        t.AddLine(TradeLine.Of(sheet.Powders[1]));
        TypeRange(sheet, 3);
        await t.RunTradeoff();
        Assert.Equal(2, t.Chart.Lines.Count);
        t.Lines[0].RemoveCommand.Execute(null);                 // the own line goes, its ink frees
        t.AddLine(TradeLine.Of(sheet.Powders[0]));               // takes the free ink
        t.AddOwnCommand.Execute(null);                           // the own line again, another ink
        Assert.Equal(3, t.Lines.Count);
        Assert.Equal(2, t.Chart.Lines.Count);                    // the new powder is not charted
        foreach (var s in t.Chart.Lines) Assert.Equal(t.Lines.First(l => l.Name == s.Name).Ink, s.Ink);
        var quick = t.Lines.First(l => l.Line.Key == TradeLine.Of(sheet.Powders[0]).Key);
        var note = Assert.Single(t.Legend, l => l.Name == quick.Name);
        Assert.Equal(Loc.T("Explorer.Trade.NotRunYet"), note.Note);
        Assert.Equal(quick.Ink, note.Ink);
        Assert.DoesNotContain(t.Chart.Lines, s => s.Name == quick.Name);
    }

    [Fact]
    public async Task The_csv_header_without_a_ceiling_says_so_and_has_no_empty_ceiling()
    {
        using var sheet = new Sheet(OpenCopy());
        var t = sheet.T;
        TypeRange(sheet, 3);
        await t.RunTradeoff();
        string text = TradeoffCsv.Csv(t.Run!.Only([0], 0), UnitSet.Metric, "My load", "", CultureInfo.InvariantCulture);
        string first = text.Split('\n')[0].Trim('"');
        Assert.Equal(Loc.F("Explorer.Trade.CsvHeaderNoCeiling", "My load"), first);
        Assert.DoesNotContain(" , ", first);
    }

    [Fact]
    public async Task In_BNP1_mode_the_chart_and_the_PDF_notes_carry_the_burn_rate_line_and_in_Gordons_model_they_do_not()
    {
        using var sheet = new Sheet(OpenCopy());
        var t = sheet.T;
        TypeRange(sheet, 3);
        await t.RunTradeoff();
        Assert.Equal("", t.FootText);
        Assert.DoesNotContain(Loc.T("Explorer.Trade.Bnp1Foot"), t.Sheet()!.Notes);
        sheet.Load!.Settings = new Settings { Model = InteriorModel.Bnp1 };
        await t.RunTradeoff();
        Assert.True(t.HasResult);
        Assert.Equal(Loc.T("Explorer.Trade.Bnp1Foot"), t.FootText);
        Assert.Contains(Loc.T("Explorer.Trade.Bnp1Foot"), t.Sheet()!.Notes);
    }

    // ── the range ────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_range_is_the_saved_ladder_when_the_load_has_one_else_the_typed_one()
    {
        using (var sheet = new Sheet(OpenCopy(Brux)))
        {
            var t = sheet.T;
            var saved = LadderSweep.SavedCharges(sheet.Load!.Doc.Snapshot())!;
            Assert.True(t.HasLadder);
            Assert.True(t.UseLadder);
            Assert.False(t.CanType);
            Assert.Equal(saved, t.Charges());
            Assert.Contains(saved.Count.ToString(CultureInfo.InvariantCulture), t.LadderText);
            t.UseLadder = false;
            Assert.Equal(Tradeoff.DefaultSteps, t.Charges()!.Count);
        }
        using (var sheet = new Sheet(OpenCopy("000 6.5 CM 144 H4350.grtload")))
        {
            var t = sheet.T;
            Assert.False(t.HasLadder);
            Assert.False(t.UseLadder);
            Assert.Equal(Loc.T("Explorer.Trade.NoLadder"), t.LadderText);
            var c = t.Charges()!;
            double kg = Kg(sheet.Load!.Doc.Snapshot());
            Assert.Equal(kg * 0.92, c[0], 4);
            Assert.Equal(kg * 1.05, c[^1], 4);
            t.StepsText = "1";
            Assert.Null(t.Charges());
            Assert.Equal(Loc.F("Explorer.Trade.StepsBad", 2, 61), t.RangeNote);
            t.StepsText = "5";
            t.ToText = t.FromText;
            Assert.Null(t.Charges());
            Assert.Equal(Loc.T("Explorer.Trade.RangeBad"), t.RangeNote);
            t.ToText = "abc";
            Assert.Null(t.Charges());
        }
        Assert.Null(Tradeoff.Range(double.NaN, 1, 5));
        Assert.Null(Tradeoff.Range(0, 1, 5));
        Assert.Equal(61, Tradeoff.Range(1, 2, 500)!.Count);
        Assert.Equal(2, Tradeoff.Range(2, 1, 0)!.Count);
    }

    // ── late results ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_result_after_the_sheet_closed_or_the_load_changed_is_dropped_and_cancel_shows_nothing()
    {
        using var sheet = new Sheet(OpenCopy());
        var t = sheet.T;
        TypeRange(sheet, 3);
        var xml = sheet.Load!.Doc.Snapshot();
        var charges = t.Charges()!;
        TradeRun Late() => Tradeoff.Run(xml, new Settings(), [TradeLine.OfLoad(xml)], charges, 0, ct: Ct);

        // closed while it ran
        var go = new TaskCompletionSource<TradeRun>();
        t.RunWork = _ => go.Task;
        var run = t.RunTradeoff();
        Assert.True(t.Running);
        Assert.False(t.CanRun);
        Assert.False(t.CanAdd);
        sheet.Vm.Close();
        Assert.False(sheet.Vm.IsOpen);
        go.SetResult(Late());
        await run;
        Assert.False(t.HasResult);
        Assert.Null(t.Run);
        Assert.False(t.Running);
        Assert.DoesNotContain(sheet.Said, s => s.Contains("Chart run", StringComparison.Ordinal));
        sheet.Vm.Open(UnitSet.Metric);
        Assert.False(t.HasResult);
        Assert.True(t.CanRun);

        // the load edited while it ran
        TypeRange(sheet, 3);
        go = new TaskCompletionSource<TradeRun>();
        t.RunWork = _ => go.Task;
        run = t.RunTradeoff();
        LoadEdit.SetBase(sheet.Load.Doc, Fields.Charge, Kg(xml) * 0.98);
        go.SetResult(Late());
        await run;
        Assert.False(t.HasResult);
        Assert.Equal(Loc.T("Explorer.Trade.Changed"), t.RunNote);

        // cancelled
        go = new TaskCompletionSource<TradeRun>();
        t.RunWork = _ => go.Task;
        run = t.RunTradeoff();
        t.Cancel();
        go.SetResult(Late());
        await run;
        Assert.False(t.HasResult);
        Assert.Equal(Loc.T("Explorer.Cancelled"), t.RunNote);
        Assert.True(t.CanRun);

        // a shown result goes when the load is edited
        t.RunWork = w => Task.Run(w);
        await t.RunTradeoff();
        Assert.True(t.HasResult);
        LoadEdit.SetBase(sheet.Load.Doc, Fields.Charge, Kg(xml) * 0.97);
        sheet.Vm.Commit();
        sheet.Vm.SetUnits(UnitSet.Metric);   // the sheet fills again
        Assert.False(t.HasResult);
    }

    // ── the PDF ──────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("fi")]
    [InlineData("ru")]
    [InlineData("ja")]
    public async Task The_pdf_is_one_page_on_A4_and_Letter_with_nothing_in_the_footer(string code)
    {
        try
        {
            using var sheet = new Sheet(OpenCopy());
            Loc.Use(code);
            sheet.Vm.SetUnits(UnitSet.Metric);
            var t = sheet.T;
            for (int i = 0; i < 5; i++) t.AddLine(TradeLine.Of(sheet.Powders[i]));
            TypeRange(sheet, 9);
            t.Axis2Pick = t.Axis2Choices.Single(c => c.Axis == TradeAxis.Pressure);
            await t.RunTradeoff();
            Assert.True(t.HasResult, t.RunNote + t.RangeNote);
            var s = t.Sheet()!;
            foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
            {
                var (bottom, height, chart) = TradeoffPdf.PageFit(s, paper);
                Assert.True(bottom <= height - TradeoffPdf.FooterRoom + 1e-6, $"{code} {paper}: {bottom} of {height}");
                Assert.InRange(chart, TradeoffPdf.ChartFloor, TradeoffPdf.ChartMost);
                string raw = Encoding.Latin1.GetString(TradeoffPdf.ToBytes(s, paper));
                Assert.StartsWith("%PDF", raw);
                Assert.Single(Regex.Matches(raw, @"/Type\s*/Page\b"));
                var texts = TradeoffPdf.PageTexts(s, paper);
                Assert.Contains(texts, x => x.Contains(Loc.T("Explorer.ModelEstimate"), StringComparison.OrdinalIgnoreCase));
                Assert.Contains(texts, x => x.Length > 0 && Loc.T("Explorer.Trade.NotALoad").StartsWith(x, StringComparison.Ordinal));
                Assert.DoesNotContain(texts, x => Regex.IsMatch(x, @"\bCUP\b|\bGRT\b"));
            }
            Assert.True(TradeoffPdf.PageFit(s, CardPaper.Letter).Chart <= TradeoffPdf.PageFit(s, CardPaper.A4).Chart + 1e-9);
        }
        finally { Loc.Use("en"); }
    }

    [Fact]
    public async Task A_long_title_and_many_notes_still_fit_one_page_and_an_empty_chart_writes_a_page()
    {
        using var sheet = new Sheet(OpenCopy());
        var t = sheet.T;
        TypeRange(sheet, 3);
        await t.RunTradeoff();
        var s = t.Sheet()!;
        var big = s with
        {
            LoadTitle = string.Concat(Enumerable.Repeat("Very long load title ", 30)),
            CeilingText = string.Concat(Enumerable.Repeat("ceiling words ", 60)),
            Notes = Enumerable.Repeat(string.Concat(Enumerable.Repeat("A note that goes on and on. ", 12)), 8).ToList(),
            Legend = Enumerable.Range(0, 6).Select(i => new TradeLegend(i, string.Concat(Enumerable.Repeat("Powder name ", 10)), string.Concat(Enumerable.Repeat("note ", 40)))).ToList(),
        };
        foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
        {
            var (bottom, height, chart) = TradeoffPdf.PageFit(big, paper);
            Assert.True(bottom <= height - TradeoffPdf.FooterRoom + 1e-6, $"{paper}: {bottom} of {height}");
            Assert.True(chart >= TradeoffPdf.ChartFloor);
            Assert.Single(Regex.Matches(Encoding.Latin1.GetString(TradeoffPdf.ToBytes(big, paper)), @"/Type\s*/Page\b"));
        }
        var empty = s with { Chart = TradeChartModel.Empty, Legend = [] };
        Assert.Single(Regex.Matches(Encoding.Latin1.GetString(TradeoffPdf.ToBytes(empty, CardPaper.A4)), @"/Type\s*/Page\b"));
    }

    [Fact]
    public async Task Save_writes_the_pdf_and_the_csv_where_the_user_picks_and_cancel_writes_nothing()
    {
        using var sheet = new Sheet(OpenCopy());
        var t = sheet.T;
        await t.SavePdf();
        Assert.Contains(Loc.T("Explorer.Trade.NothingToSave"), sheet.Said);
        TypeRange(sheet, 3);
        await t.RunTradeoff();
        string dir = TestHome.NewFolder("trade-save");
        string? asked = null;
        t.PickSave = (_, name, kind) => { asked = kind; return Task.FromResult<string?>(null); };
        await t.SavePdf();
        Assert.Equal("pdf", asked);
        Assert.Empty(Directory.GetFiles(dir));
        t.PickSave = (_, name, kind) => Task.FromResult<string?>(Path.Combine(dir, name));
        t.UseLetterCommand.Execute(null);
        await t.SavePdf();
        await t.ExportCsv();
        var files = Directory.GetFiles(dir).Select(Path.GetFileName).Order().ToList();
        Assert.Equal(2, files.Count);
        Assert.All(files, f => Assert.Contains("trade-off", f!));
        Assert.StartsWith("%PDF", Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(dir, files.Single(f => f!.EndsWith(".pdf"))!))));
        Assert.Empty(sheet.Problems);
        await t.Writing;
    }

    // ── the CSV ──────────────────────────────────────────────────────────────────────────────────────────────

    static List<List<string>> ParseCsv(string text, char sep)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else cell.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == sep) { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n') { row.Add(cell.ToString()); cell.Clear(); rows.Add(row); row = []; }
            else if (c != '\r') cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows;
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    public async Task The_csv_reads_back_in_the_systems_number_format(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        using var sheet = new Sheet(OpenCopy(), UnitSet.Imperial);
        var t = sheet.T;
        t.AddLine(TradeLine.Of(sheet.Powders[1]));
        t.AddLine(TradeLine.Of(Broken(sheet.Load!.Doc)));
        TypeRange(sheet, 4);
        await t.RunTradeoff();
        double ceiling = sheet.Vm.Ceiling(out _);
        Assert.True(ceiling > 0);
        var run = t.Run!.Only([0, 1, 2], ceiling);   // as the sheet writes it: with the ceiling now
        string text = TradeoffCsv.Csv(run, UnitSet.Imperial, sheet.Vm.LoadTitle, sheet.Vm.CeilingSourcePlain, culture);
        char sep = culture.TextInfo.ListSeparator == ";" ? ';' : ',';
        var table = ParseCsv(text, sep);
        Assert.Contains("Model estimate", string.Join(sep, table[0]));
        Assert.Equal(Loc.T("Explorer.Trade.NotALoad"), string.Join(sep, table[1]));
        var head = table[2];
        Assert.Contains("(gr)", head[2]);
        Assert.Contains("(psi)", head[4]);
        Assert.DoesNotContain(head, h => h.Contains("CUP"));
        Assert.Equal(3 * 4, table.Count - 3);
        var cu = Format.ChargeUnit(UnitSet.Imperial);
        var pu = UnitSet.Imperial.Result(Quantity.Pressure);
        var vu = UnitSet.Imperial.Result(Quantity.Velocity);
        double Read(string c) => double.Parse(c, NumberStyles.Float, culture);
        int k = 3;
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 4; j++, k++)
            {
                var r = run.Rows[i][j];
                var cells = table[k];
                Assert.Equal(run.Lines[i].Text, cells[0]);
                Assert.Equal(Math.Round(cu.FromBase(r.ChargeKg), FinderCsv.ChargeDecimals(cu)), Read(cells[2]), 9);
                if (!r.Ran)
                {
                    Assert.All(cells.Skip(3).Take(6), c => Assert.Equal("", c));
                    Assert.Equal(Loc.T("Explorer.Trade.Refused"), cells[^1]);
                    continue;
                }
                Assert.Equal(Math.Round(vu.FromBase(r.VelocityMs), FinderCsv.VelocityDecimals), Read(cells[3]), 9);
                Assert.Equal(Math.Round(pu.FromBase(r.PressureBar), FinderCsv.PressureDecimals), Read(cells[4]), 9);
                Assert.Equal(Math.Round(r.LoadRatio * 100, FinderCsv.FillDecimals), Read(cells[5]), 9);
                Assert.Equal(Math.Round(r.LeadTimeMs, Tradeoff.BarrelTimeDecimals), Read(cells[7]), 9);
                Assert.Equal(Tradeoff.IsPast(r, ceiling) ? Loc.T("Explorer.Trade.PastYes") : "", cells[8]);
                foreach (var c in cells.Skip(2).Take(6).Where(c => c.Length > 0))
                {
                    Assert.NotEqual("-0", c);
                    Assert.DoesNotContain(culture.NumberFormat.NumberGroupSeparator, c, StringComparison.Ordinal);
                }
            }
        // the export: the system's culture, a BOM, written whole
        string path = Path.Combine(TestHome.NewFolder("trade-csv"), "trade.csv");
        t.PickSave = (_, _, _) => Task.FromResult<string?>(path);
        var was = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = culture;
            Assert.Equal(text, t.Csv());
            await t.ExportCsv();
        }
        finally { CultureInfo.CurrentCulture = was; }
        var bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length > 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        Assert.Equal(text, new UTF8Encoding(false).GetString(bytes, 3, bytes.Length - 3));
    }

    [Fact]
    public void A_text_a_spreadsheet_would_run_is_made_text()
    {
        using var session = OpenCopy();
        var xml = session.Doc.Snapshot();
        var evil = SynthSheetTests.Powder(session.Doc, "=HYPERLINK(\"x\")", maker: "+Maker");
        var run = Tradeoff.Run(xml, new Settings(), [TradeLine.Of(evil)], [Kg(xml)], 0, ct: Ct);
        var table = ParseCsv(TradeoffCsv.Csv(run, UnitSet.Metric, "=title", "s", CultureInfo.InvariantCulture), ',');
        Assert.StartsWith("'", table[0][0]);
        Assert.StartsWith("'", table[3][0]);
        Assert.StartsWith("'", table[3][1]);
    }

    // ── words ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_language_has_the_trade_off_words_with_the_same_placeholders_and_no_CUP_or_GRT()
    {
        DirectoryInfo? d = new(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        Assert.NotNull(d);
        string dir = Path.Combine(d!.FullName, "src", "Ogive", "Lang");
        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(dir, "en.json")))!;
        var keys = en.Keys.Where(k => k.StartsWith("Explorer.Trade.", StringComparison.Ordinal)).ToList();
        Assert.True(keys.Count > 60);
        Assert.DoesNotContain(keys, k => Regex.IsMatch(en[k], @"\b(safe|best|recommended|optimal)\b", RegexOptions.IgnoreCase));
        var files = Directory.GetFiles(dir, "*.json");
        Assert.Equal(27, files.Length);
        foreach (var file in files)
        {
            var lang = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            foreach (var k in keys)
            {
                Assert.True(lang.TryGetValue(k, out var v) && v.Length > 0, $"{Path.GetFileName(file)} {k}");
                Assert.Equal(Regex.Matches(en[k], @"\{\d+\}").Select(m => m.Value).Order(), Regex.Matches(v!, @"\{\d+\}").Select(m => m.Value).Order());
                Assert.DoesNotMatch(@"\bCUP\b|\bGRT\b", v!);
            }
            // the barrel-time axis is GMP's lead time from 10 % of peak pressure, named as GMP's OBT window names it
            Assert.Equal(lang["Assist.McBulletLeadTime"], lang["Explorer.Trade.Axis.BarrelTime"]);
        }
    }
}
