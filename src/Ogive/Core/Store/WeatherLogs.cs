using System.Globalization;
using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>weather-logs.json. The readings of a handheld weather meter, imported from its CSV
/// log (<see cref="WeatherCsv"/>). Each import is one log; a reading is a time and what the meter said then. Nothing here
/// came from the internet: Ogive never looks weather up.</summary>
public sealed class WeatherLogFile : SideDoc
{
    public List<WeatherLog> Logs { get; set; } = [];
}

/// <summary>One imported log.</summary>
public sealed class WeatherLog : SideRecord
{
    public string Id { get; set; } = "";
    /// <summary>The name the user sees (the file's name without its folder, as imported).</summary>
    public string Name { get; set; } = "";
    /// <summary>When it was imported, "yyyy-MM-dd".</summary>
    public string Imported { get; set; } = "";
    public List<WeatherReading> Readings { get; set; } = [];
}

/// <summary>One reading. <see cref="At"/> is the meter's own wall-clock time ("yyyy-MM-ddTHH:mm:ss"), never turned into
/// another time zone. Every number is in the base unit GMP keeps for it (°C, Pa, %, m/s, degrees); a value the meter did
/// not log is null.</summary>
public sealed class WeatherReading : SideRecord
{
    public string At { get; set; } = "";
    public double? AirTempC { get; set; }
    public double? PressurePa { get; set; }
    /// <summary><see cref="RangeDay.Station"/> or <see cref="RangeDay.SeaLevel"/>, as the user said the meter logs it.</summary>
    public string PressureKind { get; set; } = RangeDay.Station;
    public double? HumidityPct { get; set; }
    public double? WindSpeedMs { get; set; }
    public double? WindFromDeg { get; set; }
    public double? AmmoTempC { get; set; }
}

public static class WeatherLogs
{
    public const string Name = "weather-logs";
    public const int Schema = 1;
    public const string TimeFormat = "yyyy-MM-ddTHH:mm:ss";
    /// <summary>The most readings kept in one log and in the whole file. A longer log is thinned evenly on import
    /// (<see cref="Thin"/>), so its span is kept; the file stays small enough for undo to hold copies of it.</summary>
    public const int MaxPerLog = 5000, MaxReadings = 20000, MaxLogs = 200, MaxName = 120;

