using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>string-days.json. For each load, the range day the user said a measured string was
/// shot on (its powder temperature goes into that string's prediction on the Spreads sheet). Only picks are kept: a string
/// with no pick is matched through the plan links when it can be (<see cref="MeasuredSpread.DayOf"/>). A string is
/// named by its sheet's title, which sheet of that title it is (two sheets may share a title), its place on the sheet and
/// its charge mass, as GMP's file gives no string an id of its own.</summary>
public sealed class StringDaysFile : SideDoc
{
    public List<LoadStringDays> Loads { get; set; } = [];
}

/// <summary>A load's picks.</summary>
public sealed class LoadStringDays : SideRecord
{
    public LoadLink Load { get; set; } = new();
    public List<StringDay> Strings { get; set; } = [];
}

/// <summary>One string's pick: a range day's id, or <see cref="StringDays.SheetTemperature"/> for "not known: the sheet's
/// powder temperature" said on purpose (so no plan link is looked for).</summary>
public sealed class StringDay : SideRecord
{
    public string Sheet { get; set; } = "";
    /// <summary>Which sheet of that title: 0 for the first in the load, 1 for the next with the same title, and so on. A
    /// record written before this was kept has none and reads as 0.</summary>
    public int TitleIndex { get; set; }
    public int Charge { get; set; }
    public double MassKg { get; set; }
    public string Day { get; set; } = "";
}

public static class StringDays
{
    public const string Name = "string-days";
    public const int Schema = 1;
    /// <summary>The pick that says "the sheet's powder temperature" (no range day).</summary>
    public const string SheetTemperature = "sheet";
    /// <summary>The most strings kept for one load, and the highest place on a sheet: far past any chrono record.</summary>
    public const int MaxStrings = 4096, MaxCharge = 9999;

    public static readonly SideKind<StringDaysFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<StringDaysFile> Open(SideStore store) => new(store, Kind);

    /// <summary>After every read: no nulls; a pick whose place on the sheet or title index is outside 0 to
    /// <see cref="MaxCharge"/>, or whose mass is not finite in 0 to <see cref="RangePlans.MaxMassKg"/>, names no string of
    /// any load and is dropped (held in range it could take another string's place); picks with no day dropped, one pick per
    /// string (the last), at most <see cref="MaxStrings"/> per load, loads with no path or no pick dropped, one record per
    /// load path (the last).</summary>
    public static void Tidy(StringDaysFile f)
    {
        f.Loads = (f.Loads ?? []).Where(l => l != null).ToList();
        foreach (var l in f.Loads)
        {
            l.Load ??= new();
            l.Load.Path ??= ""; l.Load.Caliber ??= ""; l.Load.Bullet ??= ""; l.Load.Powder ??= ""; l.Load.FileName ??= ""; l.Load.Fingerprint ??= "";
            l.Strings = (l.Strings ?? []).Where(s => s != null).ToList();
            foreach (var s in l.Strings)
            {
                s.Sheet ??= "";
                s.Day ??= "";
            }
            l.Strings = l.Strings.Where(s => s.Day.Length > 0 && InRange(s))
                .GroupBy(s => (s.Sheet, s.TitleIndex, s.Charge, s.MassKg)).Select(g => g.Last()).TakeLast(MaxStrings).ToList();
        }
        f.Loads = f.Loads.Where(l => l.Load.Path.Length > 0 && l.Strings.Count > 0)
            .GroupBy(l => l.Load.Path, BrassLots.PathComparer).Select(g => g.Last()).ToList();
    }

    static bool InRange(StringDay s) =>
        s.Charge is >= 0 and <= MaxCharge && s.TitleIndex is >= 0 and <= MaxCharge
        && double.IsFinite(s.MassKg) && s.MassKg >= 0 && s.MassKg <= RangePlans.MaxMassKg;

