using System.Globalization;
using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>string-conditions.json. For each load, when a measured string was shot (a date and
/// a from/to time, so it can be matched to an imported weather log) and any conditions the user typed for it. GMP's file
/// keeps no time for a shot, so Ogive keeps it here. A string is named as in <see cref="StringDays"/>: its sheet's title,
/// which sheet of that title, its place on the sheet and its charge mass.</summary>
public sealed class StringConditionsFile : SideDoc
{
    public List<LoadStringConditions> Loads { get; set; } = [];
}

public sealed class LoadStringConditions : SideRecord
{
    public LoadLink Load { get; set; } = new();
    public List<StringCondition> Strings { get; set; } = [];
}

/// <summary>One string's time and typed conditions. Numbers are in GMP's base units (°C, Pa, %, m/s, degrees); a value not
/// typed is null and is then taken from a weather log, else from the string's range day.</summary>
public sealed class StringCondition : SideRecord
{
    public string Id { get; set; } = "";
    public string Sheet { get; set; } = "";
    public int TitleIndex { get; set; }
    public int Charge { get; set; }
    public double MassKg { get; set; }
    /// <summary>"yyyy-MM-dd" ("" when not given).</summary>
    public string Date { get; set; } = "";
    /// <summary>"HH:mm" ("" when not given). A <see cref="To"/> earlier than <see cref="From"/> runs past midnight.</summary>
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public double? AirTempC { get; set; }
    public double? PressurePa { get; set; }
    public string PressureKind { get; set; } = RangeDay.Station;
    public double? HumidityPct { get; set; }
    public double? WindSpeedMs { get; set; }
    public double? WindFromDeg { get; set; }
    public double? AmmoTempC { get; set; }
}

public static class StringConditions
{
    public const string Name = "string-conditions";
    public const int Schema = 1;
    public const string ClockFormat = "HH:mm";

    public static readonly SideKind<StringConditionsFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<StringConditionsFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>A stored clock time ("HH:mm") read back; null when it is not one.</summary>
    public static TimeSpan? ClockOf(string? hhmm) =>
        DateTime.TryParseExact(hhmm, ClockFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t.TimeOfDay : null;

    /// <summary>After every read: no nulls; a record whose place, title index or mass names no string is dropped (as
    /// <see cref="StringDays.Tidy"/>); a date or time that does not read is cleared; numbers held to GMP's range
    /// (<see cref="RangeDays"/>); a record with nothing left dropped; one per string (the last), at most
    /// <see cref="StringDays.MaxStrings"/> per load; one record per load path (the last).</summary>
    public static void Tidy(StringConditionsFile f)
    {
        f.Loads = (f.Loads ?? []).Where(l => l != null).ToList();
        foreach (var l in f.Loads)
        {
            l.Load ??= new();
            l.Load.Path ??= ""; l.Load.Caliber ??= ""; l.Load.Bullet ??= ""; l.Load.Powder ??= ""; l.Load.FileName ??= ""; l.Load.Fingerprint ??= "";
            l.Strings = (l.Strings ?? []).Where(s => s != null).ToList();
            var ids = new HashSet<string>();
            foreach (var s in l.Strings)
            {
                s.Sheet ??= "";
                s.Date = EntryDates.Parse(s.Date) is { } day ? EntryDates.Stored(day) : "";
                s.From = ClockOf(s.From) != null ? s.From! : "";
                s.To = ClockOf(s.To) != null ? s.To! : "";
                if (s.PressureKind != RangeDay.SeaLevel) s.PressureKind = RangeDay.Station;
                s.AirTempC = Keep(s.AirTempC, RangeDays.AirOk);
                s.AmmoTempC = Keep(s.AmmoTempC, RangeDays.PowderOk);
                s.PressurePa = Keep(s.PressurePa, RangeDays.PressureOk);
                s.HumidityPct = Keep(s.HumidityPct, RangeDays.HumidityOk);
                s.WindSpeedMs = Keep(s.WindSpeedMs, RangeDays.WindOk);
                s.WindFromDeg = Keep(s.WindFromDeg, RangeDays.DirectionOk);
                if (string.IsNullOrWhiteSpace(s.Id) || !ids.Add(s.Id)) { s.Id = NewId(); ids.Add(s.Id); }
            }
            l.Strings = l.Strings.Where(s => InRange(s) && !Empty(s))
                .GroupBy(s => (s.Sheet, s.TitleIndex, s.Charge, s.MassKg)).Select(g => g.Last()).TakeLast(StringDays.MaxStrings).ToList();
        }
        f.Loads = f.Loads.Where(l => l.Load.Path.Length > 0 && l.Strings.Count > 0)
            .GroupBy(l => l.Load.Path, BrassLots.PathComparer).Select(g => g.Last()).ToList();
    }

    static double? Keep(double? v, Func<double, bool> ok) => v is { } x && ok(x) ? x : null;

    static bool InRange(StringCondition s) =>
        s.Charge is >= 0 and <= StringDays.MaxCharge && s.TitleIndex is >= 0 and <= StringDays.MaxCharge
        && double.IsFinite(s.MassKg) && s.MassKg >= 0 && s.MassKg <= RangePlans.MaxMassKg;

    /// <summary>Nothing said for the string: no date, no times, no value.</summary>
    public static bool Empty(StringCondition s) =>
        s.Date.Length == 0 && s.From.Length == 0 && s.To.Length == 0 && s.AirTempC == null && s.PressurePa == null
        && s.HumidityPct == null && s.WindSpeedMs == null && s.WindFromDeg == null && s.AmmoTempC == null;

    static StringConditionsFile? Salvage(JsonElement root)
    {
        var f = new StringConditionsFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (!root.TryGetProperty("loads", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
            if (SalvageLoad(item) is { } one) f.Loads.Add(one);
        return f.Loads.Count > 0 ? f : null;
    }

    static bool Broken(Exception e) => e is JsonException or InvalidOperationException or FormatException or OverflowException;

    static LoadStringConditions? SalvageLoad(JsonElement item)
    {
        try { return item.Deserialize<LoadStringConditions>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var l = new LoadStringConditions();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                if (p.Name == "load") l.Load = p.Value.Deserialize<LoadLink>(SideStore.Json) ?? new();
                else if (p.Name == "strings" && p.Value.ValueKind == JsonValueKind.Array)
                    foreach (var one in p.Value.EnumerateArray())
                        if (SalvageString(one) is { } c) l.Strings.Add(c);
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return l;
    }

    static StringCondition? SalvageString(JsonElement item)
    {
        try { return item.Deserialize<StringCondition>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var c = new StringCondition();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": c.Id = p.Value.GetString() ?? ""; break;
                    case "sheet": c.Sheet = p.Value.GetString() ?? ""; break;
                    case "titleIndex": c.TitleIndex = p.Value.GetInt32(); break;
                    case "charge": c.Charge = p.Value.GetInt32(); break;
                    case "massKg": c.MassKg = p.Value.GetDouble(); break;
                    case "date": c.Date = p.Value.GetString() ?? ""; break;
                    case "from": c.From = p.Value.GetString() ?? ""; break;
                    case "to": c.To = p.Value.GetString() ?? ""; break;
                    case "airTempC": c.AirTempC = p.Value.GetDouble(); break;
                    case "pressurePa": c.PressurePa = p.Value.GetDouble(); break;
                    case "pressureKind": c.PressureKind = p.Value.GetString() ?? ""; break;
                    case "humidityPct": c.HumidityPct = p.Value.GetDouble(); break;
                    case "windSpeedMs": c.WindSpeedMs = p.Value.GetDouble(); break;
                    case "windFromDeg": c.WindFromDeg = p.Value.GetDouble(); break;
                    case "ammoTempC": c.AmmoTempC = p.Value.GetDouble(); break;
                }
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return c;
    }

    // ── finding ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A load's record: by its path, or else by its identity (the load was moved); null when none.</summary>
    public static LoadStringConditions? LoadOf(StringConditionsFile f, LoadLink load)
    {
        var byPath = f.Loads.FirstOrDefault(l => BrassLots.PathComparer.Equals(l.Load.Path, load.Path));
        if (byPath != null) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        var same = f.Loads.Where(l => LoadLinks.FingerprintOf(l.Load) == fp).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    /// <summary>A string's record, or null.</summary>
    public static StringCondition? Of(StringConditionsFile? f, LoadLink load, string sheet, int titleIndex, int charge, double massKg) =>
        f == null ? null : LoadOf(f, load)?.Strings.LastOrDefault(s => Same(s, sheet, titleIndex, charge, massKg));

    public static StringCondition? Of(StringConditionsFile? f, LoadLink load, MeasuredString s) =>
        Of(f, load, s.Sheet, s.TitleIndex, s.Charge, s.MassKg);

    /// <summary>A load's string records (none when it has no record).</summary>
    public static IEnumerable<StringCondition> All(StringConditionsFile? f, LoadLink load) =>
        f == null ? [] : LoadOf(f, load)?.Strings ?? [];

    public static StringCondition? Find(StringConditionsFile? f, string id) =>
        f?.Loads.SelectMany(l => l.Strings).FirstOrDefault(s => s.Id == id);

    static bool Same(StringCondition s, string sheet, int titleIndex, int charge, double massKg) =>
        s.Sheet == sheet && s.TitleIndex == titleIndex && s.Charge == charge && s.MassKg == massKg;

    // ── changes (made inside SideBook.Change) ────────────────────────────────────────────────────────────────

    /// <summary>Sets a string's record: <paramref name="edit"/> changes it (a new one starts empty, with any field a later
    /// Ogive wrote kept on an old one). A record left empty is taken away. The load's record is found as
    /// <see cref="StringDays.Pick(StringDaysFile, LoadLink, string, int, int, double, string)"/> finds one.</summary>
    public static void Set(StringConditionsFile f, LoadLink load, string sheet, int titleIndex, int charge, double massKg, Action<StringCondition> edit)
    {
        var id = new LoadIdentity(load.Caliber, load.Bullet, load.Powder, load.FileName);
        var l = LoadOf(f, load);
        if (l == null) f.Loads.Add(l = new LoadStringConditions { Load = LoadLinks.Relinked(load, load.Path, id) });
        else if (!BrassLots.PathComparer.Equals(l.Load.Path, load.Path) && File.Exists(l.Load.Path))
        {
            var copy = new LoadStringConditions
            {
                Load = LoadLinks.Relinked(load, load.Path, id),
                Strings = l.Strings.Select(s => JsonSerializer.Deserialize<StringCondition>(JsonSerializer.SerializeToUtf8Bytes(s, SideStore.Json), SideStore.Json)!).ToList(),
            };
            foreach (var s in copy.Strings) s.Id = NewId();
            f.Loads.Add(copy);
            l = copy;
        }
        else l.Load = LoadLinks.Relinked(l.Load, load.Path, id);
        sheet ??= "";
        var mine = l.Strings.LastOrDefault(s => Same(s, sheet, titleIndex, charge, massKg));
        if (mine == null) l.Strings.Add(mine = new StringCondition { Id = NewId(), Sheet = sheet, TitleIndex = titleIndex, Charge = charge, MassKg = massKg });
        l.Strings.RemoveAll(s => s != mine && Same(s, sheet, titleIndex, charge, massKg));
        edit(mine);
        if (Empty(mine)) l.Strings.Remove(mine);
    }
}
