using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>Equipment.json. The user's tools as records: scales and their check-weight log, powder
/// thrower tests, two chronographs on the same shots, die and press settings per cartridge, and upkeep tasks counted in
/// rounds. Every mass is in kg and every velocity in m/s (GMP's base units); a number not typed is null.</summary>
public sealed class EquipmentFile : SideDoc
{
    public List<ScaleRecord> Scales { get; set; } = [];
    public List<ThrowTest> Throws { get; set; } = [];
    public List<ChronoPair> Chronos { get; set; } = [];
    public List<DieSet> Dies { get; set; } = [];
    public List<UpkeepTask> Upkeep { get; set; } = [];
}

/// <summary>A scale and the check weight it is checked with: what the weight is (its stated mass), how often it is
/// checked, how far a reading may be off before the reminder says so, and the checks.</summary>
public sealed class ScaleRecord : SideRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The check weight's stated mass (kg).</summary>
    public double? CheckKg { get; set; }
    /// <summary>Days between checks (whole days, 1 to 3650).</summary>
    public int? EveryDays { get; set; }
    /// <summary>How far a reading may be from the stated mass before the reminder says so (kg, 0 or more).</summary>
    public double? ToleranceKg { get; set; }
    public List<ScaleCheck> Checks { get; set; } = [];
}

/// <summary>One check: the day and what the scale read for the check weight (kg).</summary>
public sealed class ScaleCheck : SideRecord
{
    public string Id { get; set; } = "";
    /// <summary>"yyyy-MM-dd", or text as typed when it is not a date.</summary>
    public string Date { get; set; } = "";
    public double? ReadKg { get; set; }
    public string Note { get; set; } = "";
}

/// <summary>A powder thrower test: N throws weighed (kg each), with the thrower, its setting and the powder.</summary>
public sealed class ThrowTest : SideRecord
{
    public string Id { get; set; } = "";
    public string Date { get; set; } = "";
    public string Thrower { get; set; } = "";
    public string Setting { get; set; } = "";
    public string Powder { get; set; } = "";
    public List<double> ThrowsKg { get; set; } = [];
    public string Note { get; set; } = "";
}

/// <summary>Two chronographs on the same shots: their names and each shot's two readings (m/s; null: that one missed).</summary>
public sealed class ChronoPair : SideRecord
{
    public string Id { get; set; } = "";
    public string Date { get; set; } = "";
    public string NameA { get; set; } = "";
    public string NameB { get; set; } = "";
    public List<ChronoShot> Shots { get; set; } = [];
    public string Note { get; set; } = "";
}

public sealed class ChronoShot : SideRecord
{
    public double? A { get; set; }
    public double? B { get; set; }
}

/// <summary>The dies and press settings for one cartridge. All text, kept as typed: a lock ring's mark is the user's own.</summary>
public sealed class DieSet : SideRecord
{
    public string Id { get; set; } = "";
    public string Cartridge { get; set; } = "";
    public string Press { get; set; } = "";
    public string ShellHolder { get; set; } = "";
    public string SizerDie { get; set; } = "";
    public string SizerRing { get; set; } = "";
    public string SeaterDie { get; set; } = "";
    public string SeaterRing { get; set; } = "";
    public string SeaterSetting { get; set; } = "";
    public string Notes { get; set; } = "";
}

/// <summary>An upkeep task counted in rounds (clean the barrel every 150 rounds): what it is for, the rounds counted on
/// it so far, how often it is done and the count when it was last done. A reminder only: nothing waits on it.</summary>
public sealed class UpkeepTask : SideRecord
{
    public string Id { get; set; } = "";
    /// <summary>The rifle or tool it is for.</summary>
    public string What { get; set; } = "";
    public string Task { get; set; } = "";
    public int? Every { get; set; }
    /// <summary>Rounds counted on it so far.</summary>
    public int Rounds { get; set; }
    /// <summary>The count when it was last done.</summary>
    public int DoneAt { get; set; }
    public string DoneDate { get; set; } = "";
    public string Notes { get; set; } = "";
}

