using System.Text.Json;
using Grt.Core;

namespace Ogive.Core.Store;

/// <summary>Optics.json. The user's scopes (each on a rifle, named as typed until the rifles are there to link it to),
/// their tall-target tests (dialled against measured: the real click factor) and their zero records (date, ammunition
/// lot, load, conditions, the turret's clicks). A load is named by its link (<see cref="LoadLink"/>); nothing is ever
/// written into a .grtload.</summary>
public sealed class OpticsFile : SideDoc
{
    public List<ScopeRecord> Scopes { get; set; } = [];
    public List<TallTargetTest> Tests { get; set; } = [];
    public List<ZeroRecord> Zeros { get; set; } = [];
}

/// <summary>A scope on a rifle. Its click is a nominal angle in true minutes of angle (1/60 degree) or milliradians; a
/// tall-target test can give the factor that turns it into the angle the turret really moves.</summary>
public sealed class ScopeRecord : SideRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The rifle it sits on, by name as typed (the rifles link it later).</summary>
    public string Rifle { get; set; } = "";
    /// <summary>The height of the scope's axis above the bore's, m; null when not typed.</summary>
    public double? SightHeightM { get; set; }
    /// <summary>One click, in <see cref="ClickUnit"/>; null when not typed.</summary>
    public double? ClickValue { get; set; }
    /// <summary><see cref="OpticsMath.Moa"/> or <see cref="OpticsMath.Mil"/>.</summary>
    public string ClickUnit { get; set; } = OpticsMath.Moa;
    /// <summary>The real click over the nominal one, from a tall-target test; null for none (1).</summary>
    public double? Factor { get; set; }
    public string Notes { get; set; } = "";
}

/// <summary>A tall-target test: clicks dialled at a distance, and how far the point of impact moved on the target.</summary>
public sealed class TallTargetTest : SideRecord
{
    public string Id { get; set; } = "";
    /// <summary>The scope's id.</summary>
    public string Scope { get; set; } = "";
    public string Date { get; set; } = "";
    public double? DistanceM { get; set; }
    public double? Clicks { get; set; }
    /// <summary>The measured move on the target, m.</summary>
    public double? MeasuredM { get; set; }
    public string Notes { get; set; } = "";
}

/// <summary>A zero: the day, the distance, the ammunition (lot as typed, load as a link), the conditions, and where the
/// turrets stood, in clicks from the scope's own mark.</summary>
public sealed class ZeroRecord : SideRecord
{
    public string Id { get; set; } = "";
    public string Scope { get; set; } = "";
    public string Date { get; set; } = "";
    public double? RangeM { get; set; }
    public string AmmoLot { get; set; } = "";
    public LoadLink? Load { get; set; }
    public double? ElevationClicks { get; set; }
    public double? WindageClicks { get; set; }
    public double? AirTempC { get; set; }
    public double? PressurePa { get; set; }
    public double? HumidityPct { get; set; }
    public string Notes { get; set; } = "";
}

public static class OpticsStore
{
    public const string Name = "optics";
    public const int Schema = 1;

    public static readonly SideKind<OpticsFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<OpticsFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    // what Ogive keeps (anything else is a slip and is not kept): a sight height 0..1 m (the Downrange sheet's own box), a
    // click above 0 up to 10 units, a factor 0.5..2, a distance above 0 up to 5 km, up to 10 000 clicks dialled (more than
    // 0) or on a turret (either way), a measured move above 0 up to 50 m
    public const double MaxSightM = 1, MaxClick = 10, MinFactor = 0.5, MaxFactor = 2, MaxDistanceM = 5000, MaxClicks = 10000, MaxMeasuredM = 50;

    public static bool SightOk(double m) => double.IsFinite(m) && m >= 0 && m <= MaxSightM;
    public static bool ClickOk(double v) => double.IsFinite(v) && v > 0 && v <= MaxClick;
    public static bool FactorOk(double f) => double.IsFinite(f) && f >= MinFactor && f <= MaxFactor;
    public static bool DistanceOk(double m) => double.IsFinite(m) && m > 0 && m <= MaxDistanceM;
    public static bool DialledOk(double c) => double.IsFinite(c) && c > 0 && c <= MaxClicks;
    public static bool TurretOk(double c) => double.IsFinite(c) && Math.Abs(c) <= MaxClicks;
    public static bool MeasuredOk(double m) => double.IsFinite(m) && m > 0 && m <= MaxMeasuredM;

