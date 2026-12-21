using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>One thing Find can show: a record in one of the user's side files, or a GMP load. <see cref="Sheet"/> is the
/// side file's name (or <see cref="Find.LoadSheet"/>), <see cref="Part"/> the list it is in ("guns", "guns.checks"),
/// <see cref="Id"/> its id there (for a load, its full path). <see cref="Date"/> is a stored date ("yyyy-mm-dd") or "".
/// <see cref="LoadPath"/> is the load it belongs to, when it names one.</summary>
public sealed record FindRecord(string Sheet, string Part, string Id, string Title, string Detail, string Date, string? LoadPath);

/// <summary>A record that matched a search; a lower <see cref="Score"/> matched better.</summary>
public sealed record FindHit(string Sheet, string Part, string Id, string Title, string Detail, string Date, string? LoadPath, int Score)
{
    public FindHit(FindRecord r, int score) : this(r.Sheet, r.Part, r.Id, r.Title, r.Detail, r.Date, r.LoadPath, score) { }
}

/// <summary>What a search is narrowed to: the files it looks in (null or empty = all), a tag and a colour (null or "" =
/// any), archived records shown or not, and stored dates from and to (inclusive; "" = open). A record with no date is
/// left out when a date range is set.</summary>
public sealed record FindFilter(IReadOnlyCollection<string>? Sheets = null, string? Tag = null, string? Colour = null,
    bool WithArchived = false, string From = "", string To = "");

/// <summary>Everything the user wrote, in one index. Each side file is read raw (bounded, read only,
/// never renamed or written: a damaged one is left for its own sheet to deal with and named in <see cref="Unread"/>), and
/// every record in it is found by its shape, not by its type, so a file a later round adds is searched with no change
/// here: an object in a list counts when it has an id, a name, a note, a date or a load. Its words are its text values
/// (ids, paths, fingerprints and hashes left out); a record inside another one carries its parent's name too. GMP loads
/// come in through GMP's own reader (<see cref="GrtLoadFile"/>, <see cref="Notes"/>): caliber, bullet, powder, file name,
/// note titles and texts. The index keeps every distinct word once with the records it is in, so a search scans words,
/// not records.</summary>
public sealed class FindIndex
{
    public IReadOnlyList<FindRecord> Records => _records;
    /// <summary>Side files that are there but could not be read (their names).</summary>
    public IReadOnlyList<string> Unread => _unread;

    readonly List<FindRecord> _records = [];
    readonly List<string> _unread = [];
    internal readonly List<string> Words = [];
    internal readonly List<List<int>> Postings = [];
    readonly Dictionary<string, int> _wordIds = new(StringComparer.Ordinal);
    readonly Dictionary<(string, string), int> _byKey = [];

    /// <summary>The record with this sheet and id, or null.</summary>
    public FindRecord? Get(string sheet, string id) => _byKey.TryGetValue((sheet, id), out int i) ? _records[i] : null;

    internal int IndexOf(string sheet, string id) => _byKey.TryGetValue((sheet, id), out int i) ? i : -1;

    /// <summary>Indexes every side file in the store and the given GMP loads (missing ones are skipped).</summary>
    public static FindIndex Build(SideStore store, IEnumerable<string>? loadPaths = null, CancellationToken cancel = default)
    {
        var index = new FindIndex();
        foreach (var name in Find.SideNames)
        {
            cancel.ThrowIfCancellationRequested();
            string file = store.PathOf(name);
            if (!File.Exists(file)) continue;
            using var doc = Parse(file) ?? Parse(SideStore.BakOf(file));
            if (doc == null) { index._unread.Add(name); continue; }
            new Walker(index, name).Root(doc.RootElement);
        }
        if (loadPaths != null)
            foreach (var path in loadPaths.Distinct(StringComparer.Ordinal))
            {
                cancel.ThrowIfCancellationRequested();
                if (FindLoads.Read(path) is { } load) index.Add(load.Record, load.Text);
            }
        return index;
    }

