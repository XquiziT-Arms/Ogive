using System.Globalization;
using System.Text;
using Grt.Core;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>The powder finder's rows as a .csv, in the order shown. Written as the ladder's table and the samples are
/// (<see cref="McSamplesCsv"/>): the system's list separator and decimal sign (CultureInfo.CurrentCulture), no thousands
/// separators, a text cell a spreadsheet would run as a formula made text, "-0" written as "0", and first lines that say
/// what the table is: model estimates, not load data, with the not-a-load line. Pressure in GMP's result units, never CUP.
/// A row without numbers (refused, the model can't tell) has empty number cells and says why.</summary>
public static class FinderCsv
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public const int VelocityDecimals = 1, PressureDecimals = 0, FillDecimals = 1, PerDegreeDecimals = 2, SpreadDecimals = 1;

    /// <summary>The charge's decimals: GMP's charge search shows 0.00 gr and 0.000 g.</summary>
    public static int ChargeDecimals(UnitDef unit) => unit.Symbol == "grain" ? 2 : 3;
    public static int BurnoutDecimals(UnitDef unit) => Math.Max(0, unit.Decimals);   // as GMP's report shows it

    /// <summary>Velocity per degree in the shown units (a difference: the units' factors only, never the °F offset).</summary>
    public static double PerDegreeShown(double msPerC, UnitSet units)
    {
        var vu = units.Result(Quantity.Velocity);
        var tu = RangeDays.TemperatureUnit(units);
        double perDegree = tu.FromBase(1) - tu.FromBase(0);
        return double.IsFinite(msPerC) && perDegree > 0 ? (vu.FromBase(msPerC) - vu.FromBase(0)) / perDegree : double.NaN;
    }

    public static string OutcomeText(LimitOutcome o) => Loc.T("Explorer.Outcome." + o);

    public static string Csv(FinderRun run, IReadOnlyList<FinderRow> rows, UnitSet units, string loadTitle, string ceilingSource, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        char sep = culture.TextInfo.ListSeparator == ";" ? ';' : ',';
        var numbers = (NumberFormatInfo)Inv.NumberFormat.Clone();
        if (culture.NumberFormat.NumberDecimalSeparator == ",") numbers.NumberDecimalSeparator = ",";
        var cu = Format.ChargeUnit(units);
        var vu = units.Result(Quantity.Velocity);
        var pu = units.Result(Quantity.Pressure);
        var lu = units.Result(Quantity.Length);
        var tu = RangeDays.TemperatureUnit(units);
        string Cell(string text) => text.IndexOfAny([sep, '"', '\n', '\r']) < 0 ? text : "\"" + text.Replace("\"", "\"\"") + "\"";
        string Text(string text) => Cell(LadderExport.Safe(text));
        string Num(double v, int decimals) => double.IsFinite(v) ? (Math.Round(v, decimals) + 0.0).ToString("0." + new string('#', decimals), numbers) : "";

        var sb = new StringBuilder();
        string ceiling = run.CeilingBar > 0 ? $"{Num(pu.FromBase(run.CeilingBar), PressureDecimals)} {Format.Label(pu)}" : "";
        sb.Append(Text(Loc.F("Explorer.CsvHeader", loadTitle, ceiling, ceilingSource))).Append('\n');
        sb.Append(Text(Loc.T("Explorer.NotALoad"))).Append('\n');
        var head = new List<string>
        {
            Loc.T("Explorer.Col.Powder"), Loc.T("Explorer.Col.Maker"),
            $"{Loc.T("Explorer.Col.Charge")} ({Format.Label(cu)})",
            $"{Loc.T("Explorer.Col.Velocity")} ({Format.Label(vu)})",
            $"{Loc.T("Explorer.Col.Pressure")} ({Format.Label(pu)})",
            $"{Loc.T("Explorer.Col.Fill")} (%)",
            $"{Loc.T("Explorer.Col.Burnout")} ({Format.Label(lu)})",
            $"{Loc.T("Explorer.Col.PerDegree")} ({Format.Label(vu)}/{Format.Label(tu)})",
        };
        if (run.WithSpread) head.Add($"{Loc.T("Explorer.Col.Spread")} ({Format.Label(vu)})");
        head.Add(Loc.T("Explorer.Col.Result"));
        sb.AppendJoin(sep, head.Select(Text)).Append('\n');
        foreach (var r in rows)
        {
            bool has = r.Hit.HasCharge;
            var b = r.Hit.Row;
            var cells = new List<string>
            {
                LadderExport.Safe(r.Text), LadderExport.Safe(r.Maker),
                has ? Num(cu.FromBase(r.Hit.ChargeKg), ChargeDecimals(cu)) : "",
                has ? Num(vu.FromBase(b.VelocityMs), VelocityDecimals) : "",
                has ? Num(pu.FromBase(b.PressureBar), PressureDecimals) : "",
                has ? Num(b.LoadRatio * 100, FillDecimals) : "",
                has && b.BurnoutInBarrel ? Num(lu.FromBase(b.BurnoutM), BurnoutDecimals(lu)) : "",
                has ? Num(PerDegreeShown(r.VelocityPerDegree, units), PerDegreeDecimals) : "",
            };
            if (run.WithSpread) cells.Add(has ? Num(vu.FromBase(r.VelocitySd) - vu.FromBase(0), SpreadDecimals) : "");
            cells.Add(LadderExport.Safe(Note(r)));   // quoted once, by the join below
            sb.AppendJoin(sep, cells.Select(Cell)).Append('\n');
        }
        return Format.FileText(sb.ToString());   // No soft hyphens or word joiners in a file
    }

    /// <summary>A row's plain word on what it is: where the model reaches the ceiling, GMP's compressed-charge limit, or why there is no number.
    /// <paramref name="withTempData"/> false leaves out "No temperature data" where a Per degree column beside it already says "no data"
    /// (the table on screen); the .csv and the spoken row keep it.</summary>
    public static string Note(FinderRow r, bool withTempData = true)
    {
        var parts = new List<string> { OutcomeText(r.Hit.Outcome) };
        if (r.Hit.HasCharge && !r.Hit.Row.BurnoutInBarrel) parts.Add(Loc.T("Explorer.StillBurning"));
        if (withTempData && r.Hit.HasCharge && !double.IsFinite(r.VelocityPerDegree)) parts.Add(Loc.T("Explorer.NoTempData"));
        return string.Join(" ", parts);
    }
}
