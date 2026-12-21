using System.Globalization;
using System.Text;
using Grt.Core;

namespace Ogive.Core;

/// <summary>A Monte Carlo run's samples as a .csv, one row per sample: its number, the five inputs as
/// they were run (in the units the sheet shows them), the muzzle velocity and the peak pressure in GMP's result units
/// (never CUP), and what became of it. A refused sample or one past what the engine accepts has empty velocity and
/// pressure cells, never a number made up. Written as the ladder's table is (<see cref="LadderExport"/>): the system's
/// list separator and decimal sign, no thousands separators, a text cell a spreadsheet would run as a formula made text,
/// and a first line that says what the table is and that it is a model estimate, not load data.</summary>
public static class McSamplesCsv
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The decimals each column is written with, in its shown unit: enough that a re-read sample gives the shown
    /// numbers again (inputs four past the unit's own; velocity to 0.01, pressure to 0.1).</summary>
    public static int InputDecimals(UnitDef unit) => Math.Clamp(unit.Decimals + 4, 4, 8);
    public const int VelocityDecimals = 2, PressureDecimals = 1;

    /// <summary>The unit each input is shown and written in (as the sheet shows its SD).</summary>
    public static UnitDef InputUnit(McInput input, UnitSet units) => Format.UnitOf(MonteCarlo.Field(input), units);

    public static string OutcomeText(McOutcome o) => Loc.T("Spreads.Dist.Outcome." + o);

    public static string Csv(McResult r, UnitSet units, string loadTitle, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        char sep = culture.TextInfo.ListSeparator == ";" ? ';' : ',';
        var numbers = (NumberFormatInfo)Inv.NumberFormat.Clone();
        if (culture.NumberFormat.NumberDecimalSeparator == ",") numbers.NumberDecimalSeparator = ",";
        var vu = units.Result(Quantity.Velocity);
        var pu = units.Result(Quantity.Pressure);
        var inputUnits = McSpreads.Inputs.Select(i => InputUnit(i, units)).ToArray();
        string Cell(string text) => text.IndexOfAny([sep, '"', '\n', '\r']) < 0 ? text : "\"" + text.Replace("\"", "\"\"") + "\"";
        string Text(string text) => Cell(LadderExport.Safe(text));
        // + 0.0 turns a -0 (a value a hair under zero, rounded) into 0, so no cell reads "-0"
        string Num(double v, int decimals) => double.IsFinite(v) ? (Math.Round(v, decimals) + 0.0).ToString("0." + new string('#', decimals), numbers) : "";

        var sb = new StringBuilder();
        sb.Append(Text(Loc.F("Spreads.Dist.CsvHeader", loadTitle, r.Seed.ToString(Inv), r.Samples.ToString(Inv)))).Append('\n');
        var head = new List<string> { Loc.T("Spreads.Dist.CsvSample") };
        for (int k = 0; k < McSpreads.Inputs.Count; k++)
            head.Add($"{Loc.T("Spreads.Input." + McSpreads.Inputs[k])} ({Format.Label(inputUnits[k])})");
        head.Add(Loc.F("Ladder.MuzzleVelocityIn", Format.Label(vu)));
        head.Add(Loc.F("Ladder.PeakPressureIn", Format.Label(pu)));
        head.Add(Loc.T("Spreads.Dist.CsvOutcome"));
        sb.AppendJoin(sep, head.Select(Text)).Append('\n');
        for (int i = 0; i < r.Samples; i++)
        {
            bool ran = r.Outcome[i] == McOutcome.Ran;
            var row = new List<string> { (i + 1).ToString(Inv) };
            for (int k = 0; k < McSpreads.Inputs.Count; k++)
                row.Add(Num(inputUnits[k].FromBase(r.Inputs[k][i]), InputDecimals(inputUnits[k])));
            row.Add(ran ? Num(vu.FromBase(r.Velocity[i]), VelocityDecimals) : "");
            row.Add(ran ? Num(pu.FromBase(r.Pressure[i]), PressureDecimals) : "");
            row.Add(LadderExport.Safe(OutcomeText(r.Outcome[i])));   // quoted once, by the join below
            sb.AppendJoin(sep, row.Select(Cell)).Append('\n');
        }
        return Format.FileText(sb.ToString());   // No soft hyphens or word joiners in a file
    }
}
