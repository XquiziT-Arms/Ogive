using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>group-stats.json. The Group statistics sheet's choices for each load: which groups are
/// taken together, the number of shots the size ranges are drawn for, the ladder's sheet and the charge each of its groups
/// was shot with. The hits stay in the load's own shot group tabs (GMP's); a load is named by its link
/// (<see cref="LoadLink"/>) and nothing is ever written into a .grtload.</summary>
public sealed class GroupStatsFile : SideDoc
{
    public List<LoadGroupStats> Loads { get; set; } = [];
}

/// <summary>A group of the load, by its sheet's title and its own name.</summary>
public sealed class GroupPick : SideRecord
{
    public string Sheet { get; set; } = "";
    public string Group { get; set; } = "";
}

/// <summary>The charge a ladder's group was shot with, in kg.</summary>
public sealed class GroupCharge : SideRecord
{
    public string Sheet { get; set; } = "";
    public string Group { get; set; } = "";
    public double ChargeKg { get; set; }
}

/// <summary>The weights set by hand for the load ranking (each 0 to <see cref="GroupStatsStore.MaxWeight"/>).</summary>
public sealed class RankWeightSet : SideRecord
{
    public double MeanRadius { get; set; }
    public double Vertical { get; set; }
    public double VelocitySd { get; set; }
    public double Flat { get; set; }
}

public sealed class LoadGroupStats : SideRecord
{
    public LoadLink Load { get; set; } = new();
    /// <summary>The group the "one group" part shows; "" sheet for the first group with hits.</summary>
    public GroupPick Shown { get; set; } = new();
    /// <summary>The groups taken together.</summary>
    public List<GroupPick> Together { get; set; } = [];
    /// <summary>The shots the size ranges are drawn for (0: the sheet's default).</summary>
    public int Shots { get; set; }
    /// <summary>The ladder's sheet, by its title ("" for none chosen).</summary>
    public string LadderSheet { get; set; } = "";
    public List<GroupCharge> Charges { get; set; } = [];
    /// <summary>The load ranking's target distance (m; null: not set, the default is used).</summary>
    public double? RankTargetM { get; set; }
    /// <summary>The load ranking's weights set by hand; null: the distance-based score.</summary>
    public RankWeightSet? RankWeights { get; set; }
}

public static class GroupStatsStore
{
    public const string Name = "group-stats";
    public const int Schema = 1;
    /// <summary>The most groups or charges a load keeps (a damaged file is held small).</summary>
    public const int MaxItems = 500;
    public const int MaxText = 500;
    /// <summary>The highest charge kept (kg).</summary>
    public const double MaxChargeKg = 1;
    /// <summary>The highest weight kept for the load ranking.</summary>
    public const double MaxWeight = 100;

    public static readonly SideKind<GroupStatsFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<GroupStatsFile> Open(SideStore store) => new(store, Kind);

    static string Clip(string? s) => s is null ? "" : s.Length > MaxText ? s[..MaxText] : s;

    static bool WeightOk(double w) => double.IsFinite(w) && w >= 0 && w <= MaxWeight;

    /// <summary>Each weight in range and at least one above 0.</summary>
    public static bool WeightsOk(RankWeightSet w) =>
        WeightOk(w.MeanRadius) && WeightOk(w.Vertical) && WeightOk(w.VelocitySd) && WeightOk(w.Flat)
        && w.MeanRadius + w.Vertical + w.VelocitySd + w.Flat > 0;

    public static bool ChargeOk(double kg) => double.IsFinite(kg) && kg > 0 && kg <= MaxChargeKg;

    /// <summary>After every read: no nulls, texts held short, charges in range (one that is not is dropped), the shots in
    /// range (else 0), one pick and one charge per group, one record per load path (the last).</summary>
    public static void Tidy(GroupStatsFile f)
    {
        f.Loads = (f.Loads ?? []).Where(l => l != null).ToList();
        foreach (var l in f.Loads)
        {
            l.Load ??= new();
            l.Load.Path ??= ""; l.Load.Caliber ??= ""; l.Load.Bullet ??= ""; l.Load.Powder ??= ""; l.Load.FileName ??= ""; l.Load.Fingerprint ??= "";
            l.Shown ??= new();
            l.Shown.Sheet = Clip(l.Shown.Sheet);
            l.Shown.Group = Clip(l.Shown.Group);
            l.Together = (l.Together ?? []).Where(p => p != null).Take(MaxItems).ToList();
            foreach (var p in l.Together) { p.Sheet = Clip(p.Sheet); p.Group = Clip(p.Group); }
            l.Together = l.Together.GroupBy(p => (p.Sheet, p.Group)).Select(g => g.First()).ToList();
            l.Shots = l.Shots >= 2 && l.Shots <= GroupStats.MaxShots ? l.Shots : 0;
            l.LadderSheet = Clip(l.LadderSheet);
            l.Charges = (l.Charges ?? []).Where(c => c != null).Take(MaxItems).ToList();
            foreach (var c in l.Charges) { c.Sheet = Clip(c.Sheet); c.Group = Clip(c.Group); }
            l.Charges = l.Charges.Where(c => ChargeOk(c.ChargeKg))
                .GroupBy(c => (c.Sheet, c.Group)).Select(g => g.Last()).ToList();
            if (l.RankTargetM is { } t && !LoadRanking.TargetOk(t)) l.RankTargetM = null;
            if (l.RankWeights is { } w && !WeightsOk(w)) l.RankWeights = null;
        }
        f.Loads = f.Loads.Where(l => l.Load.Path.Length > 0)
            .GroupBy(l => l.Load.Path, BrassLots.PathComparer).Select(g => g.Last()).ToList();
    }

