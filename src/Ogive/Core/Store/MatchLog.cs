using System.Text.Json;
using Grt.Core;

namespace Ogive.Core.Store;

/// <summary>Matches.json. The user's match log: each match (date, place, discipline, conditions as typed,
/// which rifle and which ammo lot went, rounds fired, score and stage notes, misses by cause) and the ammo lots the
/// matches were shot with. No scoring rules: a score is text as the user typed it. Nothing here is sent anywhere.</summary>
public sealed class MatchFile : SideDoc
{
    public List<MatchEntry> Matches { get; set; } = [];
    public List<AmmoLot> Lots { get; set; } = [];
}

/// <summary>A batch of loaded rounds taken to matches, maybe linked to the load it was loaded to and to a brass lot.</summary>
public sealed class AmmoLot : SideRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>When it was loaded: "yyyy-MM-dd", or text as typed when it is not a date.</summary>
    public string Loaded { get; set; } = "";
    /// <summary>How many rounds were loaded (null when not typed).</summary>
    public int? Rounds { get; set; }
    public string Notes { get; set; } = "";
    public LoadLink? Load { get; set; }
    /// <summary>The id of a brass lot in brass-lots.json ("" for none). Only the id: that file owns the lot.</summary>
    public string BrassLot { get; set; } = "";
}

/// <summary>One match. Numbers in the base unit GMP keeps (°C, %, m/s, degrees); a number not typed is null.</summary>
public sealed class MatchEntry : SideRecord
{
    public string Id { get; set; } = "";
    /// <summary>"yyyy-MM-dd", or text as typed when it is not a date.</summary>
    public string Date { get; set; } = "";
    public string Place { get; set; } = "";
    /// <summary>The discipline as the user names it (F-Class, PRS, benchrest, ...). Free text: no rules come with it.</summary>
    public string Discipline { get; set; } = "";
    /// <summary>The rifle as typed.</summary>
    public string Rifle { get; set; } = "";
    /// <summary>The id of the ammo lot shot ("" for none).</summary>
    public string AmmoLot { get; set; } = "";
    public int? RoundsFired { get; set; }
    public double? AirTempC { get; set; }
    public double? HumidityPct { get; set; }
    public double? WindSpeedMs { get; set; }
    /// <summary>Where the wind came from, clockwise from 12 o'clock, as in range-days.json.</summary>
    public double? WindFromDeg { get; set; }
    public string ConditionsNote { get; set; } = "";
    /// <summary>The score as the user wrote it ("592-38X", "4th of 31", ...). Never added up or checked.</summary>
    public string Score { get; set; } = "";
    public string Notes { get; set; } = "";
    public List<MatchStage> Stages { get; set; } = [];
}

/// <summary>A stage (or relay, string, target) of a match: its name, score and notes as typed, and the misses the user
/// put down to the wind, to themselves, or to the ammunition.</summary>
public sealed class MatchStage : SideRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Score { get; set; } = "";
    public string Notes { get; set; } = "";
    public int MissWind { get; set; }
    public int MissMe { get; set; }
    public int MissAmmo { get; set; }
}

/// <summary>What the matches say about one ammo lot: counts the user typed, added up. No score is added up.</summary>
public sealed record LotResult(int Matches, int Fired, int? Left, int MissWind, int MissMe, int MissAmmo, IReadOnlyList<MatchEntry> Shot);

public static class MatchLog
{
    public const string Name = "matches";
    public const int Schema = 1;
    public const int MaxRounds = 1_000_000, MaxMisses = 9999;

    public static readonly SideKind<MatchFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<MatchFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    public static bool RoundsOk(int n) => n >= 0 && n <= MaxRounds;
    public static bool MissesOk(int n) => n >= 0 && n <= MaxMisses;

