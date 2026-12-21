using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>Handguns.json. The user's handguns (a pistol or a revolver, its barrel length and, for
/// a revolver, its cylinder gap, notes, and a log of plunk tests and feed notes), and for each handgun load the speed the
/// user measured, the power factor threshold they typed, the coldest temperature they expect and a log of crimps. A load is
/// named by its link (<see cref="LoadLink"/>), never in its own file; nothing is ever written into a .grtload. The cylinder
/// gap is a note only: Ogive has no gas-loss model of its own.</summary>
public sealed class HandgunFile : SideDoc
{
    public List<Handgun> Guns { get; set; } = [];
    public List<LoadHandgun> Loads { get; set; } = [];
}

/// <summary>One handgun. Lengths in m.</summary>
public sealed class Handgun : SideRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary><see cref="Handguns.Pistol"/> or <see cref="Handguns.Revolver"/>.</summary>
    public string Kind { get; set; } = Handguns.Pistol;
    public double? BarrelM { get; set; }
    /// <summary>The cylinder gap of a revolver (m): recorded, never modelled.</summary>
    public double? GapM { get; set; }
    public string Notes { get; set; } = "";
    public List<GunCheck> Checks { get; set; } = [];
}

/// <summary>A plunk test or a feed note for a handgun, with the load it was (its file name; "" for none).</summary>
public sealed class GunCheck : SideRecord
{
    public string Id { get; set; } = "";
    /// <summary>Stored as <see cref="EntryDates"/> keeps it.</summary>
    public string Date { get; set; } = "";
    /// <summary><see cref="Handguns.Plunk"/> or <see cref="Handguns.Feed"/>.</summary>
    public string Kind { get; set; } = Handguns.Plunk;
    /// <summary><see cref="Handguns.Passed"/>, <see cref="Handguns.Failed"/>, or "" for a note only.</summary>
    public string Result { get; set; } = "";
    public string Load { get; set; } = "";
    public string Note { get; set; } = "";
}

/// <summary>A handgun load's inputs: the measured speed (m/s) and the temperature it was measured at (°C; null for the
/// load's own powder temperature), the threshold the user typed, the coldest temperature they expect (°C), and its crimps.</summary>
public sealed class LoadHandgun : SideRecord
{
    public LoadLink Load { get; set; } = new();
    public double? VelocityMs { get; set; }
    public double? MeasuredAtC { get; set; }
    public double? Threshold { get; set; }
    public double? ColdC { get; set; }
    public List<CrimpEntry> Crimps { get; set; } = [];
}

/// <summary>One crimp of a load: its type, the diameter measured over it (m; null when none was), a note.</summary>
public sealed class CrimpEntry : SideRecord
{
    public string Id { get; set; } = "";
    public string Date { get; set; } = "";
    /// <summary>One of <see cref="Handguns.CrimpTypes"/>.</summary>
    public string Type { get; set; } = Handguns.Taper;
    public double? DiameterM { get; set; }
    public string Note { get; set; } = "";
}

public static class Handguns
{
    public const string Name = "handguns";
    public const int Schema = 1;
    public const string Pistol = "pistol", Revolver = "revolver";
    public const string Plunk = "plunk", Feed = "feed";
    public const string Passed = "passed", Failed = "failed";
    public const string Taper = "taper", Roll = "roll", Profile = "profile", NoCrimp = "none";
    public static readonly string[] Kinds = [Pistol, Revolver];
    public static readonly string[] CheckKinds = [Plunk, Feed];
    public static readonly string[] Results = [Passed, Failed, ""];
    public static readonly string[] CrimpTypes = [Taper, Roll, Profile, NoCrimp];

    /// <summary>The longest barrel kept (m), the widest cylinder gap and the widest crimp diameter: a slip is held, a
    /// nonsense number is not.</summary>
    public const double MaxBarrelM = 1, MaxGapM = 0.005, MaxDiameterM = 0.05;

    public static readonly SideKind<HandgunFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<HandgunFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    public static bool BarrelOk(double m) => double.IsFinite(m) && m > 0 && m <= MaxBarrelM;
    public static bool GapOk(double m) => double.IsFinite(m) && m >= 0 && m <= MaxGapM;
    public static bool DiameterOk(double m) => double.IsFinite(m) && m > 0 && m <= MaxDiameterM;

    static double? Keep(double? v, Func<double, bool> ok) => v is { } x && ok(x) ? x : null;

