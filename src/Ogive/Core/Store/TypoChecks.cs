using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>typo-checks.json. The typo flags the user marked "checked, it's right", for each saved load.
/// A mark names the flag's kind and field and the stored text the flag rested on (its stamp): it holds while that text is the
/// same, so a changed value is checked again. A mark never changes a load and is never written into one.</summary>
public sealed class TypoChecksFile : SideDoc
{
    public List<TypoLoadChecks> Loads { get; set; } = [];
}

/// <summary>One load's marks.</summary>
public sealed class TypoLoadChecks : SideRecord
{
    public LoadLink Load { get; set; } = new();
    public List<TypoMark> Marks { get; set; } = [];
}

/// <summary>One "checked, it's right": the flag's kind, the field (GMP's section and name), the stamp and the day.</summary>
public sealed class TypoMark : SideRecord
{
    public string Kind { get; set; } = "";
    public string Section { get; set; } = "";
    public string Name { get; set; } = "";
    public string Stamp { get; set; } = "";
    public string Date { get; set; } = "";

    public string Key => $"{Kind}|{Section}|{Name}";
}

public static class TypoChecks
{
    public const string Name = "typo-checks";
    public const int Schema = 1;
    /// <summary>The most marks kept for one load (the newest), and the longest stamp kept.</summary>
    public const int MaxMarks = 200, MaxStamp = 2000;

    public static readonly SideKind<TypoChecksFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<TypoChecksFile> Open(SideStore store) => new(store, Kind);

    /// <summary>After every read: no nulls, kinds and fields a flag can have (else dropped), stamps held to their length, one
    /// mark per kind and field (the last), the newest <see cref="MaxMarks"/>, one record per load path (the last); a load
    /// without a path or a mark is dropped.</summary>
    public static void Tidy(TypoChecksFile f)
    {
        f.Loads = (f.Loads ?? []).Where(l => l != null).ToList();
        foreach (var l in f.Loads)
        {
            l.Load ??= new();
            l.Load.Path ??= ""; l.Load.Caliber ??= ""; l.Load.Bullet ??= ""; l.Load.Powder ??= ""; l.Load.FileName ??= ""; l.Load.Fingerprint ??= "";
            l.Marks = (l.Marks ?? []).Where(m => m != null).ToList();
            foreach (var m in l.Marks)
            {
                m.Kind ??= ""; m.Section ??= ""; m.Name ??= ""; m.Stamp ??= ""; m.Date ??= "";
                if (m.Stamp.Length > MaxStamp) m.Stamp = "";
            }
            l.Marks = l.Marks.Where(m => TypoKinds.All.Contains(m.Kind) && Fields.All.Any(d => d.Section == m.Section && d.Name == m.Name) && m.Stamp.Length > 0)
                .GroupBy(m => m.Key).Select(g => g.Last()).TakeLast(MaxMarks).ToList();
        }
        f.Loads = f.Loads.Where(l => l.Load.Path.Length > 0 && l.Marks.Count > 0)
            .GroupBy(l => l.Load.Path, BrassLots.PathComparer).Select(g => g.Last()).ToList();
    }

    /// <summary>A file that does not read as a whole: keeps every load record that reads on its own, and of one whose one
    /// part is broken, the marks that read.</summary>
    static TypoChecksFile? Salvage(JsonElement root)
    {
        var f = new TypoChecksFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (root.TryGetProperty("loads", out var loads) && loads.ValueKind == JsonValueKind.Array)
            foreach (var item in loads.EnumerateArray())
                if (SalvageLoad(item) is { } one) f.Loads.Add(one);
        return f.Loads.Count > 0 ? f : null;
    }

    static bool Broken(Exception e) => e is JsonException or InvalidOperationException or FormatException or OverflowException;

    static TypoLoadChecks? SalvageLoad(JsonElement item)
    {
        try { return item.Deserialize<TypoLoadChecks>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var l = new TypoLoadChecks();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                if (p.Name == "load") l.Load = p.Value.Deserialize<LoadLink>(SideStore.Json) ?? new();
                else if (p.Name == "marks" && p.Value.ValueKind == JsonValueKind.Array)
                    foreach (var one in p.Value.EnumerateArray())
                    {
                        try { if (one.Deserialize<TypoMark>(SideStore.Json) is { } m) l.Marks.Add(m); }
                        catch (Exception e) when (Broken(e)) { }
                    }
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return l;
    }

    // ── reading and writing marks ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>A load's record: found by its path, or else by its identity (the load was moved); null when none. Only a record
    /// whose load is no longer at its path is taken by identity, so a new load with the same caliber, bullet, powder and file name
    /// in another folder does not take over the marks of a load that is still there.</summary>
    public static TypoLoadChecks? LoadOf(TypoChecksFile f, LoadLink load)
    {
        var byPath = f.Loads.FirstOrDefault(l => BrassLots.PathComparer.Equals(l.Load.Path, load.Path));
        if (byPath != null) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        var same = f.Loads.Where(l => LoadLinks.FingerprintOf(l.Load) == fp && !File.Exists(l.Load.Path)).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    /// <summary>The marks of a load (none when it has no record).</summary>
    public static IReadOnlyList<TypoMark> MarksOf(TypoChecksFile f, LoadLink load) => LoadOf(f, load)?.Marks ?? [];

    /// <summary>The flag is marked checked: a mark of its kind and field with the same stamp.</summary>
    public static bool IsChecked(IEnumerable<TypoMark> marks, TypoFlag flag) =>
        marks.Any(m => m.Key == flag.Key && m.Stamp == flag.Stamp);

    /// <summary>Marks the flag checked (replacing an older mark of its kind and field) or takes the mark away.</summary>
    public static void Set(List<TypoMark> marks, TypoFlag flag, bool on, string date)
    {
        marks.RemoveAll(m => m.Key == flag.Key);
        if (on) marks.Add(new TypoMark { Kind = flag.Kind, Section = flag.Field.Section, Name = flag.Field.Name, Stamp = flag.Stamp, Date = date });
        if (marks.Count > MaxMarks) marks.RemoveRange(0, marks.Count - MaxMarks);
    }

    /// <summary>Marks a saved load's flag in the file (the load's record is made, its link brought up to date).</summary>
    public static void Set(TypoChecksFile f, LoadLink load, TypoFlag flag, bool on, string date)
    {
        var rec = LoadOf(f, load);
        if (rec == null)
        {
            if (!on) return;
            rec = new TypoLoadChecks { Load = load };
            f.Loads.Add(rec);
        }
        else rec.Load = load;
        Set(rec.Marks, flag, on, date);
        if (rec.Marks.Count == 0) f.Loads.Remove(rec);
    }
}
