using System.Globalization;
using Grt.Core;

namespace Ogive.Core;

/// <summary>The unit a trace file's time column is in.</summary>
public enum TraceTimeUnit { Seconds, Milliseconds, Microseconds }

/// <summary>A trace file read as a table of numbers: one array per column (NaN where a cell is empty or not a number), the
/// header text of each column ("" when the file has none), and what was passed over on the way.</summary>
public sealed record TraceTable(string FileName, IReadOnlyList<string> Headers, IReadOnlyList<double[]> Columns, int Rows,
    int SkippedLines, char Delimiter, bool DecimalComma, bool Truncated);

/// <summary>Which column is which: the time column (-1: none, the samples are taken every <see cref="SampleIntervalUs"/>),
/// its unit, and the reading column.</summary>
public sealed record TraceMapping(int TimeColumn, TraceTimeUnit TimeUnit, double SampleIntervalUs, int ReadingColumn);

/// <summary>A trace's samples after the mapping: time in ms from the first sample, the reading as the file has it (a strain
/// gauge's relative reading, never turned into a pressure), the rows dropped for having no number or a time that does not
/// go forward, and whether the samples were thinned to <see cref="TraceCsv.MaxPoints"/>.</summary>
public sealed record TraceSamples(double[] TimeMs, double[] Reading, int Dropped, bool Thinned, int RawCount);

/// <summary>Why a trace file cannot be used: the key of the sentence that says so (an IOException, so it is treated as a
/// file problem wherever it is not caught by name).</summary>
public sealed class TraceFileException(string key) : IOException(key)
{
    public string Key { get; } = key;
}

/// <summary>strain-gauge pressure traces from the CSV (or tab or semicolon separated) text that trace recorders and
/// spreadsheets export. The file is untrusted: its size, rows and columns are capped, quotes are honoured, a decimal comma is
/// recognised, lines before the numbers (a recorder's notes) are passed over, and only finite numbers are kept. Nothing here
/// knows about pressure: a trace is a reading against time; its unit is never converted (a "CUP" or "psi" header is only a
/// column name).</summary>
public static class TraceCsv
{
    /// <summary>The largest file read (bytes): a 1 MHz recording of a few channels is far smaller.</summary>
    public const long MaxBytes = 32L << 20;
    public const int MaxRows = 500_000;
    public const int MaxColumns = 32;
    /// <summary>Cells kept at most (rows × columns), so a wide file cannot fill memory.</summary>
    public const int MaxCells = 4_000_000;
    /// <summary>The fewest samples a trace needs.</summary>
    public const int MinSamples = 8;
    /// <summary>The most points a stored trace keeps; more are thinned (every k-th, the peak always kept).</summary>
    public const int MaxPoints = 1500;
    /// <summary>The longest header text kept.</summary>
    public const int MaxHeader = 60;
    /// <summary>A line longer than this is not a row of a trace export: it is read as one field, never split.</summary>
    public const int MaxLine = 4096;

    /// <summary>The file at <paramref name="path"/> as a table; throws <see cref="TraceFileException"/> (or the file's own
    /// IOException) when it cannot be used.</summary>
    public static TraceTable Read(string path) =>
        Parse(BoundedFile.Decode(BoundedFile.ReadAllBytes(path, MaxBytes)), Path.GetFileName(path));

    public static TraceTable Parse(string text, string fileName)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = SplitLines(text);
        char delim = Delimiter(lines);
        bool comma = delim != ',' && DecimalComma(lines, delim);

        // the first line of numbers that two more lines of numbers with as many fields follow: the data starts there
        int start = -1, columns = 0;
        for (int i = 0; i < lines.Count && start < 0; i++)
        {
            var f = Fields(lines[i], delim);
            if (!AllNumbers(f, comma)) continue;
            int n = f.Count, run = 1;
            for (int j = i + 1; j < lines.Count && run < 3; j++)
            {
                if (lines[j].Trim().Length == 0) continue;
                var g = Fields(lines[j], delim);
                if (g.Count == n && AllNumbers(g, comma)) run++; else break;
            }
            if (run >= 3) { start = i; columns = n; }
        }
        if (start < 0) throw new TraceFileException("Traces.Csv.NoNumbers");
        if (columns > MaxColumns) throw new TraceFileException("Traces.Csv.TooManyColumns");

