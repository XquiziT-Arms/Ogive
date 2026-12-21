namespace Ogive.Core;

/// <summary>A chart's data as a table and as a few sentences, built from the very numbers the
/// chart draws (never written by hand), for its "Show as table" view and for a screen reader. Every cell is already
/// in the user's language and units.</summary>
public sealed class ChartTable
{
    /// <summary>The most rows a table lists; a longer series is thinned to evenly spaced points that keep its first,
    /// last, lowest and highest ones, and the words say how many are shown.</summary>
    public const int MaxRows = 60;

    public IReadOnlyList<string> Columns { get; init; } = [];
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; init; } = [];
    /// <summary>The rows there were before thinning.</summary>
    public int Total { get; init; }
    public IReadOnlyList<string> Words { get; init; } = [];

    public bool IsEmpty => Rows.Count == 0;
    public bool Thinned => Total > Rows.Count;
    public string Description => string.Join(" ", Words);
    public static ChartTable Empty => new() { Words = [Loc.T("Access.Words.Empty")] };

    /// <summary>A row as a screen reader says it: "column: value" for every filled cell.</summary>
    public string Spoken(int row) => row < 0 || row >= Rows.Count ? "" :
        string.Join(", ", Columns.Zip(Rows[row]).Where(c => c.Second.Length > 0).Select(c => ChartWords.Pair(c.First, c.Second)));

    /// <summary>The table as tab-separated text, header first.</summary>
    public string Text() => string.Join("\n", new[] { Columns }.Concat(Rows).Select(r => string.Join("\t", r)));
}

/// <summary>One line of an x–y chart: its name (empty for a chart of one line) and its points in drawing order.</summary>
public sealed record ChartLine(string Name, IReadOnlyList<(double X, double Y)> Points);

/// <summary>An axis of an x–y chart: what it is, its unit and how many decimals its numbers show.</summary>
public sealed record ChartAxis(string Name, string Unit, int Decimals);

/// <summary>Builds <see cref="ChartTable"/>s: the generic one for x–y lines, and the pieces the other charts use.</summary>
public static class ChartWords
{
    public static string Num(double v, int decimals) =>
        double.IsFinite(v) ? v.ToString("N" + Math.Clamp(decimals, 0, 6), Loc.Culture) : "–";

    public static string Value(double v, int decimals, string unit) =>
        unit.Length > 0 && double.IsFinite(v) ? $"{Num(v, decimals)} {unit}" : Num(v, decimals);

    public static string Value(double? v, int decimals, string unit) => v is { } x ? Value(x, decimals, unit) : "";

    /// <summary>"label: value" in the language's own punctuation.</summary>
    public static string Pair(string label, string value) => label.Length == 0 ? value : Loc.F("Access.Words.Pair", label, value);

    /// <summary>A sentence: a capital first letter and the language's full stop (unless it has one).</summary>
    static string Sentence(string s)
    {
        if (s.Length == 0) return s;
        string stop = Loc.T("Access.Words.Stop");
        s = char.ToUpper(s[0], Loc.Culture) + s[1..];
        return s.EndsWith(stop, StringComparison.Ordinal) || s.EndsWith('.') ? s : s + stop;
    }

    /// <summary>Words alone, no rows (a chart that is already a table, as the heat grid is).</summary>
    public static ChartTable Only(IEnumerable<string> words) =>
        new() { Words = words.Where(w => w.Length > 0).Select(Sentence).ToList() };

    /// <summary>The indices a long run of <paramref name="count"/> points keeps: evenly spaced, with the first, the last
    /// and the given ones (the lowest and highest).</summary>
    public static IReadOnlyList<int> Thin(int count, int most, params int[] keep)
    {
        if (count <= most) return Enumerable.Range(0, count).ToList();
        most = Math.Max(2, most);
        var set = new SortedSet<int>(keep.Where(k => k >= 0 && k < count)) { 0, count - 1 };
        int room = most - set.Count;
        for (int i = 0; i < room; i++) set.Add((int)Math.Round((i + 1) * (count - 1.0) / (room + 1)));
        return set.ToList();
    }

    /// <summary>One sentence for a line: its points, the span of x, and where it is lowest and highest.</summary>
    public static string LineWords(string name, IReadOnlyList<(double X, double Y)> pts, ChartAxis x, ChartAxis y) =>
        LineWords(name, pts, v => Value(v, x.Decimals, x.Unit), v => Value(v, y.Decimals, y.Unit), y.Name);

