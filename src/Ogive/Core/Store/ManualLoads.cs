using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>manual-loads.json. For each load, the published loads the user typed in from their own
/// manuals, to see how GMP's engine compares with them. It is the user's own private copy: Ogive ships none (not even an
/// example), never puts it in a bundle (<see cref="Bundles"/> lists the side files it carries, and this is not one), and it
/// stays on this computer (only the local backups copy it, as every side file). Everything is in GMP's base units: kg, m,
/// m/s and bar. Pressure is a piezo or a conformal transducer figure in bar or psi as typed; a CUP figure is never taken
/// (it is another way of measuring, not a unit).</summary>
public sealed class ManualLoadsFile : SideDoc
{
    public List<ManualLoadSet> Loads { get; set; } = [];
}

/// <summary>A load's published loads.</summary>
public sealed class ManualLoadSet : SideRecord
{
    public LoadLink Load { get; set; } = new();
    public List<PublishedLoad> Rows { get; set; } = [];
}

/// <summary>One published load as the user typed it. <see cref="Powder"/> is "" for the load's own powder, else a powder's
/// name as the powder lists show it (maker, name and lot) with <see cref="PowderUser"/> saying it is one of the user's own
/// entries. A barrel length or overall length of 0 means the load's own. A pressure of 0 means none was given.</summary>
public sealed class PublishedLoad : SideRecord
{
    public string Id { get; set; } = "";
    /// <summary>Where it is from, in the user's words (a manual and its page, say).</summary>
    public string Source { get; set; } = "";
    public string Powder { get; set; } = "";
    public bool PowderUser { get; set; }
    public double ChargeKg { get; set; }
    public double BarrelM { get; set; }
    public double OalM { get; set; }
    public double VelocityMs { get; set; }
    public double PressureBar { get; set; }
}

public static class ManualLoads
{
    public const string Name = "manual-loads";
    public const int Schema = 1;
    /// <summary>The most published loads kept for one load, and the longest text kept.</summary>
    public const int MaxRows = 2000, MaxText = 200;
    /// <summary>The ranges a value must be in to be kept (GMP's base units): far past any cartridge, so only nonsense is
    /// dropped. A pressure of 0 is "none given".</summary>
    public const double MaxBarrelM = 5, MaxOalM = 1, MaxVelocityMs = 3000, MaxPressureBar = 20000;

    public static readonly SideKind<ManualLoadsFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<ManualLoadsFile> Open(SideStore store) => new(store, Kind);

    /// <summary>After every read: no nulls; texts cut to <see cref="MaxText"/>; a row with no id, or whose charge or velocity
    /// is not finite and above 0, or whose barrel length, overall length or pressure is not finite in range (0 allowed), is
    /// dropped (held in range it would be another load than the one typed); one row per id (the last), at most
    /// <see cref="MaxRows"/> per load, loads with no path or no row dropped, one record per load path (the last).</summary>
    public static void Tidy(ManualLoadsFile f)
    {
        f.Loads = (f.Loads ?? []).Where(l => l != null).ToList();
        foreach (var l in f.Loads)
        {
            l.Load ??= new();
            l.Load.Path ??= ""; l.Load.Caliber ??= ""; l.Load.Bullet ??= ""; l.Load.Powder ??= ""; l.Load.FileName ??= ""; l.Load.Fingerprint ??= "";
            l.Rows = (l.Rows ?? []).Where(r => r != null).ToList();
            foreach (var r in l.Rows)
            {
                r.Id = Cut(r.Id);
                r.Source = Cut(r.Source);
                r.Powder = Cut(r.Powder);
            }
            l.Rows = l.Rows.Where(r => r.Id.Length > 0 && InRange(r)).GroupBy(r => r.Id).Select(g => g.Last()).TakeLast(MaxRows).ToList();
        }
        f.Loads = f.Loads.Where(l => l.Load.Path.Length > 0 && l.Rows.Count > 0)
            .GroupBy(l => l.Load.Path, BrassLots.PathComparer).Select(g => g.Last()).ToList();
    }

    static string Cut(string? s) => s == null ? "" : s.Length > MaxText ? s[..MaxText] : s;

    /// <summary>A row's numbers are in the ranges kept.</summary>
    public static bool InRange(PublishedLoad r) =>
        Positive(r.ChargeKg, RangePlans.MaxMassKg) && Positive(r.VelocityMs, MaxVelocityMs)
        && Optional(r.BarrelM, MaxBarrelM) && Optional(r.OalM, MaxOalM) && Optional(r.PressureBar, MaxPressureBar);

    static bool Positive(double v, double max) => double.IsFinite(v) && v > 0 && v <= max;
    static bool Optional(double v, double max) => double.IsFinite(v) && v >= 0 && v <= max;

