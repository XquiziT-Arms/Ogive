using System.Text.Json;
using Grt.Core;

namespace Ogive.Core.Store;

/// <summary>range-waits.json, the time between shots and the barrel's temperature, kept per load
/// next to each shot. A load is named by its link (<see cref="LoadLink"/>), never in its own file; nothing is written
/// into a .grtload. A string is named by a key the caller owns (range mode's string, or the bench's own); the speeds stay
/// where GMP keeps them, and a shot's speed is kept here only when the bench logged it on its own.</summary>
public sealed class RangeWaitsFile : SideDoc
{
    public List<LoadWaits> Loads { get; set; } = [];
}

public sealed class LoadWaits : SideRecord
{
    public LoadLink Load { get; set; } = new();
    public List<WaitString> Strings { get; set; } = [];
}

public sealed class WaitString : SideRecord
{
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public List<WaitShot> Shots { get; set; } = [];
}

/// <summary>A shot: its number in the string, when it was logged, the seconds since the shot before it (null for the
/// first of a load, or after a day's break), the barrel's temperature typed for it (°C) and, from the bench, its speed
/// (m/s).</summary>
public sealed class WaitShot : SideRecord
{
    public int N { get; set; }
    public DateTimeOffset? At { get; set; }
    public double? WaitS { get; set; }
    public double? BarrelC { get; set; }
    public double? VelocityMs { get; set; }
}

public static class RangeWaitsStore
{
    public const string Name = "range-waits";
    public const int Schema = 1;
    /// <summary>A wait longer than a day is not a cool-down: it is not kept.</summary>
    public const double MaxWaitS = 86_400;
    public const double MinBarrelC = -60, MaxBarrelC = 400;
    /// <summary>GMP's measured speeds are under this (m/s); a slip past it is not kept.</summary>
    public const double MaxVelocityMs = 3000;
    public const int MaxStrings = 1000, MaxShots = 500, MaxTitle = 200, MaxKey = 100;

    public static readonly SideKind<RangeWaitsFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<RangeWaitsFile> Open(SideStore store) => new(store, Kind);

    public static bool BarrelOk(double c) => double.IsFinite(c) && c >= MinBarrelC && c <= MaxBarrelC;
    public static bool VelocityOk(double ms) => double.IsFinite(ms) && ms > 0 && ms < MaxVelocityMs;