    /// <summary>One sentence for a line, its x and y numbers written by the given functions (a date, a range).</summary>
    public static string LineWords(string name, IReadOnlyList<(double X, double Y)> pts, Func<double, string> fx, Func<double, string> fy, string yName)
    {
        var ok = pts.Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y)).ToList();
        string head = name.Length > 0 ? name : yName;
        if (ok.Count == 0) return Sentence(Pair(head, Loc.T("Access.Words.Empty").TrimEnd('.')));
        var lo = ok.MinBy(p => p.Y);
        var hi = ok.MaxBy(p => p.Y);
        var parts = new List<string>
        {
            Loc.F("Access.Words.Points", ok.Count),
            Loc.F("Access.Words.Span", fx(ok.Min(p => p.X)), fx(ok.Max(p => p.X))),
        };
        if (ok.Count > 1 && hi.Y > lo.Y)
        {
            parts.Add(Loc.F("Access.Words.Lowest", fy(lo.Y), fx(lo.X)));
            parts.Add(Loc.F("Access.Words.Highest", fy(hi.Y), fx(hi.X)));
        }
        else parts.Add(Pair(yName, fy(lo.Y)));
        return Sentence(Pair(head, string.Join(", ", parts)));
    }

    /// <summary>The decimals a set of numbers needs to tell its points apart: about a twentieth of its range, at most
    /// <paramref name="most"/>.</summary>
    public static int Places(IEnumerable<double> values, int most = 3)
    {
        var v = values.Where(double.IsFinite).ToList();
        if (v.Count == 0) return 0;
        double range = v.Max() - v.Min(), mag = range > 0 ? range : Math.Abs(v[0]);
        if (!(mag > 0) || !double.IsFinite(mag)) return 0;
        return Math.Clamp((int)Math.Ceiling(-Math.Log10(mag / 20)), 0, most);
    }

    /// <summary>The table and words of a chart of x–y lines: one row per point (the line's name first when there is
    /// more than one line), and a sentence per line after a count of the lines; <paramref name="extra"/> sentences
    /// (a limit, a mark) come last.</summary>
    public static ChartTable Lines(IReadOnlyList<ChartLine> lines, ChartAxis x, ChartAxis y, IEnumerable<string>? extra = null)
    {
        var shown = lines.Where(l => l.Points.Count > 0).ToList();
        if (shown.Count == 0) return ChartTable.Empty;
        bool many = shown.Count > 1;
        var words = new List<string>();
        if (many) words.Add(Sentence(Loc.F("Access.Words.Lines", shown.Count)));
        words.AddRange(shown.Select(l => LineWords(l.Name, l.Points, x, y)));
        var rows = new List<IReadOnlyList<string>>();
        int total = 0, each = Math.Max(8, ChartTable.MaxRows / shown.Count);
        foreach (var l in shown)
        {
            total += l.Points.Count;
            int lo = -1, hi = -1;
            for (int i = 0; i < l.Points.Count; i++)
            {
                if (!double.IsFinite(l.Points[i].Y)) continue;
                if (lo < 0 || l.Points[i].Y < l.Points[lo].Y) lo = i;
                if (hi < 0 || l.Points[i].Y > l.Points[hi].Y) hi = i;
            }
            foreach (int i in Thin(l.Points.Count, each, lo, hi))
            {
                var (px, py) = l.Points[i];
                var cells = new List<string>();
                if (many) cells.Add(l.Name);
                cells.Add(Value(px, x.Decimals, x.Unit));
                cells.Add(Value(py, y.Decimals, y.Unit));
                rows.Add(cells);
            }
        }
        if (extra != null) words.AddRange(extra.Where(e => e.Length > 0).Select(Sentence));
        var t = new ChartTable { Columns = Head(many, x, y), Rows = rows, Total = total, Words = words };
        return WithShown(t);
    }

    static List<string> Head(bool many, ChartAxis x, ChartAxis y)
    {
        var h = new List<string>();
        if (many) h.Add(Loc.T("Access.Col.Line"));
        h.Add(x.Name.Length > 0 ? x.Name : Loc.T("Access.Col.At"));
        h.Add(y.Name.Length > 0 ? y.Name : Loc.T("Access.Col.Value"));
        return h;
    }

    /// <summary>A table of given columns and rows, with the words given (a sentence each).</summary>
    public static ChartTable Table(IReadOnlyList<string> columns, IReadOnlyList<IReadOnlyList<string>> rows, IEnumerable<string> words)
    {
        if (rows.Count == 0) return ChartTable.Empty;
        var keep = Thin(rows.Count, ChartTable.MaxRows);
        return WithShown(new ChartTable
        {
            Columns = columns,
            Rows = keep.Select(i => rows[i]).ToList(),
            Total = rows.Count,
            Words = words.Where(w => w.Length > 0).Select(Sentence).ToList(),
        });
    }

    static ChartTable WithShown(ChartTable t) => !t.Thinned ? t : new ChartTable
    {
        Columns = t.Columns, Rows = t.Rows, Total = t.Total,
        Words = [.. t.Words, Sentence(Loc.F("Access.Words.Shown", t.Rows.Count, t.Total))],
    };

    /// <summary>"highest: value at label" and "lowest: …" over labelled values (a category chart's bars or rows).</summary>
    public static IEnumerable<string> HighLow(IEnumerable<(string Label, double Value)> values, int decimals, string unit)
    {
        var ok = values.Where(v => double.IsFinite(v.Value)).ToList();
        if (ok.Count == 0) yield break;
        var lo = ok.MinBy(v => v.Value);
        var hi = ok.MaxBy(v => v.Value);
        if (ok.Count > 1 && hi.Value > lo.Value)
        {
            yield return Loc.F("Access.Words.Lowest", Value(lo.Value, decimals, unit), lo.Label);
            yield return Loc.F("Access.Words.Highest", Value(hi.Value, decimals, unit), hi.Label);
        }
    }
}
