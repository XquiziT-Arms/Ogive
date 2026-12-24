using System.Globalization;
using System.Text;
using Grt.Core;

namespace Ogive.Core;

/// <summary>The inputs a batch may vary and a formula may read, by name. The short names are
/// Ogive's (charge, seating, barrel ...); every input can also be named by GMP's own name in a load file (mc, gdepth, xe ...).
/// Names are compared without case.</summary>
public static class BatchInputs
{
    /// <summary>The short names, in the order the help lists them.</summary>
    public static readonly IReadOnlyList<(string Name, FieldDef Field)> Short =
    [
        ("charge", Fields.Charge), ("bullet", Fields.BulletWeight), ("seating", Fields.SeatingDepth), ("oal", Fields.Oal),
        ("barrel", Fields.BarrelLength), ("temperature", Fields.Temperature), ("casevol", Fields.CaseVolume), ("caselen", Fields.CaseLength),
        ("maxpressure", Fields.MaxPressure), ("startpressure", Fields.StartPressure), ("groove", Fields.GrooveDiameter), ("twist", Fields.Twist),
        ("bulletdia", Fields.BulletDiameter), ("bulletlen", Fields.BulletLength),
    ];

    static readonly Dictionary<string, FieldDef> ByName = Build();

    static Dictionary<string, FieldDef> Build()
    {
        var d = new Dictionary<string, FieldDef>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, f) in Short) d[name] = f;
        d["temp"] = Fields.Temperature;
        foreach (var f in Fields.All) d.TryAdd(f.Name, f);
        return d;
    }

    /// <summary>The input a column or formula name means; null when none. (8): an input's heading in a
    /// results file (its label in the app's language, such as Case capacity) names it too, so a results file's headings
    /// can be used for the next variation CSV.</summary>
    public static FieldDef? Find(string? name)
    {
        if (name == null) return null;
        string n = name.Trim();
        if (ByName.TryGetValue(n, out var f)) return f;
        return n.Length == 0 ? null : Fields.All.FirstOrDefault(x => string.Equals(Format.FileText(x.FullLabel).Trim(), Format.FileText(n), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The unit a heading's brackets name. (8): the spellings Ogive writes itself (gr H₂O,
    /// °F, cm³, lbf·s …, as <see cref="Format.Label"/>), GMP's stored ones (<see cref="UnitCatalog.Find"/>), and a few
    /// common ones: F and C, cc and ml, fps, grains. Null when none of them.</summary>
    public static UnitDef? FindUnit(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string s = string.Join(' ', Format.FileText(text).Replace('\u2082', '2').Replace('\u00B2', '2').Replace('\u00B3', '3').Replace("^", "")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        UnitDef? common = s.ToLowerInvariant() switch
        {
            "gr h2o" or "grain h2o" or "grains h2o" or "grh2o" or "gr. h2o" => UnitCatalog.GrainH2O,
            "g h2o" or "gh2o" => UnitCatalog.GramH2O,
            "cc" or "ml" or "cm 3" => UnitCatalog.CubicCentimetre,
            "f" or "\u00B0f" or "degf" or "deg f" or "fahrenheit" => UnitCatalog.Fahrenheit,
            "c" or "\u00B0c" or "degc" or "deg c" or "celsius" => UnitCatalog.Celsius,
            "grains" or "grs" or "gr." => UnitCatalog.Grain,
            "fps" or "ft/sec" => UnitCatalog.FootPerSecond,
            "inch" or "inches" => UnitCatalog.Inch,
            "ft\u00B7lb" or "ft-lbs" or "ft lb" or "ftlb" or "ft-lbf" => UnitCatalog.FootPound,
            _ => null,
        };
        return common ?? UnitCatalog.Find(s);
    }

    /// <summary>Every name an input answers to (lower case).</summary>
    public static IEnumerable<string> Names => ByName.Keys.Select(k => k.ToLowerInvariant());

    /// <summary>The name a column of the results table uses for an input: its short name, else GMP's.</summary>
    public static string NameOf(FieldDef f) => Short.FirstOrDefault(s => s.Field == f).Name ?? f.Name;

    /// <summary>The unit an input is shown in (null for a powder constant without a quantity).</summary>
    public static UnitDef? ShownUnit(FieldDef f, UnitSet units) => f.Quantity is { } q ? units[f.UnitKey, q] : null;

    /// <summary>Whether GMP's engine takes the value (in base units): finite, within the input's limits, and above 0 for an
    /// input that is a size, a mass, a volume, a density or the pressure limit (a seating depth, a primer jump, the bore
    /// resistance, a tail and a temperature may be 0).</summary>
    public static bool Accepts(FieldDef f, double baseValue)
    {
        if (!double.IsFinite(baseValue) || baseValue > f.Max || baseValue < f.Min) return false;
        bool positive = f.Quantity is Quantity.Mass or Quantity.Volume or Quantity.Area or Quantity.Density or Quantity.GunMass
            || f == Fields.Oal || f == Fields.CaseLength || f == Fields.GrooveDiameter || f == Fields.BarrelLength || f == Fields.Twist
            || f == Fields.BulletDiameter || f == Fields.BulletLength || f == Fields.MaxPressure;
        return !positive || baseValue > 0;
    }
}

/// <summary>A column of a variation CSV: the input it sets and the unit its numbers are in (null for a powder constant).</summary>
public sealed record BatchColumn(string Heading, FieldDef Field, UnitDef? Unit)
{
    /// <summary>The column's name in the results table.</summary>
    public string Name => BatchInputs.NameOf(Field);
}

/// <summary>One variation: its label and the inputs it sets, in GMP's base units, in the CSV's column order. An empty cell
/// leaves the input as the load has it (it is not in <see cref="Values"/>).</summary>
public sealed record BatchVariation(int Line, string Name, IReadOnlyList<(FieldDef Field, double Base)> Values)
{
    /// <summary>The load as it is.</summary>
    public static readonly BatchVariation AsIs = new(0, "", []);
}

/// <summary>Why a variation CSV did not read. Its text is <c>Batch.Csv.&lt;code&gt;</c>.</summary>
public enum CsvError { Empty, TooBig, TooManyRows, TooManyColumns, UnknownColumn, SameColumn, BadUnit, NoColumns, BadNumber, TooManyCells, OpenQuote }

/// <summary>A problem of a variation CSV, at a line and a column (1-based; 0 when it is about the whole file or line).</summary>
public sealed record CsvProblem(CsvError Error, int Line, int Column, string Word)
{
    public string Text
    {
        get
        {
            string what = Loc.F("Batch.Csv." + Error, Word, Format.Number(BatchVariations.MaxRows, 0), Format.Number(BatchVariations.MaxColumns, 0),
                Format.Number(BatchVariations.MaxChars / 1_000_000, 0));
            if (Line <= 0) return what;
            return (Column > 0 ? Loc.F("Batch.OnLineColumn", Format.Number(Line, 0), Format.Number(Column, 0)) : Loc.F("Batch.OnLine", Format.Number(Line, 0)))
                + " " + what;
        }
    }
}

/// <summary>A variation CSV, one row per variation. The first line that is not blank and does not
/// start with # is the heading: an optional label column (<c>name</c>, <c>variation</c> or <c>label</c>) and a column for
/// each input it varies, named as <see cref="BatchInputs"/> knows them, with an optional unit in brackets
/// (<c>charge [gr]</c>, <c>barrel (in)</c>); without one, the numbers are in the units Ogive shows. The separator is found
/// from the heading: a comma, a semicolon or a tab. Numbers are written with a point; with a semicolon or a tab as the
/// separator a decimal comma is read too. Quotes are as RFC 4180. Blank lines and lines starting with # are skipped. An
/// empty cell leaves the input as the load has it. Limits: <see cref="MaxChars"/> characters, <see cref="MaxRows"/> rows,
/// <see cref="MaxColumns"/> columns; reading stops after <see cref="MaxProblems"/> problems. A value GMP's engine does not
/// take is not a problem here: its run is counted as out of range.</summary>
public sealed class BatchVariations
{
    public const int MaxChars = 4_000_000, MaxRows = 10_000, MaxColumns = 64, MaxProblems = 50, MaxLabel = 80;

    static readonly string[] LabelNames = ["name", "variation", "label"];

    BatchVariations(IReadOnlyList<BatchColumn> columns, IReadOnlyList<BatchVariation> rows, IReadOnlyList<CsvProblem> problems, char separator)
    {
        Columns = columns;
        Rows = rows;
        Problems = problems;
        Separator = separator;
    }

    public IReadOnlyList<BatchColumn> Columns { get; }
    public IReadOnlyList<BatchVariation> Rows { get; }
    public IReadOnlyList<CsvProblem> Problems { get; }
    public char Separator { get; }
    public bool Ok => Problems.Count == 0;

    /// <summary>No variations: each load runs once, as it is.</summary>
    public static readonly BatchVariations None = new([], [], [], ',');

    /// <summary>Reads a variation CSV. Empty text (or only comments) is <see cref="None"/>.</summary>
    public static BatchVariations Parse(string? text, UnitSet units)
    {
        text ??= "";
        if (text.Length > MaxChars) return new([], [], [new(CsvError.TooBig, 0, 0, "")], ',');
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        var problems = new List<CsvProblem>();
        var lines = new LineReader(text);
        // the heading
        List<string>? head = null;
        int headLine = 0;
        char sep = ',';
        while (lines.Next(out var raw, out int at))
        {
            if (Skip(raw)) continue;
            sep = SeparatorOf(raw);
            head = Split(raw, sep, lines, at, problems, out _);
            headLine = at;
            break;
        }
        if (head == null) return problems.Count > 0 ? new([], [], problems, sep) : None;
        if (head.Count > MaxColumns) return new([], [], [new(CsvError.TooManyColumns, headLine, 0, "")], sep);
        int labelAt = -1;
        var slots = new BatchColumn?[head.Count];
        for (int c = 0; c < head.Count; c++)
        {
            string h = head[c].Trim();
            if (h.Length == 0) continue;
            if (labelAt < 0 && LabelNames.Contains(h, StringComparer.OrdinalIgnoreCase)) { labelAt = c; continue; }
            var (name, unitText) = SplitUnit(h);
            var f = BatchInputs.Find(name);
            if (f == null) { problems.Add(new(CsvError.UnknownColumn, headLine, c + 1, Clip(h))); continue; }
            if (slots.Any(s => s?.Field == f)) { problems.Add(new(CsvError.SameColumn, headLine, c + 1, Clip(h))); continue; }
            UnitDef? unit = BatchInputs.ShownUnit(f, units);
            if (unitText != null)
            {
                var asked = BatchInputs.FindUnit(unitText);
                if (f.Quantity == null || asked == null || asked.Quantity != f.Quantity)
                {
                    problems.Add(new(CsvError.BadUnit, headLine, c + 1, Clip(unitText)));
                    continue;
                }
                unit = asked;
            }
            slots[c] = new BatchColumn(h, f, unit);
        }
        var columns = slots.Where(s => s != null).Select(s => s!).ToList();
        if (problems.Count == 0 && columns.Count == 0) problems.Add(new(CsvError.NoColumns, headLine, 0, ""));
        if (problems.Count > 0) return new(columns, [], problems, sep);

        var rows = new List<BatchVariation>();
        bool decimalComma = sep != ',';
        while (lines.Next(out var raw, out int at))
        {
            if (Skip(raw)) continue;
            if (rows.Count >= MaxRows) { problems.Add(new(CsvError.TooManyRows, at, 0, "")); break; }
            var cells = Split(raw, sep, lines, at, problems, out bool open);
            if (open) break;
            if (cells.Count > head.Count && cells.Skip(head.Count).Any(x => x.Trim().Length > 0))
            {
                problems.Add(new(CsvError.TooManyCells, at, head.Count + 1, ""));
                if (problems.Count >= MaxProblems) break;
                continue;
            }
            var values = new List<(FieldDef, double)>();
            string label = labelAt >= 0 && labelAt < cells.Count ? Label(cells[labelAt]) : "";
            for (int c = 0; c < head.Count && c < cells.Count; c++)
            {
                if (slots[c] is not { } col) continue;
                string cell = cells[c].Trim();
                if (cell.Length == 0) continue;
                if (!TryNumber(cell, decimalComma, out double v))
                {
                    problems.Add(new(CsvError.BadNumber, at, c + 1, Clip(cell)));
                    continue;
                }
                values.Add((col.Field, col.Unit is { } u ? u.ToBase(v) : v));
            }
            if (problems.Count >= MaxProblems) break;
            rows.Add(new BatchVariation(at, label, values));
        }
        return new(columns, problems.Count > 0 ? [] : rows, problems, sep);
    }

    static bool Skip(string line) => line.Trim().Length == 0 || line.TrimStart().StartsWith('#');

    static string Clip(string s)
    {
        s = new string(s.Where(ch => !char.IsControl(ch)).ToArray());
        return s.Length <= 40 ? s : s[..40] + "…";
    }

    static string Label(string cell)
    {
        // a line break or tab inside a quoted label becomes one space; other control characters go
        var s = string.Join(' ', new string(cell.Select(ch => ch is '\n' or '\r' or '\t' ? ' ' : ch).Where(ch => !char.IsControl(ch)).ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return s.Length <= MaxLabel ? s : s[..MaxLabel];
    }

    /// <summary>The separator of a heading: the one of comma, semicolon and tab found most outside quotes (comma on a tie).</summary>
    static char SeparatorOf(string line)
    {
        int comma = 0, semi = 0, tab = 0;
        bool quoted = false;
        foreach (char ch in line)
        {
            if (ch == '"') quoted = !quoted;
            else if (!quoted) { if (ch == ',') comma++; else if (ch == ';') semi++; else if (ch == '\t') tab++; }
        }
        if (tab > comma && tab >= semi) return '\t';
        if (semi > comma) return ';';
        return ',';
    }

    /// <summary>"charge [gr]" or "charge (gr)" as the name and the unit; the unit is null when none is given.</summary>
    static (string Name, string? Unit) SplitUnit(string h)
    {
        foreach (var (open, close) in new[] { ('[', ']'), ('(', ')') })
        {
            int a = h.IndexOf(open);
            if (a > 0 && h.EndsWith(close)) return (h[..a].Trim(), h[(a + 1)..^1].Trim());
        }
        return (h, null);
    }

    /// <summary>A number as the CSV writes it: invariant (a point), a leading sign and an exponent allowed, no thousands
    /// separator; a decimal comma too when <paramref name="decimalComma"/>.</summary>
    public static bool TryNumber(string cell, bool decimalComma, out double v)
    {
        string s = cell.Trim().Replace('−', '-');
        if (decimalComma && s.Contains(',') && !s.Contains('.')) s = s.Replace(',', '.');
        return double.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out v) && double.IsFinite(v);
    }

    /// <summary>Splits a line into cells; a quoted cell may run over line ends (the next lines are read from
    /// <paramref name="lines"/>). An open quote at the end of the text is a problem.</summary>
    static List<string> Split(string first, char sep, LineReader lines, int at, List<CsvProblem> problems, out bool open)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        string line = first;
        int i = 0;
        bool quoted = false;
        open = false;
        while (true)
        {
            if (i >= line.Length)
            {
                if (!quoted) break;
                if (!lines.Next(out line, out _)) { problems.Add(new(CsvError.OpenQuote, at, cells.Count + 1, "")); open = true; break; }
                cell.Append('\n');
                i = 0;
                if (cell.Length > MaxChars) { problems.Add(new(CsvError.OpenQuote, at, cells.Count + 1, "")); open = true; break; }
                continue;
            }
            char ch = line[i];
            if (quoted)
            {
                if (ch == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"') { cell.Append('"'); i += 2; continue; }
                    quoted = false; i++; continue;
                }
                cell.Append(ch); i++; continue;
            }
            if (ch == '"' && cell.ToString().Trim().Length == 0) { cell.Clear(); quoted = true; i++; continue; }
            if (ch == sep)
            {
                cells.Add(cell.ToString());
                cell.Clear();
                if (cells.Count > MaxColumns * 4) break;
                i++;
                continue;
            }
            cell.Append(ch); i++;
        }
        cells.Add(cell.ToString());
        return cells;
    }

    /// <summary>The lines of a text with their numbers (CRLF, LF and CR all end a line).</summary>
    sealed class LineReader(string text)
    {
        readonly string[] _lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        int _next;

        public bool Next(out string line, out int number)
        {
            if (_next >= _lines.Length) { line = ""; number = _next; return false; }
            line = _lines[_next++];
            number = _next;
            return true;
        }
    }
}
