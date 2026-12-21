using System.Globalization;
using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>Suppressors.json. The user's suppressors ("cans"), each on a rifle, with its mount,
/// length and weight, a dated log (rounds fired through it, cleanings, first-round shifts) and a cleaning reminder; and,
/// for each load, which measured strings and shot groups were shot with a can on (and which one) or with none. GMP's
/// engine has no suppressor model: nothing here goes into a prediction, it is only what the user measured.</summary>
public sealed class SuppressorFile : SideDoc
{
    public List<Can> Cans { get; set; } = [];
    public List<LoadCanTags> Loads { get; set; } = [];
}

/// <summary>One suppressor. The rifle is named, not linked (Ogive keeps no rifles of its own); length and weight are
/// metres and kilograms, null when not given; the reminder is a round count since the last cleaning (null: none).</summary>
public sealed class Can : SideRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Rifle { get; set; } = "";
    public string Mount { get; set; } = "";
    public double? LengthM { get; set; }
    public double? WeightKg { get; set; }
    public int? RemindRounds { get; set; }
    public string Notes { get; set; } = "";
    public List<CanEvent> Events { get; set; } = [];
}

/// <summary>An entry of a can's log: <see cref="Rounds"/> fired through it, a cleaning, or a first-round shift (the first
/// shot of a cold or freshly cleaned can against the rest of that string: velocity in m/s, and the point of impact in
/// MIL, up and right). A rounds entry made by tagging a string carries the string's <see cref="Tag"/>, so untagging it
/// takes the entry away again.</summary>
public sealed class CanEvent : SideRecord
{
    public const string Fired = "rounds", Cleaned = "cleaned", First = "first";
    public const string Cold = "cold", Clean = "clean";
    public static readonly IReadOnlyList<string> Kinds = [Fired, Cleaned, First];
    public static readonly IReadOnlyList<string> States = [Cold, Clean];

    public string Id { get; set; } = "";
    public string Kind { get; set; } = Fired;
    public string Date { get; set; } = "";
    public int? Rounds { get; set; }
    public string State { get; set; } = "";
    public double? VelocityMs { get; set; }
    public double? UpMil { get; set; }
    public double? RightMil { get; set; }
    public string Note { get; set; } = "";
    public string Tag { get; set; } = "";
}

/// <summary>A load's tags: which can (its id, or <see cref="Suppressors.Off"/>) each string and group was shot with.</summary>
public sealed class LoadCanTags : SideRecord
{
    public LoadLink Load { get; set; } = new();
    public List<StringTag> Strings { get; set; } = [];
    public List<GroupTag> Groups { get; set; } = [];
}

/// <summary>A measured string, named as <see cref="StringDay"/> names one (sheet title, which sheet of that title, place,
/// charge mass), and its can.</summary>
public sealed class StringTag : SideRecord
{
    public string Sheet { get; set; } = "";
    public int TitleIndex { get; set; }
    public int Charge { get; set; }
    public double MassKg { get; set; }
    public string Can { get; set; } = "";
}

/// <summary>A shot group: its sheet's title, which sheet of that title, its place on the sheet, and its can.</summary>
public sealed class GroupTag : SideRecord
{
    public string Sheet { get; set; } = "";
    public int TitleIndex { get; set; }
    public int Group { get; set; }
    public string Can { get; set; } = "";
}

public static class Suppressors
{
    public const string Name = "suppressors";
    public const int Schema = 1;
    /// <summary>The tag for "shot with no can on".</summary>
    public const string Off = "off";
    public const int MaxCans = 500, MaxEvents = 5000, MaxTags = 4096, MaxPlace = 9999, MaxRounds = 100_000;
    /// <summary>The longest and heaviest can kept (2 m, 20 kg), and the largest shift (500 m/s, 100 MIL): past any real one.</summary>
    public const double MaxLengthM = 2, MaxWeightKg = 20, MaxShiftMs = 500, MaxShiftMil = 100;