    static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 64 };

    static JsonDocument? Parse(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var bytes = BoundedFile.ReadAllBytes(file, SideStore.MaxBytes);
            ReadOnlyMemory<byte> mem = bytes;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) mem = mem[3..];
            var doc = JsonDocument.Parse(mem, Lenient);
            if (doc.RootElement.ValueKind == JsonValueKind.Object) return doc;
            doc.Dispose();
            return null;
        }
        catch (Exception e) when (e is not OutOfMemoryException and not StackOverflowException) { return null; }
    }

    internal void Add(FindRecord r, string text)
    {
        if (_byKey.ContainsKey((r.Sheet, r.Id))) return;   // the first one wins (a hand-made file with a repeated id)
        int at = _records.Count;
        _records.Add(r);
        _byKey[(r.Sheet, r.Id)] = at;
        foreach (var w in FindText.Words(FindText.Fold(text)))
        {
            string word = w.Length > 256 ? w[..256] : w;
            if (!_wordIds.TryGetValue(word, out int id))
            {
                id = Words.Count;
                _wordIds[word] = id;
                Words.Add(word);
                Postings.Add([]);
            }
            var list = Postings[id];
            if (list.Count == 0 || list[^1] != at) list.Add(at);
        }
    }

    /// <summary>Walks one side file's JSON.</summary>
    sealed class Walker(FindIndex index, string sheet)
    {
        const int MaxText = 4096, MaxDepth = 12;
        static readonly string[] TitleKeys = ["name", "title", "what", "label", "cartridge", "model", "thrower", "match", "place", "powder", "bullet"];
        static readonly string[] DateKeys = ["date", "saved", "day", "at", "doneDate", "from", "when"];
        static readonly string[] NoteKeys = ["notes", "note", "text", "comment"];
        static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase) { "id", "fingerprint", "path", "hash", "schema", "file", "folder" };
        static readonly Regex Iso = new(@"^\d{4}-\d{2}-\d{2}", RegexOptions.CultureInvariant);

        int _count;

        public void Root(JsonElement root)
        {
            foreach (var p in root.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.Array) List(p.Value, p.Name, null, null, 0);
        }

        void List(JsonElement arr, string part, string? parentTitle, string? parentLoad, int depth)
        {
            int i = 0;
            foreach (var item in arr.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && IsRecord(item, depth > 0)) Record(item, part, i, parentTitle, parentLoad, depth);
                i++;
            }
        }

        static string Str(JsonElement o, string key) =>
            o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        static bool IsRecord(JsonElement o, bool nested)
        {
            bool id = Str(o, "id").Length > 0;
            bool words = TitleKeys.Any(k => Str(o, k).Trim().Length > 0) || NoteKeys.Any(k => Str(o, k).Trim().Length > 0);
            bool date = DateKeys.Any(k => Iso.IsMatch(Str(o, k)));
            bool load = o.TryGetProperty("load", out var l) && l.ValueKind == JsonValueKind.Object;
            return nested ? id && (words || date || load) : id || words || date || load;
        }

        static string? DateOf(JsonElement o)
        {
            foreach (var k in DateKeys)
                if (Str(o, k) is { Length: >= 10 } s && Iso.IsMatch(s) && EntryDates.Parse(s[..10]) != null) return s[..10];
            return null;
        }

        /// <summary>The newest date anywhere inside (for a record with no date of its own).</summary>
        static string NewestInside(JsonElement o, int depth)
        {
            string best = "";
            if (depth > MaxDepth) return best;
            foreach (var p in o.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.Array) continue;
                foreach (var item in p.Value.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    string d = DateOf(item) ?? NewestInside(item, depth + 1);
                    if (string.CompareOrdinal(d, best) > 0) best = d;
                }
            }
            return best;
        }

        void Record(JsonElement o, string part, int at, string? parentTitle, string? parentLoad, int depth)
        {
            if (++_count > 500_000) return;
            string? loadPath = parentLoad, loadName = null, loadDetail = null;
            if (o.TryGetProperty("load", out var l) && l.ValueKind == JsonValueKind.Object)
            {
                if (Str(l, "path") is { Length: > 0 } p) loadPath = p;
                loadName = Str(l, "fileName");
                loadDetail = string.Join(" · ", new[] { Str(l, "caliber"), Str(l, "bullet"), Str(l, "powder") }.Where(s => s.Trim().Length > 0));
            }
            string id = Str(o, "id");
            if (id.Length == 0) id = depth == 0 && loadPath is { Length: > 0 } ? "load:" + loadPath : $"{part}#{at}";
            string note = NoteKeys.Select(k => Str(o, k)).FirstOrDefault(s => s.Trim().Length > 0) ?? "";
            string title = TitleKeys.Select(k => Str(o, k)).FirstOrDefault(s => s.Trim().Length > 0)
                ?? (loadName is { Length: > 0 } ? loadName : null)
                ?? parentTitle
                ?? Line(note, 60);
            string detail = parentTitle != null && parentTitle != title ? parentTitle
                : loadDetail is { Length: > 0 } && loadDetail != title ? loadDetail
                : Line(note, 120) is var n && n != title ? n : "";
            string date = DateOf(o) ?? NewestInside(o, 0);

            var text = new System.Text.StringBuilder();
            if (parentTitle != null) text.Append(parentTitle).Append(' ');
            Text(o, text, 0);
            index.Add(new FindRecord(sheet, part, id, title.Trim(), detail.Trim(), date, loadPath is { Length: > 0 } ? loadPath : null), text.ToString());

            if (depth >= MaxDepth) return;
            foreach (var p in o.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.Array)
                    List(p.Value, part + "." + p.Name, title.Trim().Length > 0 ? title.Trim() : parentTitle, loadPath, depth + 1);
        }

        /// <summary>The words of a record: its text values and those of what is inside it that is not a record of its own.</summary>
        static void Text(JsonElement o, System.Text.StringBuilder text, int depth)
        {
            if (depth > MaxDepth) return;
            foreach (var p in o.EnumerateObject())
            {
                if (Skip.Contains(p.Name) || p.Name.EndsWith("Id", StringComparison.Ordinal) || p.Name.EndsWith("Ids", StringComparison.Ordinal)) continue;
                var v = p.Value;
                switch (v.ValueKind)
                {
                    case JsonValueKind.String:
                        if (v.GetString() is { Length: > 0 and <= MaxText } s) text.Append(s).Append(' ');
                        break;
                    case JsonValueKind.Object:
                        Text(v, text, depth + 1);
                        break;
                    case JsonValueKind.Array:
                        foreach (var item in v.EnumerateArray())
                        {
                            if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 and <= MaxText } t) text.Append(t).Append(' ');
                            else if (item.ValueKind == JsonValueKind.Object && !IsRecord(item, true)) Text(item, text, depth + 1);
                        }
                        break;
                }
            }
        }
    }

    internal static string Line(string text, int max)
    {
        string first = text.Split('\n', 2)[0].Trim();
        return first.Length > max ? first[..max].TrimEnd() + "…" : first;
    }
}

