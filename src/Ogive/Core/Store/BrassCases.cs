using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>brass-cases.json. For each of the brass lots, the cases weighed in the bulk density
/// (Pcd) assistant, kept as the assistant had them (empty, struck level with powder, filled with water), and the lot's
/// measurement logs: runout, neck wall and headspace. Kept apart from brass-lots.json, so a damaged weighing never costs a
/// lot. A lot is named by its id in brass-lots.json; a lot that was deleted keeps its record here, so Brass's undo brings
/// the lot back with its weights.</summary>
public sealed class CasesFile : SideDoc
{
    public List<LotCases> Lots { get; set; } = [];
}

/// <summary>One lot's weighings and logs.</summary>
public sealed class LotCases : SideRecord
{
    /// <summary>The lot's id in brass-lots.json.</summary>
    public string Lot { get; set; } = "";
    public List<WeighSet> Sets { get; set; } = [];
    public List<CaseMeasure> Logs { get; set; } = [];
}

/// <summary>The cases kept from the assistant at one time (up to its ten rows).</summary>
public sealed class WeighSet : SideRecord
{
    public string Id { get; set; } = "";
    /// <summary>The date kept, "yyyy-MM-dd".</summary>
    public string Date { get; set; } = "";
    public List<CaseWeight> Cases { get; set; } = [];
}

/// <summary>One weighed case, in kg (GMP's base unit of mass); a weight not taken is null.</summary>
public sealed class CaseWeight : SideRecord
{
    /// <summary>The case's number in its lot (written on the case), from 1.</summary>
    public int Number { get; set; }
    public double? EmptyKg { get; set; }
    /// <summary>Struck level with powder.</summary>
    public double? PowderKg { get; set; }
    /// <summary>Filled with water.</summary>
    public double? WaterKg { get; set; }
}

/// <summary>One measurement in a lot's log.</summary>
public sealed class CaseMeasure : SideRecord
{
    public const string Runout = "runout", NeckWall = "neckwall", Headspace = "headspace";
    public static readonly IReadOnlyList<string> Kinds = [Runout, NeckWall, Headspace];

    public string Id { get; set; } = "";
    public string Kind { get; set; } = Runout;
    public string Date { get; set; } = "";
    /// <summary>The case measured (its number in the lot); null when not said.</summary>
    public int? Case { get; set; }
    /// <summary>In metres (GMP's base unit of length).</summary>
    public double ValueM { get; set; }
    public string Note { get; set; } = "";
}

public static class BrassCases
{
    public const string Name = "brass-cases";
    public const int Schema = 1;
    /// <summary>The highest case number, the most sets and the most log entries one lot keeps.</summary>
    public const int MaxNumber = 1_000_000, MaxSets = 2000, MaxLogs = 20_000;
    /// <summary>The heaviest weight kept, kg (a case and its water are some tens of grams; a typo of many digits is dropped).</summary>
    public const double MaxKg = 1;
    /// <summary>The longest measurement kept, m.</summary>
    public const double MaxM = 1;

    public static readonly SideKind<CasesFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<CasesFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>After every read: no nulls; every set and entry an id (unique in its lot); a weight that is not a number
    /// above 0 and at most <see cref="MaxKg"/> is not taken; a case numbered outside 1 to <see cref="MaxNumber"/>, a
    /// second case of one number in a set, a case with no weight and a set past the assistant's rows are dropped; a
    /// measurement that is not a number in 0 to <see cref="MaxM"/> is dropped, its case number dropped when out of range;
    /// an unknown kind is kept as written (a later Ogive may add kinds); lots with no id or nothing kept dropped, one
    /// record per lot (the last), at most <see cref="MaxSets"/> sets and <see cref="MaxLogs"/> entries each (the latest).</summary>
    public static void Tidy(CasesFile f)
    {
        f.Lots = (f.Lots ?? []).Where(l => l != null).ToList();
        foreach (var lot in f.Lots)
        {
            lot.Lot ??= "";
            var ids = new HashSet<string>();
            lot.Sets = (lot.Sets ?? []).Where(s => s != null).ToList();
            foreach (var s in lot.Sets)
            {
                s.Date ??= "";
                if (string.IsNullOrWhiteSpace(s.Id) || !ids.Add(s.Id)) { s.Id = NewId(); ids.Add(s.Id); }
                s.Cases = (s.Cases ?? []).Where(c => c != null).ToList();
                foreach (var c in s.Cases)
                {
                    c.EmptyKg = Mass(c.EmptyKg);
                    c.PowderKg = Mass(c.PowderKg);
                    c.WaterKg = Mass(c.WaterKg);
                }
                s.Cases = s.Cases.Where(c => c.Number is >= 1 and <= MaxNumber && (c.EmptyKg ?? c.PowderKg ?? c.WaterKg) != null)
                    .GroupBy(c => c.Number).Select(g => g.First()).Take(BulkDensity.MaxCases).ToList();
            }
            lot.Sets = lot.Sets.Where(s => s.Cases.Count > 0).TakeLast(MaxSets).ToList();
            lot.Logs = (lot.Logs ?? []).Where(m => m != null).ToList();
            foreach (var m in lot.Logs)
            {
                m.Kind ??= CaseMeasure.Runout; m.Date ??= ""; m.Note ??= "";
                if (string.IsNullOrWhiteSpace(m.Id) || !ids.Add(m.Id)) { m.Id = NewId(); ids.Add(m.Id); }
                if (m.Case is { } n && n is < 1 or > MaxNumber) m.Case = null;
            }
            lot.Logs = lot.Logs.Where(m => double.IsFinite(m.ValueM) && m.ValueM >= 0 && m.ValueM <= MaxM).TakeLast(MaxLogs).ToList();
        }
        f.Lots = f.Lots.Where(l => !string.IsNullOrWhiteSpace(l.Lot) && (l.Sets.Count > 0 || l.Logs.Count > 0))
            .GroupBy(l => l.Lot, StringComparer.Ordinal).Select(g => g.Last()).ToList();
    }

