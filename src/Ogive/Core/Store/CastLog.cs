using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>Cast.json. The user's alloy log (one entry per casting: the mix, its hardness, how it was
/// cooled, the date, the size it was sized to, gas check and lube or powder coat, and the bullet lot its weights go
/// into), the barrel slugs it is sized against (throat and groove), and the leading notes kept per load. Never inside a
/// load's own file; the weights themselves are in bullets.json.</summary>
public sealed class CastFile : SideDoc
{
    public List<CastEntry> Casts { get; set; } = [];
    public List<CastSlug> Slugs { get; set; } = [];
    public List<CastLoad> Loads { get; set; } = [];
}

/// <summary>One casting in the alloy log. Sizes in m (GMP's base unit); a value not known is null.</summary>
public sealed class CastEntry : SideRecord
{
    public const string Water = "water", Air = "air", NoCooling = "";
    public static readonly IReadOnlyList<string> Coolings = [Water, Air, NoCooling];
    public const string NoCoat = "none", Lube = "lube", PowderCoat = "powder";
    public static readonly IReadOnlyList<string> Coats = [NoCoat, Lube, PowderCoat];

    public string Id { get; set; } = "";
    /// <summary>The alloy as the user writes it ("wheel weights + 2% tin").</summary>
    public string Mix { get; set; } = "";
    /// <summary>Brinell hardness the user measured (or was told); null when not known.</summary>
    public double? Bhn { get; set; }
    /// <summary>How the bullets were cooled from the mould: water-dropped, air-cooled, or not said ("").</summary>
    public string Cooling { get; set; } = NoCooling;
    /// <summary>"yyyy-MM-dd", as GMP stores a date; "" when not known.</summary>
    public string Date { get; set; } = "";
    /// <summary>The diameter the bullets were sized to.</summary>
    public double? SizedM { get; set; }
    /// <summary>The slug (<see cref="CastSlug.Id"/>) the size is held against; "" when none.</summary>
    public string Slug { get; set; } = "";
    public bool GasCheck { get; set; }
    /// <summary>Lubed, powder coated or neither.</summary>
    public string Coat { get; set; } = NoCoat;
    /// <summary>The lube's or coating's name, as the user writes it.</summary>
    public string CoatName { get; set; } = "";
    /// <summary>The bullet lot (bullets.json) the measured weights go into; "" until the first weight.</summary>
    public string BulletLot { get; set; } = "";
    public string Notes { get; set; } = "";
}

/// <summary>A barrel slugged: the throat and groove diameters the user measured.</summary>
public sealed class CastSlug : SideRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double? ThroatM { get; set; }
    public double? GrooveM { get; set; }
    public string Date { get; set; } = "";
}

/// <summary>The leading notes of one load (found by its link, as the lots).</summary>
public sealed class CastLoad : SideRecord
{
    public LoadLink Load { get; set; } = new();
    public List<LeadingNote> Notes { get; set; } = [];
}

/// <summary>What the user saw in the bore after shooting a load: how much leading and where, and with which casting.</summary>
public sealed class LeadingNote : SideRecord
{
    public const string None = "none", Light = "light", Heavy = "heavy";
    public static readonly IReadOnlyList<string> Levels = [None, Light, Heavy];

    public string Id { get; set; } = "";
    public string Date { get; set; } = "";
    public string Level { get; set; } = None;
    /// <summary>The casting shot (<see cref="CastEntry.Id"/>), "" when none; its mix is kept too, so the note reads after
    /// the casting is gone.</summary>
    public string Cast { get; set; } = "";
    public string Mix { get; set; } = "";
    public string Text { get; set; } = "";
}

public static class CastLog
{
    public const string Name = "cast";
    public const int Schema = 1;
    /// <summary>A hardness above this (BHN) is a typo: harder than any lead alloy cast for bullets.</summary>
    public const double MaxBhn = 60;
    /// <summary>A diameter larger than this (m, about 1 inch) is a typo.</summary>
    public const double MaxDiameterM = 0.0254;
    /// <summary>The most castings, slugs, loads and notes a load kept.</summary>
    public const int MaxRecords = 10_000;
    /// <summary>The longest text kept in one box.</summary>
    public const int MaxText = 4_000;

    public static readonly SideKind<CastFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<CastFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    public static bool BhnOk(double b) => double.IsFinite(b) && b > 0 && b <= MaxBhn;
    public static bool DiameterOk(double m) => double.IsFinite(m) && m > 0 && m <= MaxDiameterM;

    static string Cut(string? s) => s == null ? "" : s.Length > MaxText ? s[..MaxText] : s;

