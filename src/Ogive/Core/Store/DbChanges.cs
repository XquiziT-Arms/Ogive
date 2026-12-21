using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>db-changes.json. The user's choice for each load a database update changed: keep the
/// old data (the load is pinned to it and not listed again until the database changes that entry again) or use the new
/// (the load file was rewritten, the file before it kept in the load history). Each choice keeps the data versions, the
/// load-history versions before and after, and GMP's results (muzzle velocity and peak pressure, base units: m/s and bar)
/// with the old and the new data, so the old result stays on record. Nothing is ever written into a .grtload.</summary>
public sealed class DbChangeFile : SideDoc
{
    public List<DbChoice> Choices { get; set; } = [];
}

/// <summary>One choice for one load. <see cref="Id"/> is a stable string (32 hex digits).</summary>
public sealed class DbChoice : SideRecord
{
    public const string Pinned = "pinned", Accepted = "accepted";

    public string Id { get; set; } = "";
    public LoadLink Load { get; set; } = new();
    /// <summary><see cref="Pinned"/> (keep the old data) or <see cref="Accepted"/> (use the new).</summary>
    public string Choice { get; set; } = Pinned;
    /// <summary>When it was made, ISO 8601 in UTC.</summary>
    public string Made { get; set; } = "";
    /// <summary>The data versions compared (0 when not known).</summary>
    public int OldVersion { get; set; }
    public int NewVersion { get; set; }
    /// <summary>The entries it was made on, each with the hash of its new row: the choice holds while every one is the same.</summary>
    public List<DbChoicePart> Parts { get; set; } = [];
    /// <summary>For a use of the new data: the SHA-256 of the load file before it was rewritten (its copy is in the load
    /// history) and of the file written, and the load-history version ids of both ("" when not kept).</summary>
    public string BeforeHash { get; set; } = "";
    public string AfterHash { get; set; } = "";
    public string BeforeVersion { get; set; } = "";
    public string AfterVersion { get; set; } = "";
    /// <summary>GMP's results with the old and the new data (NaN as null: no result).</summary>
    public double? OldVelocityMs { get; set; }
    public double? NewVelocityMs { get; set; }
    public double? OldPressureBar { get; set; }
    public double? NewPressureBar { get; set; }
}

/// <summary>An entry a choice was made on: its table, identity, name and the hash of its new row ("removed" when gone).</summary>
public sealed class DbChoicePart : SideRecord
{
    public string Table { get; set; } = "";
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string NewHash { get; set; } = "";
}

public static class DbChanges
{
    public const string Name = "db-changes";
    public const int Schema = 1;
    public const int MaxChoices = 5000, MaxParts = 3, MaxText = 300;
    static readonly string[] TableNames = ["caliber", "projectile", "propellant"];

    public static readonly SideKind<DbChangeFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<DbChangeFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    static string Cut(string? s, int max) => s is null ? "" : s.Length <= max ? s : s[..max];

    static string Hash(string? s) => s is { Length: 64 } && s.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f') ? s : "";

    static double? Finite(double? v) => v is double d && double.IsFinite(d) ? d : null;

    /// <summary>After every read: no nulls, at most <see cref="MaxChoices"/> choices (the newest: a new choice
    /// past the cap pushes out the oldest, never itself), every choice an id (unique), a known kind, a link with no nulls,
    /// at most one part per table with a known table, text within its length, hashes proper or blank, results finite or none.</summary>
    public static void Tidy(DbChangeFile f)
    {
        f.Choices = (f.Choices ?? []).Where(c => c != null).TakeLast(MaxChoices).ToList();
        var ids = new HashSet<string>();
        foreach (var c in f.Choices)
        {
            if (string.IsNullOrWhiteSpace(c.Id) || c.Id.Length > 64 || !ids.Add(c.Id)) { c.Id = NewId(); ids.Add(c.Id); }
            if (c.Choice is not (DbChoice.Pinned or DbChoice.Accepted)) c.Choice = DbChoice.Pinned;
            c.Made = Cut(c.Made, 40);
            c.OldVersion = Math.Max(0, c.OldVersion);
            c.NewVersion = Math.Max(0, c.NewVersion);
            c.Load ??= new();
            c.Load.Path = Cut(c.Load.Path, 4096); c.Load.Caliber = Cut(c.Load.Caliber, MaxText); c.Load.Bullet = Cut(c.Load.Bullet, MaxText);
            c.Load.Powder = Cut(c.Load.Powder, MaxText); c.Load.FileName = Cut(c.Load.FileName, MaxText); c.Load.Fingerprint = Cut(c.Load.Fingerprint, 128);
            c.Parts = (c.Parts ?? []).Where(p => p != null && TableNames.Contains(p.Table))
                .GroupBy(p => p.Table).Select(g => g.First()).Take(MaxParts).ToList();
            foreach (var p in c.Parts)
            {
                p.Key = Cut(p.Key, MaxText); p.Name = Cut(p.Name, MaxText);
                p.NewHash = p.NewHash == "removed" ? p.NewHash : Hash(p.NewHash);
            }
            c.BeforeHash = Hash(c.BeforeHash); c.AfterHash = Hash(c.AfterHash);
            c.BeforeVersion = Cut(c.BeforeVersion, 64); c.AfterVersion = Cut(c.AfterVersion, 64);
            c.OldVelocityMs = Finite(c.OldVelocityMs); c.NewVelocityMs = Finite(c.NewVelocityMs);
            c.OldPressureBar = Finite(c.OldPressureBar); c.NewPressureBar = Finite(c.NewPressureBar);
        }
    }

    /// <summary>A file that does not read as a whole: keeps every choice that reads on its own.</summary>
    static DbChangeFile? Salvage(JsonElement root)
    {
        var f = new DbChangeFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (!root.TryGetProperty("choices", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
        {
            try { if (item.Deserialize<DbChoice>(SideStore.Json) is { } c) f.Choices.Add(c); }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
        }
        return f.Choices.Count > 0 ? f : null;
    }

    // ── choices ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The choice that still covers a load's changes: made on the same load (by path) and on every one of
    /// <paramref name="parts"/> with the same new row. Null when none: the load is listed.</summary>
    public static DbChoice? Covering(DbChangeFile f, string path, IReadOnlyList<DbPart> parts) =>
        f.Choices.LastOrDefault(c => BrassLots.PathComparer.Equals(c.Load.Path, path)
            && parts.All(p => c.Parts.Any(x => x.Table == p.Table && x.Key == p.Key && x.NewHash == p.NewHash)));

    /// <summary>A new choice for <paramref name="item"/>.</summary>
    public static DbChoice For(DbChangeItem item, string choice, int oldVersion, int newVersion, DateTime now) => new()
    {
        Id = NewId(),
        Load = LoadLinks.Of(item.Path, item.Id),
        Choice = choice,
        Made = now.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture),
        OldVersion = Math.Max(0, oldVersion),
        NewVersion = Math.Max(0, newVersion),
        Parts = item.Parts.Select(p => new DbChoicePart { Table = p.Table, Key = Cut(p.Key, MaxText), Name = Cut(p.Name, MaxText), NewHash = p.NewHash }).ToList(),
    };

    /// <summary>The choices of a load, newest first.</summary>
    public static IReadOnlyList<DbChoice> Of(DbChangeFile f, string path) =>
        f.Choices.Where(c => BrassLots.PathComparer.Equals(c.Load.Path, path)).Reverse().ToList();
}