/// <summary>GMP loads for Find, read with GMP's own reader and kept by path, size and time written, so a search that
/// is run again does not open every load again. Read only.</summary>
public static class FindLoads
{
    public sealed record Entry(FindRecord Record, string Text);

    static readonly ConcurrentDictionary<string, (long Size, DateTime Written, Entry? Entry)> Cache = new(StringComparer.Ordinal);

    public static Entry? Read(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            string full = Path.GetFullPath(path);
            var info = new FileInfo(full);
            if (!info.Exists) return null;
            if (Cache.TryGetValue(full, out var hit) && hit.Size == info.Length && hit.Written == info.LastWriteTimeUtc) return hit.Entry;
            Entry? entry = null;
            if (GrtLoadFile.IsLoadPath(full) && !PlainFile.IsSomethingElse(full))
            {
                var doc = GrtLoadFile.Open(full);
                var id = LoadLinks.IdentityOf(doc, full);
                var notes = Notes.List(doc);
                string date = notes.Select(n => n.Date).Where(d => d != null).Select(d => d!.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                    .DefaultIfEmpty(EntryDates.Stored(info.LastWriteTime.Date)).Max()!;
                string detail = string.Join(" · ", new[] { id.Caliber, id.Bullet, id.Powder }.Where(s => s.Length > 0));
                var text = string.Join(" ", new[] { id.FileName, id.Caliber, id.Bullet, id.Powder }.Concat(notes.SelectMany(n => new[] { n.Title, n.Text })));
                entry = new(new FindRecord(Find.LoadSheet, "", full, id.FileName, detail, date, full), text);
            }
            Cache[full] = (info.Length, info.LastWriteTimeUtc, entry);
            return entry;
        }
        catch (Exception e) when (e is not OutOfMemoryException and not StackOverflowException) { return null; }
    }
}

/// <summary>The search. A small public surface for other sheets: <see cref="Search"/> takes an index,
/// the words typed and a filter and gives hits that name their file (<see cref="FindHit.Sheet"/>) and id.</summary>
public static class Find
{
    /// <summary>The sheet name of a GMP load (its id is its full path).</summary>
    public const string LoadSheet = "load";