    public static readonly SideKind<SuppressorFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<SuppressorFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>After every read: no nulls, every can and entry an id of its own, values held in range (a length, weight,
    /// shift or reminder outside it is not kept; a round count is held in 0 to <see cref="MaxRounds"/>); tags whose place
    /// or mass is outside range, or whose can is gone, dropped (held in range they could name another string); one tag per
    /// string and group (the last), loads with no path or no tag dropped, one record per load path (the last).</summary>
    public static void Tidy(SuppressorFile f)
    {
        f.Cans = (f.Cans ?? []).Where(c => c != null).TakeLast(MaxCans).ToList();
        f.Loads = (f.Loads ?? []).Where(l => l != null).ToList();
        var ids = new HashSet<string>(StringComparer.Ordinal) { Off };
        foreach (var can in f.Cans)
        {
            can.Name ??= ""; can.Rifle ??= ""; can.Mount ??= ""; can.Notes ??= "";
            if (string.IsNullOrWhiteSpace(can.Id) || !ids.Add(can.Id)) { can.Id = NewId(); ids.Add(can.Id); }
            if (can.LengthM is { } m && !(double.IsFinite(m) && m > 0 && m <= MaxLengthM)) can.LengthM = null;
            if (can.WeightKg is { } w && !(double.IsFinite(w) && w > 0 && w <= MaxWeightKg)) can.WeightKg = null;
            if (can.RemindRounds is { } r && r is < 1 or > MaxRounds) can.RemindRounds = null;
            can.Events = (can.Events ?? []).Where(e => e != null).TakeLast(MaxEvents).ToList();
            var eventIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in can.Events)
            {
                e.Kind ??= CanEvent.Fired; e.Date ??= ""; e.State ??= ""; e.Note ??= ""; e.Tag ??= "";
                if (string.IsNullOrWhiteSpace(e.Id) || !eventIds.Add(e.Id)) { e.Id = NewId(); eventIds.Add(e.Id); }
                if (e.Rounds is { } n) e.Rounds = Math.Clamp(n, 0, MaxRounds);
                if (e.VelocityMs is { } v && !(double.IsFinite(v) && Math.Abs(v) <= MaxShiftMs)) e.VelocityMs = null;
                if (e.UpMil is { } u && !(double.IsFinite(u) && Math.Abs(u) <= MaxShiftMil)) e.UpMil = null;
                if (e.RightMil is { } x && !(double.IsFinite(x) && Math.Abs(x) <= MaxShiftMil)) e.RightMil = null;
            }
        }
        foreach (var l in f.Loads)
        {
            l.Load ??= new();
            l.Load.Path ??= ""; l.Load.Caliber ??= ""; l.Load.Bullet ??= ""; l.Load.Powder ??= ""; l.Load.FileName ??= ""; l.Load.Fingerprint ??= "";
            l.Strings = (l.Strings ?? []).Where(s => s != null).ToList();
            l.Groups = (l.Groups ?? []).Where(g => g != null).ToList();
            foreach (var s in l.Strings) { s.Sheet ??= ""; s.Can ??= ""; }
            foreach (var g in l.Groups) { g.Sheet ??= ""; g.Can ??= ""; }
            l.Strings = l.Strings.Where(s => ids.Contains(s.Can) && InRange(s))
                .GroupBy(s => (s.Sheet, s.TitleIndex, s.Charge, s.MassKg)).Select(g => g.Last()).TakeLast(MaxTags).ToList();
            l.Groups = l.Groups.Where(g => ids.Contains(g.Can) && g.Group is >= 0 and <= MaxPlace && g.TitleIndex is >= 0 and <= MaxPlace)
                .GroupBy(g => (g.Sheet, g.TitleIndex, g.Group)).Select(g => g.Last()).TakeLast(MaxTags).ToList();
        }
        f.Loads = f.Loads.Where(l => l.Load.Path.Length > 0 && (l.Strings.Count > 0 || l.Groups.Count > 0))
            .GroupBy(l => l.Load.Path, BrassLots.PathComparer).Select(g => g.Last()).ToList();
    }

    static bool InRange(StringTag s) =>
        s.Charge is >= 0 and <= MaxPlace && s.TitleIndex is >= 0 and <= MaxPlace
        && double.IsFinite(s.MassKg) && s.MassKg >= 0 && s.MassKg <= RangePlans.MaxMassKg;

    static bool Broken(Exception e) => e is JsonException or InvalidOperationException or FormatException or OverflowException;

