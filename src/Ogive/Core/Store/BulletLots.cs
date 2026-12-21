using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>Bullets.json. The user's bullet lots with the measurements taken of each bullet (weight,
/// base to ogive, bearing surface, overall length), and the seating tools: the comparator offset and the magazine length
/// the user types, and how the distance to the lands is measured. Never inside a load's own file.</summary>
public sealed class BulletFile : SideDoc
{
    public List<BulletLot> Lots { get; set; } = [];
    public SeatingTools Tools { get; set; } = new();
}

/// <summary>A lot (a box) of bullets and the measurements of its bullets.</summary>
public sealed class BulletLot : SideRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The bullet's name as the load had it when the lot was made ("" when none).</summary>
    public string Bullet { get; set; } = "";
    /// <summary>"yyyy-MM-dd", as GMP stores a date; "" when not known.</summary>
    public string Date { get; set; } = "";
    public string Notes { get; set; } = "";
    public List<BulletPiece> Pieces { get; set; } = [];
}

/// <summary>One measured bullet. Mass in kg and lengths in m (GMP's base units); a measurement not taken is null.</summary>
public sealed class BulletPiece : SideRecord
{
    /// <summary>The bullet's number in the lot, as the user counts them (1, 2, 3 …).</summary>
    public int No { get; set; }
    public double? WeightKg { get; set; }
    /// <summary>Base to ogive, measured with the comparator insert (GMP's BBTO is the same length).</summary>
    public double? BtoM { get; set; }
    public double? BearingM { get; set; }
    public double? LengthM { get; set; }
}

/// <summary>The user's seating tools.</summary>
public sealed class SeatingTools : SideRecord
{
    public const string Overall = "oal", Comparator = "cbto";
    public static readonly IReadOnlyList<string> LandsKinds = [Overall, Comparator];

    /// <summary>What the user's comparator reads over the length (reading = length + offset); may be negative.</summary>
    public double? ComparatorOffsetM { get; set; }
    /// <summary>The inside length of the magazine (the longest cartridge it takes).</summary>
    public double? MagazineM { get; set; }
    /// <summary>How the distance to the lands in the barrel log is measured: as an overall length or on the comparator.</summary>
    public string LandsAs { get; set; } = Overall;
}

public static class BulletLots
{
    public const string Name = "bullets";
    public const int Schema = 1;
    /// <summary>The most bullets kept in one lot.</summary>
    public const int MaxPieces = 10_000;
    /// <summary>The largest bullet number kept.</summary>
    public const int MaxNo = 1_000_000;
    /// <summary>A bullet heavier than this (kg, about 1,500 gr) is a typo.</summary>
    public const double MaxWeightKg = 0.1;
    /// <summary>A bullet length (base to ogive, bearing, overall) longer than this (m) is a typo.</summary>
    public const double MaxBulletM = 0.2;
    /// <summary>A magazine longer than this (m) is a typo.</summary>
    public const double MaxMagazineM = 0.5;
    /// <summary>A comparator offset larger than this either way (m) is a typo.</summary>
    public const double MaxOffsetM = 0.1;

    public static readonly SideKind<BulletFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<BulletFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    public static bool WeightOk(double kg) => double.IsFinite(kg) && kg > 0 && kg <= MaxWeightKg;
    public static bool LengthOk(double m) => double.IsFinite(m) && m > 0 && m <= MaxBulletM;
    public static bool MagazineOk(double m) => double.IsFinite(m) && m > 0 && m <= MaxMagazineM;
    public static bool OffsetOk(double m) => double.IsFinite(m) && Math.Abs(m) <= MaxOffsetM;