    /// <summary>A file that does not read as a whole: keeps every load's record that reads on its own, and of a record
    /// whose one part is broken, the parts (and the rows) that read.</summary>
    static ManualLoadsFile? Salvage(JsonElement root)
    {
        var f = new ManualLoadsFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (!root.TryGetProperty("loads", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
            if (SalvageLoad(item) is { } one) f.Loads.Add(one);
        return f.Loads.Count > 0 ? f : null;
    }

    static bool Broken(Exception e) => e is JsonException or InvalidOperationException or FormatException or OverflowException;

    static ManualLoadSet? SalvageLoad(JsonElement item)
    {
        try { return item.Deserialize<ManualLoadSet>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var l = new ManualLoadSet();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                if (p.Name == "load") l.Load = p.Value.Deserialize<LoadLink>(SideStore.Json) ?? new();
                else if (p.Name == "rows" && p.Value.ValueKind == JsonValueKind.Array)
                    foreach (var one in p.Value.EnumerateArray())
                    {
                        try { if (one.Deserialize<PublishedLoad>(SideStore.Json) is { } r) l.Rows.Add(r); }
                        catch (Exception e) when (Broken(e)) { }
                    }
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return l;
    }

    // ── finding ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A load's published loads: found by its path, or else by its identity (the load was moved); null when none.</summary>
    public static ManualLoadSet? LoadOf(ManualLoadsFile f, LoadLink load)
    {
        var byPath = f.Loads.FirstOrDefault(l => BrassLots.PathComparer.Equals(l.Load.Path, load.Path));
        if (byPath != null) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        var same = f.Loads.Where(l => LoadLinks.FingerprintOf(l.Load) == fp).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    /// <summary>A new row id.</summary>
    public static string NewId() => Guid.NewGuid().ToString("N");

    // ── changes (made inside SideBook.Change) ────────────────────────────────────────────────────────────────

    /// <summary>The load's record to change, made when there is none. Found as <see cref="LoadOf"/> finds one; a copy of a
    /// load still at its old path gets a record of its own that starts with the same rows (each with its own fields).</summary>
    static ManualLoadSet SetFor(ManualLoadsFile f, LoadLink load, Func<string, bool> exists)
    {
        var id = new LoadIdentity(load.Caliber, load.Bullet, load.Powder, load.FileName);
        var l = LoadOf(f, load);
        if (l == null) f.Loads.Add(l = new ManualLoadSet { Load = LoadLinks.Relinked(load, load.Path, id) });
        else if (!BrassLots.PathComparer.Equals(l.Load.Path, load.Path) && exists(l.Load.Path))
        {
            var copy = new ManualLoadSet { Load = LoadLinks.Relinked(load, load.Path, id), Rows = l.Rows.Select(Copy).ToList() };
            f.Loads.Add(copy);
            l = copy;
        }
        else l.Load = LoadLinks.Relinked(l.Load, load.Path, id);
        return l;
    }

    public static PublishedLoad Copy(PublishedLoad r) => new()
    {
        Id = r.Id, Source = r.Source, Powder = r.Powder, PowderUser = r.PowderUser, ChargeKg = r.ChargeKg, BarrelM = r.BarrelM,
        OalM = r.OalM, VelocityMs = r.VelocityMs, PressureBar = r.PressureBar, Extra = r.Extra == null ? null : new(r.Extra),
    };

    /// <summary>Adds a row, or puts it in place of the row with its id (whatever else that row holds is kept).</summary>
    public static void Put(ManualLoadsFile f, LoadLink load, PublishedLoad row) => Put(f, load, row, File.Exists);

    internal static void Put(ManualLoadsFile f, LoadLink load, PublishedLoad row, Func<string, bool> exists)
    {
        var l = SetFor(f, load, exists);
        var kept = l.Rows.LastOrDefault(r => r.Id == row.Id);
        if (kept == null) { l.Rows.Add(Copy(row)); return; }
        l.Rows.RemoveAll(r => r != kept && r.Id == row.Id);
        kept.Source = row.Source; kept.Powder = row.Powder; kept.PowderUser = row.PowderUser; kept.ChargeKg = row.ChargeKg;
        kept.BarrelM = row.BarrelM; kept.OalM = row.OalM; kept.VelocityMs = row.VelocityMs; kept.PressureBar = row.PressureBar;
    }

    /// <summary>Takes a row away.</summary>
    public static void Remove(ManualLoadsFile f, LoadLink load, string id) => Remove(f, load, id, File.Exists);

    internal static void Remove(ManualLoadsFile f, LoadLink load, string id, Func<string, bool> exists)
    {
        if (LoadOf(f, load) == null) return;
        SetFor(f, load, exists).Rows.RemoveAll(r => r.Id == id);
    }
}