    /// <summary>A file that does not read as a whole: keeps every load's record that reads on its own (and of a record whose
    /// one part is broken, the parts that read).</summary>
    static GroupStatsFile? Salvage(JsonElement root)
    {
        var f = new GroupStatsFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (!root.TryGetProperty("loads", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
            if (SalvageLoad(item) is { } one) f.Loads.Add(one);
        return f.Loads.Count > 0 ? f : null;
    }

    static bool Bad(Exception e) => e is JsonException or InvalidOperationException or FormatException or OverflowException;

    static LoadGroupStats? SalvageLoad(JsonElement item)
    {
        try { return item.Deserialize<LoadGroupStats>(SideStore.Json); }
        catch (Exception e) when (Bad(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var l = new LoadGroupStats();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "load": l.Load = p.Value.Deserialize<LoadLink>(SideStore.Json) ?? new(); break;
                    case "shown": l.Shown = p.Value.Deserialize<GroupPick>(SideStore.Json) ?? new(); break;
                    case "together": l.Together = Each<GroupPick>(p.Value); break;
                    case "shots": l.Shots = p.Value.GetInt32(); break;
                    case "ladderSheet": l.LadderSheet = p.Value.GetString() ?? ""; break;
                    case "charges": l.Charges = Each<GroupCharge>(p.Value); break;
                    case "rankTargetM": l.RankTargetM = p.Value.ValueKind == JsonValueKind.Null ? null : p.Value.GetDouble(); break;
                    case "rankWeights": l.RankWeights = p.Value.Deserialize<RankWeightSet>(SideStore.Json); break;
                }
            }
            catch (Exception e) when (Bad(e)) { }
        }
        return l;
    }

    /// <summary>The items of an array that read on their own.</summary>
    static List<T> Each<T>(JsonElement arr) where T : class
    {
        var list = new List<T>();
        if (arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in arr.EnumerateArray())
        {
            try { if (e.Deserialize<T>(SideStore.Json) is { } one) list.Add(one); }
            catch (Exception ex) when (Bad(ex)) { }
        }
        return list;
    }

    /// <summary>A load's record: found by its path, or else by its identity (the load was moved); null when none.</summary>
    public static LoadGroupStats? LoadOf(GroupStatsFile f, LoadLink load)
    {
        var byPath = f.Loads.FirstOrDefault(l => BrassLots.PathComparer.Equals(l.Load.Path, load.Path));
        if (byPath != null) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        var same = f.Loads.Where(l => LoadLinks.FingerprintOf(l.Load) == fp).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    public static LoadGroupStats Copy(LoadGroupStats r) => new()
    {
        Load = r.Load,
        Shown = new GroupPick { Sheet = r.Shown.Sheet, Group = r.Shown.Group },
        Together = r.Together.Select(p => new GroupPick { Sheet = p.Sheet, Group = p.Group }).ToList(),
        Shots = r.Shots,
        LadderSheet = r.LadderSheet,
        Charges = r.Charges.Select(c => new GroupCharge { Sheet = c.Sheet, Group = c.Group, ChargeKg = c.ChargeKg }).ToList(),
        RankTargetM = r.RankTargetM,
        RankWeights = r.RankWeights is { } w ? new RankWeightSet { MeanRadius = w.MeanRadius, Vertical = w.Vertical, VelocitySd = w.VelocitySd, Flat = w.Flat } : null,
    };

    /// <summary>The record to change for a load (inside SideBook.Change), made new when there is none; a copy of a load still
    /// at its old path gets its own record, a moved load's record is pointed at where it is now (as DownrangeStore.For).</summary>
    public static LoadGroupStats For(GroupStatsFile f, LoadLink load) => For(f, load, File.Exists);

    internal static LoadGroupStats For(GroupStatsFile f, LoadLink load, Func<string, bool> exists)
    {
        var id = new LoadIdentity(load.Caliber, load.Bullet, load.Powder, load.FileName);
        var l = LoadOf(f, load);
        if (l == null)
        {
            l = new LoadGroupStats { Load = LoadLinks.Relinked(load, load.Path, id) };
            f.Loads.Add(l);
        }
        else if (!BrassLots.PathComparer.Equals(l.Load.Path, load.Path) && exists(l.Load.Path))
        {
            var copy = Copy(l);
            copy.Load = LoadLinks.Relinked(load, load.Path, id);
            f.Loads.Add(copy);
            l = copy;
        }
        else l.Load = LoadLinks.Relinked(l.Load, load.Path, id);
        return l;
    }

    /// <summary>The charge kept for a group (kg); null when none.</summary>
    public static double? ChargeOf(LoadGroupStats r, string sheet, string group) =>
        r.Charges.LastOrDefault(c => c.Sheet == sheet && c.Group == group) is { } c && ChargeOk(c.ChargeKg) ? c.ChargeKg : null;

    /// <summary>Sets (or, with null, clears) the charge kept for a group.</summary>
    public static void SetCharge(LoadGroupStats r, string sheet, string group, double? kg)
    {
        r.Charges.RemoveAll(c => c.Sheet == sheet && c.Group == group);
        if (kg is { } v && ChargeOk(v)) r.Charges.Add(new GroupCharge { Sheet = sheet, Group = group, ChargeKg = v });
    }

    public static bool IsTogether(LoadGroupStats r, string sheet, string group) => r.Together.Any(p => p.Sheet == sheet && p.Group == group);

    public static void SetTogether(LoadGroupStats r, string sheet, string group, bool on)
    {
        r.Together.RemoveAll(p => p.Sheet == sheet && p.Group == group);
        if (on && r.Together.Count < MaxItems) r.Together.Add(new GroupPick { Sheet = sheet, Group = group });
    }
}