        // the header: the nearest line above the data with as many fields that is not all numbers
        var headers = Enumerable.Repeat("", columns).ToList();
        for (int i = start - 1; i >= 0; i--)
        {
            if (lines[i].Trim().Length == 0) continue;
            var f = Fields(lines[i], delim);
            if (f.Count == columns) headers = f.Select(Header).ToList();
            break;
        }

        int maxRows = Math.Min(MaxRows, MaxCells / Math.Max(1, columns));
        var cols = new List<double>[columns];
        for (int c = 0; c < columns; c++) cols[c] = new List<double>(Math.Min(lines.Count - start, maxRows));
        int skipped = 0, rows = 0;
        bool truncated = false;
        for (int i = start; i < lines.Count; i++)
        {
            if (lines[i].Trim().Length == 0) continue;
            var f = Fields(lines[i], delim);
            if (f.Count != columns || !AllNumbers(f, comma)) { skipped++; continue; }
            if (rows == maxRows) { truncated = true; break; }
            for (int c = 0; c < columns; c++) cols[c].Add(Number(f[c], comma) ?? double.NaN);
            rows++;
        }
        return new(fileName ?? "", headers, cols.Select(c => c.ToArray()).ToList(), rows, skipped, delim, comma, truncated);
    }

    // ── guesses ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    static readonly string[] TimeWords = ["time", "zeit", "temps", "tiempo", "tempo", "czas", "tid", "aika", "время", "čas", "idő", "時間", "时间", "시간", "sec", "ms", "µs", "μs", "us"];
    static readonly string[] ReadingWords = ["pressure", "druck", "pression", "presión", "pressione", "ciśnienie", "tryk", "paine", "давление", "tlak", "nyomás",
        "psi", "bar", "mpa", "cup", "strain", "dehnung", "volt", "mv", "reading", "signal", "ch", "channel", "kanal", "amplitude", "value", "y"];

    /// <summary>The mapping Ogive guesses for a table: a time column named so, or else a first column that always goes
    /// forward; its unit from its name or else from its span; the reading column named so, or else the first other one.</summary>
    public static TraceMapping Guess(TraceTable t)
    {
        int n = t.Columns.Count;
        int time = -1;
        for (int c = 0; c < n && time < 0; c++)
            if (HasWord(t.Headers[c], TimeWords) && Increasing(t.Columns[c])) time = c;
        if (time < 0 && n > 1 && Increasing(t.Columns[0])) time = 0;
        int reading = -1;
        for (int c = 0; c < n && reading < 0; c++)
            if (c != time && HasWord(t.Headers[c], ReadingWords)) reading = c;
        if (reading < 0) reading = Enumerable.Range(0, n).FirstOrDefault(c => c != time, 0);
        if (reading == time) reading = -1;
        var unit = time >= 0 ? UnitOf(t.Headers[time], t.Columns[time]) : TraceTimeUnit.Microseconds;
        return new(time, unit, 1.0, reading);
    }

    /// <summary>A time column's unit: its name's "(s)", "ms" or "µs", or else its span (a shot lasts a few milliseconds: up
    /// to 1 is seconds, up to 200 milliseconds, more microseconds).</summary>
    public static TraceTimeUnit UnitOf(string header, double[] column)
    {
        string h = (header ?? "").ToLowerInvariant();
        if (h.Contains("µs") || h.Contains("μs") || h.Contains("usec") || Bracketed(h, "us")) return TraceTimeUnit.Microseconds;
        if (h.Contains("ms") || h.Contains("msec")) return TraceTimeUnit.Milliseconds;
        if (Bracketed(h, "s") || h.Contains("sec")) return TraceTimeUnit.Seconds;
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        foreach (var v in column) if (double.IsFinite(v)) { lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
        double span = hi - lo;
        return !double.IsFinite(span) || span <= 1 ? TraceTimeUnit.Seconds : span <= 200 ? TraceTimeUnit.Milliseconds : TraceTimeUnit.Microseconds;
    }

    static bool Bracketed(string h, string unit) => h.Contains("(" + unit + ")") || h.Contains("[" + unit + "]") || h == unit;

    static bool HasWord(string header, string[] words)
    {
        string h = (header ?? "").ToLowerInvariant();
        if (h.Length == 0) return false;
        var parts = h.Split([' ', '(', ')', '[', ']', '_', '-', '/', '.', ':'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var w in words)
            if (w.Length <= 3 ? parts.Any(p => p == w || (w == "ch" && p.StartsWith("ch") && p[2..].All(char.IsDigit))) : h.Contains(w)) return true;
        return false;
    }

    static bool Increasing(double[] c)
    {
        int seen = 0;
        double last = double.NegativeInfinity;
        foreach (var v in c)
        {
            if (!double.IsFinite(v)) continue;
            if (v <= last) return false;
            last = v; seen++;
        }
        return seen >= 2;
    }

    // ── mapping ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The trace the mapping picks out: rows with no number or a time that does not go forward dropped (and counted),
    /// time in ms from the first sample, thinned to <see cref="MaxPoints"/> keeping the highest reading, every value kept to 6
    /// significant digits. Throws <see cref="TraceFileException"/> when the mapping leaves too few samples.</summary>
    public static TraceSamples Apply(TraceTable t, TraceMapping m)
    {
        int n = t.Columns.Count;
        if (m.ReadingColumn < 0 || m.ReadingColumn >= n || m.TimeColumn >= n || m.TimeColumn == m.ReadingColumn)
            throw new TraceFileException("Traces.Csv.PickColumns");
        if (m.TimeColumn < 0 && !(double.IsFinite(m.SampleIntervalUs) && m.SampleIntervalUs > 0 && m.SampleIntervalUs <= 1e6))
            throw new TraceFileException("Traces.Csv.Interval");
        var reading = t.Columns[m.ReadingColumn];
        var time = m.TimeColumn >= 0 ? t.Columns[m.TimeColumn] : null;
        double scale = m.TimeUnit switch { TraceTimeUnit.Seconds => 1000, TraceTimeUnit.Milliseconds => 1, _ => 0.001 };
        var ts = new List<double>(t.Rows);
        var rs = new List<double>(t.Rows);
        int dropped = 0;
        double last = double.NegativeInfinity;
        for (int i = 0; i < t.Rows; i++)
        {
            double r = reading[i];
            double ms = time != null ? time[i] * scale : i * m.SampleIntervalUs * 0.001;
            if (!double.IsFinite(r) || !double.IsFinite(ms) || Math.Abs(r) > 1e12 || ms <= last) { dropped++; continue; }
            ts.Add(ms); rs.Add(r);
            last = ms;
        }
        if (ts.Count < MinSamples) throw new TraceFileException("Traces.Csv.TooFew");
        double t0 = ts[0];
        for (int i = 0; i < ts.Count; i++) ts[i] -= t0;
        if (!(ts[^1] > 0) || !double.IsFinite(ts[^1])) throw new TraceFileException("Traces.Csv.TooFew");
        int raw = ts.Count;
        var (tt, rr) = Thin(ts, rs, MaxPoints);
        for (int i = 0; i < tt.Length; i++) { tt[i] = Round6(tt[i]); rr[i] = Round6(rr[i]); }
        // rounding can make two close times equal: keep the time going forward
        var keepT = new List<double>(tt.Length);
        var keepR = new List<double>(tt.Length);
        for (int i = 0; i < tt.Length; i++)
            if (keepT.Count == 0 || tt[i] > keepT[^1]) { keepT.Add(tt[i]); keepR.Add(rr[i]); }
        if (keepT.Count < MinSamples) throw new TraceFileException("Traces.Csv.TooFew");
        return new(keepT.ToArray(), keepR.ToArray(), dropped, raw > MaxPoints, raw);
    }

    /// <summary>Every k-th sample so at most <paramref name="max"/> remain, and the highest one always.</summary>
    public static (double[] Time, double[] Reading) Thin(IReadOnlyList<double> t, IReadOnlyList<double> r, int max)
    {
        int n = t.Count;
        if (n <= max) return (t.ToArray(), r.ToArray());
        int peak = 0;
        for (int i = 1; i < n; i++) if (r[i] > r[peak]) peak = i;
        int k = (int)Math.Ceiling(n / (double)(max - 1));
        var idx = new List<int>(max);
        for (int i = 0; i < n; i += k) idx.Add(i);
        if (peak % k != 0) { idx.Add(peak); idx.Sort(); }
        return (idx.Select(i => t[i]).ToArray(), idx.Select(i => r[i]).ToArray());
    }

    public static double Round6(double v) => v == 0 || !double.IsFinite(v) ? v
        : double.Parse(v.ToString("G6", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    // ── text ────────────────────────────────────────────────────────────────────────────────────────────────────────────

    static List<string> SplitLines(string text)
    {
        var lines = new List<string>();
        int i = 0;
        while (i < text.Length && lines.Count <= MaxRows + 1000)
        {
            int j = text.IndexOfAny(['\r', '\n'], i);
            if (j < 0) { lines.Add(text[i..]); break; }
            lines.Add(text[i..j]);
            i = j + (text[j] == '\r' && j + 1 < text.Length && text[j + 1] == '\n' ? 2 : 1);
        }
        return lines;
    }

    /// <summary>The field separator: tab, semicolon, comma or spaces, the first that splits the last lines of the sample into
    /// the same number (two or more) of fields; none (one column) when nothing does.</summary>
    static char Delimiter(List<string> lines)
    {
        var sample = lines.Where(l => l.Trim().Length > 0).Take(400).ToList();
        if (sample.Count == 0) return ',';
        var tail = sample.Skip(sample.Count / 2).ToList();
        foreach (char d in new[] { '\t', ';', ',', ' ' })
        {
            var counts = tail.Select(l => Fields(l, d).Count).ToList();
            int mode = counts.GroupBy(c => c).OrderByDescending(g => g.Count()).First().Key;
            if (mode >= 2 && counts.Count(c => c == mode) >= Math.Max(1, (int)(0.8 * counts.Count))) return d;
        }
        return '\0';
    }

    static bool DecimalComma(List<string> lines, char delim)
    {
        int commas = 0, dots = 0;
        foreach (var l in lines.Take(2000))
            foreach (var f in Fields(l, delim))
            {
                string s = f.Trim();
                if (s.Length == 0 || !(char.IsDigit(s[^1]))) continue;
                if (s.Contains(',') && !s.Contains('.')) commas++;
                else if (s.Contains('.')) dots++;
            }
        return commas > dots;
    }

    /// <summary>A line's fields: quotes honoured ("" inside quotes is one quote), spaces around a field trimmed; with the
    /// space separator any run of spaces or tabs separates.</summary>
    public static List<string> Fields(string line, char delim)
    {
        var fields = new List<string>();
        if (delim == '\0' || line.Length > MaxLine) { fields.Add(line.Length > MaxLine ? "" : line.Trim()); return fields; }
        if (delim == ' ')
        {
            fields.AddRange(line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(Unquote));
            return fields;
        }
        var sb = new System.Text.StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char ch = line[i];
            if (quoted)
            {
                if (ch == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else quoted = false; }
                else sb.Append(ch);
            }
            else if (ch == '"') quoted = true;
            else if (ch == delim) { fields.Add(sb.ToString().Trim()); sb.Clear(); if (fields.Count > MaxColumns * 4) return fields; }
            else sb.Append(ch);
        }
        fields.Add(sb.ToString().Trim());
        return fields;
    }

    static string Unquote(string s) => s.Length >= 2 && s[0] == '"' && s[^1] == '"' ? s[1..^1] : s;

    static string Header(string s)
    {
        var clean = new string((s ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return clean.Length > MaxHeader ? clean[..MaxHeader] : clean;
    }

    static bool AllNumbers(List<string> fields, bool comma)
    {
        bool any = false;
        foreach (var f in fields)
        {
            if (f.Length == 0) continue;
            if (Number(f, comma) == null) return false;
            any = true;
        }
        return any;
    }

    /// <summary>A field as a finite number (decimal point, or decimal comma in a file that uses one), or null. No thousands
    /// separators, no units.</summary>
    public static double? Number(string field, bool comma)
    {
        string s = field.Trim();
        if (s.Length == 0 || s.Length > 40) return null;
        if (comma) { if (s.Contains('.')) return null; s = s.Replace(',', '.'); }
        else if (s.Contains(',')) return null;
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : null;
    }
}