    /// <summary>After every read: no nulls, ids unique, values in range (else none), known kinds, a slug that is gone
    /// cleared, one record per load path and none without notes.</summary>
    public static void Tidy(CastFile f)
    {
        f.Casts = (f.Casts ?? []).Where(c => c != null).Take(MaxRecords).ToList();
        f.Slugs = (f.Slugs ?? []).Where(s => s != null).Take(MaxRecords).ToList();
        f.Loads = (f.Loads ?? []).Where(l => l != null).Take(MaxRecords).ToList();
        var ids = new HashSet<string>();
        foreach (var s in f.Slugs)
        {
            (s.Name, s.Date) = (Cut(s.Name), Cut(s.Date));
            if (string.IsNullOrWhiteSpace(s.Id) || !ids.Add(s.Id)) { s.Id = NewId(); ids.Add(s.Id); }
            if (s.ThroatM is { } t && !DiameterOk(t)) s.ThroatM = null;
            if (s.GrooveM is { } g && !DiameterOk(g)) s.GrooveM = null;
        }
        var slugs = f.Slugs.Select(s => s.Id).ToHashSet();
        ids.Clear();
        foreach (var c in f.Casts)
        {
            (c.Mix, c.Date, c.CoatName, c.Notes) = (Cut(c.Mix), Cut(c.Date), Cut(c.CoatName), Cut(c.Notes));
            c.BulletLot ??= "";
            c.Slug ??= "";
            if (string.IsNullOrWhiteSpace(c.Id) || !ids.Add(c.Id)) { c.Id = NewId(); ids.Add(c.Id); }
            if (c.Bhn is { } b && !BhnOk(b)) c.Bhn = null;
            if (c.SizedM is { } d && !DiameterOk(d)) c.SizedM = null;
            if (!CastEntry.Coolings.Contains(c.Cooling ?? "")) c.Cooling = CastEntry.NoCooling;
            if (!CastEntry.Coats.Contains(c.Coat ?? "")) c.Coat = CastEntry.NoCoat;
            if (!slugs.Contains(c.Slug)) c.Slug = "";
        }
        ids.Clear();
        foreach (var l in f.Loads)
        {
            l.Load ??= new();
            l.Load.Path ??= ""; l.Load.Caliber ??= ""; l.Load.Bullet ??= ""; l.Load.Powder ??= ""; l.Load.FileName ??= ""; l.Load.Fingerprint ??= "";
            l.Notes = (l.Notes ?? []).Where(n => n != null).Take(MaxRecords).ToList();
            foreach (var n in l.Notes)
            {
                (n.Date, n.Mix, n.Text) = (Cut(n.Date), Cut(n.Mix), Cut(n.Text));
                n.Cast ??= "";
                if (string.IsNullOrWhiteSpace(n.Id) || !ids.Add(n.Id)) { n.Id = NewId(); ids.Add(n.Id); }
                if (!LeadingNote.Levels.Contains(n.Level ?? "")) n.Level = LeadingNote.None;
            }
        }
        f.Loads = f.Loads.Where(l => l.Load.Path.Length > 0 && l.Notes.Count > 0)
            .GroupBy(l => l.Load.Path, BrassLots.PathComparer).Select(g => g.Last()).ToList();
    }

    static bool Bad(Exception e) => e is JsonException or InvalidOperationException or FormatException;

    /// <summary>A file that does not read as a whole: keeps every casting, slug, load and note that reads on its own, and
    /// in a casting every value that does.</summary>
    static CastFile? Salvage(JsonElement root)
    {
        var f = new CastFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (root.TryGetProperty("casts", out var casts) && casts.ValueKind == JsonValueKind.Array)
            foreach (var item in casts.EnumerateArray())
                if (SalvageCast(item) is { } c) f.Casts.Add(c);
        if (root.TryGetProperty("slugs", out var slugs) && slugs.ValueKind == JsonValueKind.Array)
            foreach (var item in slugs.EnumerateArray())
                if (One<CastSlug>(item) is { } one) f.Slugs.Add(one);
        if (root.TryGetProperty("loads", out var loads) && loads.ValueKind == JsonValueKind.Array)
            foreach (var item in loads.EnumerateArray())
                if (SalvageLoad(item) is { } l) f.Loads.Add(l);
        return f.Casts.Count > 0 || f.Slugs.Count > 0 || f.Loads.Count > 0 ? f : null;
    }

    static T? One<T>(JsonElement item) where T : class
    {
        try { return item.Deserialize<T>(SideStore.Json); }
        catch (Exception e) when (Bad(e)) { return null; }
    }

