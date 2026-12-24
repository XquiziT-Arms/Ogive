using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Batch;
using Xunit;

namespace Ogive.Tests;

/// <summary>Batch runs from a variation CSV, formula columns, recipes, the CSV export and the command
/// line. Every row is GMP's own Interior.Run of the load as the variation changed it, to the last digit.</summary>
public class Round26BatchTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static XDocument Xml(string name) => XDocument.Load(GmpLoads.Path_(name));
    static double Kg(XDocument load) => GrtLoad.Parse(load).P.mc;
    static string Gr(double kg) => (kg / UnitCatalog.Find("gr")!.Factor).ToString("R", CultureInfo.InvariantCulture);

    static int _copies;
    static string CopyOf(string example, string folder)
    {
        string path = Path.Combine(folder, $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example), path);
        return path;
    }

    static IReadOnlyList<BatchFormula> Formulas(string text)
    {
        var list = BatchFormula.ParseList(text, BatchTable.Names, out var problems, BatchCli.ReservedHeadings());
        Assert.Empty(problems);
        return list;
    }

    // ── parity ───────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void Every_row_is_GMPs_Interior_Run_of_the_changed_load_to_the_last_digit(string name)
    {
        var xml = Xml(name);
        double kg = Kg(xml);
        string csv = "name,charge [gr],seating [mm],temperature [°C]\n" +
                     $"as is,,,\nlow,{Gr(kg * 0.97)},,\nhigh,{Gr(kg * 1.01)},,\ndeeper,,4.5,\ncold,,,-10\n";
        var variations = BatchVariations.Parse(csv, UnitSet.Metric);
        Assert.True(variations.Ok, string.Join("; ", variations.Problems.Select(p => p.Text)));
        Assert.Equal(5, variations.Rows.Count);
        var table = BatchTable.Run([new BatchLoad("load", xml)], variations, [], new Settings(), UnitSet.Metric, ct: Ct, workers: 2);
        Assert.Equal(5, table.Rows.Count);
        Assert.True(table.AllRan);
        for (int i = 0; i < table.Rows.Count; i++)
        {
            var v = variations.Rows[i];
            // GMP itself on the copy the variation describes, each value written as the canvas writes it
            var copy = new XDocument(xml);
            var doc = new LoadDocument(copy);
            foreach (var (f, value) in v.Values) LoadEdit.SetBase(doc, f, value);
            var gmp = Interior.Run(doc.Snapshot(), new Settings());
            var row = table.Rows[i].Row;
            Assert.Equal(v.Name, table.Rows[i].Variation);
            Assert.Equal(gmp.MuzzleVelocity, row.VelocityMs);
            Assert.Equal(gmp.MaxPressure, row.PressureBar);
            Assert.Equal(gmp.LoadRatio, row.LoadRatio);
            Assert.Equal(gmp.MuzzleTime, row.BarrelTimeMs);
            Assert.Equal(gmp.MuzzleEnergy, table.Rows[i].EnergyJ);
            Assert.Equal(gmp.BurnoutInBarrel, row.BurnoutInBarrel);
            if (gmp.BurnoutInBarrel) Assert.Equal(gmp.Points[gmp.PointIdxBurnout].xp, row.BurnoutM);
        }
        // and the same as the app's own batch runner (Explorer's) for the same jobs
        var jobs = variations.Rows.Select(v => new BatchJob(v.Name, load =>
        {
            var d = new LoadDocument(new XDocument(load));
            foreach (var (f, value) in v.Values) LoadEdit.SetBase(d, f, value);
            return d.Snapshot();
        })).ToArray();
        var batch = Batch.Simulate(xml, new Settings(), jobs, ct: Ct);
        for (int i = 0; i < jobs.Length; i++)
        {
            Assert.Equal(batch.Rows[i].VelocityMs, table.Rows[i].Row.VelocityMs);
            Assert.Equal(batch.Rows[i].PressureBar, table.Rows[i].Row.PressureBar);
        }
        // the as-is row is the file's own numbers
        var own = Interior.Run(xml, new Settings());
        Assert.Equal(own.MuzzleVelocity, table.Rows[0].Row.VelocityMs);
        Assert.Equal(own.MaxPressure, table.Rows[0].Row.PressureBar);
        // the charge variations are exactly BatchJob.Field's charge jobs
        var charged = Batch.Simulate(xml, new Settings(), [BatchJob.Charge(variations.Rows[1].Values[0].Base)], ct: Ct);
        Assert.Equal(charged.Rows[0].VelocityMs, table.Rows[1].Row.VelocityMs);
    }

    [Fact]
    public void One_worker_and_many_give_the_same_table()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        double kg = Kg(xml);
        var csv = new StringBuilder("charge [gr]\n");
        for (int i = 0; i < 12; i++) csv.Append(Gr(kg * (0.94 + i * 0.01))).Append('\n');
        var variations = BatchVariations.Parse(csv.ToString(), UnitSet.Imperial);
        var one = BatchTable.Run([new BatchLoad("a", xml)], variations, [], new Settings(), UnitSet.Imperial, ct: Ct, workers: 1);
        var many = BatchTable.Run([new BatchLoad("a", xml)], variations, [], new Settings(), UnitSet.Imperial, ct: Ct, workers: 4);
        Assert.Equal(BatchCsv.Write(one), BatchCsv.Write(many));
        Assert.Equal(Enumerable.Range(1, 12).Select(i => i.ToString(CultureInfo.InvariantCulture)), one.Rows.Select(r => r.Variation));
    }

    [Fact]
    public void A_value_the_engine_does_not_take_is_out_of_range_and_the_rest_still_run()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        var variations = BatchVariations.Parse("name;barrel [in];charge [gr]\nzero;0;\nnegative;;-3\nfine;24;\n", UnitSet.Imperial);
        Assert.True(variations.Ok);
        var table = BatchTable.Run([new BatchLoad("a", xml), new BatchLoad("broken", null, "bad file")], variations, [], new Settings(), UnitSet.Imperial, ct: Ct);
        Assert.Equal(4, table.Rows.Count);
        Assert.Equal(BatchOutcome.OutOfRange, table.Rows[0].Row.Outcome);
        Assert.Equal(BatchOutcome.OutOfRange, table.Rows[1].Row.Outcome);
        Assert.True(table.Rows[2].Ran);
        Assert.True(table.Rows[3].Unreadable);
        Assert.Equal((1, 2, 1), (table.Ran, table.OutOfRange, table.Unreadable));
        Assert.False(table.AllRan);
        Assert.Equal(Loc.T("Batch.Outcome.OutOfRange"), BatchCsv.Outcome(table.Rows[0]));
        Assert.Equal(Loc.T("Batch.Outcome.Unreadable"), BatchCsv.Outcome(table.Rows[3]));
        // the barrel read back from the copy that ran
        Assert.Equal(24 * 0.0254, table.Rows[2].Inputs[0], 12);
    }

    [Fact]
    public void Cancelling_a_batch_throws_and_gives_no_table()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        var csv = new StringBuilder("seating [mm]\n");
        for (int i = 0; i < 200; i++) csv.Append(3 + i * 0.01).Append('\n');
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            BatchTable.Run([new BatchLoad("a", xml)], BatchVariations.Parse(csv.ToString(), UnitSet.Metric), [], new Settings(), UnitSet.Metric, ct: cts.Token));
    }

    // ── the variation CSV ────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_variation_csv_reads_units_separators_quotes_and_empty_cells()
    {
        var m = UnitSet.Metric;
        // a BOM, a quoted label with a comma and a line break, an empty cell, a unit in parentheses
        var v = BatchVariations.Parse("﻿Label,Charge (gr),OAL [in],temp\r\n\"a, \"\"one\"\"\nline\",42,2.8,21\r\nb,,2.9,\r\n\r\n", m);
        Assert.True(v.Ok, string.Join("; ", v.Problems.Select(p => p.Text)));
        Assert.Equal(',', v.Separator);
        Assert.Equal([Fields.Charge, Fields.Oal, Fields.Temperature], v.Columns.Select(c => c.Field));
        Assert.Equal(2, v.Rows.Count);
        Assert.Equal("a, \"one\" line", v.Rows[0].Name);   // a line break in a label is a space
        Assert.Equal(42 * UnitCatalog.Find("gr")!.Factor, v.Rows[0].Values[0].Base, 15);
        Assert.Equal(2.8 * 0.0254, v.Rows[0].Values[1].Base, 15);
        Assert.Equal(21.0, UnitCatalog.Celsius.FromBase(v.Rows[0].Values[2].Base), 9);
        Assert.Single(v.Rows[1].Values);   // the empty cells keep the load's own values
        // a semicolon file with decimal commas
        var s = BatchVariations.Parse("charge [gr];seating [in]\n41,5;0,3\n", m);
        Assert.True(s.Ok);
        Assert.Equal(';', s.Separator);
        Assert.Equal(41.5 * UnitCatalog.Find("gr")!.Factor, s.Rows[0].Values[0].Base, 15);
        // a tab file; a comma file never reads a decimal comma
        Assert.True(BatchVariations.Parse("charge [gr]\tbarrel [in]\n41.5\t24\n", m).Ok);
        var c = BatchVariations.Parse("charge [gr],barrel [in]\n\"41,5\",24\n", m);
        Assert.Contains(c.Problems, p => p.Error == CsvError.BadNumber && p.Line == 2 && p.Column == 1);
        // no unit: the units shown
        var shown = BatchVariations.Parse("barrel\n24\n", UnitSet.Imperial);
        Assert.Equal(24 * 0.0254, shown.Rows[0].Values[0].Base, 12);
        // every GMP field name reads too, any case
        Assert.Equal(Fields.Charge, BatchVariations.Parse("MC\n0.002\n", m).Columns[0].Field);
        Assert.Same(BatchVariations.None, BatchVariations.Parse("", m));
    }

    /// <summary>(8): a results file's own headings, unit and all, read back as a variation CSV's, and a
    /// few common spellings are units too; a unit of another quantity is still refused.</summary>
    [Fact]
    public void The_units_Ogive_writes_and_common_spellings_read_in_a_variation_heading()
    {
        var m = UnitSet.Metric;
        foreach (var (name, f) in BatchInputs.Short)
            foreach (var unit in UnitCatalog.For(f.Quantity!.Value))
            {
                var v = BatchVariations.Parse(name + " [" + Format.Label(unit) + "]\n1\n", m);
                Assert.True(v.Ok, name + " [" + Format.Label(unit) + "]: " + string.Join("; ", v.Problems.Select(p => p.Text)));
                Assert.Same(unit, v.Columns[0].Unit);
            }
        // the heading a results file has for the case capacity: its label, and gr H₂O with a small 2
        var head = Format.FileText(Fields.CaseVolume.FullLabel) + " [" + Format.Label(UnitCatalog.GrainH2O) + "]";
        var back = BatchVariations.Parse(head + "\n52.5\n", m);
        Assert.True(back.Ok, string.Join("; ", back.Problems.Select(p => p.Text)));
        Assert.Equal(Fields.CaseVolume, back.Columns[0].Field);
        Assert.Equal(52.5, UnitCatalog.GrainH2O.FromBase(back.Rows[0].Values[0].Base), 9);
        foreach (var (spelling, unit) in new[]
        {
            ("F", UnitCatalog.Fahrenheit), ("°F", UnitCatalog.Fahrenheit), ("C", UnitCatalog.Celsius), ("°C", UnitCatalog.Celsius),
            ("cc", UnitCatalog.CubicCentimetre), ("ml", UnitCatalog.CubicCentimetre), ("mL", UnitCatalog.CubicCentimetre),
            ("cm³", UnitCatalog.CubicCentimetre), ("gr H2O", UnitCatalog.GrainH2O), ("grain H2O", UnitCatalog.GrainH2O),
            ("fps", UnitCatalog.FootPerSecond), ("grains", UnitCatalog.Grain), ("gr", UnitCatalog.Grain), ("psi", UnitCatalog.Psi),
        })
            Assert.Same(unit, BatchInputs.FindUnit(spelling));
        Assert.Equal(70.0, UnitCatalog.Fahrenheit.FromBase(BatchVariations.Parse("temp [F]\n70\n", m).Rows[0].Values[0].Base), 9);
        Assert.Contains(BatchVariations.Parse("barrel [F]\n24\n", m).Problems, p => p.Error == CsvError.BadUnit);
        Assert.Null(BatchInputs.FindUnit("furlongs"));
    }

    [Fact]
    public void A_wrong_variation_csv_names_the_line_the_column_and_what_is_wrong()
    {
        var m = UnitSet.Metric;
        var v = BatchVariations.Parse("charge [gr],wind,charge,barrel [gr]\n1,2,3,4\n", m);
        Assert.Contains(v.Problems, p => p.Error == CsvError.UnknownColumn && p.Line == 1 && p.Column == 2 && p.Word == "wind");
        Assert.Contains(v.Problems, p => p.Error == CsvError.SameColumn && p.Column == 3);
        Assert.Contains(v.Problems, p => p.Error == CsvError.BadUnit && p.Column == 4 && p.Word == "gr");
        var bad = BatchVariations.Parse("charge [gr]\n41.5\nforty\n1e999\n1,2\n", m);
        Assert.Contains(bad.Problems, p => p.Error == CsvError.BadNumber && p.Line == 3 && p.Word == "forty");
        Assert.Contains(bad.Problems, p => p.Error == CsvError.BadNumber && p.Line == 4);
        Assert.Contains(bad.Problems, p => p.Error == CsvError.TooManyCells && p.Line == 5);
        Assert.Contains(BatchVariations.Parse("name\nx\n", m).Problems, p => p.Error == CsvError.NoColumns);
        Assert.Contains(BatchVariations.Parse("name,charge [gr]\n\"open,1\n", m).Problems, p => p.Error == CsvError.OpenQuote);
        var text = bad.Problems.First(p => p.Line == 3).Text;
        Assert.Contains("3", text);
        Assert.Contains("forty", text);
        Assert.DoesNotContain("Batch.", text);
        // too many rows: it says so, and nothing runs until the file is fixed
        var many = new StringBuilder("charge [gr]\n");
        for (int i = 0; i <= BatchVariations.MaxRows; i++) many.Append("40\n");
        var big = BatchVariations.Parse(many.ToString(), m);
        Assert.Contains(big.Problems, p => p.Error == CsvError.TooManyRows);
        Assert.Empty(big.Rows);
        Assert.False(big.Ok);
    }

    // ── formulas ─────────────────────────────────────────────────────────────────────────────────────────────────

    static double Eval(string expr, params (string, double)[] values)
    {
        var f = BatchFormula.Parse(expr, BatchTable.Names, out var problem);
        Assert.True(f != null, problem?.Text);
        return f!.Evaluate(values.ToDictionary(v => v.Item1, v => v.Item2));
    }

    [Fact]
    public void Formulas_follow_the_usual_rules_of_arithmetic()
    {
        Assert.Equal(7, Eval("1 + 2 * 3"));
        Assert.Equal(9, Eval("(1 + 2) * 3"));
        Assert.Equal(512, Eval("2 ^ 3 ^ 2"));   // right to left
        Assert.Equal(-4, Eval("-2 ^ 2"));        // the power first
        Assert.Equal(1, Eval("10 - 4 - 5"));
        Assert.Equal(2.5, Eval("10 / 2 / 2"));
        Assert.Equal(1500, Eval("1.5e3"));
        Assert.Equal(6, Eval("2 × 3"));
        Assert.Equal(-1, Eval("2 − 3"));
        Assert.Equal(4, Eval("8 ÷ 2"));
        Assert.Equal(3, Eval("abs(-3)"));
        Assert.Equal(3, Eval("sqrt(9)"));
        Assert.Equal(1, Eval("min(4, 1, 3)"));
        Assert.Equal(4, Eval("max(4, 1, 3)"));
        Assert.Equal(2.35, Eval("round(2.345, 2)"), 12);
        Assert.Equal(2, Eval("floor(2.7)"));
        Assert.Equal(3, Eval("ceil(2.1)"));
        Assert.Equal(1, Eval("ln(exp(1))"), 12);
        Assert.Equal(3, Eval("log10(1000)"), 12);
        Assert.Equal(2900.0 / 41.5, Eval("Velocity / CHARGE", ("velocity", 2900), ("charge", 41.5)));
        Assert.True(double.IsNaN(Eval("1 / 0")));
        Assert.True(double.IsNaN(Eval("sqrt(-1)")));
        Assert.True(double.IsNaN(Eval("burnout * 2")));   // a value that is not there
        Assert.True(double.IsNaN(Eval("10 ^ 400")));
    }

    [Fact]
    public void A_formula_is_only_arithmetic_and_a_wrong_one_says_where()
    {
        FormulaProblem Wrong(string expr)
        {
            Assert.Null(BatchFormula.Parse(expr, BatchTable.Names, out var p));
            return p!;
        }
        Assert.Equal(FormulaError.UnknownName, Wrong("velocity / wind").Error);
        Assert.Equal(FormulaError.UnknownFunction, Wrong("system(1)").Error);
        Assert.Equal(FormulaError.BadCharacter, Wrong("File.Delete(1)").Error);   // no members, no calls of anything else
        Assert.Equal(FormulaError.BadCharacter, Wrong("velocity; charge").Error);
        Assert.Equal(FormulaError.BadCharacter, Wrong("\"text\"").Error);
        Assert.Equal(FormulaError.ArgumentCount, Wrong("sqrt(1, 2)").Error);
        Assert.Equal(FormulaError.Expected, Wrong("(1 + 2").Error);
        Assert.Equal(FormulaError.Expected, Wrong("sqrt").Error);
        Assert.Equal(FormulaError.Unexpected, Wrong("1 2").Error);
        Assert.Equal(FormulaError.Unexpected, Wrong("1 +").Error);
        Assert.Equal(FormulaError.BadNumber, Wrong("1.2.3").Error);
        Assert.Equal(FormulaError.Empty, Wrong("  ").Error);
        Assert.Equal(FormulaError.TooLong, Wrong(new string('1', BatchFormula.MaxLength + 1)).Error);
        Assert.Equal(FormulaError.TooDeep, Wrong(new string('(', 40) + "1" + new string(')', 40)).Error);
        Assert.Equal(FormulaError.TooManyTokens, Wrong(string.Join("+", Enumerable.Repeat("1", 150))).Error);
        var at = Wrong("velocity + wind");
        Assert.Equal(12, at.Position);
        Assert.Contains("wind", at.Text);
        // the list: names, equals, duplicates, the table's own headings, comments
        var list = BatchFormula.ParseList("# a comment\nper_grain = velocity / charge\n\nper_grain = 1\nvelocity = 2\nnothing\n = 3\nok = 1 +", BatchTable.Names,
            out var problems, BatchCli.ReservedHeadings());
        Assert.Single(list);
        Assert.Equal(("per_grain", "velocity / charge"), (list[0].Name, list[0].Expression));
        Assert.Equal(["charge", "velocity"], list[0].Uses.Order());
        Assert.Equal([(FormulaError.SameName, 4), (FormulaError.SameName, 5), (FormulaError.NoEquals, 6), (FormulaError.NoName, 7), (FormulaError.Unexpected, 8)],
            problems.Select(p => (p.Error, p.Line)));
        var tooMany = string.Join("\n", Enumerable.Range(0, BatchFormula.MaxFormulas + 1).Select(i => $"f{i} = {i}"));
        BatchFormula.ParseList(tooMany, BatchTable.Names, out var over);
        Assert.Contains(over, p => p.Error == FormulaError.TooMany);
        Assert.Equal("per_grain = velocity / charge", BatchFormula.Text(list));
    }

    [Fact]
    public void Formula_columns_work_in_the_units_shown()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        var variations = BatchVariations.Parse($"charge [gr]\n{Gr(Kg(xml))}\n", UnitSet.Imperial);
        var formulas = Formulas("per_grain = velocity / charge\nmargin = maxpressure - pressure\nlong = barrel * 2");
        foreach (var units in new[] { UnitSet.Imperial, UnitSet.Metric })
        {
            var t = BatchTable.Run([new BatchLoad("a", xml)], variations, formulas, new Settings(), units, ct: Ct);
            var r = t.Rows[0];
            Assert.True(r.Ran);
            double v = units.Result(Quantity.Velocity).FromBase(r.Row.VelocityMs), c = Format.ChargeUnit(units).FromBase(r.Row.ChargeKg);
            Assert.Equal(v / c, r.Formulas[0]);
            var doc = new LoadDocument(new XDocument(xml));
            double max = BatchTable.Shown(Fields.MaxPressure, LoadEdit.GetBase(doc, Fields.MaxPressure), units);
            Assert.Equal(max - units.Result(Quantity.Pressure).FromBase(r.Row.PressureBar), r.Formulas[1]);
            Assert.Equal(BatchTable.Shown(Fields.BarrelLength, LoadEdit.GetBase(doc, Fields.BarrelLength), units) * 2, r.Formulas[2]);
        }
    }

    // ── the CSV export ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_csv_has_its_documented_columns_and_numbers_that_read_back_exactly()
    {
        var xml = Xml(GmpLoads.Examples[1]);
        double kg = Kg(xml);
        var variations = BatchVariations.Parse($"name,charge [gr],seating [in]\n=cmd,{Gr(kg * 0.98)},0.25\n\"b,c\",{Gr(kg)},\n", UnitSet.Metric);
        var t = BatchTable.Run([new BatchLoad("@load", xml)], variations, Formulas("ratio = velocity / pressure"), new Settings(), UnitSet.Metric, ct: Ct);
        string csv = BatchCsv.Write(t);
        var lines = csv.Split("\r\n");
        Assert.Equal(t.Rows.Count + 3, lines.Length);   // note, headings, rows, then the last line end
        Assert.Equal("", lines[^1]);
        Assert.Equal(BatchCsv.Cell(Loc.T("Batch.CsvNote")), lines[0]);
        var heads = BatchCsv.Headings(t);
        Assert.Equal(BatchCsv.FixedColumns + 2 + 1, heads.Count);
        Assert.Equal([Loc.T("Batch.Col.Load"), Loc.T("Batch.Col.Variation"), Loc.T("Batch.Col.Outcome")], heads.Take(3));
        Assert.Equal([Loc.T("Batch.Col.Model"), Loc.T("Batch.Col.Limit")], heads.Skip(3).Take(2));
        Assert.StartsWith(Loc.T("Batch.Col.Charge") + " [", heads[5]);
        Assert.StartsWith(Loc.T("Batch.Col.Velocity") + " [m/s]", heads[6]);
        Assert.StartsWith(Loc.T("Batch.Col.Burnout") + " [", heads[13]);
        Assert.StartsWith(Fields.Charge.FullLabel + " [", heads[14]);
        Assert.StartsWith(Fields.SeatingDepth.FullLabel + " [", heads[15]);
        Assert.Equal("ratio", heads[16]);
        // text cells a spreadsheet would run are made inert; a comma is quoted
        Assert.StartsWith("'@load,'=cmd,", lines[2]);
        Assert.StartsWith("'@load,\"b,c\",", lines[3]);
        // the numbers, invariant, in the units shown, to the decimals the screen shows
        var r = t.Rows[0];
        var cells = lines[2].Split(',');
        Assert.Equal(heads.Count, cells.Length);
        Assert.Equal(Loc.T("W79Model.GordonsModel"), cells[3]);
        Assert.Equal(Status.TextOf(r.Row.PressureBar, r.LimitBar), cells[4]);
        var expected = BatchTable.ResultValues(r.Row, r.EnergyJ, UnitSet.Metric).Select(p => p.Value).ToList();
        int[] decimals = [2, 1, 0, 0, 1, 1, 4, 4, -1];
        for (int i = 0; i < 9; i++)
        {
            if (!double.IsFinite(expected[i])) { Assert.Equal("", cells[5 + i]); continue; }
            double read = double.Parse(cells[5 + i], NumberStyles.Float, CultureInfo.InvariantCulture);
            if (decimals[i] >= 0) Assert.True(Math.Abs(read - expected[i]) <= 0.5 * Math.Pow(10, -decimals[i]) + 1e-9, $"{i}: {cells[5 + i]} for {expected[i]}");
        }
        Assert.Equal(Format.MuzzleVelocity(r.Row.VelocityMs, UnitSet.Metric).Replace(",", ""), cells[6]);
        Assert.DoesNotContain("e", cells[5], StringComparison.OrdinalIgnoreCase);
        Assert.Equal(r.Formulas[0], double.Parse(cells[16], NumberStyles.Float, CultureInfo.InvariantCulture), 4);
        Assert.DoesNotContain(";", lines[2]);
    }

    [Fact]
    public void The_numbers_stay_invariant_in_every_language()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        var t = BatchTable.Run([new BatchLoad("a", xml)], BatchVariations.None, [], new Settings(), UnitSet.Metric, ct: Ct);
        string before = BatchCsv.Write(t).Split("\r\n")[2];
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal(before.Split(',').Skip(3), BatchCsv.Write(t).Split("\r\n")[2].Split(',').Skip(3));
        }
        finally { CultureInfo.CurrentCulture = culture; }
        Assert.Matches("^[0-9.-]+$", before.Split(',')[6]);
    }

    // ── the command line ─────────────────────────────────────────────────────────────────────────────────────────

    sealed record CliRun(int Code, string Error, string Output);

    static CliRun Cli(SideStore? store, params string[] args)
    {
        var error = new StringWriter();
        var output = new StringWriter();
        int code = BatchCli.Run(args, error, output, new Settings(), store ?? new SideStore(TestHome.NewFolder("batch-cli-store")), new Prefs { Imperial = false }, Ct);
        return new CliRun(code, error.ToString(), output.ToString());
    }

    [Fact]
    public void The_command_line_runs_a_load_with_variations_and_writes_csv_with_a_bom()
    {
        string dir = TestHome.NewFolder("batch-cli");
        string load = CopyOf(GmpLoads.Examples[0], dir);
        var xml = XDocument.Load(load);
        string vary = Path.Combine(dir, "vary.csv");
        File.WriteAllText(vary, $"name,charge [gr]\nlow,{Gr(Kg(xml) * 0.97)}\nown,\n");
        string outPath = Path.Combine(dir, "results.csv");
        var run = Cli(null, "--run", load, "--vary", vary, "--out", outPath, "--formula", "per_grain = velocity / charge", "--units", "metric");
        Assert.True(run.Code == BatchCli.Exit.AllRan, run.Error);
        var bytes = File.ReadAllBytes(outPath);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        string text = Encoding.UTF8.GetString(bytes[3..]);
        // the same as the app's table, which is GMP's numbers
        var expected = BatchTable.Run([new BatchLoad(Path.GetFileNameWithoutExtension(load), xml)],
            BatchVariations.Parse(File.ReadAllText(vary), UnitSet.Metric), Formulas("per_grain = velocity / charge"), new Settings(), UnitSet.Metric, ct: Ct);
        Assert.Equal(BatchCsv.Write(expected), text);
        Assert.Equal(Interior.Run(xml, new Settings()).MuzzleVelocity.ToString("F1", CultureInfo.InvariantCulture), text.Split("\r\n")[3].Split(',')[6]);
        Assert.Contains(Loc.F("Batch.Cli.Written", Path.GetFullPath(outPath)), run.Error);
        Assert.Equal("", run.Output);
        // the load file is not changed
        Assert.Equal(File.ReadAllBytes(GmpLoads.Path_(GmpLoads.Examples[0])), File.ReadAllBytes(load));
    }

    [Fact]
    public void The_command_line_runs_a_folder_and_writes_to_standard_output_without_a_bom()
    {
        string dir = TestHome.NewFolder("batch-cli-folder");
        string loads = Path.Combine(dir, "loads");
        Directory.CreateDirectory(loads);
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[1]), Path.Combine(loads, "b.grtload"));
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), Path.Combine(loads, "a.grtload"));
        File.WriteAllText(Path.Combine(loads, "notes.txt"), "not a load");
        var run = Cli(null, "--run", loads, "--out", "-");
        Assert.True(run.Code == BatchCli.Exit.AllRan, run.Error);
        var lines = run.Output.Split("\r\n");
        Assert.NotEqual('﻿', run.Output[0]);
        Assert.Equal(5, lines.Length);
        Assert.StartsWith("a,", lines[2]);
        Assert.StartsWith("b,", lines[3]);
        // a load in the folder that does not read is a row of its own, and the code says some did not run
        File.WriteAllText(Path.Combine(loads, "c.grtload"), "<broken");
        var some = Cli(null, "--run", loads, "--out", "-");
        Assert.Equal(BatchCli.Exit.SomeDidNotRun, some.Code);
        Assert.StartsWith("c,,", some.Output.Split("\r\n")[4]);
        Assert.Contains("c.grtload", some.Error);
    }

    [Fact]
    public void The_command_line_exit_codes_say_what_went_wrong()
    {
        string dir = TestHome.NewFolder("batch-cli-codes");
        string load = CopyOf(GmpLoads.Examples[0], dir);
        string outPath = Path.Combine(dir, "out.csv");
        // 0: help
        var help = Cli(null, "--run", "--help");
        Assert.Equal(BatchCli.Exit.AllRan, help.Code);
        Assert.Contains("--vary", help.Error);
        // (7): the help alone, as the unknown-option message tells users to type it
        foreach (var alone in new[] { "--help", "-h" })
        {
            var bare = Cli(null, alone);
            Assert.Equal(BatchCli.Exit.AllRan, bare.Code);
            Assert.Contains("--vary", bare.Error);
        }
        // 2: the command line
        Assert.Equal(BatchCli.Exit.Usage, Cli(null, "--run", load).Code);   // no --out
        Assert.Equal(BatchCli.Exit.Usage, Cli(null, "--run", load, "--out", outPath, "--wat").Code);
        Assert.Equal(BatchCli.Exit.Usage, Cli(null, "--run", load, "--out", outPath, "--units", "furlongs").Code);
        Assert.Equal(BatchCli.Exit.Usage, Cli(null, "--run", load, "--out").Code);
        Assert.Equal(BatchCli.Exit.Usage, Cli(null, "--run", load, "--out", load).Code);   // never over a load
        Assert.Equal(BatchCli.Exit.Usage, Cli(null, "--run", load, "--out", dir).Code);
        var wrong = Cli(null, "--run", load, "--out", outPath, "--wat");
        Assert.Contains("--wat", wrong.Error);
        Assert.Contains(Loc.T("Batch.Cli.SeeHelp"), wrong.Error);
        // 3: an input
        Assert.Equal(BatchCli.Exit.Input, Cli(null, "--run", Path.Combine(dir, "missing.grtload"), "--out", outPath).Code);
        Assert.Equal(BatchCli.Exit.Input, Cli(null, "--run", load, "--out", outPath, "--vary", Path.Combine(dir, "missing.csv")).Code);
        File.WriteAllText(Path.Combine(dir, "bad.csv"), "wind\n3\n");
        var badVary = Cli(null, "--run", load, "--out", outPath, "--vary", Path.Combine(dir, "bad.csv"));
        Assert.Equal(BatchCli.Exit.Input, badVary.Code);
        Assert.Contains("wind", badVary.Error);
        Assert.Equal(BatchCli.Exit.Input, Cli(null, "--run", load, "--out", outPath, "--formula", "x = velocity / wind").Code);
        Assert.Equal(BatchCli.Exit.Input, Cli(null, "--run", load, "--out", outPath, "--recipe", "nothing").Code);
        string broken = Path.Combine(dir, "broken.grtload");
        File.WriteAllText(broken, "<nope");
        Assert.Equal(BatchCli.Exit.Input, Cli(null, "--run", broken, "--out", outPath).Code);
        string empty = Path.Combine(dir, "empty");
        Directory.CreateDirectory(empty);
        Assert.Equal(BatchCli.Exit.Input, Cli(null, "--run", empty, "--out", outPath).Code);
        Assert.False(File.Exists(outPath));   // nothing was written for any of them
        // 4: the output
        var cantWrite = Cli(null, "--run", load, "--out", Path.Combine(dir, "no such folder", "out.csv"));
        Assert.Equal(BatchCli.Exit.Output, cantWrite.Code);
        // 1: some did not run
        File.WriteAllText(Path.Combine(dir, "zero.csv"), "barrel [in]\n0\n24\n");
        Assert.Equal(BatchCli.Exit.SomeDidNotRun, Cli(null, "--run", load, "--out", outPath, "--vary", Path.Combine(dir, "zero.csv")).Code);
        Assert.True(File.Exists(outPath));
        // 6: stopped
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var stopped = BatchCli.Run(["--run", load, "--out", Path.Combine(dir, "stopped.csv")], new StringWriter(), new StringWriter(), new Settings(),
            new SideStore(TestHome.NewFolder("batch-cli-stop")), new Prefs(), cts.Token);
        Assert.Equal(BatchCli.Exit.Stopped, stopped);
        Assert.False(File.Exists(Path.Combine(dir, "stopped.csv")));
        Assert.True(BatchCli.Wanted(["--run", "x"]));
        Assert.False(BatchCli.Wanted(["--self-test"]));
    }

    [Fact]
    public void The_command_line_runs_a_saved_recipe()
    {
        string dir = TestHome.NewFolder("batch-cli-recipe");
        string load = CopyOf(GmpLoads.Examples[2], dir);
        var store = new SideStore(TestHome.NewFolder("batch-cli-recipe-store"));
        var book = BatchRecipes.Open(store);
        Assert.True(book.Change(f => BatchRecipes.Put(f, "Seating sweep", "seating [mm]\n3\n4\n5\n", "fps_per_mm = velocity / seating")));
        var run = Cli(store, "--run", load, "--recipe", "seating SWEEP", "--out", "-");
        Assert.True(run.Code == BatchCli.Exit.AllRan, run.Error);
        var lines = run.Output.Split("\r\n");
        Assert.Equal(6, lines.Length);
        Assert.EndsWith(",fps_per_mm", lines[1]);
        // a damaged recipes file is not used and is not written over
        File.WriteAllText(store.PathOf(BatchRecipes.Name), "{ not json");
        var damaged = Cli(store, "--run", load, "--recipe", "Seating sweep", "--out", "-");
        Assert.Equal(BatchCli.Exit.Input, damaged.Code);
    }

    // ── recipes ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Recipes_are_kept_by_name_without_case_and_capped()
    {
        var f = new BatchRecipesFile();
        Assert.True(BatchRecipes.Put(f, "  Charge  ladder\u0007 ", "charge [gr]\n40\n", "a = 1"));
        Assert.Equal("Charge  ladder", f.Recipes[0].Name);
        Assert.True(BatchRecipes.Put(f, "charge  LADDER", "charge [gr]\n41\n", ""));
        Assert.Single(f.Recipes);
        Assert.Equal("charge  LADDER", f.Recipes[0].Name);
        Assert.Equal("charge [gr]\n41\n", BatchRecipes.Find(f, "Charge  Ladder")!.Variations);
        Assert.False(BatchRecipes.Put(f, "   ", "", ""));
        for (int i = 0; f.Recipes.Count < BatchRecipes.MaxRecipes; i++) Assert.True(BatchRecipes.Put(f, "r" + i, "", ""));
        Assert.False(BatchRecipes.Put(f, "one more", "", ""));
        Assert.True(BatchRecipes.Put(f, "r0", "x", ""));   // replacing one is fine when full
        Assert.True(BatchRecipes.Delete(f, "R0"));
        Assert.False(BatchRecipes.Delete(f, "R0"));
        Assert.Equal(new string('n', BatchRecipes.MaxName), BatchRecipes.CleanName(new string('n', 300)));
        // the side file is one of Ogive's backed-up files and has a name in every language
        Assert.Matches("^[a-z0-9][a-z0-9-]{0,63}\\.json$", BatchRecipes.Name + ".json");
        Assert.True(Loc.Has("Store.Kind." + BatchRecipes.Name));
    }

    // ── the sheet ────────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet : IDisposable
    {
        public readonly BatchViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("batch-sheet"));
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Load;
        public Sheet(LoadSession? load, UnitSet? units = null)
        {
            Load = load;
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.RunWork = work => Task.FromResult(work());
            Vm.Open(units ?? UnitSet.Metric);
        }
        public void Dispose() => Load?.Dispose();
    }

    static LoadSession OpenCopy(string example = "") =>
        LoadSession.Open(CopyOf(example.Length > 0 ? example : GmpLoads.Examples[0], TestHome.NewFolder("batch-load")));

    [Fact]
    public async Task The_sheet_runs_the_open_load_shows_the_table_and_exports_it()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        Assert.True(vm.CanRun);
        Assert.False(vm.HasTable);
        Assert.Equal(Loc.T("Batch.NoVariations"), vm.VariationsNote);
        vm.VariationsText = "name,seating [mm]\nshort,3\nlong,5\n";
        Assert.False(vm.VariationsBad);
        vm.FormulasText = "per_mm = velocity / seating";
        Assert.False(vm.FormulasBad);
        await vm.Run();
        Assert.True(vm.HasTable);
        Assert.Equal(2, vm.Lines.Count);
        Assert.Equal(BatchCsv.FixedColumns + 2, vm.Headings.Count);
        Assert.All(vm.Lines, l => Assert.Equal(vm.Headings.Count, l.Cells.Count));
        Assert.Equal("short", vm.Lines[0].Cells[1]);
        Assert.Equal(Loc.T("Batch.Outcome.Ran"), vm.Lines[0].Cells[2]);
        Assert.Contains(vm.CountsText, sheet.Said);
        // the load is not changed
        Assert.False(sheet.Load!.Changed);
        // export: a BOM and the table's own text
        string path = Path.Combine(TestHome.NewFolder("batch-export"), "out.csv");
        vm.PickSave = (_, name, ext) => { Assert.EndsWith(" batch.csv", name); Assert.Equal("csv", ext); return Task.FromResult<string?>(path); };
        await vm.ExportCsv();
        await vm.Writing;
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.Equal(vm.Csv(), Encoding.UTF8.GetString(bytes[3..]));
        // a wrong box stops the run and says why
        vm.VariationsText = "wind\n1\n";
        Assert.True(vm.VariationsBad);
        Assert.Contains("wind", vm.VariationsNote);
        await vm.Run();
        Assert.Equal(Loc.T("Batch.FixVariations"), vm.RunNote);
        vm.VariationsText = "";
        vm.FormulasText = "x = 1 +";
        Assert.True(vm.FormulasBad);
        await vm.Run();
        Assert.Equal(Loc.T("Batch.FixFormulas"), vm.RunNote);
        // the units changed: the table is put away
        vm.FormulasText = "";
        await vm.Run();
        Assert.True(vm.HasTable);
        vm.SetUnits(UnitSet.Imperial);
        Assert.False(vm.HasTable);
        Assert.Equal(Loc.T("Batch.UnitsChanged"), vm.RunNote);
    }

    [Fact]
    public async Task A_result_after_the_sheet_closed_or_the_load_changed_is_dropped()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        var go = new TaskCompletionSource<BatchTable>();
        Func<BatchTable>? work = null;
        vm.RunWork = w => { work = w; return go.Task; };
        var run = vm.Run();
        Assert.True(vm.Running);
        Assert.False(vm.CanRun);
        vm.Close();
        Assert.False(vm.IsOpen);
        go.SetResult(BatchTable.Run([new BatchLoad("x", sheet.Load!.Doc.Snapshot())], BatchVariations.None, [], new Settings(), UnitSet.Metric, ct: Ct));
        await run;
        Assert.Null(vm.Table);
        Assert.Empty(vm.Lines);
        Assert.Empty(sheet.Said);
        vm.Open(UnitSet.Metric);
        Assert.False(vm.HasTable);
        Assert.False(vm.Running);
        Assert.True(vm.CanRun);

        // the load changed while it ran
        go = new TaskCompletionSource<BatchTable>();
        run = vm.Run();
        var late = BatchTable.Run([new BatchLoad("x", sheet.Load!.Doc.Snapshot())], BatchVariations.None, [], new Settings(), UnitSet.Metric, ct: Ct);
        LoadEdit.SetBase(sheet.Load!.Doc, Fields.Charge, Kg(sheet.Load.Doc.Snapshot()) * 0.98);
        go.SetResult(late);
        await run;
        Assert.False(vm.HasTable);
        Assert.Equal(Loc.T("Batch.Changed"), vm.RunNote);

        // cancelled
        go = new TaskCompletionSource<BatchTable>();
        run = vm.Run();
        vm.Cancel();
        go.SetResult(late);
        await run;
        Assert.False(vm.HasTable);
        Assert.Equal(Loc.T("Batch.Cancelled"), vm.RunNote);
        Assert.True(vm.CanRun);
        Assert.NotNull(work);
    }

    [Fact]
    public async Task The_sheet_saves_loads_and_deletes_recipes()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        vm.VariationsText = "charge [gr]\n40\n41\n";
        vm.FormulasText = "per_grain = velocity / charge";
        vm.SaveRecipe();
        Assert.Equal(Loc.T("Batch.NeedName"), vm.RunNote);
        vm.RecipeName = "Ladder";
        vm.SaveRecipe();
        Assert.Equal(["Ladder"], vm.RecipeNames);
        Assert.Equal("Ladder", vm.RecipePick);
        var kept = sheet.Store.Read(BatchRecipes.Kind).Data.Recipes.Single();
        Assert.Equal(("Ladder", "charge [gr]\n40\n41\n", "per_grain = velocity / charge"), (kept.Name, kept.Variations, kept.Formulas));
        vm.VariationsText = vm.FormulasText = "";
        vm.RecipePick = null;
        vm.RecipePick = "Ladder";
        Assert.Equal("charge [gr]\n40\n41\n", vm.VariationsText);
        Assert.Equal("per_grain = velocity / charge", vm.FormulasText);
        vm.Ask = (_, _, _, _) => Task.FromResult(true);   // Delete asks first
        await vm.DeleteRecipe();
        Assert.Empty(vm.RecipeNames);
        Assert.Empty(sheet.Store.Read(BatchRecipes.Kind).Data.Recipes);
        // a recipes file that does not read: the sheet says so and writes nothing over it
        var store = new SideStore(TestHome.NewFolder("batch-sheet-damaged"));
        File.WriteAllText(store.PathOf(BatchRecipes.Name), "\0\0\0");
        var other = new BatchViewModel { Store = () => store, CurrentLoad = () => sheet.Load, SayProblem = (_, _) => { } };
        other.Open(UnitSet.Metric);
        Assert.True(other.HasFileNote);
        other.Close();
    }

    // ── strings ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_problem_and_outcome_has_its_text_in_every_language()
    {
        var keys = Enum.GetNames<FormulaError>().Select(e => "Batch.Formula." + e)
            .Concat(Enum.GetNames<CsvError>().Select(e => "Batch.Csv." + e))
            .Concat(["Batch.Outcome.Ran", "Batch.Outcome.RanOverfull", "Batch.Outcome.OutOfRange", "Batch.Outcome.Refused", "Batch.Outcome.Unreadable",
                "Batch.Cli.NeedsValue", "Batch.Cli.BadUnits", "Batch.Cli.BadModel", "Batch.Cli.Unknown", "Batch.Cli.NeedsOut", "Store.Kind.batch-recipes",
                "Guide.batch.Title", "Guide.batch.Body", "Guide.cli.Title", "Guide.cli.Body"]).ToList();
        var english = Loc.Texts("en");
        foreach (var code in Loc.Languages.Select(l => l.Code))
        {
            var texts = Loc.Texts(code);
            foreach (var key in keys)
            {
                Assert.True(texts.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v), $"{code}: {key}");
                foreach (var word in new[] { "safe", "best", "recommended", "optimal", "CUP" })
                    Assert.False(code == "en" && v.Contains(word, StringComparison.OrdinalIgnoreCase) && !english[key].Contains("CUP"), $"{key}: {word}");
            }
        }
        Assert.Contains(HelpPages.All, p => p.Id == "batch");
        Assert.Contains(HelpPages.All, p => p.Id == "cli");
        Assert.Equal(HelpPages.Safety, HelpPages.All[^1].Id);
    }
}