    public static readonly SideKind<WeatherLogFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<WeatherLogFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>A stored time read back; null when it is not one.</summary>
    public static DateTime? TimeOf(string? at) =>
        DateTime.TryParseExact(at, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;

    public static string Stored(DateTime t) => t.ToString(TimeFormat, CultureInfo.InvariantCulture);

    /// <summary>After every read: no nulls; every log an id (unique) and a name of at most <see cref="MaxName"/>; a reading
    /// with no time, or no value left once every value is held to GMP's range (<see cref="RangeDays"/>), dropped; readings
    /// in time order, at most <see cref="MaxPerLog"/> per log; logs with no reading dropped; at most <see cref="MaxLogs"/>
    /// logs and <see cref="MaxReadings"/> readings in all (the newest imports kept).</summary>
    public static void Tidy(WeatherLogFile f)
    {
        f.Logs = (f.Logs ?? []).Where(l => l != null).ToList();
        var ids = new HashSet<string>();
        foreach (var l in f.Logs)
        {
            l.Name ??= ""; l.Imported ??= "";
            if (l.Name.Length > MaxName) l.Name = l.Name[..MaxName];
            if (string.IsNullOrWhiteSpace(l.Id) || !ids.Add(l.Id)) { l.Id = NewId(); ids.Add(l.Id); }
            l.Readings = (l.Readings ?? []).Where(r => r != null).ToList();
            foreach (var r in l.Readings) TidyReading(r);
            l.Readings = Thin(l.Readings.Where(r => TimeOf(r.At) != null && HasValue(r)).OrderBy(r => r.At, StringComparer.Ordinal).ToList(), MaxPerLog);
        }
        f.Logs = f.Logs.Where(l => l.Readings.Count > 0).TakeLast(MaxLogs).ToList();
        int total = 0;
        var kept = new List<WeatherLog>();
        for (int i = f.Logs.Count - 1; i >= 0; i--)
        {
            if (total + f.Logs[i].Readings.Count > MaxReadings) continue;
            total += f.Logs[i].Readings.Count;
            kept.Insert(0, f.Logs[i]);
        }
        f.Logs = kept;
    }

    internal static void TidyReading(WeatherReading r)
    {
        r.At ??= "";
        if (r.PressureKind != RangeDay.SeaLevel) r.PressureKind = RangeDay.Station;
        r.AirTempC = Keep(r.AirTempC, RangeDays.AirOk);
        r.AmmoTempC = Keep(r.AmmoTempC, RangeDays.PowderOk);
        r.PressurePa = Keep(r.PressurePa, RangeDays.PressureOk);
        r.HumidityPct = Keep(r.HumidityPct, RangeDays.HumidityOk);
        r.WindSpeedMs = Keep(r.WindSpeedMs, RangeDays.WindOk);
        r.WindFromDeg = Keep(r.WindFromDeg, RangeDays.DirectionOk);
    }

    public static bool HasValue(WeatherReading r) =>
        r.AirTempC != null || r.PressurePa != null || r.HumidityPct != null || r.WindSpeedMs != null || r.WindFromDeg != null || r.AmmoTempC != null;

    static double? Keep(double? v, Func<double, bool> ok) => v is { } x && ok(x) ? x : null;

    /// <summary>At most <paramref name="max"/> readings, taken evenly from the whole list (the first and last kept), so a
    /// long log keeps its span.</summary>
    public static List<WeatherReading> Thin(List<WeatherReading> all, int max)
    {
        if (all.Count <= max) return all;
        if (max <= 1) return all.Take(Math.Max(0, max)).ToList();
        var kept = new List<WeatherReading>(max);
        for (int i = 0; i < max; i++) kept.Add(all[(int)Math.Round(i * (all.Count - 1) / (double)(max - 1))]);
        return kept;
    }

    /// <summary>A file that does not read as a whole: keeps every log that reads on its own and, of a log with a broken
    /// part, the readings that read.</summary>
    static WeatherLogFile? Salvage(JsonElement root)
    {
        var f = new WeatherLogFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (!root.TryGetProperty("logs", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
            if (SalvageLog(item) is { } one) f.Logs.Add(one);
        return f.Logs.Count > 0 ? f : null;
    }

    static bool Broken(Exception e) => e is JsonException or InvalidOperationException or FormatException or OverflowException;

    static WeatherLog? SalvageLog(JsonElement item)
    {
        try { return item.Deserialize<WeatherLog>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var l = new WeatherLog();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": l.Id = p.Value.GetString() ?? ""; break;
                    case "name": l.Name = p.Value.GetString() ?? ""; break;
                    case "imported": l.Imported = p.Value.GetString() ?? ""; break;
                    case "readings" when p.Value.ValueKind == JsonValueKind.Array:
                        foreach (var one in p.Value.EnumerateArray())
                            if (SalvageReading(one) is { } r) l.Readings.Add(r);
                        break;
                }
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return l;
    }

    static WeatherReading? SalvageReading(JsonElement item)
    {
        try { return item.Deserialize<WeatherReading>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var r = new WeatherReading();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "at": r.At = p.Value.GetString() ?? ""; break;
                    case "airTempC": r.AirTempC = p.Value.GetDouble(); break;
                    case "pressurePa": r.PressurePa = p.Value.GetDouble(); break;
                    case "pressureKind": r.PressureKind = p.Value.GetString() ?? ""; break;
                    case "humidityPct": r.HumidityPct = p.Value.GetDouble(); break;
                    case "windSpeedMs": r.WindSpeedMs = p.Value.GetDouble(); break;
                    case "windFromDeg": r.WindFromDeg = p.Value.GetDouble(); break;
                    case "ammoTempC": r.AmmoTempC = p.Value.GetDouble(); break;
                }
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return r;
    }

    // ── finding and changing ─────────────────────────────────────────────────────────────────────────────────

    public static WeatherLog? Find(WeatherLogFile f, string id) => f.Logs.FirstOrDefault(l => l.Id == id);

    public static void Delete(WeatherLogFile f, string id) => f.Logs.RemoveAll(l => l.Id == id);

    /// <summary>Adds an imported log (its readings tidied and thinned as on a read); returns its id ("" when nothing in it
    /// was kept). Older logs give way if the file would pass <see cref="MaxReadings"/>.</summary>
    public static string Add(WeatherLogFile f, string name, IEnumerable<WeatherReading> readings, DateTime today)
    {
        var log = new WeatherLog { Id = NewId(), Name = name ?? "", Imported = EntryDates.Stored(today), Readings = readings.ToList() };
        f.Logs.Add(log);
        Tidy(f);
        return f.Logs.Contains(log) ? log.Id : "";
    }

    /// <summary>The span of a log (first and last reading); null when it has none.</summary>
    public static (DateTime From, DateTime To)? SpanOf(WeatherLog l) =>
        l.Readings.Count == 0 || TimeOf(l.Readings[0].At) is not { } a || TimeOf(l.Readings[^1].At) is not { } b ? null : (a, b);
}
