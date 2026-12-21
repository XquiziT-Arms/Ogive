using System.Globalization;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;

namespace Ogive.Tests;

/// <summary>(a title a spreadsheet would run as a formula) and N10 (the CSV's culture).</summary>
[Collection("Language")]   // one test writes in German: it must not run beside the others
public sealed class LadderCsvTests
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    internal static LadderSweep Sweep()
    {
        var xml = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])).Snapshot();
        double own = LadderSweep.OwnValue(xml, LadderAxis.BarrelLength);
        return LadderSweep.Run(LadderAxis.BarrelLength, xml, new Settings(), own - 0.05, own + 0.05, 3, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("=HYPERLINK(\"http://example.invalid\",\"open me\")")]
    [InlineData("@SUM(A1:A9)")]
    [InlineData("+1+1")]
    [InlineData("-2+3")]
    [InlineData("\tlead")]
    [InlineData("\rlead")]
    public void A_title_a_spreadsheet_would_run_is_written_as_text(string title)
    {
        var sweep = Sweep();
        string csv = LadderExport.Csv(sweep, UnitSet.Metric, title, Inv), tabbed = LadderExport.Tabbed(sweep, UnitSet.Metric, title, Inv);
        // the first cell starts with ' inside its quotes (when quoted), so no spreadsheet runs it
        Assert.StartsWith("'" + title[0], csv.TrimStart('"'));
        Assert.StartsWith("'" + title[0], tabbed.TrimStart('"'));
        Assert.Equal("\"'=HYPERLINK(\"\"http://example.invalid\"\",\"\"open me\"\")",
            LadderExport.Csv(sweep, UnitSet.Metric, "=HYPERLINK(\"http://example.invalid\",\"open me\")", Inv).Split(". ")[0]);
    }

    [Fact]
    public void A_plain_title_and_every_number_are_left_as_they_are()
    {
        var sweep = Sweep();
        var lines = LadderExport.Csv(sweep, UnitSet.Metric, "Load", Inv).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("Load. ", lines[0].TrimStart('"'));
        Assert.DoesNotContain("'", string.Join("\n", lines.Skip(1)));
    }

    /// <summary>A negative number is a number: a grid down a powder temperature below zero keeps "-10" as it is.</summary>
    [Fact]
    public void A_negative_number_cell_is_not_touched()
    {
        var xml = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])).Snapshot();
        double kg = LadderSweep.OwnValue(xml, LadderAxis.Charge);
        var grid = LadderGrid.Run(xml, new Settings(), GridDown.Temperature, [kg], [-10.0, 21.0], ct: TestContext.Current.CancellationToken);
        foreach (var text in new[] { LadderExport.GridCsv(grid, UnitSet.Metric, "t", Inv), LadderExport.GridTabbed(grid, UnitSet.Metric, "t", Inv) })
        {
            var rows = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            char sep = text.Contains('\t') ? '\t' : ',';
            Assert.Equal("-10", rows[2].Split(sep)[0]);
            Assert.DoesNotContain("'", rows[2]);
        }
    }

    /// <summary>N10: the CSV's numbers follow the system's formats (its list separator and decimal sign, the fix),
    /// never the language chosen in Ogive, as GMP's CSV exports never follow its language: on an English system a
    /// German Ogive writes points and commas, while the table on screen writes the German comma.</summary>
    [Fact]
    public void The_csv_follows_the_systems_formats_not_the_chosen_language()
    {
        var sweep = Sweep();
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Loc.Use("de");
            Assert.Equal(",", Loc.Culture.NumberFormat.NumberDecimalSeparator);
            var cells = LadderExport.Csv(sweep, UnitSet.Metric, "Load").Split('\n', StringSplitOptions.RemoveEmptyEntries)[2].Split(',');
            Assert.Equal(10, cells.Length);
            Assert.Contains(".", cells[6]);
            Assert.Equal(sweep.Points[0].Sim.Result.MuzzleTime, double.Parse(cells[6], Inv), 3);

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Loc.Use("en");
            var german = LadderExport.Csv(sweep, UnitSet.Metric, "Load").Split('\n', StringSplitOptions.RemoveEmptyEntries)[2].Split(';');
            Assert.Equal(10, german.Length);
            Assert.Contains(",", german[6]);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
            Loc.Use("en");
        }
    }
}
