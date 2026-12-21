using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>A table read from a weather meter's CSV log. <see cref="Columns"/> are the header's names (with a
/// units row's unit after them; "" when the file has no header), <see cref="Rows"/> the data rows (each at most
/// <see cref="WeatherCsv.MaxColumns"/> cells, each cell at most <see cref="WeatherCsv.MaxCell"/> characters, no control
/// characters). <see cref="Problem"/> is a language key ("" when the file reads); <see cref="Truncated"/> says rows past
/// <see cref="WeatherCsv.MaxRows"/> were left out.</summary>
public sealed record CsvTable(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows, char Delimiter, string Problem, bool Truncated)
{
    public static CsvTable Failed(string problem) => new([], [], ',', problem, false);
}

/// <summary>The order of a date's day and month when the year is not first.</summary>
public enum DateOrder { MonthDayYear, DayMonthYear }

/// <summary>Which column holds each quantity (-1: none) and its unit. <see cref="DateColumn"/> is used when the date and
/// the time are in two columns. <see cref="LineOfFireDeg"/> is the compass bearing the user shot along: a meter logs the
/// wind's compass direction, and Ogive keeps it as GMP's calculator does, from the line of fire (0 = head wind); no line
/// of fire, no direction.</summary>
public sealed record CsvMapping
{
    public int TimeColumn { get; init; } = -1;
    public int DateColumn { get; init; } = -1;
    public DateOrder Order { get; init; } = DateOrder.MonthDayYear;
    public int AirColumn { get; init; } = -1;
    public UnitDef AirUnit { get; init; } = UnitCatalog.Celsius;
    public int PressureColumn { get; init; } = -1;
    public UnitDef PressureUnit { get; init; } = RangeDays.HectoPascal;
    public string PressureKind { get; init; } = RangeDay.Station;
    public int HumidityColumn { get; init; } = -1;
    public int WindColumn { get; init; } = -1;
    public UnitDef WindUnit { get; init; } = RangeDays.Mps;
    public int DirectionColumn { get; init; } = -1;
    public double? LineOfFireDeg { get; init; }
    public int AmmoColumn { get; init; } = -1;
    public UnitDef AmmoUnit { get; init; } = UnitCatalog.Celsius;

    public bool HasValue => AirColumn >= 0 || PressureColumn >= 0 || HumidityColumn >= 0 || WindColumn >= 0 || DirectionColumn >= 0 || AmmoColumn >= 0;
}

/// <summary>What an import makes of a table: the readings, the rows with no time or no value (skipped), the values left
/// out because they were outside GMP's range (dropped), and whether directions were left out for want of a line of fire.</summary>
public sealed record CsvImport(IReadOnlyList<WeatherReading> Readings, int Rows, int Skipped, int Dropped, bool DirectionsLeftOut);

/// <summary>Reads a handheld weather meter's CSV log. The file is untrusted: it is capped in
/// size (<see cref="MaxBytes"/>, checked before it is read), rows (<see cref="MaxRows"/>), columns and cell length; a file
/// that is not text is refused; cells are only ever read as text or numbers, so a spreadsheet formula in one is never run
/// (it is a cell that is not a number). Nothing is fetched: no network, ever.</summary>
public static partial class WeatherCsv
{
    public const long MaxBytes = 4 << 20;
    public const int MaxRows = 20000, MaxColumns = 64, MaxCell = 200;
    /// <summary>Rows looked at for the header and the delimiter.</summary>
    const int HeadRows = 40;

    // ── units the mapping offers (GMP's UnitDefs where GMP has one) ──────────────────────────────────────────

    public static readonly UnitDef Kelvin = new(Quantity.Temperature, "K", 1, 2, -273.15);
    public static readonly UnitDef Millibar = new(Quantity.Pressure, "mbar", 100, 1);
    public static readonly UnitDef KiloPascal = new(Quantity.Pressure, "kPa", 1000, 2);
    public static readonly UnitDef Pascal = new(Quantity.Pressure, "Pa", 1, 0);
    public static readonly UnitDef MmHg = new(Quantity.Pressure, "mmHg", 133.322387415, 1);
    /// <summary>psi in Pa: GMP's bar per psi.</summary>
    public static readonly UnitDef PsiPa = new(Quantity.Pressure, "psi", Grt.Engine.Units.BarPerPsi * 1e5, 2);
    public static readonly UnitDef KmH = new(Quantity.Velocity, "km/h", 1 / 3.6, 1);
    public static readonly UnitDef Knot = new(Quantity.Velocity, "kn", 1852.0 / 3600, 1);
    public static readonly UnitDef FtMin = new(Quantity.Velocity, "ft/min", Grt.Engine.Units.Foot / 60, 0);

    public static IReadOnlyList<UnitDef> TemperatureUnits { get; } = [UnitCatalog.Celsius, UnitCatalog.Fahrenheit, Kelvin];
    public static IReadOnlyList<UnitDef> PressureUnits { get; } = [RangeDays.HectoPascal, Millibar, RangeDays.InHg, MmHg, KiloPascal, Pascal, PsiPa];
    public static IReadOnlyList<UnitDef> WindUnits { get; } = [RangeDays.Mps, KmH, RangeDays.Mph, Knot, FtMin];

    // ── reading ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Reads a file: refused when it is larger than <see cref="MaxBytes"/> (nothing of it read) or cannot be read.</summary>
    public static CsvTable Read(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return CsvTable.Failed("Weather.Csv.Unreadable");
            if (info.Length > MaxBytes) return CsvTable.Failed("Weather.Csv.TooBig");
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buf = new byte[MaxBytes + 1];
            int n = 0, got;
            while (n < buf.Length && (got = s.Read(buf, n, buf.Length - n)) > 0) n += got;
            if (n > MaxBytes) return CsvTable.Failed("Weather.Csv.TooBig");   // it grew while being read
            return Parse(buf.AsSpan(0, n).ToArray());
        }
        catch (Exception e) when (Trouble.IsFileProblem(e)) { return CsvTable.Failed("Weather.Csv.Unreadable"); }
    }

    /// <summary>Reads a file's bytes as a table. Never throws on any bytes.</summary>
    public static CsvTable Parse(byte[] bytes)
    {
        if (bytes.LongLength > MaxBytes) return CsvTable.Failed("Weather.Csv.TooBig");
        if (Decode(bytes) is not { } text) return CsvTable.Failed("Weather.Csv.NotText");
        char delim = DelimiterOf(text);
        var rows = Split(text, delim, MaxRows + HeadRows + 1, out bool more);
        rows.RemoveAll(r => r.All(c => c.Length == 0));
        if (rows.Count == 0) return CsvTable.Failed("Weather.Csv.NoRows");
        int first = FirstDataRow(rows, delim);
        if (first < 0) return CsvTable.Failed("Weather.Csv.NoData");
        var columns = HeaderOf(rows, first);
        var data = rows.Skip(first).ToList();
        bool truncated = more || data.Count > MaxRows;
        if (data.Count > MaxRows) data = data.Take(MaxRows).ToList();
        int width = Math.Min(MaxColumns, Math.Max(columns.Count, data.Max(r => r.Length)));
        while (columns.Count < width) columns.Add("");
        if (columns.Count > width) columns = columns.Take(width).ToList();
        return new CsvTable(columns, data, delim, "", truncated);
    }

    /// <summary>Text from bytes: by a byte-order mark, else UTF-8 when it is valid, else Latin-1. Null when
    /// it holds a NUL (a binary file, or UTF-16 with no mark).</summary>
    internal static string? Decode(byte[] bytes)
    {
        string text;
        try
        {
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) text = new UTF8Encoding(false, true).GetString(bytes, 3, bytes.Length - 3);
            else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) text = new UnicodeEncoding(false, false, true).GetString(bytes, 2, bytes.Length - 2);
            else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) text = new UnicodeEncoding(true, false, true).GetString(bytes, 2, bytes.Length - 2);
            else
            {
                try { text = new UTF8Encoding(false, true).GetString(bytes); }
                catch (DecoderFallbackException) { text = Encoding.Latin1.GetString(bytes); }
            }
        }
        catch (DecoderFallbackException) { return null; }
        return text.Contains('\0') ? null : text;
    }

    /// <summary>The delimiter: tab, then semicolon, when it is on most of the first lines the same number of times (a
    /// semicolon file may use decimal commas); else a comma.</summary>
    internal static char DelimiterOf(string text)
    {
        var lines = new List<string>();
        foreach (var line in text.Split('\n', HeadRows + 1).Take(HeadRows))
            if (line.Trim().Length > 0) lines.Add(line);
        if (lines.Count == 0) return ',';
        foreach (char c in new[] { '\t', ';' })
        {
            var counts = lines.Select(l => l.Count(x => x == c)).Where(n => n > 0).ToList();
            if (counts.Count * 2 < lines.Count) continue;
            int mode = counts.GroupBy(n => n).OrderByDescending(g => g.Count()).First().Key;
            if (counts.Count(n => n == mode) * 2 >= lines.Count) return c;
        }
        return ',';
    }

    /// <summary>RFC 4180 rows: quoted cells may hold the delimiter, quotes ("") and line breaks; CR, LF and CRLF end a row.
    /// Stops after <paramref name="maxRows"/> rows (<paramref name="more"/>: there were more). Cells are cut to
    /// <see cref="MaxCell"/> characters and rows to <see cref="MaxColumns"/> cells; control characters are dropped.</summary>
    internal static List<string[]> Split(string text, char delim, int maxRows, out bool more)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false, any = false;
        more = false;
        void EndCell()
        {
            if (row.Count < MaxColumns) row.Add(Clean(cell.ToString()));
            cell.Clear();
        }
        int i = 0;
        for (; i < text.Length; i++)
        {
            char ch = text[i];
            if (quoted)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { if (cell.Length <= MaxCell) cell.Append('"'); i++; }
                    else quoted = false;
                }
                else if (cell.Length <= MaxCell) cell.Append(ch);
                continue;
            }
            if (ch == '"' && cell.Length == 0) { quoted = true; any = true; continue; }
            if (ch == delim) { EndCell(); any = true; continue; }
            if (ch == '\r' || ch == '\n')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                EndCell();
                rows.Add([.. row]);
                row.Clear();
                any = false;
                if (rows.Count >= maxRows) { more = text.AsSpan(i + 1).Trim().Length > 0; return rows; }
                continue;
            }
            if (cell.Length <= MaxCell) cell.Append(ch);
            any = true;
        }
        if (any || cell.Length > 0 || row.Count > 0) { EndCell(); rows.Add([.. row]); }
        return rows;
    }

    /// <summary>A cell as shown and parsed: no control characters, trimmed, at most <see cref="MaxCell"/> characters.</summary>
    static string Clean(string s)
    {
        var b = new StringBuilder(Math.Min(s.Length, MaxCell));
        foreach (char c in s)
            if (!char.IsControl(c) && c != '\u2028' && c != '\u2029' && b.Length < MaxCell) b.Append(c);
        return b.ToString().Trim();
    }

    /// <summary>The first row that holds data: two or more cells that read as numbers or a date and time.</summary>
    static int FirstDataRow(List<string[]> rows, char delim)
    {
        for (int r = 0; r < rows.Count && r < HeadRows + 1; r++)
            if (rows[r].Count(c => TryNumber(c, delim, out _) || DateParts(c) != null || TimeOnly().IsMatch(c)) >= 2) return r;
        return -1;
    }

    /// <summary>The column names: of the rows above the data, the first with the most cells that are text; a row right after
    /// it that looks like units ("°F", "%", "inHg") has its cells put after the names.</summary>
    static List<string> HeaderOf(List<string[]> rows, int first)
    {
        if (first == 0) return [];
        int best = -1, cells = 0;
        for (int r = 0; r < first; r++)
        {
            int n = rows[r].Count(c => c.Length > 0);
            if (n > cells) (best, cells) = (r, n);
        }
        if (best < 0 || cells < 2) return [];
        var names = rows[best].ToList();
        if (best + 1 < first && rows[best + 1].Count(c => c.Length > 0) >= 2 && rows[best + 1].Count(LooksLikeUnit) * 2 >= rows[best + 1].Count(c => c.Length > 0))
            for (int c = 0; c < names.Count && c < rows[best + 1].Length; c++)
                if (rows[best + 1][c].Length > 0) names[c] = $"{names[c]} ({rows[best + 1][c]})".Trim();
        return names.Select(n => n.Length > MaxCell ? n[..MaxCell] : n).ToList();
    }

    static bool LooksLikeUnit(string c) =>
        c.Length > 0 && (c.Length <= 6 || c.Contains('°') || c.Contains("yyyy", StringComparison.OrdinalIgnoreCase) || c.Contains("hh", StringComparison.OrdinalIgnoreCase));

    // ── cells ────────────────────────────────────────────────────────────────────────────────────────────────

    [GeneratedRegex(@"^[+-]?(\d+([.,]\d*)?|[.,]\d+)([eE][+-]?\d{1,3})?$")]
    private static partial Regex NumberText();

    [GeneratedRegex(@"^\s*([+-]?[\d.,]+(?:[eE][+-]?\d{1,3})?)\s*(?:°\s*[CFK]?|%|[A-Za-z/]{1,6})?\s*$")]
    private static partial Regex NumberWithUnit();

    /// <summary>A cell as a number: digits with a decimal point (or a decimal comma when the file is not comma-separated),
    /// maybe a short unit after it ("23.4 °F", "45%"). Never NaN or infinity; a formula ("=1+1") is not a number.</summary>
    public static bool TryNumber(string cell, char delimiter, out double value)
    {
        value = 0;
        if (string.IsNullOrEmpty(cell) || cell.Length > 40) return false;
        var m = NumberWithUnit().Match(cell);
        if (!m.Success) return false;
        string t = m.Groups[1].Value;
        if (t.Contains(','))
        {
            if (delimiter == ',' || t.Contains('.') || t.Count(c => c == ',') > 1) return false;
            t = t.Replace(',', '.');
        }
        if (!NumberText().IsMatch(t)) return false;
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }

    [GeneratedRegex(@"^(\d{1,4})[-/.](\d{1,2})[-/.](\d{1,4})(?:[ T,]+(\d{1,2}):(\d{2})(?::(\d{2})(?:[.,]\d{1,7})?)?(?:\s*([AaPp])\.?\s*[Mm]\.?)?)?\s*(?:Z|[+-]\d{2}:?\d{2}|UTC|GMT)?$")]
    private static partial Regex DateTimeText();

    [GeneratedRegex(@"^(\d{1,2}):(\d{2})(?::(\d{2})(?:[.,]\d{1,7})?)?\s*(?:([AaPp])\.?\s*[Mm]\.?)?$")]
    private static partial Regex TimeOnly();

    /// <summary>The numbers of a date (and maybe a time) in a cell; null when it is not one.</summary>
    static Match? DateParts(string cell)
    {
        if (string.IsNullOrEmpty(cell) || cell.Length > 48) return null;
        var m = DateTimeText().Match(cell.Trim());
        return m.Success ? m : null;
    }

    /// <summary>A date and time from a cell (or a date cell and a time cell): year first, else day and month in
    /// <paramref name="order"/>; a two-digit year is 20xx; a 12-hour time with AM/PM; any time zone after it is left off (the
    /// meter's own clock is kept). Null when it is not a whole date and time.</summary>
    public static DateTime? TryTime(string timeCell, string? dateCell, DateOrder order)
    {
        string text = string.IsNullOrEmpty(dateCell) ? timeCell : $"{dateCell.Trim()} {timeCell.Trim()}";
        if (DateParts(text) is not { } m || !m.Groups[4].Success) return null;
        if (!int.TryParse(m.Groups[1].Value, out int a) || !int.TryParse(m.Groups[2].Value, out int b) || !int.TryParse(m.Groups[3].Value, out int c)) return null;
        int y, mo, d;
        int l1 = m.Groups[1].Value.Length, l3 = m.Groups[3].Value.Length;
        if (l1 >= 3)
        {
            if (l1 != 4 || l3 > 2) return null;
            (y, mo, d) = (a, b, c);
        }
        else
        {
            if (l3 is not (2 or 4)) return null;
            if (order == DateOrder.MonthDayYear) (mo, d, y) = (a, b, c);
            else (d, mo, y) = (a, b, c);
            if (l3 == 2) y += 2000;
        }
        int.TryParse(m.Groups[4].Value, out int h);
        int.TryParse(m.Groups[5].Value, out int mi);
        int s = m.Groups[6].Success && int.TryParse(m.Groups[6].Value, out int ss) ? ss : 0;
        if (m.Groups[7].Success)
        {
            if (h is < 1 or > 12) return null;
            bool pm = m.Groups[7].Value is "p" or "P";
            h = h % 12 + (pm ? 12 : 0);
        }
        if (y is < 1900 or > 2200 || mo is < 1 or > 12 || d < 1 || d > DateTime.DaysInMonth(y, mo) || h > 23 || mi > 59 || s > 59) return null;
        return new DateTime(y, mo, d, h, mi, s);
    }

    /// <summary>The date order a column's dates show (a first number over 12 is a day, a second one is too); null when every
    /// date reads both ways or the year is first.</summary>
    public static DateOrder? OrderOf(CsvTable t, int column)
    {
        if (column < 0) return null;
        foreach (var r in t.Rows.Take(2000))
        {
            if (column >= r.Length || DateParts(r[column]) is not { } m || m.Groups[1].Value.Length >= 3) continue;
            if (int.TryParse(m.Groups[1].Value, out int a) && a > 12) return DateOrder.DayMonthYear;
            if (int.TryParse(m.Groups[2].Value, out int b) && b > 12) return DateOrder.MonthDayYear;
        }
        return null;
    }

    // ── a first guess at the mapping ─────────────────────────────────────────────────────────────────────────

    /// <summary>A first guess from the column names (and units in them), then from the values; the user checks and changes
    /// it. <paramref name="imperial"/> picks °F, inHg and mph for a column whose unit is not said; <paramref name="culture"/>
    /// the day/month order when the dates read both ways.</summary>
    public static CsvMapping Guess(CsvTable t, bool imperial, CultureInfo culture)
    {
        var names = t.Columns.Select(c => c.ToLowerInvariant()).ToList();
        int Col(Func<string, bool> ok, int skip = -1)
        {
            for (int i = 0; i < names.Count; i++) if (i != skip && ok(names[i])) return i;
            return -1;
        }
        bool Has(string n, params string[] words) => words.Any(w => n.Contains(w, StringComparison.Ordinal));

        int time = Col(n => Has(n, "date", "time", "zeit", "datum", "fecha", "hora", "heure", "tid"));
        int date = -1;
        if (time >= 0 && !Has(names[time], "time", "zeit", "hora", "heure"))
        {
            int other = Col(n => Has(n, "time", "zeit", "hora", "heure", "tid"), time);
            if (other >= 0) (date, time) = (time, other);
        }
        if (time < 0)   // no header: the first column whose cells read as a date and time
            time = Enumerable.Range(0, t.Columns.Count).FirstOrDefault(c => t.Rows.Take(20).Any(r => c < r.Length && TryTime(r[c], null, DateOrder.MonthDayYear) is not null || c < r.Length && TryTime(r[c], null, DateOrder.DayMonthYear) is not null), -1);

        bool NotAir(string n) => Has(n, "wet", "dew", "heat", "chill", "powder", "ammo", "cartridge", "globe", "pulver", "munition", "bulb", "thi", "wbgt");
        int ammo = Col(n => Has(n, "powder", "ammo", "cartridge", "pulver", "munition"));
        int air = Col(n => Has(n, "temp") && !NotAir(n));
        int humidity = Col(n => Has(n, "humid", "feucht", "humed", "rh", "%") && !Has(n, "dew", "heat"));
        int station = Col(n => Has(n, "station", "abs") && Has(n, "press", "druck", "baro", "presi"));
        int baro = Col(n => Has(n, "press", "druck", "baro", "presi") && !Has(n, "altitude"));
        int pressure = station >= 0 ? station : baro;
        string kind = station >= 0 || pressure < 0 || !Has(names[pressure], "baro", "sea", "qnh", "msl") ? RangeDay.Station : RangeDay.SeaLevel;
        int wind = Col(n => Has(n, "wind") && !Has(n, "chill", "dir", "cross", "head", "richt", "compass"));
        int direction = Col(n => Has(n, "direction", "dir", "compass", "richtung", "heading"));

        var order = OrderOf(t, date >= 0 ? date : time)
            ?? (EntryDates.Pattern(culture).TrimStart().StartsWith('d') ? DateOrder.DayMonthYear : DateOrder.MonthDayYear);
        return new CsvMapping
        {
            TimeColumn = time, DateColumn = date, Order = order,
            AirColumn = air, AirUnit = TempUnitOf(names, air, imperial),
            AmmoColumn = ammo, AmmoUnit = TempUnitOf(names, ammo, imperial),
            HumidityColumn = humidity,
            PressureColumn = pressure, PressureKind = kind, PressureUnit = PressureUnitOf(t, names, pressure, imperial),
            WindColumn = wind, WindUnit = WindUnitOf(names, wind, imperial),
            DirectionColumn = direction,
        };
    }

    static UnitDef TempUnitOf(List<string> names, int col, bool imperial)
    {
        if (col < 0) return imperial ? UnitCatalog.Fahrenheit : UnitCatalog.Celsius;
        string n = names[col];
        if (n.Contains("°f") || n.Contains("(f)") || n.Contains("degf") || n.Contains("fahrenheit")) return UnitCatalog.Fahrenheit;
        if (n.Contains("°c") || n.Contains("(c)") || n.Contains("degc") || n.Contains("celsius")) return UnitCatalog.Celsius;
        if (n.Contains("(k)") || n.Contains("kelvin")) return Kelvin;
        return imperial ? UnitCatalog.Fahrenheit : UnitCatalog.Celsius;
    }

    static UnitDef PressureUnitOf(CsvTable t, List<string> names, int col, bool imperial)
    {
        if (col < 0) return imperial ? RangeDays.InHg : RangeDays.HectoPascal;
        string n = names[col];
        if (n.Contains("inhg")) return RangeDays.InHg;
        if (n.Contains("mmhg") || n.Contains("torr")) return MmHg;
        if (n.Contains("hpa")) return RangeDays.HectoPascal;
        if (n.Contains("mbar") || n.Contains("(mb")) return Millibar;
        if (n.Contains("kpa")) return KiloPascal;
        if (n.Contains("psi")) return PsiPa;
        if (n.Contains("(pa)")) return Pascal;
        // no unit said: by the size of the values
        var values = t.Rows.Take(200).Select(r => col < r.Length && TryNumber(r[col], t.Delimiter, out double v) ? v : double.NaN).Where(double.IsFinite).ToList();
        if (values.Count == 0) return imperial ? RangeDays.InHg : RangeDays.HectoPascal;
        double mid = values.OrderBy(v => v).ElementAt(values.Count / 2);
        return mid switch { >= 20 and <= 35 => RangeDays.InHg, >= 8 and < 20 => PsiPa, >= 50 and <= 120 => KiloPascal, > 20000 => Pascal, _ => RangeDays.HectoPascal };
    }

    static UnitDef WindUnitOf(List<string> names, int col, bool imperial)
    {
        if (col < 0) return imperial ? RangeDays.Mph : RangeDays.Mps;
        string n = names[col];
        if (n.Contains("mph")) return RangeDays.Mph;
        if (n.Contains("km/h") || n.Contains("kph") || n.Contains("kmh")) return KmH;
        if (n.Contains("knot") || n.Contains("(kn") || n.Contains("(kt")) return Knot;
        if (n.Contains("ft/min") || n.Contains("fpm")) return FtMin;
        if (n.Contains("m/s") || n.Contains("mps")) return RangeDays.Mps;
        return imperial ? RangeDays.Mph : RangeDays.Mps;
    }

    // ── import ───────────────────────────────────────────────────────────────────────────────────────────────

    static readonly string[] Compass = ["N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE", "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW"];

    /// <summary>A compass direction in degrees: a number, or a point of the compass ("NW").</summary>
    static bool TryDirection(string cell, char delim, out double deg)
    {
        if (TryNumber(cell, delim, out deg)) return true;
        int i = Array.IndexOf(Compass, cell.Trim().ToUpperInvariant());
        deg = i * 22.5;
        return i >= 0;
    }

    /// <summary>The readings the mapping makes of the table: each row with a date and time and at least one value kept;
    /// every value turned to GMP's base unit through its UnitDef and kept only inside GMP's range (as
    /// <see cref="RangeDays"/>). A direction is kept from the line of fire (clockwise, 0 = head wind) when one is given.</summary>
    public static CsvImport Apply(CsvTable t, CsvMapping m)
    {
        var list = new List<WeatherReading>();
        int skipped = 0, dropped = 0;
        bool dirLeftOut = m.DirectionColumn >= 0 && m.LineOfFireDeg is null;
        string Cell(string[] r, int c) => c >= 0 && c < r.Length ? r[c] : "";
        double? Value(string[] r, int c, UnitDef? unit, Func<double, bool> ok)
        {
            if (c < 0 || !TryNumber(Cell(r, c), t.Delimiter, out double v)) return null;
            double b = unit != null ? unit.ToBase(v) : v;
            if (ok(b)) return b;
            dropped++;
            return null;
        }
        foreach (var r in t.Rows)
        {
            if (m.TimeColumn < 0 || TryTime(Cell(r, m.TimeColumn), m.DateColumn >= 0 ? Cell(r, m.DateColumn) : null, m.Order) is not { } at) { skipped++; continue; }
            var x = new WeatherReading
            {
                At = WeatherLogs.Stored(at),
                AirTempC = Value(r, m.AirColumn, m.AirUnit, RangeDays.AirOk),
                AmmoTempC = Value(r, m.AmmoColumn, m.AmmoUnit, RangeDays.PowderOk),
                PressurePa = Value(r, m.PressureColumn, m.PressureUnit, RangeDays.PressureOk),
                PressureKind = m.PressureKind == RangeDay.SeaLevel ? RangeDay.SeaLevel : RangeDay.Station,
                HumidityPct = Value(r, m.HumidityColumn, null, RangeDays.HumidityOk),
                WindSpeedMs = Value(r, m.WindColumn, m.WindUnit, RangeDays.WindOk),
            };
            if (m.DirectionColumn >= 0 && m.LineOfFireDeg is { } line && double.IsFinite(line) && TryDirection(Cell(r, m.DirectionColumn), t.Delimiter, out double compass))
            {
                if (double.IsFinite(compass) && Math.Abs(compass) <= 360) x.WindFromDeg = ((compass - line) % 360 + 360) % 360;
                else dropped++;
            }
            if (!WeatherLogs.HasValue(x)) { skipped++; continue; }
            list.Add(x);
        }
        return new CsvImport(list, t.Rows.Count, skipped, dropped, dirLeftOut);
    }
}
