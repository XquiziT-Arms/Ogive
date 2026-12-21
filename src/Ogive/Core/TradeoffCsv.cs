using System.Globalization;
using System.Text;
using Grt.Core;

namespace Ogive.Core;

/// <summary>A trade-off run as a .csv, one row per line and charge, written as the powder finder's
/// table is (<see cref="FinderCsv"/>): the system's list separator and decimal sign, no thousands separators, a text cell a
/// spreadsheet would run as a formula made text, "-0" written as "0", and first lines that say what it is (model estimates,
/// not load data) with the not-a-load line. Pressure in GMP's result units, never CUP. A run without numbers has empty
/// number cells and says why.</summary>
public static class TradeoffCsv
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Csv(TradeRun run, UnitSet units, string loadTitle, string ceilingSource, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        char sep = culture.TextInfo.ListSeparator == ";" ? ';' : ',';
        var numbers = (NumberFormatInfo)Inv.NumberFormat.Clone();
        if (culture.NumberFormat.NumberDecimalSeparator == ",") numbers.NumberDecimalSeparator = ",";
        var cu = Format.ChargeUnit(units);
        var vu = units.Result(Quantity.Velocity);
        var pu = units.Result(Quantity.Pressure);
        var lu = units.Result(Quantity.Length);
        string Cell(string text) => text.IndexOfAny([sep, '"', '\n', '\r']) < 0 ? text : "\"" + text.Replace("\"", "\"\"") + "\"";
        string Text(string text) => Cell(LadderExport.Safe(text));
        string Num(double v, int decimals) => double.IsFinite(v) ? (Math.Round(v, decimals) + 0.0).ToString("0." + new string('#', decimals), numbers) : "";

        var sb = new StringBuilder();
        string ceiling = run.CeilingBar > 0 ? $"{Num(pu.FromBase(run.CeilingBar), FinderCsv.PressureDecimals)} {Format.Label(pu)}" : "";
        sb.Append(Text(run.CeilingBar > 0
            ? Loc.F("Explorer.Trade.CsvHeader", loadTitle, ceiling, ceilingSource)
            : Loc.F("Explorer.Trade.CsvHeaderNoCeiling", loadTitle))).Append('\n');
        sb.Append(Text(Loc.T("Explorer.Trade.NotALoad"))).Append('\n');
        string[] head =
        [
            Loc.T("Explorer.Col.Powder"), Loc.T("Explorer.Col.Maker"),
            $"{Loc.T("Explorer.Col.Charge")} ({Format.Label(cu)})",
            $"{Loc.T("Explorer.Col.Velocity")} ({Format.Label(vu)})",
            $"{Loc.T("Explorer.Col.Pressure")} ({Format.Label(pu)})",
            $"{Loc.T("Explorer.Col.Fill")} (%)",
            $"{Loc.T("Explorer.Col.Burnout")} ({Format.Label(lu)})",
            $"{Loc.T("Explorer.Trade.Axis.BarrelTime")} (ms)",
            Loc.T("Explorer.Trade.Col.Past"),
            Loc.T("Explorer.Col.Result"),
        ];
        sb.AppendJoin(sep, head.Select(Text)).Append('\n');
        for (int i = 0; i < run.Lines.Count; i++)
        {
            var line = run.Lines[i];
            foreach (var r in run.Rows[i])
            {
                bool ran = r.Ran;
                string[] cells =
                [
                    LadderExport.Safe(line.Text), LadderExport.Safe(line.Maker),
                    Num(cu.FromBase(r.ChargeKg), FinderCsv.ChargeDecimals(cu)),
                    ran ? Num(vu.FromBase(r.VelocityMs), FinderCsv.VelocityDecimals) : "",
                    ran ? Num(pu.FromBase(r.PressureBar), FinderCsv.PressureDecimals) : "",
                    ran ? Num(r.LoadRatio * 100, FinderCsv.FillDecimals) : "",
                    ran && r.BurnoutInBarrel ? Num(lu.FromBase(r.BurnoutM), FinderCsv.BurnoutDecimals(lu)) : "",
                    ran && double.IsFinite(r.LeadTimeMs) ? Num(r.LeadTimeMs, Tradeoff.BarrelTimeDecimals) : "",
                    Tradeoff.IsPast(r, run.CeilingBar) ? LadderExport.Safe(Loc.T("Explorer.Trade.PastYes")) : "",
                    LadderExport.Safe(Note(r)),
                ];
                sb.AppendJoin(sep, cells.Select(Cell)).Append('\n');
            }
        }
        return Format.FileText(sb.ToString());   // No soft hyphens or word joiners in a file
    }

    /// <summary>A run's plain word: why there is no number, or what GMP flags about it.</summary>
    public static string Note(BatchRow r)
    {
        if (r.Outcome == BatchOutcome.Refused) return Loc.T("Explorer.Trade.Refused");
        if (r.Outcome == BatchOutcome.OutOfRange) return Loc.T("Explorer.Trade.OutOfRange");
        var parts = new List<string>();
        if (!r.BurnoutInBarrel) parts.Add(Loc.T("Explorer.StillBurning"));
        if (!double.IsFinite(r.LeadTimeMs)) parts.Add(Loc.T("Explorer.Trade.NoLeadTime"));
        if (r.ChargeTooHigh) parts.Add(Loc.T("Explorer.Trade.TooMuch"));
        return string.Join(" ", parts);
    }
}