    /// <summary>Every side file Find reads: every side kind there is (<see cref="SideKinds.All"/>, held by a test to
    /// package.sh's must-not list) without find.json itself, in name order. Taken from the one list so a
    /// later round's side file (db-changes.json was the first) is searched without being added here by hand.</summary>
    public static readonly IReadOnlyList<string> SideNames =
        SideKinds.All.Select(k => k.Name).Where(n => n != FindMarks.Name).Order(StringComparer.Ordinal).ToList();

    /// <summary>The records that match every word typed (each with typos allowed by its length), narrowed by the filter
    /// and the user's marks (archived records left out unless the filter shows them); best match first, then newest.
    /// No words gives every record the filter lets through, newest first. A word also matches a record's tags.</summary>
    public static IReadOnlyList<FindHit> Search(FindIndex index, string? query, FindFilter? filter = null, FindFile? marks = null, int max = 1000)
    {
        filter ??= new();
        var words = FindText.Words(FindText.Fold(query)).Distinct().ToList();
        var markOf = new Dictionary<(string, string), FindMark>();
        if (marks != null) foreach (var m in marks.Marks) markOf[(m.Sheet, m.Id)] = m;

        int n = index.Records.Count;
        int[]? score = null;
        if (words.Count > 0)
        {
            score = new int[n];
            bool[] alive = new bool[n];
            Array.Fill(alive, true);
            foreach (var q in words)
            {
                var best = new int[n];
                Array.Fill(best, int.MaxValue);
                for (int w = 0; w < index.Words.Count; w++)
                {
                    int s = FindText.Match(q, index.Words[w]);
                    if (s < 0) continue;
                    foreach (int r in index.Postings[w]) if (s < best[r]) best[r] = s;
                }
                foreach (var (key, m) in markOf)   // tags are words of the record too
                {
                    int r = index.IndexOf(key.Item1, key.Item2);
                    if (r < 0) continue;
                    foreach (var t in m.Tags)
                        foreach (var tw in FindText.Words(FindText.Fold(t)))
                            if (FindText.Match(q, tw) is >= 0 and var s && s < best[r]) best[r] = s;
                }
                for (int r = 0; r < n; r++)
                {
                    if (best[r] == int.MaxValue) alive[r] = false;
                    else score[r] += best[r];
                }
            }
            for (int r = 0; r < n; r++) if (!alive[r]) score[r] = -1;
        }

        string tag = FindMarks.CleanTag(filter.Tag);
        bool ranged = filter.From.Length > 0 || filter.To.Length > 0;
        var hits = new List<FindHit>();
        for (int r = 0; r < n; r++)
        {
            if (score != null && score[r] < 0) continue;
            var rec = index.Records[r];
            if (filter.Sheets is { Count: > 0 } sheets && !sheets.Contains(rec.Sheet)) continue;
            markOf.TryGetValue((rec.Sheet, rec.Id), out var mark);
            if (mark is { Archived: true } && !filter.WithArchived) continue;
            if (tag.Length > 0 && (mark == null || !mark.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))) continue;
            if (!string.IsNullOrEmpty(filter.Colour) && mark?.Colour != filter.Colour) continue;
            if (ranged && (rec.Date.Length == 0
                || (filter.From.Length > 0 && string.CompareOrdinal(rec.Date, filter.From) < 0)
                || (filter.To.Length > 0 && string.CompareOrdinal(rec.Date, filter.To) > 0))) continue;
            hits.Add(new FindHit(rec, score?[r] ?? 0));
        }
        hits.Sort((a, b) =>
        {
            int c = a.Score.CompareTo(b.Score);
            if (c == 0) c = string.CompareOrdinal(b.Date, a.Date);
            if (c == 0) c = string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase);
            return c;
        });
        return hits.Count > max ? hits.GetRange(0, max) : hits;
    }

    /// <summary>Hits by month for a timeline: newest month first, each month's hits newest first; undated hits last
    /// (key "").</summary>
    public static IReadOnlyList<(string Month, IReadOnlyList<FindHit> Hits)> Timeline(IEnumerable<FindHit> hits) =>
        hits.GroupBy(h => h.Date.Length >= 7 ? h.Date[..7] : "")
            .OrderBy(g => g.Key.Length == 0 ? 1 : 0).ThenByDescending(g => g.Key, StringComparer.Ordinal)
            .Select(g => (g.Key, (IReadOnlyList<FindHit>)g.OrderByDescending(h => h.Date, StringComparer.Ordinal).ThenBy(h => h.Title, StringComparer.CurrentCultureIgnoreCase).ToList()))
            .ToList();
}