    /// <summary>A file that does not read as a whole: keeps every can and load record that reads on its own, and of one
    /// whose part is broken, the parts (entries, tags) that read.</summary>
    static SuppressorFile? Salvage(JsonElement root)
    {
        var f = new SuppressorFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (root.TryGetProperty("cans", out var cans) && cans.ValueKind == JsonValueKind.Array)
            foreach (var item in cans.EnumerateArray())
                if (SalvageCan(item) is { } one) f.Cans.Add(one);
        if (root.TryGetProperty("loads", out var loads) && loads.ValueKind == JsonValueKind.Array)
            foreach (var item in loads.EnumerateArray())
                if (SalvageLoad(item) is { } one) f.Loads.Add(one);
        return f.Cans.Count > 0 || f.Loads.Count > 0 ? f : null;
    }

    static List<T> Each<T>(JsonElement arr)
    {
        var list = new List<T>();
        if (arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var one in arr.EnumerateArray())
        {
            try { if (one.Deserialize<T>(SideStore.Json) is { } t) list.Add(t); }
            catch (Exception e) when (Broken(e)) { }
        }
        return list;
    }

    static Can? SalvageCan(JsonElement item)
    {
        try { return item.Deserialize<Can>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var can = new Can();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": can.Id = p.Value.GetString() ?? ""; break;
                    case "name": can.Name = p.Value.GetString() ?? ""; break;
                    case "rifle": can.Rifle = p.Value.GetString() ?? ""; break;
                    case "mount": can.Mount = p.Value.GetString() ?? ""; break;
                    case "notes": can.Notes = p.Value.GetString() ?? ""; break;
                    case "lengthM": can.LengthM = p.Value.GetDouble(); break;
                    case "weightKg": can.WeightKg = p.Value.GetDouble(); break;
                    case "remindRounds": can.RemindRounds = p.Value.GetInt32(); break;
                    case "events": can.Events = Each<CanEvent>(p.Value); break;
                }
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return can;
    }