    /// <summary>After every read: no nulls, every record an id (unique in its list), every number in range or not there, a
    /// known click unit, a link without a path dropped.</summary>
    public static void Tidy(OpticsFile f)
    {
        f.Scopes = (f.Scopes ?? []).Where(s => s != null).ToList();
        f.Tests = (f.Tests ?? []).Where(t => t != null).ToList();
        f.Zeros = (f.Zeros ?? []).Where(z => z != null).ToList();
        var ids = new HashSet<string>();
        foreach (var s in f.Scopes)
        {
            s.Name ??= ""; s.Rifle ??= ""; s.Notes ??= "";
            Unique(s.Id, ids, id => s.Id = id);
            if (s.ClickUnit != OpticsMath.Mil) s.ClickUnit = OpticsMath.Moa;
            s.SightHeightM = Keep(s.SightHeightM, SightOk);
            s.ClickValue = Keep(s.ClickValue, ClickOk);
            s.Factor = Keep(s.Factor, FactorOk);
        }
        ids.Clear();
        foreach (var t in f.Tests)
        {
            t.Scope ??= ""; t.Date ??= ""; t.Notes ??= "";
            Unique(t.Id, ids, id => t.Id = id);
            t.DistanceM = Keep(t.DistanceM, DistanceOk);
            t.Clicks = Keep(t.Clicks, DialledOk);
            t.MeasuredM = Keep(t.MeasuredM, MeasuredOk);
        }
        ids.Clear();
        foreach (var z in f.Zeros)
        {
            z.Scope ??= ""; z.Date ??= ""; z.AmmoLot ??= ""; z.Notes ??= "";
            Unique(z.Id, ids, id => z.Id = id);
            z.RangeM = Keep(z.RangeM, DistanceOk);
            z.ElevationClicks = Keep(z.ElevationClicks, TurretOk);
            z.WindageClicks = Keep(z.WindageClicks, TurretOk);
            z.AirTempC = Keep(z.AirTempC, RangeDays.AirOk);
            z.PressurePa = Keep(z.PressurePa, RangeDays.PressureOk);
            z.HumidityPct = Keep(z.HumidityPct, RangeDays.HumidityOk);
            if (z.Load != null)
            {
                z.Load.Path ??= ""; z.Load.Caliber ??= ""; z.Load.Bullet ??= ""; z.Load.Powder ??= ""; z.Load.FileName ??= ""; z.Load.Fingerprint ??= "";
                if (z.Load.Path.Length == 0) z.Load = null;
            }
        }
    }

    static void Unique(string? id, HashSet<string> ids, Action<string> set)
    {
        if (!string.IsNullOrWhiteSpace(id) && ids.Add(id)) return;
        string fresh = NewId();
        ids.Add(fresh);
        set(fresh);
    }

    static double? Keep(double? v, Func<double, bool> ok) => v is { } x && ok(x) ? x : null;

    /// <summary>A file that does not read as a whole: keeps every record that reads on its own (and of a record whose one
    /// value is broken, the values that read).</summary>
    static OpticsFile? Salvage(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        var f = new OpticsFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        f.Scopes = List(root, "scopes", SalvageScope);
        f.Tests = List(root, "tests", SalvageTest);
        f.Zeros = List(root, "zeros", SalvageZero);
        return f.Scopes.Count + f.Tests.Count + f.Zeros.Count > 0 ? f : null;
    }

    static List<T> List<T>(JsonElement root, string name, Func<JsonElement, T?> one) where T : class
    {
        var list = new List<T>();
        if (!root.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var item in arr.EnumerateArray())
            if (one(item) is { } x) list.Add(x);
        return list;
    }