    static double? Mass(double? kg) => kg is { } v && double.IsFinite(v) && v > 0 && v <= MaxKg ? v : null;

    /// <summary>A file that does not read as a whole: keeps every lot that reads on its own, and of a lot with one broken
    /// part, the sets, cases and entries that read.</summary>
    static CasesFile? Salvage(JsonElement root)
    {
        var f = new CasesFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (!root.TryGetProperty("lots", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
            if (SalvageLot(item) is { } lot) f.Lots.Add(lot);
        return f.Lots.Count > 0 ? f : null;
    }

    static LotCases? SalvageLot(JsonElement item)
    {
        try { return item.Deserialize<LotCases>(SideStore.Json); }
        catch (JsonException) when (item.ValueKind == JsonValueKind.Object) { }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
        var lot = new LotCases();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "lot": lot.Lot = p.Value.GetString() ?? ""; break;
                    case "sets" when p.Value.ValueKind == JsonValueKind.Array:
                        foreach (var e in p.Value.EnumerateArray())
                            if (SalvageSet(e) is { } set) lot.Sets.Add(set);
                        break;
                    case "logs" when p.Value.ValueKind == JsonValueKind.Array:
                        foreach (var e in p.Value.EnumerateArray())
                            try { if (e.Deserialize<CaseMeasure>(SideStore.Json) is { } m) lot.Logs.Add(m); }
                            catch (Exception x) when (x is JsonException or InvalidOperationException or FormatException) { }
                        break;
                }
            }
            catch (Exception e) when (e is InvalidOperationException or FormatException) { }
        }
        return lot;
    }

    static WeighSet? SalvageSet(JsonElement item)
    {
        try { return item.Deserialize<WeighSet>(SideStore.Json); }
        catch (JsonException) when (item.ValueKind == JsonValueKind.Object) { }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
        var set = new WeighSet();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": set.Id = p.Value.GetString() ?? ""; break;
                    case "date": set.Date = p.Value.GetString() ?? ""; break;
                    case "cases" when p.Value.ValueKind == JsonValueKind.Array:
                        foreach (var e in p.Value.EnumerateArray())
                            try { if (e.Deserialize<CaseWeight>(SideStore.Json) is { } c) set.Cases.Add(c); }
                            catch (Exception x) when (x is JsonException or InvalidOperationException or FormatException) { }
                        break;
                }
            }
            catch (Exception e) when (e is InvalidOperationException or FormatException) { }
        }
        return set;
    }

    // ── reading (no writes) ───────────────────────────────────────────────────────────────────────────────────

    public static LotCases? Of(CasesFile f, string lotId) => f.Lots.FirstOrDefault(l => l.Lot == lotId);

    /// <summary>The lot's cases as weighed last: a case weighed again in a later set takes that set's weights. In case
    /// number order.</summary>
    public static IReadOnlyList<CaseWeight> Latest(LotCases? lot)
    {
        if (lot == null) return [];
        var by = new Dictionary<int, CaseWeight>();
        foreach (var s in lot.Sets)
            foreach (var c in s.Cases) by[c.Number] = c;
        return by.Values.OrderBy(c => c.Number).ToList();
    }

    /// <summary>The number the next set's first case gets: one past the highest kept.</summary>
    public static int NextNumber(LotCases? lot)
    {
        int most = lot?.Sets.SelectMany(s => s.Cases).Select(c => c.Number).DefaultIfEmpty(0).Max() ?? 0;
        return Math.Min(most + 1, MaxNumber);
    }

    // ── changes (made inside SideBook.Change) ─────────────────────────────────────────────────────────────────

    /// <summary>The lot's record, made when it has none.</summary>
    public static LotCases For(CasesFile f, string lotId)
    {
        if (Of(f, lotId) is { } found) return found;
        var lot = new LotCases { Lot = lotId };
        f.Lots.Add(lot);
        return lot;
    }

    /// <summary>Keeps a set: replaces the set of that id when there is one (the assistant was filled from it), else adds it.</summary>
    public static void Keep(CasesFile f, string lotId, WeighSet set)
    {
        var lot = For(f, lotId);
        int at = lot.Sets.FindIndex(s => s.Id == set.Id);
        if (at >= 0) lot.Sets[at] = set;
        else lot.Sets.Add(set);
    }

    public static void DeleteSet(CasesFile f, string lotId, string setId) => Of(f, lotId)?.Sets.RemoveAll(s => s.Id == setId);

    /// <summary>Takes a case out of every set of the lot (a case lost or set aside); a set left empty goes too.</summary>
    public static void DeleteCase(CasesFile f, string lotId, int number)
    {
        if (Of(f, lotId) is not { } lot) return;
        foreach (var s in lot.Sets) s.Cases.RemoveAll(c => c.Number == number);
        lot.Sets.RemoveAll(s => s.Cases.Count == 0);
    }

    public static void AddMeasures(CasesFile f, string lotId, IEnumerable<CaseMeasure> entries) => For(f, lotId).Logs.AddRange(entries);

    public static void DeleteMeasure(CasesFile f, string lotId, string id) => Of(f, lotId)?.Logs.RemoveAll(m => m.Id == id);
}