public static class Equipment
{
    public const string Name = "equipment";
    public const int Schema = 1;

    public static readonly SideKind<EquipmentFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<EquipmentFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    // A mass above 0 up to 1 kg (a check weight, a reading, a throw: a kilogram is past any powder scale's pan); a velocity
    // above 0 below 3000 m/s (GMP's measured shots are positive); whole days 1..3650; rounds 0..10,000,000.
    public const double MassMaxKg = 1, SpeedMaxMs = 3000;
    public const int DaysMax = 3650, RoundsMax = 10_000_000;
    /// <summary>At most this many throws in a test, and shots in a chronograph pair.</summary>
    public const int ListMax = 500;

    public static bool MassOk(double kg) => double.IsFinite(kg) && kg > 0 && kg <= MassMaxKg;
    public static bool ToleranceOk(double kg) => double.IsFinite(kg) && kg >= 0 && kg <= MassMaxKg;
    public static bool SpeedOk(double ms) => double.IsFinite(ms) && ms > 0 && ms < SpeedMaxMs;
    public static bool DaysOk(int d) => d is >= 1 and <= DaysMax;
    public static bool EveryOk(int r) => r is >= 1 and <= RoundsMax;
    public static bool RoundsOk(int r) => r is >= 0 and <= RoundsMax;

    /// <summary>After every read: no nulls, every record an id (unique in its list), every number in range or not there,
    /// lists no longer than <see cref="ListMax"/>, a task's last-done count never past its count.</summary>
    public static void Tidy(EquipmentFile f)
    {
        f.Scales = Clean(f.Scales);
        f.Throws = Clean(f.Throws);
        f.Chronos = Clean(f.Chronos);
        f.Dies = Clean(f.Dies);
        f.Upkeep = Clean(f.Upkeep);
        var ids = new HashSet<string>();
        string Unique(string? id)
        {
            if (string.IsNullOrWhiteSpace(id) || !ids.Add(id)) { id = NewId(); ids.Add(id); }
            return id;
        }
        foreach (var s in f.Scales)
        {
            s.Id = Unique(s.Id);
            s.Name ??= "";
            s.CheckKg = Keep(s.CheckKg, MassOk);
            s.ToleranceKg = Keep(s.ToleranceKg, ToleranceOk);
            if (s.EveryDays is { } d && !DaysOk(d)) s.EveryDays = null;
            s.Checks = Clean(s.Checks);
            var checkIds = new HashSet<string>();
            foreach (var c in s.Checks)
            {
                if (string.IsNullOrWhiteSpace(c.Id) || !checkIds.Add(c.Id)) { c.Id = NewId(); checkIds.Add(c.Id); }
                c.Date ??= ""; c.Note ??= "";
                c.ReadKg = Keep(c.ReadKg, MassOk);
            }
            if (s.Checks.Count > ListMax) s.Checks = s.Checks.Take(ListMax).ToList();
        }
        foreach (var t in f.Throws)
        {
            t.Id = Unique(t.Id);
            t.Date ??= ""; t.Thrower ??= ""; t.Setting ??= ""; t.Powder ??= ""; t.Note ??= "";
            t.ThrowsKg = (t.ThrowsKg ?? []).Where(MassOk).Take(ListMax).ToList();
        }
        foreach (var c in f.Chronos)
        {
            c.Id = Unique(c.Id);
            c.Date ??= ""; c.NameA ??= ""; c.NameB ??= ""; c.Note ??= "";
            c.Shots = Clean(c.Shots);
            foreach (var s in c.Shots) { s.A = Keep(s.A, SpeedOk); s.B = Keep(s.B, SpeedOk); }
            if (c.Shots.Count > ListMax) c.Shots = c.Shots.Take(ListMax).ToList();
            TrimShots(c);
        }
        foreach (var d in f.Dies)
        {
            d.Id = Unique(d.Id);
            d.Cartridge ??= ""; d.Press ??= ""; d.ShellHolder ??= ""; d.SizerDie ??= ""; d.SizerRing ??= "";
            d.SeaterDie ??= ""; d.SeaterRing ??= ""; d.SeaterSetting ??= ""; d.Notes ??= "";
        }
        foreach (var u in f.Upkeep)
        {
            u.Id = Unique(u.Id);
            u.What ??= ""; u.Task ??= ""; u.DoneDate ??= ""; u.Notes ??= "";
            if (u.Every is { } e && !EveryOk(e)) u.Every = null;
            if (!RoundsOk(u.Rounds)) u.Rounds = 0;
            if (!RoundsOk(u.DoneAt) || u.DoneAt > u.Rounds) u.DoneAt = Math.Clamp(u.DoneAt, 0, u.Rounds);
        }
    }