    // a casting with one bad value keeps the values that read
    static CastEntry? SalvageCast(JsonElement item)
    {
        if (One<CastEntry>(item) is { } whole) return whole;
        if (item.ValueKind != JsonValueKind.Object) return null;
        var c = new CastEntry();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": c.Id = p.Value.GetString() ?? ""; break;
                    case "mix": c.Mix = p.Value.GetString() ?? ""; break;
                    case "bhn": c.Bhn = p.Value.GetDouble(); break;
                    case "cooling": c.Cooling = p.Value.GetString() ?? ""; break;
                    case "date": c.Date = p.Value.GetString() ?? ""; break;
                    case "sizedM": c.SizedM = p.Value.GetDouble(); break;
                    case "slug": c.Slug = p.Value.GetString() ?? ""; break;
                    case "gasCheck": c.GasCheck = p.Value.GetBoolean(); break;
                    case "coat": c.Coat = p.Value.GetString() ?? ""; break;
                    case "coatName": c.CoatName = p.Value.GetString() ?? ""; break;
                    case "bulletLot": c.BulletLot = p.Value.GetString() ?? ""; break;
                    case "notes": c.Notes = p.Value.GetString() ?? ""; break;
                }
            }
            catch (Exception e) when (Bad(e)) { }
        }
        return c;
    }

    // a load with one bad note keeps the notes that read
    static CastLoad? SalvageLoad(JsonElement item)
    {
        if (One<CastLoad>(item) is { } whole) return whole;
        if (item.ValueKind != JsonValueKind.Object) return null;
        var l = new CastLoad();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                if (p.Name == "load") l.Load = p.Value.Deserialize<LoadLink>(SideStore.Json) ?? new();
                else if (p.Name == "notes" && p.Value.ValueKind == JsonValueKind.Array)
                    foreach (var n in p.Value.EnumerateArray())
                        if (One<LeadingNote>(n) is { } note) l.Notes.Add(note);
            }
            catch (Exception e) when (Bad(e)) { }
        }
        return l;
    }

    // ── reading ──────────────────────────────────────────────────────────────────────────────────────────────

    public static CastEntry? Find(CastFile f, string id) => f.Casts.FirstOrDefault(c => c.Id == id);
    public static CastSlug? FindSlug(CastFile f, string id) => f.Slugs.FirstOrDefault(s => s.Id == id);

    /// <summary>A load's record: found by its path, or else by its identity (the load was moved); null when none.</summary>
    public static CastLoad? LoadOf(CastFile f, LoadLink load)
    {
        var byPath = f.Loads.FirstOrDefault(l => BrassLots.PathComparer.Equals(l.Load.Path, load.Path));
        if (byPath != null) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        var same = f.Loads.Where(l => LoadLinks.FingerprintOf(l.Load) == fp).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    /// <summary>A load's leading notes, newest first (by date, then the last kept first).</summary>
    public static IReadOnlyList<LeadingNote> NotesOf(CastFile f, LoadLink load) =>
        LoadOf(f, load)?.Notes.Select((n, i) => (n, i)).OrderByDescending(x => EntryDates.Parse(x.n.Date) ?? DateTime.MinValue)
            .ThenByDescending(x => x.i).Select(x => x.n).ToList() ?? [];

    // ── changes (made inside SideBook.Change) ────────────────────────────────────────────────────────────────

    /// <summary>A casting taken away; leading notes that name it keep its mix.</summary>
    public static void Delete(CastFile f, string id) => f.Casts.RemoveAll(c => c.Id == id);

    /// <summary>A slug taken away: the castings held against it no longer are.</summary>
    public static void DeleteSlug(CastFile f, string id)
    {
        f.Slugs.RemoveAll(s => s.Id == id);
        foreach (var c in f.Casts) if (c.Slug == id) c.Slug = "";
    }

    /// <summary>Adds a leading note to a load. Its record is found by path, else by identity (and moved to the path now);
    /// a copy of a load still at its old path gets a record of its own that starts with the same notes (as the lots).</summary>
    public static void AddNote(CastFile f, LoadLink load, LeadingNote note) => AddNote(f, load, note, File.Exists);

    internal static void AddNote(CastFile f, LoadLink load, LeadingNote note, Func<string, bool> exists)
    {
        var id = new LoadIdentity(load.Caliber, load.Bullet, load.Powder, load.FileName);
        var l = LoadOf(f, load);
        if (l == null) f.Loads.Add(l = new CastLoad { Load = LoadLinks.Relinked(load, load.Path, id) });
        else if (!BrassLots.PathComparer.Equals(l.Load.Path, load.Path) && exists(l.Load.Path))
        {
            var copy = new CastLoad
            {
                Load = LoadLinks.Relinked(load, load.Path, id),
                Notes = l.Notes.Select(n => new LeadingNote
                {
                    Id = NewId(), Date = n.Date, Level = n.Level, Cast = n.Cast, Mix = n.Mix, Text = n.Text,
                    Extra = n.Extra == null ? null : new(n.Extra),
                }).ToList(),
            };
            f.Loads.Add(copy);
            l = copy;
        }
        else l.Load = LoadLinks.Relinked(l.Load, load.Path, id);
        l.Notes.Add(note);
    }

    public static void DeleteNote(CastFile f, string noteId)
    {
        foreach (var l in f.Loads) l.Notes.RemoveAll(n => n.Id == noteId);
        f.Loads.RemoveAll(l => l.Notes.Count == 0);
    }
}