    /// <summary>A file that does not read as a whole: keeps every load's record that reads on its own, and of a record
    /// whose one part is broken, the parts (and the picks) that read.</summary>
    static StringDaysFile? Salvage(JsonElement root)
    {
        var f = new StringDaysFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (!root.TryGetProperty("loads", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
            if (SalvageLoad(item) is { } one) f.Loads.Add(one);
        return f.Loads.Count > 0 ? f : null;
    }

    static bool Broken(Exception e) => e is JsonException or InvalidOperationException or FormatException or OverflowException;

    static LoadStringDays? SalvageLoad(JsonElement item)
    {
        try { return item.Deserialize<LoadStringDays>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var l = new LoadStringDays();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                if (p.Name == "load") l.Load = p.Value.Deserialize<LoadLink>(SideStore.Json) ?? new();
                else if (p.Name == "strings" && p.Value.ValueKind == JsonValueKind.Array)
                    foreach (var one in p.Value.EnumerateArray())
                    {
                        try { if (one.Deserialize<StringDay>(SideStore.Json) is { } d) l.Strings.Add(d); }
                        catch (Exception e) when (Broken(e)) { }
                    }
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return l;
    }

    // ── finding ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A load's picks: found by its path, or else by its identity (the load was moved); null when none.</summary>
    public static LoadStringDays? LoadOf(StringDaysFile f, LoadLink load)
    {
        var byPath = f.Loads.FirstOrDefault(l => BrassLots.PathComparer.Equals(l.Load.Path, load.Path));
        if (byPath != null) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        var same = f.Loads.Where(l => LoadLinks.FingerprintOf(l.Load) == fp).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    /// <summary>The pick for a string ("" when none).</summary>
    public static string PickOf(StringDaysFile f, LoadLink load, string sheet, int titleIndex, int charge, double massKg) =>
        LoadOf(f, load)?.Strings.LastOrDefault(s => Same(s, sheet, titleIndex, charge, massKg))?.Day ?? "";

    static bool Same(StringDay s, string sheet, int titleIndex, int charge, double massKg) =>
        s.Sheet == sheet && s.TitleIndex == titleIndex && s.Charge == charge && s.MassKg == massKg;

    // ── changes (made inside SideBook.Change) ────────────────────────────────────────────────────────────────

    /// <summary>Sets a string's pick ("" takes it away: the string is matched again). A string picked before keeps its
    /// record, with any field a later Ogive wrote, and only its day changes; the record goes only when the pick is taken
    /// away. The load's record is found as <see cref="Spreads.For(SpreadsFile, LoadLink, Func{int}?)"/> finds one: by path,
    /// else by identity; a copy of a load still at its old path gets a record of its own that starts with the same picks.</summary>
    public static void Pick(StringDaysFile f, LoadLink load, string sheet, int titleIndex, int charge, double massKg, string day) =>
        Pick(f, load, sheet, titleIndex, charge, massKg, day, File.Exists);

    internal static void Pick(StringDaysFile f, LoadLink load, string sheet, int titleIndex, int charge, double massKg, string day, Func<string, bool> exists)
    {
        var id = new LoadIdentity(load.Caliber, load.Bullet, load.Powder, load.FileName);
        var l = LoadOf(f, load);
        if (l == null) f.Loads.Add(l = new LoadStringDays { Load = LoadLinks.Relinked(load, load.Path, id) });
        else if (!BrassLots.PathComparer.Equals(l.Load.Path, load.Path) && exists(l.Load.Path))
        {
            var copy = new LoadStringDays
            {
                Load = LoadLinks.Relinked(load, load.Path, id),
                Strings = l.Strings.Select(s => new StringDay
                {
                    Sheet = s.Sheet, TitleIndex = s.TitleIndex, Charge = s.Charge, MassKg = s.MassKg, Day = s.Day,
                    Extra = s.Extra == null ? null : new(s.Extra),
                }).ToList(),
            };
            f.Loads.Add(copy);
            l = copy;
        }
        else l.Load = LoadLinks.Relinked(l.Load, load.Path, id);
        sheet ??= "";
        day ??= "";
        var mine = l.Strings.Where(s => Same(s, sheet, titleIndex, charge, massKg)).ToList();
        if (day.Length == 0) { l.Strings.RemoveAll(s => Same(s, sheet, titleIndex, charge, massKg)); return; }
        if (mine.Count == 0) { l.Strings.Add(new StringDay { Sheet = sheet, TitleIndex = titleIndex, Charge = charge, MassKg = massKg, Day = day }); return; }
        // the record in place (one only: the last, as it is the one read), with whatever else it holds
        var kept = mine[^1];
        l.Strings.RemoveAll(s => s != kept && Same(s, sheet, titleIndex, charge, massKg));
        kept.Day = day;
    }
}