    /// <summary>After every read: no nulls, unique ids, numbers in range or not there, a link without a path dropped,
    /// a match's lot that is not in the file let go.</summary>
    public static void Tidy(MatchFile f)
    {
        f.Lots = (f.Lots ?? []).Where(l => l != null).ToList();
        f.Matches = (f.Matches ?? []).Where(m => m != null).ToList();
        var lotIds = new HashSet<string>();
        foreach (var l in f.Lots)
        {
            l.Name ??= ""; l.Loaded ??= ""; l.Notes ??= ""; l.BrassLot ??= "";
            if (string.IsNullOrWhiteSpace(l.Id) || !lotIds.Add(l.Id)) { l.Id = NewId(); lotIds.Add(l.Id); }
            if (l.Rounds is { } r && !RoundsOk(r)) l.Rounds = null;
            if (l.Load != null)
            {
                l.Load.Path ??= ""; l.Load.Caliber ??= ""; l.Load.Bullet ??= ""; l.Load.Powder ??= ""; l.Load.FileName ??= ""; l.Load.Fingerprint ??= "";
                if (l.Load.Path.Length == 0) l.Load = null;
            }
        }
        var ids = new HashSet<string>();
        foreach (var m in f.Matches)
        {
            m.Date ??= ""; m.Place ??= ""; m.Discipline ??= ""; m.Rifle ??= ""; m.AmmoLot ??= "";
            m.ConditionsNote ??= ""; m.Score ??= ""; m.Notes ??= "";
            if (string.IsNullOrWhiteSpace(m.Id) || !ids.Add(m.Id)) { m.Id = NewId(); ids.Add(m.Id); }
            if (m.AmmoLot.Length > 0 && !lotIds.Contains(m.AmmoLot)) m.AmmoLot = "";
            if (m.RoundsFired is { } r && !RoundsOk(r)) m.RoundsFired = null;
            m.AirTempC = Keep(m.AirTempC, RangeDays.AirOk);
            m.HumidityPct = Keep(m.HumidityPct, RangeDays.HumidityOk);
            m.WindSpeedMs = Keep(m.WindSpeedMs, RangeDays.WindOk);
            m.WindFromDeg = Keep(m.WindFromDeg, RangeDays.DirectionOk);
            m.Stages = (m.Stages ?? []).Where(s => s != null).ToList();
            var stageIds = new HashSet<string>();
            foreach (var s in m.Stages)
            {
                s.Name ??= ""; s.Score ??= ""; s.Notes ??= "";
                if (string.IsNullOrWhiteSpace(s.Id) || !stageIds.Add(s.Id)) { s.Id = NewId(); stageIds.Add(s.Id); }
                if (!MissesOk(s.MissWind)) s.MissWind = 0;
                if (!MissesOk(s.MissMe)) s.MissMe = 0;
                if (!MissesOk(s.MissAmmo)) s.MissAmmo = 0;
            }
        }
    }

    static double? Keep(double? v, Func<double, bool> ok) => v is { } x && ok(x) ? x : null;