    static T? Whole<T>(JsonElement item) where T : class
    {
        try { return item.Deserialize<T>(SideStore.Json); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { return null; }
    }

    /// <summary>Each property on its own: one that does not read is left at its default.</summary>
    static void Each(JsonElement item, Action<JsonProperty> read)
    {
        foreach (var p in item.EnumerateObject())
        {
            try { read(p); }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { }
        }
    }

    static ScopeRecord? SalvageScope(JsonElement item)
    {
        if (Whole<ScopeRecord>(item) is { } whole) return whole;
        if (item.ValueKind != JsonValueKind.Object) return null;
        var s = new ScopeRecord();
        Each(item, p =>
        {
            switch (p.Name)
            {
                case "id": s.Id = p.Value.GetString() ?? ""; break;
                case "name": s.Name = p.Value.GetString() ?? ""; break;
                case "rifle": s.Rifle = p.Value.GetString() ?? ""; break;
                case "sightHeightM": s.SightHeightM = p.Value.GetDouble(); break;
                case "clickValue": s.ClickValue = p.Value.GetDouble(); break;
                case "clickUnit": s.ClickUnit = p.Value.GetString() ?? ""; break;
                case "factor": s.Factor = p.Value.GetDouble(); break;
                case "notes": s.Notes = p.Value.GetString() ?? ""; break;
            }
        });
        return s;
    }

    static TallTargetTest? SalvageTest(JsonElement item)
    {
        if (Whole<TallTargetTest>(item) is { } whole) return whole;
        if (item.ValueKind != JsonValueKind.Object) return null;
        var t = new TallTargetTest();
        Each(item, p =>
        {
            switch (p.Name)
            {
                case "id": t.Id = p.Value.GetString() ?? ""; break;
                case "scope": t.Scope = p.Value.GetString() ?? ""; break;
                case "date": t.Date = p.Value.GetString() ?? ""; break;
                case "distanceM": t.DistanceM = p.Value.GetDouble(); break;
                case "clicks": t.Clicks = p.Value.GetDouble(); break;
                case "measuredM": t.MeasuredM = p.Value.GetDouble(); break;
                case "notes": t.Notes = p.Value.GetString() ?? ""; break;
            }
        });
        return t;
    }

    static ZeroRecord? SalvageZero(JsonElement item)
    {
        if (Whole<ZeroRecord>(item) is { } whole) return whole;
        if (item.ValueKind != JsonValueKind.Object) return null;
        var z = new ZeroRecord();
        Each(item, p =>
        {
            switch (p.Name)
            {
                case "id": z.Id = p.Value.GetString() ?? ""; break;
                case "scope": z.Scope = p.Value.GetString() ?? ""; break;
                case "date": z.Date = p.Value.GetString() ?? ""; break;
                case "rangeM": z.RangeM = p.Value.GetDouble(); break;
                case "ammoLot": z.AmmoLot = p.Value.GetString() ?? ""; break;
                case "load": z.Load = p.Value.Deserialize<LoadLink>(SideStore.Json); break;
                case "elevationClicks": z.ElevationClicks = p.Value.GetDouble(); break;
                case "windageClicks": z.WindageClicks = p.Value.GetDouble(); break;
                case "airTempC": z.AirTempC = p.Value.GetDouble(); break;
                case "pressurePa": z.PressurePa = p.Value.GetDouble(); break;
                case "humidityPct": z.HumidityPct = p.Value.GetDouble(); break;
                case "notes": z.Notes = p.Value.GetString() ?? ""; break;
            }
        });
        return z;
    }

    // ── what the file says ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>The scopes by rifle, then by name, then as entered.</summary>
    public static IReadOnlyList<ScopeRecord> Ordered(OpticsFile f) =>
        f.Scopes.Select((s, i) => (s, i))
            .OrderBy(x => x.s.Rifle.Trim().Length == 0 ? 1 : 0).ThenBy(x => x.s.Rifle.Trim(), StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.s.Name.Trim(), StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.i).Select(x => x.s).ToList();

    public static ScopeRecord? Find(OpticsFile f, string id) => f.Scopes.FirstOrDefault(s => s.Id == id);

    /// <summary>A scope's tests, newest first.</summary>
    public static IReadOnlyList<TallTargetTest> TestsOf(OpticsFile f, string scope) =>
        f.Tests.Select((t, i) => (t, i)).Where(x => x.t.Scope == scope)
            .OrderByDescending(x => EntryDates.Parse(x.t.Date) ?? DateTime.MinValue).ThenByDescending(x => x.i).Select(x => x.t).ToList();

    /// <summary>A scope's zeros, oldest first (the order the shift log reads in).</summary>
    public static IReadOnlyList<ZeroRecord> ZerosOf(OpticsFile f, string scope) =>
        f.Zeros.Select((z, i) => (z, i)).Where(x => x.z.Scope == scope)
            .OrderBy(x => EntryDates.Parse(x.z.Date) ?? DateTime.MinValue).ThenBy(x => x.i).Select(x => x.z).ToList();

    /// <summary>Deletes a scope with its tests and zeros (one undo step brings them all back).</summary>
    public static void Delete(OpticsFile f, string id)
    {
        f.Scopes.RemoveAll(s => s.Id == id);
        f.Tests.RemoveAll(t => t.Scope == id);
        f.Zeros.RemoveAll(z => z.Scope == id);
    }

    /// <summary>The scope's real click in its unit: the nominal click times the tall-target factor (1 when there is none);
    /// null when no click is typed.</summary>
    public static double? RealClick(ScopeRecord s) => s.ClickValue is { } c ? OpticsMath.RealClick(c, s.Factor) : null;
}
