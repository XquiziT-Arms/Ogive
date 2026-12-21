using System.Globalization;
using System.Text;
using Grt.Core;

namespace Ogive.Core;

/// <summary>A ladder as a table of text: a .csv for a file, tab-separated for the clipboard (pastes straight into a
/// spreadsheet). Numbers are in the units shown, without thousands separators, straight from each step's result.
/// Both are written the way the system's spreadsheet reads them: where the list separator is a semicolon (German,
/// French … Windows) the file's cells are parted by semicolons, and where the decimal sign is a comma the numbers
/// carry one; elsewhere commas part the cells and a point the decimals. The language chosen in Ogive changes the words,
/// never the numbers' form: GMP's own CSV exports do not follow its language either. The first line
/// says what the table is and that it is a simulation. A text cell (the title, a heading, a pressure verdict) that a
/// spreadsheet would take for a formula gets a leading <c>'</c> (<see cref="Safe"/>); number cells never do.</summary>
public static class LadderExport
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Title(LadderAxis axis) => Loc.T("Ladder.Title." + axis);

    /// <summary>A text cell as a spreadsheet must read it: one starting with =, +, -, @, a tab or a carriage return would
    /// run as a formula (a load received as "=HYPERLINK(…).grtload" names the table), so it gets a leading <c>'</c>,
    /// which spreadsheets read as "this is text". Quoting alone does not stop it. GMP's CSV writers have no such guard;
    /// only text goes through here, so a negative number stays a number.</summary>
    public static string Safe(string text) =>
        text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + text : text;

    public static string AxisName(LadderAxis axis) => axis switch
    {
        LadderAxis.SeatingDepth => Loc.T("Ladder.SeatingDepth"),
        LadderAxis.BarrelLength => Loc.T("Ladder.BarrelLength"),
        _ => Loc.T("Ladder.Charge"),
    };

    /// <summary>The unit a ladder's steps are shown in.</summary>
    public static UnitDef AxisUnit(LadderAxis axis, UnitSet units) =>
        axis == LadderAxis.Charge ? Format.ChargeUnit(units) : Format.UnitOf(LadderSweep.Field(axis), units);

    public static string Csv(LadderSweep sweep, UnitSet units, string title, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        return Table(sweep, units, title, culture.TextInfo.ListSeparator == ";" ? ';' : ',', culture);
    }

    public static string Tabbed(LadderSweep sweep, UnitSet units, string title, CultureInfo? culture = null) =>
        Table(sweep, units, title, '\t', culture ?? CultureInfo.CurrentCulture);

    static string Table(LadderSweep sweep, UnitSet units, string title, char sep, CultureInfo culture)
    {
        var numbers = (NumberFormatInfo)Inv.NumberFormat.Clone();
        if (culture.NumberFormat.NumberDecimalSeparator == ",") numbers.NumberDecimalSeparator = ",";
        var xu = AxisUnit(sweep.Axis, units);
        var vu = units.Result(Quantity.Velocity);
        var pu = units.Result(Quantity.Pressure);
        var eu = units.Result(Quantity.Energy);
        string Cell(string text) =>
            text.IndexOfAny([sep, '"', '\n', '\r']) < 0 ? text : "\"" + text.Replace("\"", "\"\"") + "\"";
        string Num(double v, int decimals) => double.IsFinite(v) ? Math.Round(v, decimals).ToString("0." + new string('#', decimals), numbers) : "";
        var sb = new StringBuilder();
        sb.Append(Cell(Safe(Loc.F("Ladder.CsvHeader", title, Title(sweep.Axis))))).Append('\n');
        string[] head =
        [
            $"{AxisName(sweep.Axis)} ({Format.Label(xu)})", Loc.F("Ladder.MuzzleVelocityIn", Format.Label(vu)), Loc.F("Ladder.PeakPressureIn", Format.Label(pu)),
            Loc.T("Ladder.OfPressureLimit"), Format.Plain(Loc.T("Ladder.CaseFill")), Loc.T("Ladder.PowderBurnt"), Format.Plain(Loc.T("Ladder.BarrelTimeMs")), Loc.F("Ladder.MuzzlePressureIn", Format.Label(pu)),
            Loc.F("Ladder.MuzzleEnergyIn", Format.Label(eu)), Loc.T("Canvas.Pressure"),
        ];
        // a compared ladder adds GMP's three compare values of each step: the other model's peak
        // pressure, muzzle velocity and powder burnt
        bool compared = sweep.Points.Any(p => p.Gordon != null);
        if (compared)
            head = [.. head, Loc.F("Ladder.GordonPressureIn", Format.Label(pu)), Loc.F("Ladder.GordonVelocityIn", Format.Label(vu)), Loc.T("Ladder.GordonBurnt")];
        sb.AppendJoin(sep, head.Select(h => Cell(Safe(h)))).Append('\n');
        foreach (var p in sweep.Points)
        {
            var r = p.Sim.Result;
            bool ok = p.Valid;
            string[] row =
            [
                Num(xu.FromBase(p.Value), 4),
                ok ? Num(vu.FromBase(r.MuzzleVelocity), 1) : "",
                ok ? Num(pu.FromBase(r.MaxPressure), 0) : "",
                ok && sweep.MaxAllowedBar > 0 ? Num(p.Sim.PressureRatio * 100, 1) : "",
                ok ? Num(r.LoadRatio * 100, 1) : "",
                ok ? Num(r.z * 100, 1) : "",
                ok ? Num(r.MuzzleTime, 4) : "",
                ok ? Num(pu.FromBase(r.MuzzlePressure), 0) : "",
                ok ? Num(eu.FromBase(r.MuzzleEnergy), 0) : "",
                Safe(!ok ? Loc.T("Ladder.NoResult") : p.Sim.Level switch
                {
                    PressureLevel.Over => Loc.T("Ladder.OverTheLimit"), PressureLevel.Near => Loc.T("Ladder.NearTheLimit"), PressureLevel.Ok => Loc.T("Ladder.WithinTheLimit"), _ => Loc.T("Ladder.NoLimitSet"),
                }),
            ];
            if (compared)
            {
                var g = ok ? p.Gordon?.Result : null;
                row = [.. row, g != null ? Num(pu.FromBase(g.MaxPressure), 0) : "", g != null ? Num(vu.FromBase(g.MuzzleVelocity), 1) : "", g != null ? Num(g.z * 100, 1) : ""];
            }
            sb.AppendJoin(sep, row.Select(Cell)).Append('\n');
        }
        return Format.FileText(sb.ToString());   // No soft hyphens or word joiners in a file
    }

    // ── the two-input ladder ──────────────────────────────────────────────────────────────────────

    /// <summary>The pair's title: "Charge × powder temperature", "Seating depth × barrel length" …</summary>
    public static string GridTitle(GridAcross across, GridDown down) =>
        Loc.T("Ladder.Title.Grid" + (across == GridAcross.SeatingDepth ? "Depth" : "") + down);

    public static string GridDownName(GridDown down) => down switch
    {
        GridDown.Oal => Loc.T("Ladder.Coal"),
        GridDown.Temperature => Loc.T("Fields.PowderTemperature"),
        GridDown.BarrelLength => Loc.T("Ladder.BarrelLength"),
        _ => Loc.T("Ladder.SeatingDepth"),
    };

    public static string GridAcrossName(GridAcross across) => across == GridAcross.SeatingDepth ? Loc.T("Ladder.SeatingDepth") : Loc.T("Ladder.Charge");

    /// <summary>The unit a grid's values across are shown in.</summary>
    public static UnitDef GridAcrossUnit(GridAcross across, UnitSet units) =>
        across == GridAcross.Charge ? Format.ChargeUnit(units) : Format.UnitOf(LadderGrid.Field(across), units);

    public static string GridCsv(LadderGrid grid, UnitSet units, string title, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        return GridTable(grid, units, title, culture.TextInfo.ListSeparator == ";" ? ';' : ',', culture);
    }

    public static string GridTabbed(LadderGrid grid, UnitSet units, string title, CultureInfo? culture = null) =>
        GridTable(grid, units, title, '\t', culture ?? CultureInfo.CurrentCulture);

    /// <summary>One line per cell (row by row), so a spreadsheet can sort or pivot it.</summary>
    static string GridTable(LadderGrid grid, UnitSet units, string title, char sep, CultureInfo culture)
    {
        var numbers = (NumberFormatInfo)Inv.NumberFormat.Clone();
        if (culture.NumberFormat.NumberDecimalSeparator == ",") numbers.NumberDecimalSeparator = ",";
        var cu = GridAcrossUnit(grid.AcrossBy, units);
        var du = Format.UnitOf(LadderGrid.Field(grid.Down), units);
        var vu = units.Result(Quantity.Velocity);
        var pu = units.Result(Quantity.Pressure);
        string Cell(string text) =>
            text.IndexOfAny([sep, '"', '\n', '\r']) < 0 ? text : "\"" + text.Replace("\"", "\"\"") + "\"";
        string Num(double v, int decimals) => double.IsFinite(v) ? Math.Round(v, decimals).ToString("0." + new string('#', decimals), numbers) : "";
        var sb = new StringBuilder();
        sb.Append(Cell(Safe(Loc.F("Ladder.CsvHeader", title, GridTitle(grid.AcrossBy, grid.Down))))).Append('\n');
        string[] head =
        [
            $"{GridDownName(grid.Down)} ({Format.Label(du)})", $"{GridAcrossName(grid.AcrossBy)} ({Format.Label(cu)})",
            Loc.F("Ladder.MuzzleVelocityIn", Format.Label(vu)), Loc.F("Ladder.PeakPressureIn", Format.Label(pu)),
            Loc.T("Ladder.OfPressureLimit"), Format.Plain(Loc.T("Ladder.CaseFill")), Format.Plain(Loc.T("Ladder.BarrelTimeMs")), Loc.T("Canvas.Pressure"),
        ];
        sb.AppendJoin(sep, head.Select(h => Cell(Safe(h)))).Append('\n');
        for (int r = 0; r < grid.Downs.Count; r++)
            for (int c = 0; c < grid.Across.Count; c++)
            {
                if (grid.Cell(r, c) is not { } p) continue;
                var res = p.Sim.Result;
                bool ok = p.Valid;
                string[] row =
                [
                    Num(du.FromBase(grid.Downs[r]), 4), Num(cu.FromBase(grid.Across[c]), 4),
                    ok ? Num(vu.FromBase(res.MuzzleVelocity), 1) : "",
                    ok ? Num(pu.FromBase(res.MaxPressure), 0) : "",
                    ok && grid.MaxAllowedBar > 0 ? Num(p.Sim.PressureRatio * 100, 1) : "",
                    ok ? Num(res.LoadRatio * 100, 1) : "",
                    ok ? Num(res.MuzzleTime, 4) : "",
                    Safe(!ok ? Loc.T("Ladder.NoResult") : p.Sim.Level switch
                    {
                        PressureLevel.Over => Loc.T("Ladder.OverTheLimit"), PressureLevel.Near => Loc.T("Ladder.NearTheLimit"), PressureLevel.Ok => Loc.T("Ladder.WithinTheLimit"), _ => Loc.T("Ladder.NoLimitSet"),
                    }),
                ];
                sb.AppendJoin(sep, row.Select(Cell)).Append('\n');
            }
        return Format.FileText(sb.ToString());   // No soft hyphens or word joiners in a file
    }
}
