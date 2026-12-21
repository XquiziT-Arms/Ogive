using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>Find.json. What the user put on records across their data: tags, a colour label, and
/// "archived" (hidden from Find and its timeline, never deleted: the record stays in its own file, untouched, and shows
/// again when "Show archived" is on or it is taken out of the archive), plus the user's saved filters. A record is named by
/// the file it lives in (<see cref="FindMark.Sheet"/>, a side file's name or <see cref="Find.LoadSheet"/> for a GMP load)
/// and its id there; nothing is ever written into another side file or a .grtload.</summary>
public sealed class FindFile : SideDoc
{
    public List<FindMark> Marks { get; set; } = [];
    public List<SavedFilter> Filters { get; set; } = [];
}

/// <summary>The tags, colour and archive state of one record.</summary>
public sealed class FindMark : SideRecord
{
    public string Sheet { get; set; } = "";
    public string Id { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    /// <summary>One of <see cref="FindMarks.Colours"/>, or "" for none.</summary>
    public string Colour { get; set; } = "";
    public bool Archived { get; set; }
    /// <summary>When it was archived (stored as <see cref="EntryDates"/> keeps it), "" when it is not.</summary>
    public string ArchivedOn { get; set; } = "";
}

/// <summary>A search the user named and kept: the words, the files it looks in (none = all), a tag and a colour (""
/// = any), whether archived records show, and a date range (stored dates, "" = open).</summary>
public sealed class SavedFilter : SideRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Query { get; set; } = "";
    public List<string> Sheets { get; set; } = [];
    public string Tag { get; set; } = "";
    public string Colour { get; set; } = "";
    public bool WithArchived { get; set; }
    public string From { get; set; } = "";
    public string To { get; set; } = "";
}

public static class FindMarks
{
    public const string Name = "find";
    public const int Schema = 1;
    public const string Red = "red", Orange = "orange", Yellow = "yellow", Green = "green", Blue = "blue", Purple = "purple";
    public static readonly string[] Colours = [Red, Orange, Yellow, Green, Blue, Purple];
    /// <summary>The most marks and saved filters kept, tags on one record, and letters in a tag or a name.</summary>
    public const int MaxMarks = 100_000, MaxFilters = 200, MaxTags = 30, MaxTagLength = 60, MaxNameLength = 120, MaxQueryLength = 500;

    public static readonly SideKind<FindFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<FindFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>A tag as it is kept: trimmed, one line, no longer than <see cref="MaxTagLength"/>; "" when nothing is left.</summary>
    public static string CleanTag(string? tag)
    {
        string t = string.Join(" ", (tag ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return t.Length > MaxTagLength ? t[..MaxTagLength] : t;
    }

    static string Clip(string? s, int max) => (s ??= "").Length > max ? s[..max] : s;

    /// <summary>The mark of a record, or null when it has none.</summary>
    public static FindMark? MarkOf(FindFile f, string sheet, string id) =>
        f.Marks.FirstOrDefault(m => m.Sheet == sheet && m.Id == id);

    /// <summary>Whether a record is archived (for a sheet that wants to grey it out or hide it); false when find.json is
    /// missing or cannot be read. Read only.</summary>
    public static bool IsArchived(SideStore store, string sheet, string id) =>
        store.PeekGood(Kind) is { } f && MarkOf(f, sheet, id) is { Archived: true };

    /// <summary>After every read: no nulls, one mark per record (the last), marks with nothing on them dropped, tags
    /// cleaned and unique (case ignored), colours one of <see cref="Colours"/>, saved filters with unique ids and names.</summary>
    public static void Tidy(FindFile f)
    {
        var seen = new Dictionary<(string, string), int>();
        var marks = new List<FindMark>();
        foreach (var m in (f.Marks ?? []).Where(m => m != null))
        {
            m.Sheet = Clip(m.Sheet, 64).Trim();
            m.Id = Clip(m.Id, 4096);
            if (m.Sheet.Length == 0 || m.Id.Length == 0) continue;
            var tags = new List<string>();
            foreach (var t in m.Tags ?? [])
            {
                string c = CleanTag(t);
                if (c.Length > 0 && tags.Count < MaxTags && !tags.Contains(c, StringComparer.OrdinalIgnoreCase)) tags.Add(c);
            }
            m.Tags = tags;
            if (!Colours.Contains(m.Colour ?? "")) m.Colour = "";
            m.Colour ??= "";
            m.ArchivedOn = m.Archived ? Clip(m.ArchivedOn, 32) : "";
            if (m.Tags.Count == 0 && m.Colour.Length == 0 && !m.Archived) continue;
            if (seen.TryGetValue((m.Sheet, m.Id), out int at)) marks[at] = m;
            else { seen[(m.Sheet, m.Id)] = marks.Count; marks.Add(m); }
        }
        f.Marks = marks.Count > MaxMarks ? marks[^MaxMarks..] : marks;
        var ids = new HashSet<string>();
        var filters = new List<SavedFilter>();
        foreach (var s in (f.Filters ?? []).Where(s => s != null))
        {
            if (string.IsNullOrWhiteSpace(s.Id) || !ids.Add(s.Id)) { s.Id = NewId(); ids.Add(s.Id); }
            s.Name = Clip(s.Name, MaxNameLength).Trim();
            if (s.Name.Length == 0) s.Name = "…";
            s.Query = Clip(s.Query, MaxQueryLength);
            s.Sheets = (s.Sheets ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => Clip(x, 64)).Distinct().Take(64).ToList();
            s.Tag = CleanTag(s.Tag);
            if (!Colours.Contains(s.Colour ?? "")) s.Colour = "";
            s.Colour ??= "";
            s.From = EntryDates.Parse(s.From) is { } from ? EntryDates.Stored(from) : "";
            s.To = EntryDates.Parse(s.To) is { } to ? EntryDates.Stored(to) : "";
            if (filters.Count < MaxFilters) filters.Add(s);
        }
        f.Filters = filters;
    }

    static bool Broken(Exception e) => e is JsonException or InvalidOperationException or FormatException or OverflowException;

    /// <summary>Keeps every mark and saved filter that reads on its own.</summary>
    static FindFile? Salvage(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        var f = new FindFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (root.TryGetProperty("marks", out var marks) && marks.ValueKind == JsonValueKind.Array)
            foreach (var item in marks.EnumerateArray())
                if (One<FindMark>(item) is { } m) f.Marks.Add(m);
        if (root.TryGetProperty("filters", out var filters) && filters.ValueKind == JsonValueKind.Array)
            foreach (var item in filters.EnumerateArray())
                if (One<SavedFilter>(item) is { } x) f.Filters.Add(x);
        return f.Marks.Count + f.Filters.Count > 0 ? f : null;
    }

    static T? One<T>(JsonElement item) where T : class
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        try { return item.Deserialize<T>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { return null; }
    }
}