    /// <summary>After every read: no nulls, every gun and entry an id (unique), the choices one of theirs, every number in
    /// range or not there, a gap only on a revolver, one record per load path (the last).</summary>
    public static void Tidy(HandgunFile f)
    {
        f.Guns = (f.Guns ?? []).Where(g => g != null).ToList();
        var ids = new HashSet<string>();
        string Unique(string? id)
        {
            if (string.IsNullOrWhiteSpace(id) || !ids.Add(id)) { id = NewId(); ids.Add(id); }
            return id;
        }
        foreach (var g in f.Guns)
        {
            g.Id = Unique(g.Id);
            g.Name ??= ""; g.Notes ??= "";
            if (!Kinds.Contains(g.Kind)) g.Kind = Pistol;
            g.BarrelM = Keep(g.BarrelM, BarrelOk);
            g.GapM = g.Kind == Revolver ? Keep(g.GapM, GapOk) : null;
            g.Checks = (g.Checks ?? []).Where(c => c != null).ToList();
            foreach (var c in g.Checks)
            {
                c.Id = Unique(c.Id);
                c.Date ??= ""; c.Load ??= ""; c.Note ??= "";
                if (!CheckKinds.Contains(c.Kind)) c.Kind = Plunk;
                if (!Results.Contains(c.Result ?? "")) c.Result = "";
                c.Result ??= "";
            }
        }
        f.Loads = (f.Loads ?? []).Where(l => l != null).ToList();
        foreach (var l in f.Loads)
        {
            l.Load ??= new();
            l.Load.Path ??= ""; l.Load.Caliber ??= ""; l.Load.Bullet ??= ""; l.Load.Powder ??= ""; l.Load.FileName ??= ""; l.Load.Fingerprint ??= "";
            l.VelocityMs = Keep(l.VelocityMs, PowerFactor.VelocityOk);
            l.MeasuredAtC = Keep(l.MeasuredAtC, RangeDays.PowderOk);
            l.Threshold = Keep(l.Threshold, PowerFactor.ThresholdOk);
            l.ColdC = Keep(l.ColdC, RangeDays.PowderOk);
            l.Crimps = (l.Crimps ?? []).Where(c => c != null).ToList();
            foreach (var c in l.Crimps)
            {
                c.Id = Unique(c.Id);
                c.Date ??= ""; c.Note ??= "";
                if (!CrimpTypes.Contains(c.Type)) c.Type = Taper;
                c.DiameterM = Keep(c.DiameterM, DiameterOk);
            }
        }
        f.Loads = f.Loads.Where(l => l.Load.Path.Length > 0)
            .GroupBy(l => l.Load.Path, BrassLots.PathComparer).Select(g => g.Last()).ToList();
    }

    // ── a file that does not read as a whole ─────────────────────────────────────────────────────────────────────

    static bool Broken(Exception e) => e is JsonException or InvalidOperationException or FormatException or OverflowException;

    /// <summary>Keeps every gun and every load's record that reads on its own (and of one whose one part is broken, the
    /// parts that read).</summary>
    static HandgunFile? Salvage(JsonElement root)
    {
        var f = new HandgunFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (root.TryGetProperty("guns", out var guns) && guns.ValueKind == JsonValueKind.Array)
            foreach (var item in guns.EnumerateArray())
                if (SalvageGun(item) is { } g) f.Guns.Add(g);
        if (root.TryGetProperty("loads", out var loads) && loads.ValueKind == JsonValueKind.Array)
            foreach (var item in loads.EnumerateArray())
                if (SalvageLoad(item) is { } l) f.Loads.Add(l);
        return f.Guns.Count + f.Loads.Count > 0 ? f : null;
    }

    static List<T> SalvageList<T>(JsonElement arr, Func<JsonElement, T?> one) where T : class
    {
        var list = new List<T>();
        if (arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var item in arr.EnumerateArray())
            if (one(item) is { } x) list.Add(x);
        return list;
    }

    static Handgun? SalvageGun(JsonElement item)
    {
        try { return item.Deserialize<Handgun>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var g = new Handgun();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": g.Id = p.Value.GetString() ?? ""; break;
                    case "name": g.Name = p.Value.GetString() ?? ""; break;
                    case "kind": g.Kind = p.Value.GetString() ?? ""; break;
                    case "barrelM": g.BarrelM = p.Value.ValueKind == JsonValueKind.Null ? null : p.Value.GetDouble(); break;
                    case "gapM": g.GapM = p.Value.ValueKind == JsonValueKind.Null ? null : p.Value.GetDouble(); break;
                    case "notes": g.Notes = p.Value.GetString() ?? ""; break;
                    case "checks": g.Checks = SalvageList(p.Value, SalvageCheck); break;
                }
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return g;
    }