    static List<T> Clean<T>(List<T>? list) where T : class => (list ?? []).Where(x => x != null).ToList();
    static double? Keep(double? v, Func<double, bool> ok) => v is { } x && ok(x) ? x : null;

    /// <summary>A file that does not read as a whole: keeps every record that reads on its own (and of a record whose one
    /// value is broken, the values that read).</summary>
    static EquipmentFile? Salvage(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        var f = new EquipmentFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        int found = 0;
        found += Each(root, "scales", f.Scales, SalvageScale);
        found += Each(root, "throws", f.Throws, item => Record<ThrowTest>(item, (t, p) =>
        {
            switch (p.Name)
            {
                case "id": t.Id = p.Value.GetString() ?? ""; break;
                case "date": t.Date = p.Value.GetString() ?? ""; break;
                case "thrower": t.Thrower = p.Value.GetString() ?? ""; break;
                case "setting": t.Setting = p.Value.GetString() ?? ""; break;
                case "powder": t.Powder = p.Value.GetString() ?? ""; break;
                case "note": t.Note = p.Value.GetString() ?? ""; break;
                case "throwsKg":
                    if (p.Value.ValueKind == JsonValueKind.Array)
                        foreach (var v in p.Value.EnumerateArray())
                            if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double kg)) t.ThrowsKg.Add(kg);
                    break;
            }
        }));
        found += Each(root, "chronos", f.Chronos, item => Record<ChronoPair>(item, (c, p) =>
        {
            switch (p.Name)
            {
                case "id": c.Id = p.Value.GetString() ?? ""; break;
                case "date": c.Date = p.Value.GetString() ?? ""; break;
                case "nameA": c.NameA = p.Value.GetString() ?? ""; break;
                case "nameB": c.NameB = p.Value.GetString() ?? ""; break;
                case "note": c.Note = p.Value.GetString() ?? ""; break;
                case "shots":
                    if (p.Value.ValueKind == JsonValueKind.Array)
                        foreach (var v in p.Value.EnumerateArray())
                            if (Record<ChronoShot>(v, (shot, q) =>
                                {
                                    if (q.Name == "a") shot.A = q.Value.GetDouble();
                                    else if (q.Name == "b") shot.B = q.Value.GetDouble();
                                }) is { } one) c.Shots.Add(one);
                    break;
            }
        }));
        found += Each(root, "dies", f.Dies, item => Record<DieSet>(item, (d, p) =>
        {
            string v = p.Value.GetString() ?? "";
            switch (p.Name)
            {
                case "id": d.Id = v; break;
                case "cartridge": d.Cartridge = v; break;
                case "press": d.Press = v; break;
                case "shellHolder": d.ShellHolder = v; break;
                case "sizerDie": d.SizerDie = v; break;
                case "sizerRing": d.SizerRing = v; break;
                case "seaterDie": d.SeaterDie = v; break;
                case "seaterRing": d.SeaterRing = v; break;
                case "seaterSetting": d.SeaterSetting = v; break;
                case "notes": d.Notes = v; break;
            }
        }));
        found += Each(root, "upkeep", f.Upkeep, item => Record<UpkeepTask>(item, (u, p) =>
        {
            switch (p.Name)
            {
                case "id": u.Id = p.Value.GetString() ?? ""; break;
                case "what": u.What = p.Value.GetString() ?? ""; break;
                case "task": u.Task = p.Value.GetString() ?? ""; break;
                case "every": u.Every = p.Value.GetInt32(); break;
                case "rounds": u.Rounds = p.Value.GetInt32(); break;
                case "doneAt": u.DoneAt = p.Value.GetInt32(); break;
                case "doneDate": u.DoneDate = p.Value.GetString() ?? ""; break;
                case "notes": u.Notes = p.Value.GetString() ?? ""; break;
            }
        }));
        return found > 0 ? f : null;
    }

    static int Each<T>(JsonElement root, string name, List<T> into, Func<JsonElement, T?> one) where T : class
    {
        if (!root.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) return 0;
        int n = 0;
        foreach (var item in arr.EnumerateArray())
            if (one(item) is { } r) { into.Add(r); n++; }
        return n;
    }

    static ScaleRecord? SalvageScale(JsonElement item) => Record<ScaleRecord>(item, (s, p) =>
    {
        switch (p.Name)
        {
            case "id": s.Id = p.Value.GetString() ?? ""; break;
            case "name": s.Name = p.Value.GetString() ?? ""; break;
            case "checkKg": s.CheckKg = p.Value.GetDouble(); break;
            case "everyDays": s.EveryDays = p.Value.GetInt32(); break;
            case "toleranceKg": s.ToleranceKg = p.Value.GetDouble(); break;
            case "checks":
                if (p.Value.ValueKind == JsonValueKind.Array)
                    foreach (var v in p.Value.EnumerateArray())
                        if (Record<ScaleCheck>(v, (c, q) =>
                            {
                                switch (q.Name)
                                {
                                    case "id": c.Id = q.Value.GetString() ?? ""; break;
                                    case "date": c.Date = q.Value.GetString() ?? ""; break;
                                    case "readKg": c.ReadKg = q.Value.GetDouble(); break;
                                    case "note": c.Note = q.Value.GetString() ?? ""; break;
                                }
                            }) is { } check) s.Checks.Add(check);
                break;
        }
    });

    /// <summary>A record read whole, or else value by value (a value that does not read is left at its default).</summary>
    static T? Record<T>(JsonElement item, Action<T, JsonProperty> set) where T : class, new()
    {
        try { return item.Deserialize<T>(SideStore.Json); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or NotSupportedException) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var r = new T();
        foreach (var p in item.EnumerateObject())
        {
            try { set(r, p); }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
        }
        return r;
    }

    // ── finding and ordering ──────────────────────────────────────────────────────────────────────────────

    /// <summary>A list newest first by its dates (as entered when two have the same date or none).</summary>
    /// <summary>Shots are lines: shot i is line i of both boxes, so a shot neither chronograph read stays where it is between
    /// two that were read (the lines keep lining up); only such shots at the end are dropped.</summary>
    public static void TrimShots(ChronoPair c)
    {
        int n = c.Shots.Count;
        while (n > 0 && c.Shots[n - 1].A == null && c.Shots[n - 1].B == null) n--;
        if (n < c.Shots.Count) c.Shots.RemoveRange(n, c.Shots.Count - n);
    }

    public static IReadOnlyList<T> Newest<T>(IReadOnlyList<T> list, Func<T, string> date) =>
        list.Select((x, i) => (x, i)).OrderByDescending(p => EntryDates.Parse(date(p.x)) ?? DateTime.MinValue).ThenByDescending(p => p.i)
            .Select(p => p.x).ToList();

    /// <summary>A scale's checks, oldest first (by date, then as entered): the drift chart's order.</summary>
    public static IReadOnlyList<ScaleCheck> Oldest(ScaleRecord s) =>
        s.Checks.Select((c, i) => (c, i)).OrderBy(p => EntryDates.Parse(p.c.Date) ?? DateTime.MinValue).ThenBy(p => p.i).Select(p => p.c).ToList();
}