    static LoadCanTags? SalvageLoad(JsonElement item)
    {
        try { return item.Deserialize<LoadCanTags>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var l = new LoadCanTags();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                if (p.Name == "load") l.Load = p.Value.Deserialize<LoadLink>(SideStore.Json) ?? new();
                else if (p.Name == "strings") l.Strings = Each<StringTag>(p.Value);
                else if (p.Name == "groups") l.Groups = Each<GroupTag>(p.Value);
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return l;
    }

    // ── finding ──────────────────────────────────────────────────────────────────────────────────────────────

    public static Can? Find(SuppressorFile f, string id) => f.Cans.FirstOrDefault(c => c.Id == id);

    /// <summary>A load's tags: found by its path, or else by its identity (the load was moved); null when none.</summary>
    public static LoadCanTags? LoadOf(SuppressorFile f, LoadLink load)
    {
        var byPath = f.Loads.FirstOrDefault(l => BrassLots.PathComparer.Equals(l.Load.Path, load.Path));
        if (byPath != null) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        var same = f.Loads.Where(l => LoadLinks.FingerprintOf(l.Load) == fp).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    static bool Same(StringTag s, string sheet, int titleIndex, int charge, double massKg) =>
        s.Sheet == sheet && s.TitleIndex == titleIndex && s.Charge == charge && s.MassKg == massKg;

    /// <summary>A string's tag: a can's id, <see cref="Off"/>, or "" when it has none.</summary>
    public static string TagOf(SuppressorFile f, LoadLink load, string sheet, int titleIndex, int charge, double massKg) =>
        LoadOf(f, load)?.Strings.LastOrDefault(s => Same(s, sheet, titleIndex, charge, massKg))?.Can ?? "";

    /// <summary>A group's tag: a can's id, <see cref="Off"/>, or "" when it has none.</summary>
    public static string GroupTagOf(SuppressorFile f, LoadLink load, string sheet, int titleIndex, int group) =>
        LoadOf(f, load)?.Groups.LastOrDefault(g => g.Sheet == sheet && g.TitleIndex == titleIndex && g.Group == group)?.Can ?? "";

    /// <summary>The key a rounds entry made by tagging a string carries: the load's identity and the string's name.</summary>
    public static string StringKey(LoadLink load, string sheet, int titleIndex, int charge, double massKg) =>
        string.Join("|", LoadLinks.FingerprintOf(load), sheet, titleIndex.ToString(CultureInfo.InvariantCulture),
            charge.ToString(CultureInfo.InvariantCulture), massKg.ToString("R", CultureInfo.InvariantCulture));

    /// <summary>The can's rounds: every rounds entry added up.</summary>
    public static int Rounds(Can can) => (int)Math.Min(int.MaxValue, can.Events.Where(e => e.Kind == CanEvent.Fired).Sum(e => (long)(e.Rounds ?? 0)));

    /// <summary>The last cleaning's date (stored form), or null when it was never cleaned.</summary>
    public static string? LastCleaned(Can can) =>
        can.Events.Where(e => e.Kind == CanEvent.Cleaned && EntryDates.Parse(e.Date) != null)
            .OrderBy(e => EntryDates.Parse(e.Date)).Select(e => e.Date).LastOrDefault();

    /// <summary>The rounds since the last cleaning: rounds entries dated after it (on the same day too, when the entry was
    /// added after the cleaning). Without a cleaning, every round.</summary>
    public static int RoundsSinceCleaned(Can can)
    {
        int at = -1;
        DateTime when = DateTime.MinValue;
        for (int i = 0; i < can.Events.Count; i++)
        {
            var e = can.Events[i];
            if (e.Kind != CanEvent.Cleaned || EntryDates.Parse(e.Date) is not { } d) continue;
            if (d > when || d == when) { when = d; at = i; }
        }
        if (at < 0) return Rounds(can);
        long sum = 0;
        for (int i = 0; i < can.Events.Count; i++)
        {
            var e = can.Events[i];
            if (e.Kind != CanEvent.Fired) continue;
            var d = EntryDates.Parse(e.Date) ?? DateTime.MinValue;
            if (d > when || d == when && i > at) sum += e.Rounds ?? 0;
        }
        return (int)Math.Min(int.MaxValue, sum);
    }

    /// <summary>The cleaning reminder is due: a reminder is set and the rounds since the last cleaning reached it. Only
    /// ever said; it stops nothing.</summary>
    public static bool CleaningDue(Can can) => can.RemindRounds is { } r && RoundsSinceCleaned(can) >= r;

    /// <summary>The log, newest first (by date, then the order entered).</summary>
    public static IReadOnlyList<CanEvent> Log(Can can) =>
        can.Events.Select((e, i) => (e, i)).OrderByDescending(x => EntryDates.Parse(x.e.Date) ?? DateTime.MinValue).ThenByDescending(x => x.i).Select(x => x.e).ToList();

    /// <summary>The cans by rifle (rifles in name order, a can with no rifle last), then by name.</summary>
    public static IReadOnlyList<Can> ByRifle(SuppressorFile f) =>
        f.Cans.OrderBy(c => c.Rifle.Trim().Length == 0).ThenBy(c => c.Rifle.Trim(), StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(c => c.Name.Trim(), StringComparer.CurrentCultureIgnoreCase).ToList();

    // ── changes (made inside SideBook.Change) ────────────────────────────────────────────────────────────────

    /// <summary>Deletes a can; its tags go with it (a string it was on has no tag again).</summary>
    public static void Delete(SuppressorFile f, string id)
    {
        f.Cans.RemoveAll(c => c.Id == id);
        foreach (var l in f.Loads)
        {
            l.Strings.RemoveAll(s => s.Can == id);
            l.Groups.RemoveAll(g => g.Can == id);
        }
        f.Loads.RemoveAll(l => l.Strings.Count == 0 && l.Groups.Count == 0);
    }

    /// <summary>The load's record, found by path or identity; made when there is none and <paramref name="make"/>. A copy of
    /// a load still at its old path gets a record of its own that starts with the same tags (as <see cref="StringDays"/>).</summary>
    static LoadCanTags? Record(SuppressorFile f, LoadLink load, bool make, Func<string, bool> exists)
    {
        var id = new LoadIdentity(load.Caliber, load.Bullet, load.Powder, load.FileName);
        var l = LoadOf(f, load);
        if (l == null)
        {
            if (!make) return null;
            f.Loads.Add(l = new LoadCanTags { Load = LoadLinks.Relinked(load, load.Path, id) });
        }
        else if (!BrassLots.PathComparer.Equals(l.Load.Path, load.Path) && exists(l.Load.Path))
        {
            var copy = new LoadCanTags
            {
                Load = LoadLinks.Relinked(load, load.Path, id),
                Strings = l.Strings.Select(s => new StringTag { Sheet = s.Sheet, TitleIndex = s.TitleIndex, Charge = s.Charge, MassKg = s.MassKg, Can = s.Can, Extra = s.Extra == null ? null : new(s.Extra) }).ToList(),
                Groups = l.Groups.Select(g => new GroupTag { Sheet = g.Sheet, TitleIndex = g.TitleIndex, Group = g.Group, Can = g.Can, Extra = g.Extra == null ? null : new(g.Extra) }).ToList(),
            };
            f.Loads.Add(copy);
            l = copy;
        }
        else l.Load = LoadLinks.Relinked(l.Load, load.Path, id);
        return l;
    }

    /// <summary>Tags a string with a can (its id), with <see cref="Off"/>, or with "" (no tag). Tagging it with a can adds a
    /// rounds entry of <paramref name="rounds"/> dated <paramref name="date"/> to that can's log, carrying the string's key;
    /// any such entry the string made before (on any can) goes, so the count follows the tag. One undo step with the tag.</summary>
    public static void Tag(SuppressorFile f, LoadLink load, string sheet, int titleIndex, int charge, double massKg, string can, int rounds, string date) =>
        Tag(f, load, sheet, titleIndex, charge, massKg, can, rounds, date, File.Exists);

    internal static void Tag(SuppressorFile f, LoadLink load, string sheet, int titleIndex, int charge, double massKg, string can, int rounds, string date, Func<string, bool> exists)
    {
        sheet ??= "";
        can ??= "";
        if (can.Length > 0 && can != Off && Find(f, can) == null) return;
        var l = Record(f, load, can.Length > 0, exists);
        string key = StringKey(load, sheet, titleIndex, charge, massKg);
        foreach (var c in f.Cans) c.Events.RemoveAll(e => e.Kind == CanEvent.Fired && e.Tag == key);
        if (l == null) return;
        var mine = l.Strings.Where(s => Same(s, sheet, titleIndex, charge, massKg)).ToList();
        if (can.Length == 0) l.Strings.RemoveAll(s => Same(s, sheet, titleIndex, charge, massKg));
        else if (mine.Count == 0) l.Strings.Add(new StringTag { Sheet = sheet, TitleIndex = titleIndex, Charge = charge, MassKg = massKg, Can = can });
        else
        {
            var kept = mine[^1];
            l.Strings.RemoveAll(s => s != kept && Same(s, sheet, titleIndex, charge, massKg));
            kept.Can = can;
        }
        if (can.Length > 0 && can != Off && rounds > 0 && Find(f, can) is { } target)
            target.Events.Add(new CanEvent { Id = NewId(), Kind = CanEvent.Fired, Date = date ?? "", Rounds = Math.Min(rounds, MaxRounds), Tag = key });
        if (l.Strings.Count == 0 && l.Groups.Count == 0) f.Loads.Remove(l);
    }

    /// <summary>Tags a shot group with a can, with <see cref="Off"/>, or with "" (no tag). A group adds no rounds (its shots
    /// are most often a string's too).</summary>
    public static void TagGroup(SuppressorFile f, LoadLink load, string sheet, int titleIndex, int group, string can) =>
        TagGroup(f, load, sheet, titleIndex, group, can, File.Exists);

    internal static void TagGroup(SuppressorFile f, LoadLink load, string sheet, int titleIndex, int group, string can, Func<string, bool> exists)
    {
        sheet ??= "";
        can ??= "";
        if (can.Length > 0 && can != Off && Find(f, can) == null) return;
        var l = Record(f, load, can.Length > 0, exists);
        if (l == null) return;
        bool Mine(GroupTag g) => g.Sheet == sheet && g.TitleIndex == titleIndex && g.Group == group;
        var mine = l.Groups.Where(Mine).ToList();
        if (can.Length == 0) l.Groups.RemoveAll(Mine);
        else if (mine.Count == 0) l.Groups.Add(new GroupTag { Sheet = sheet, TitleIndex = titleIndex, Group = group, Can = can });
        else
        {
            var kept = mine[^1];
            l.Groups.RemoveAll(g => g != kept && Mine(g));
            kept.Can = can;
        }
        if (l.Strings.Count == 0 && l.Groups.Count == 0) f.Loads.Remove(l);
    }
}