    /// <summary>After every read: no nulls, every lot an id (unique), measurements that are numbers and in range.</summary>
    public static void Tidy(BulletFile f)
    {
        f.Lots = (f.Lots ?? []).Where(l => l != null).ToList();
        f.Tools ??= new();
        var t = f.Tools;
        if (t.ComparatorOffsetM is { } o && !OffsetOk(o)) t.ComparatorOffsetM = null;
        if (t.MagazineM is { } mag && !MagazineOk(mag)) t.MagazineM = null;
        if (!SeatingTools.LandsKinds.Contains(t.LandsAs ?? "")) t.LandsAs = SeatingTools.Overall;
        var ids = new HashSet<string>();
        foreach (var l in f.Lots)
        {
            l.Name ??= ""; l.Bullet ??= ""; l.Date ??= ""; l.Notes ??= "";
            if (string.IsNullOrWhiteSpace(l.Id) || !ids.Add(l.Id)) { l.Id = NewId(); ids.Add(l.Id); }
            l.Pieces = (l.Pieces ?? []).Where(p => p != null).Take(MaxPieces).ToList();
            foreach (var p in l.Pieces)
            {
                p.No = Math.Clamp(p.No, 1, MaxNo);
                if (p.WeightKg is { } w && !WeightOk(w)) p.WeightKg = null;
                if (p.BtoM is { } b && !LengthOk(b)) p.BtoM = null;
                if (p.BearingM is { } s && !LengthOk(s)) p.BearingM = null;
                if (p.LengthM is { } len && !LengthOk(len)) p.LengthM = null;
            }
        }
    }

    static bool Bad(Exception e) => e is JsonException or InvalidOperationException or FormatException;

    /// <summary>A file that does not read as a whole: keeps every lot (and in it every bullet) that reads on its own, and
    /// each tool setting that does.</summary>
    static BulletFile? Salvage(JsonElement root)
    {
        var f = new BulletFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (root.TryGetProperty("lots", out var lots) && lots.ValueKind == JsonValueKind.Array)
            foreach (var item in lots.EnumerateArray())
                if (SalvageLot(item) is { } l) f.Lots.Add(l);
        if (root.TryGetProperty("tools", out var tools) && tools.ValueKind == JsonValueKind.Object)
            foreach (var p in tools.EnumerateObject())
            {
                try
                {
                    switch (p.Name)
                    {
                        case "comparatorOffsetM": f.Tools.ComparatorOffsetM = p.Value.GetDouble(); break;
                        case "magazineM": f.Tools.MagazineM = p.Value.GetDouble(); break;
                        case "landsAs": f.Tools.LandsAs = p.Value.GetString() ?? SeatingTools.Overall; break;
                    }
                }
                catch (Exception e) when (Bad(e)) { }
            }
        return f.Lots.Count > 0 || f.Tools.MagazineM != null || f.Tools.ComparatorOffsetM != null ? f : null;
    }

    // a lot with one bad bullet keeps the lot and the bullets that read
    static BulletLot? SalvageLot(JsonElement item)
    {
        try { return item.Deserialize<BulletLot>(SideStore.Json); }
        catch (Exception e) when (Bad(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var l = new BulletLot();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": l.Id = p.Value.GetString() ?? ""; break;
                    case "name": l.Name = p.Value.GetString() ?? ""; break;
                    case "bullet": l.Bullet = p.Value.GetString() ?? ""; break;
                    case "date": l.Date = p.Value.GetString() ?? ""; break;
                    case "notes": l.Notes = p.Value.GetString() ?? ""; break;
                    case "pieces" when p.Value.ValueKind == JsonValueKind.Array:
                        foreach (var b in p.Value.EnumerateArray())
                            if (SalvagePiece(b) is { } piece) l.Pieces.Add(piece);
                        break;
                }
            }
            catch (Exception e) when (Bad(e)) { }
        }
        return l;
    }

    // a bullet with one bad measurement keeps the ones that read
    static BulletPiece? SalvagePiece(JsonElement item)
    {
        try { return item.Deserialize<BulletPiece>(SideStore.Json); }
        catch (Exception e) when (Bad(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var b = new BulletPiece();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "no": b.No = p.Value.GetInt32(); break;
                    case "weightKg": b.WeightKg = p.Value.GetDouble(); break;
                    case "btoM": b.BtoM = p.Value.GetDouble(); break;
                    case "bearingM": b.BearingM = p.Value.GetDouble(); break;
                    case "lengthM": b.LengthM = p.Value.GetDouble(); break;
                }
            }
            catch (Exception e) when (Bad(e)) { }
        }
        return b;
    }

    // ── changes (made inside SideBook.Change) ────────────────────────────────────────────────────────────────

    public static BulletLot? Find(BulletFile f, string id) => f.Lots.FirstOrDefault(l => l.Id == id);

    /// <summary>The number the next bullet of a lot gets: one past the highest.</summary>
    public static int NextNo(BulletLot l) => l.Pieces.Count == 0 ? 1 : Math.Min(l.Pieces.Max(p => p.No) + 1, MaxNo);

    public static void Delete(BulletFile f, string id) => f.Lots.RemoveAll(l => l.Id == id);
}