    static GunCheck? SalvageCheck(JsonElement item)
    {
        try { return item.Deserialize<GunCheck>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var c = new GunCheck();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": c.Id = p.Value.GetString() ?? ""; break;
                    case "date": c.Date = p.Value.GetString() ?? ""; break;
                    case "kind": c.Kind = p.Value.GetString() ?? ""; break;
                    case "result": c.Result = p.Value.GetString() ?? ""; break;
                    case "load": c.Load = p.Value.GetString() ?? ""; break;
                    case "note": c.Note = p.Value.GetString() ?? ""; break;
                }
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return c;
    }

    static LoadHandgun? SalvageLoad(JsonElement item)
    {
        try { return item.Deserialize<LoadHandgun>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var l = new LoadHandgun();
        static double? Number(JsonElement v) => v.ValueKind == JsonValueKind.Null ? null : v.GetDouble();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "load": l.Load = p.Value.Deserialize<LoadLink>(SideStore.Json) ?? new(); break;
                    case "velocityMs": l.VelocityMs = Number(p.Value); break;
                    case "measuredAtC": l.MeasuredAtC = Number(p.Value); break;
                    case "threshold": l.Threshold = Number(p.Value); break;
                    case "coldC": l.ColdC = Number(p.Value); break;
                    case "crimps": l.Crimps = SalvageList(p.Value, SalvageCrimp); break;
                }
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return l;
    }

    static CrimpEntry? SalvageCrimp(JsonElement item)
    {
        try { return item.Deserialize<CrimpEntry>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var c = new CrimpEntry();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": c.Id = p.Value.GetString() ?? ""; break;
                    case "date": c.Date = p.Value.GetString() ?? ""; break;
                    case "type": c.Type = p.Value.GetString() ?? ""; break;
                    case "diameterM": c.DiameterM = p.Value.ValueKind == JsonValueKind.Null ? null : p.Value.GetDouble(); break;
                    case "note": c.Note = p.Value.GetString() ?? ""; break;
                }
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return c;
    }

    // ── finding and changing ─────────────────────────────────────────────────────────────────────────────────────

    public static Handgun? Find(HandgunFile f, string id) => f.Guns.FirstOrDefault(g => g.Id == id);

    public static void Delete(HandgunFile f, string id) => f.Guns.RemoveAll(g => g.Id == id);

    /// <summary>A log's entries, newest first (by date, then as entered).</summary>
    public static IReadOnlyList<T> Newest<T>(IEnumerable<T> entries, Func<T, string> date) =>
        entries.Select((e, i) => (e, i)).OrderByDescending(x => EntryDates.Parse(date(x.e)) ?? DateTime.MinValue).ThenByDescending(x => x.i)
            .Select(x => x.e).ToList();

    /// <summary>A load's record: found by its path, or else by its identity (the load was moved); null when none.</summary>
    public static LoadHandgun? LoadOf(HandgunFile f, LoadLink load)
    {
        var byPath = f.Loads.FirstOrDefault(l => BrassLots.PathComparer.Equals(l.Load.Path, load.Path));
        if (byPath != null) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        var same = f.Loads.Where(l => LoadLinks.FingerprintOf(l.Load) == fp).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    public static LoadHandgun Copy(LoadHandgun r) => new()
    {
        Load = r.Load, VelocityMs = r.VelocityMs, MeasuredAtC = r.MeasuredAtC, Threshold = r.Threshold, ColdC = r.ColdC,
        Crimps = r.Crimps.Select(c => new CrimpEntry { Id = NewId(), Date = c.Date, Type = c.Type, DiameterM = c.DiameterM, Note = c.Note }).ToList(),
    };

    /// <summary>The record to change for a load (inside SideBook.Change), made when there is none; a copy of a load still at
    /// its old path gets its own record, a moved load's record is pointed at where it is now (as
    /// <see cref="DownrangeStore.For(DownrangeFile, LoadLink, Func{LoadDownrange})"/>).</summary>
    public static LoadHandgun For(HandgunFile f, LoadLink load) => For(f, load, File.Exists);

    internal static LoadHandgun For(HandgunFile f, LoadLink load, Func<string, bool> exists)
    {
        var id = new LoadIdentity(load.Caliber, load.Bullet, load.Powder, load.FileName);
        var l = LoadOf(f, load);
        if (l == null)
        {
            l = new LoadHandgun { Load = LoadLinks.Relinked(load, load.Path, id) };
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
}