    /// <summary>A file that does not read as a whole: keeps every match and lot that reads on its own (and of one whose
    /// value is broken, the values that read).</summary>
    static MatchFile? Salvage(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        var f = new MatchFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (root.TryGetProperty("lots", out var lots) && lots.ValueKind == JsonValueKind.Array)
            foreach (var item in lots.EnumerateArray())
                if (SalvageLot(item) is { } lot) f.Lots.Add(lot);
        if (root.TryGetProperty("matches", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var item in arr.EnumerateArray())
                if (SalvageMatch(item) is { } m) f.Matches.Add(m);
        return f.Matches.Count + f.Lots.Count > 0 ? f : null;
    }

    static bool Broken(Exception e) => e is JsonException or InvalidOperationException or FormatException;

    static AmmoLot? SalvageLot(JsonElement item)
    {
        try { return item.Deserialize<AmmoLot>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var l = new AmmoLot();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": l.Id = p.Value.GetString() ?? ""; break;
                    case "name": l.Name = p.Value.GetString() ?? ""; break;
                    case "loaded": l.Loaded = p.Value.GetString() ?? ""; break;
                    case "rounds": l.Rounds = p.Value.ValueKind == JsonValueKind.Null ? null : p.Value.GetInt32(); break;
                    case "notes": l.Notes = p.Value.GetString() ?? ""; break;
                    case "load": l.Load = p.Value.Deserialize<LoadLink>(SideStore.Json); break;
                    case "brassLot": l.BrassLot = p.Value.GetString() ?? ""; break;
                }
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return l;
    }

    static MatchEntry? SalvageMatch(JsonElement item)
    {
        try { return item.Deserialize<MatchEntry>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var m = new MatchEntry();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": m.Id = p.Value.GetString() ?? ""; break;
                    case "date": m.Date = p.Value.GetString() ?? ""; break;
                    case "place": m.Place = p.Value.GetString() ?? ""; break;
                    case "discipline": m.Discipline = p.Value.GetString() ?? ""; break;
                    case "rifle": m.Rifle = p.Value.GetString() ?? ""; break;
                    case "ammoLot": m.AmmoLot = p.Value.GetString() ?? ""; break;
                    case "roundsFired": m.RoundsFired = p.Value.ValueKind == JsonValueKind.Null ? null : p.Value.GetInt32(); break;
                    case "airTempC": m.AirTempC = p.Value.GetDouble(); break;
                    case "humidityPct": m.HumidityPct = p.Value.GetDouble(); break;
                    case "windSpeedMs": m.WindSpeedMs = p.Value.GetDouble(); break;
                    case "windFromDeg": m.WindFromDeg = p.Value.GetDouble(); break;
                    case "conditionsNote": m.ConditionsNote = p.Value.GetString() ?? ""; break;
                    case "score": m.Score = p.Value.GetString() ?? ""; break;
                    case "notes": m.Notes = p.Value.GetString() ?? ""; break;
                    case "stages":
                        if (p.Value.ValueKind == JsonValueKind.Array)
                            foreach (var st in p.Value.EnumerateArray())
                                if (SalvageStage(st) is { } stage) m.Stages.Add(stage);
                        break;
                }
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return m;
    }

    static MatchStage? SalvageStage(JsonElement item)
    {
        try { return item.Deserialize<MatchStage>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var s = new MatchStage();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": s.Id = p.Value.GetString() ?? ""; break;
                    case "name": s.Name = p.Value.GetString() ?? ""; break;
                    case "score": s.Score = p.Value.GetString() ?? ""; break;
                    case "notes": s.Notes = p.Value.GetString() ?? ""; break;
                    case "missWind": s.MissWind = p.Value.GetInt32(); break;
                    case "missMe": s.MissMe = p.Value.GetInt32(); break;
                    case "missAmmo": s.MissAmmo = p.Value.GetInt32(); break;
                }
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return s;
    }

    // ── what the log says ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>The matches, newest first (by date, then as entered).</summary>
    public static IReadOnlyList<MatchEntry> Ordered(MatchFile f) =>
        f.Matches.Select((m, i) => (m, i)).OrderByDescending(x => EntryDates.Parse(x.m.Date) ?? DateTime.MinValue).ThenByDescending(x => x.i).Select(x => x.m).ToList();

    /// <summary>The ammo lots, newest loaded first.</summary>
    public static IReadOnlyList<AmmoLot> OrderedLots(MatchFile f) =>
        f.Lots.Select((l, i) => (l, i)).OrderByDescending(x => EntryDates.Parse(x.l.Loaded) ?? DateTime.MinValue).ThenByDescending(x => x.i).Select(x => x.l).ToList();

    public static MatchEntry? Find(MatchFile f, string id) => f.Matches.FirstOrDefault(m => m.Id == id);
    public static AmmoLot? FindLot(MatchFile f, string id) => id.Length == 0 ? null : f.Lots.FirstOrDefault(l => l.Id == id);

    public static void Delete(MatchFile f, string id) => f.Matches.RemoveAll(m => m.Id == id);

    /// <summary>Deletes a lot; the matches shot with it keep everything else and no longer name a lot.</summary>
    public static void DeleteLot(MatchFile f, string id)
    {
        f.Lots.RemoveAll(l => l.Id == id);
        foreach (var m in f.Matches) if (m.AmmoLot == id) m.AmmoLot = "";
    }

    public static (int Wind, int Me, int Ammo) Misses(MatchEntry m) =>
        (m.Stages.Sum(s => s.MissWind), m.Stages.Sum(s => s.MissMe), m.Stages.Sum(s => s.MissAmmo));

    /// <summary>The matches an ammo lot went to, newest first, with the rounds fired and misses added up; what is left
    /// is the rounds loaded less the rounds fired (never below 0), null when the rounds loaded were not typed.</summary>
    public static LotResult ResultOf(MatchFile f, string lotId)
    {
        var shot = Ordered(f).Where(m => m.AmmoLot == lotId && lotId.Length > 0).ToList();
        int fired = shot.Sum(m => m.RoundsFired ?? 0);
        int? left = FindLot(f, lotId)?.Rounds is { } loaded ? Math.Max(0, loaded - fired) : null;
        int w = 0, me = 0, a = 0;
        foreach (var m in shot) { var x = Misses(m); w += x.Wind; me += x.Me; a += x.Ammo; }
        return new LotResult(shot.Count, fired, left, w, me, a, shot);
    }

    /// <summary>Rounds fired at matches with each rifle name as typed (trimmed, case kept as first written). Kept here
    /// until the rifles file is on master;.</summary>
    public static IReadOnlyList<(string Rifle, int Rounds)> RoundsByRifle(MatchFile f) =>
        f.Matches.Where(m => m.Rifle.Trim().Length > 0)
            .GroupBy(m => m.Rifle.Trim(), StringComparer.CurrentCultureIgnoreCase)
            .Select(g => (g.First().Rifle.Trim(), g.Sum(m => m.RoundsFired ?? 0)))
            .OrderBy(x => x.Item1, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Points a lot's load at where it is now (found again, or kept after its identity changed).</summary>
    public static void Relink(MatchFile f, string lotId, string newPath, LoadIdentity id)
    {
        if (FindLot(f, lotId) is { Load: { } link } lot) lot.Load = LoadLinks.Relinked(link, newPath, id);
    }
}