    /// <summary>After every read: no nulls; each string has a key of its own (one made when missing or used twice), a
    /// short title and at most <see cref="MaxShots"/> shots numbered 1, 2, …; a wait, barrel temperature or speed out of
    /// range is dropped; one record per load path (the last).</summary>
    public static void Tidy(RangeWaitsFile f)
    {
        f.Loads = (f.Loads ?? []).Where(l => l != null).ToList();
        foreach (var l in f.Loads)
        {
            l.Load ??= new();
            l.Load.Path ??= ""; l.Load.Caliber ??= ""; l.Load.Bullet ??= ""; l.Load.Powder ??= ""; l.Load.FileName ??= ""; l.Load.Fingerprint ??= "";
            l.Strings = (l.Strings ?? []).Where(s => s != null).Take(MaxStrings).ToList();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            int made = 0;
            foreach (var s in l.Strings)
            {
                s.Key = (s.Key ?? "").Trim();
                if (s.Key.Length > MaxKey) s.Key = s.Key[..MaxKey];
                while (s.Key.Length == 0 || !keys.Add(s.Key)) s.Key = "s" + (++made);
                s.Title = (s.Title ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
                if (s.Title.Length > MaxTitle) s.Title = s.Title[..MaxTitle];
                s.Shots = (s.Shots ?? []).Where(x => x != null).Take(MaxShots).ToList();
                for (int i = 0; i < s.Shots.Count; i++)
                {
                    var x = s.Shots[i];
                    x.N = i + 1;
                    if (x.At is { } at && (at.Year < 2000 || at.Year > 9000)) x.At = null;
                    if (x.WaitS is { } w && !(double.IsFinite(w) && w >= 0 && w <= MaxWaitS)) x.WaitS = null;
                    if (x.BarrelC is { } c && !BarrelOk(c)) x.BarrelC = null;
                    if (x.VelocityMs is { } v && !VelocityOk(v)) x.VelocityMs = null;
                }
            }
        }
        f.Loads = f.Loads.Where(l => l.Load.Path.Length > 0)
            .GroupBy(l => l.Load.Path, BrassLots.PathComparer).Select(g => g.Last()).ToList();
    }

    static bool Caught(Exception e) => e is JsonException or InvalidOperationException or FormatException or OverflowException or ArgumentException;

    /// <summary>A file that does not read as a whole: keeps every load, string and shot that reads on its own (and of a
    /// shot whose one part is broken, the parts that read).</summary>
    static RangeWaitsFile? Salvage(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        var f = new RangeWaitsFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (!root.TryGetProperty("loads", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
            if (SalvageLoad(item) is { } one) f.Loads.Add(one);
        return f.Loads.Count > 0 ? f : null;
    }

    static LoadWaits? SalvageLoad(JsonElement item)
    {
        try { return item.Deserialize<LoadWaits>(SideStore.Json); }
        catch (Exception e) when (Caught(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var l = new LoadWaits();
        foreach (var p in item.EnumerateObject())
            try
            {
                if (p.Name == "load") l.Load = p.Value.Deserialize<LoadLink>(SideStore.Json) ?? new();
                else if (p.Name == "strings" && p.Value.ValueKind == JsonValueKind.Array)
                    foreach (var one in p.Value.EnumerateArray())
                        if (SalvageString(one) is { } str) l.Strings.Add(str);
            }
            catch (Exception e) when (Caught(e)) { }
        return l;
    }

    static WaitString? SalvageString(JsonElement item)
    {
        try { return item.Deserialize<WaitString>(SideStore.Json); }
        catch (Exception e) when (Caught(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var s = new WaitString();
        foreach (var p in item.EnumerateObject())
            try
            {
                switch (p.Name)
                {
                    case "key": s.Key = p.Value.GetString() ?? ""; break;
                    case "title": s.Title = p.Value.GetString() ?? ""; break;
                    case "shots" when p.Value.ValueKind == JsonValueKind.Array:
                        foreach (var one in p.Value.EnumerateArray())
                            if (SalvageShot(one) is { } shot) s.Shots.Add(shot);
                        break;
                }
            }
            catch (Exception e) when (Caught(e)) { }
        return s;
    }

    static WaitShot? SalvageShot(JsonElement item)
    {
        try { return item.Deserialize<WaitShot>(SideStore.Json); }
        catch (Exception e) when (Caught(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var x = new WaitShot();
        foreach (var p in item.EnumerateObject())
            try
            {
                switch (p.Name)
                {
                    case "n": x.N = p.Value.GetInt32(); break;
                    case "at": x.At = p.Value.GetDateTimeOffset(); break;
                    case "waitS": x.WaitS = p.Value.GetDouble(); break;
                    case "barrelC": x.BarrelC = p.Value.GetDouble(); break;
                    case "velocityMs": x.VelocityMs = p.Value.GetDouble(); break;
                }
            }
            catch (Exception e) when (Caught(e)) { }
        return x;
    }

    /// <summary>A load's record: found by its path, or else by its identity (the load was moved); null when none.</summary>
    public static LoadWaits? LoadOf(RangeWaitsFile f, LoadLink load)
    {
        var byPath = f.Loads.FirstOrDefault(l => BrassLots.PathComparer.Equals(l.Load.Path, load.Path));
        if (byPath != null) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        var same = f.Loads.Where(l => LoadLinks.FingerprintOf(l.Load) == fp).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    /// <summary>The record to change for a load (inside SideBook.Change), made when there is none; a copy of a load still
    /// at its old path gets its own record, a moved load's record is pointed at where it is now (as
    /// <see cref="DownrangeStore.For(DownrangeFile, LoadLink, Func{LoadDownrange})"/>).</summary>
    public static LoadWaits For(RangeWaitsFile f, LoadLink load) => For(f, load, File.Exists);

    internal static LoadWaits For(RangeWaitsFile f, LoadLink load, Func<string, bool> exists)
    {
        var id = new LoadIdentity(load.Caliber, load.Bullet, load.Powder, load.FileName);
        var l = LoadOf(f, load);
        if (l == null)
        {
            l = new LoadWaits { Load = LoadLinks.Relinked(load, load.Path, id) };
            f.Loads.Add(l);
        }
        else if (!BrassLots.PathComparer.Equals(l.Load.Path, load.Path) && exists(l.Load.Path))
        {
            var copy = SideStore.Copy(new RangeWaitsFile { Loads = [l] }).Loads[0];
            copy.Load = LoadLinks.Relinked(load, load.Path, id);
            f.Loads.Add(copy);
            l = copy;
        }
        else l.Load = LoadLinks.Relinked(l.Load, load.Path, id);
        return l;
    }

    /// <summary>A string of a load's record, made (with <paramref name="title"/>) when there is none.</summary>
    public static WaitString StringOf(LoadWaits l, string key, string title)
    {
        var s = l.Strings.FirstOrDefault(x => x.Key == key);
        if (s == null) l.Strings.Add(s = new WaitString { Key = key, Title = title });
        return s;
    }

    /// <summary>The newest shot of a load, any string.</summary>
    public static WaitShot? Latest(LoadWaits l) =>
        l.Strings.SelectMany(s => s.Shots).Where(x => x.At != null).MaxBy(x => x.At);

    /// <summary>Logs a shot at <paramref name="at"/> in a load's string (inside SideBook.Change): its wait is the time since
    /// the load's newest shot, whole seconds, unless that was more than a day ago. Null when the string is full.</summary>
    public static WaitShot? Log(RangeWaitsFile f, LoadLink load, string key, string title, DateTimeOffset at, double? barrelC, double? velocityMs)
    {
        var l = For(f, load);
        var s = StringOf(l, key, title);
        if (s.Shots.Count >= MaxShots) return null;
        double? wait = Latest(l)?.At is { } before && (at - before).TotalSeconds is var w && w >= 0 && w <= MaxWaitS ? Math.Round(w) : null;
        var shot = new WaitShot
        {
            N = s.Shots.Count + 1, At = at, WaitS = wait,
            BarrelC = barrelC is { } c && BarrelOk(c) ? c : null,
            VelocityMs = velocityMs is { } v && VelocityOk(v) ? v : null,
        };
        s.Shots.Add(shot);
        return shot;
    }

    /// <summary>Takes back the string's last shot (inside SideBook.Change); false when it has none.</summary>
    public static bool TakeBack(RangeWaitsFile f, LoadLink load, string key)
    {
        if (LoadOf(f, load)?.Strings.FirstOrDefault(s => s.Key == key) is not { Shots.Count: > 0 } s) return false;
        s.Shots.RemoveAt(s.Shots.Count - 1);
        return true;
    }
}
