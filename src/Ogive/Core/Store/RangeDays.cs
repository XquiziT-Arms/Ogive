using System.Text.Json;
using Grt.Core;

namespace Ogive.Core.Store;

/// <summary>range-days.json. The conditions of the user's days at the range, each maybe linked to a load
/// (<see cref="LoadLink"/>) and to a test plan (its id only: the plan's own record belongs to the plan's file).</summary>
public sealed class RangeDayFile : SideDoc
{
    public List<RangeDay> Days { get; set; } = [];
}

/// <summary>One day at the range. Every number is in the base unit GMP keeps for it (°C, Pa, %, m/s, degrees); a
/// number not typed is null.</summary>
public sealed class RangeDay : SideRecord
{
    public const string Station = "station", SeaLevel = "sea-level";
    public const string Measured = "measured", SameAsAir = "air";

    public string Id { get; set; } = "";
    /// <summary>"yyyy-MM-dd" (as GMP stores a date), or text as typed when it is not a date.</summary>
    public string Date { get; set; } = "";
    public string Place { get; set; } = "";
    public double? AirTempC { get; set; }
    public double? PressurePa { get; set; }
    /// <summary>What the pressure is: <see cref="Station"/> (as read at the range) or <see cref="SeaLevel"/> (as a weather
    /// report gives it). Kept as typed; Ogive never turns one into the other.</summary>
    public string PressureKind { get; set; } = Station;
    public double? HumidityPct { get; set; }
    public double? WindSpeedMs { get; set; }
    /// <summary>Where the wind comes from, clockwise from 12 o'clock (0 = head wind, 90 = from the right): GMP's ballistic
    /// calculator's direction. Kept for the wind of a later round; the interior simulation does not use it.</summary>
    public double? WindFromDeg { get; set; }
    /// <summary>How the ammunition's (powder's) temperature was found: <see cref="Measured"/> (<see cref="AmmoTempC"/>) or
    /// <see cref="SameAsAir"/> (the air temperature is taken).</summary>
    public string AmmoTemp { get; set; } = SameAsAir;
    public double? AmmoTempC { get; set; }
    public string Notes { get; set; } = "";
    public LoadLink? Load { get; set; }
    /// <summary>The id of the test plan the day was shot to ("" for none). Only the id: the plan file owns the plan.</summary>
    public string Plan { get; set; } = "";
}

public static class RangeDays
{
    public const string Name = "range-days";
    public const int Schema = 1;

    public static readonly SideKind<RangeDayFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<RangeDayFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    // GMP's own limits (its ballistic calculator's boxes and BallisticCalcState.Checked): a powder temperature
    // -60..80 °C, an air temperature above -100 and below 100 °C, a pressure above 1 Pa up to 2e5 Pa, humidity 0..100 %,
    // a wind 0..1000 m/s from -360..360 degrees.
    public const double PowderMinC = -60, PowderMaxC = 80;
    public const double AirMinC = -100, AirMaxC = 100;
    public const double PressureMinPa = 1, PressureMaxPa = 2e5;
    public const double WindMaxMs = 1000, DirectionMaxDeg = 360;

    public static bool AirOk(double c) => double.IsFinite(c) && c > AirMinC && c < AirMaxC;
    public static bool PowderOk(double c) => double.IsFinite(c) && c >= PowderMinC && c <= PowderMaxC;
    public static bool PressureOk(double pa) => double.IsFinite(pa) && pa > PressureMinPa && pa <= PressureMaxPa;
    public static bool HumidityOk(double pct) => double.IsFinite(pct) && pct >= 0 && pct <= 100;
    public static bool WindOk(double ms) => double.IsFinite(ms) && ms >= 0 && ms <= WindMaxMs;
    public static bool DirectionOk(double deg) => double.IsFinite(deg) && Math.Abs(deg) <= DirectionMaxDeg;

    /// <summary>After every read: no nulls, every day an id (unique), every number in GMP's range or not there, the two
    /// choices one of theirs, a link without a path dropped.</summary>
    public static void Tidy(RangeDayFile f)
    {
        f.Days = (f.Days ?? []).Where(d => d != null).ToList();
        var ids = new HashSet<string>();
        foreach (var d in f.Days)
        {
            d.Date ??= ""; d.Place ??= ""; d.Notes ??= ""; d.Plan ??= "";
            if (string.IsNullOrWhiteSpace(d.Id) || !ids.Add(d.Id)) { d.Id = NewId(); ids.Add(d.Id); }
            if (d.PressureKind != RangeDay.SeaLevel) d.PressureKind = RangeDay.Station;
            if (d.AmmoTemp != RangeDay.Measured) d.AmmoTemp = RangeDay.SameAsAir;
            d.AirTempC = Keep(d.AirTempC, AirOk);
            d.AmmoTempC = Keep(d.AmmoTempC, PowderOk);
            d.PressurePa = Keep(d.PressurePa, PressureOk);
            d.HumidityPct = Keep(d.HumidityPct, HumidityOk);
            d.WindSpeedMs = Keep(d.WindSpeedMs, WindOk);
            d.WindFromDeg = Keep(d.WindFromDeg, DirectionOk);
            if (d.Load != null)
            {
                d.Load.Path ??= ""; d.Load.Caliber ??= ""; d.Load.Bullet ??= ""; d.Load.Powder ??= ""; d.Load.FileName ??= ""; d.Load.Fingerprint ??= "";
                if (d.Load.Path.Length == 0) d.Load = null;
            }
        }
    }

    static double? Keep(double? v, Func<double, bool> ok) => v is { } x && ok(x) ? x : null;

    /// <summary>A file that does not read as a whole: keeps every day that reads on its own (and of a day whose one value
    /// is broken, the values that read).</summary>
    static RangeDayFile? Salvage(JsonElement root)
    {
        var f = new RangeDayFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (!root.TryGetProperty("days", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
            if (SalvageDay(item) is { } day) f.Days.Add(day);
        return f.Days.Count > 0 ? f : null;
    }

    static RangeDay? SalvageDay(JsonElement item)
    {
        try { return item.Deserialize<RangeDay>(SideStore.Json); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var d = new RangeDay();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": d.Id = p.Value.GetString() ?? ""; break;
                    case "date": d.Date = p.Value.GetString() ?? ""; break;
                    case "place": d.Place = p.Value.GetString() ?? ""; break;
                    case "airTempC": d.AirTempC = p.Value.GetDouble(); break;
                    case "pressurePa": d.PressurePa = p.Value.GetDouble(); break;
                    case "pressureKind": d.PressureKind = p.Value.GetString() ?? ""; break;
                    case "humidityPct": d.HumidityPct = p.Value.GetDouble(); break;
                    case "windSpeedMs": d.WindSpeedMs = p.Value.GetDouble(); break;
                    case "windFromDeg": d.WindFromDeg = p.Value.GetDouble(); break;
                    case "ammoTemp": d.AmmoTemp = p.Value.GetString() ?? ""; break;
                    case "ammoTempC": d.AmmoTempC = p.Value.GetDouble(); break;
                    case "notes": d.Notes = p.Value.GetString() ?? ""; break;
                    case "load": d.Load = p.Value.Deserialize<LoadLink>(SideStore.Json); break;
                    case "plan": d.Plan = p.Value.GetString() ?? ""; break;
                }
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
        }
        return d;
    }

    // ── what a day says ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The powder temperature of the day in °C: the measured one, or the air's when it is "same as air"; null
    /// when that one was not typed.</summary>
    public static double? PowderTempC(RangeDay d) => d.AmmoTemp == RangeDay.Measured ? d.AmmoTempC : d.AirTempC;

    /// <summary>The days, newest first (by date, then as entered).</summary>
    public static IReadOnlyList<RangeDay> Ordered(RangeDayFile f) =>
        f.Days.Select((d, i) => (d, i)).OrderByDescending(x => EntryDates.Parse(x.d.Date) ?? DateTime.MinValue).ThenByDescending(x => x.i).Select(x => x.d).ToList();

    public static RangeDay? Find(RangeDayFile f, string id) => f.Days.FirstOrDefault(d => d.Id == id);

    public static void Delete(RangeDayFile f, string id) => f.Days.RemoveAll(d => d.Id == id);

    /// <summary>Points a day's load at where it is now (found again, or kept after its identity changed).</summary>
    public static void Relink(RangeDayFile f, string dayId, string newPath, LoadIdentity id)
    {
        if (Find(f, dayId) is { Load: { } link } day) day.Load = LoadLinks.Relinked(link, newPath, id);
    }

    // ── units: the ballistic calculator's ───────────────────────────────────────────────────────────────────

    // GMP's ballistic calculator shows air pressure in hPa or inHg and wind in m/s or mph (its BallisticViewModel's own
    // UnitDefs, private to Grt.App, which Ogive does not compile). The same UnitDefs, so the same digits; each converts
    // through GMP's UnitDef.ToBase/FromBase. Their base is Pa and m/s, as GMP's BallisticCalcState keeps them.
    public static readonly UnitDef HectoPascal = new(Quantity.Pressure, "hPa", 100, 1);
    public static readonly UnitDef InHg = new(Quantity.Pressure, "inHg", 3386.389, 2);
    public static readonly UnitDef Mps = new(Quantity.Velocity, "m/s", 1, 1);
    public static readonly UnitDef Mph = new(Quantity.Velocity, "mph", 0.44704, 1);

    /// <summary>The range row of the Units panel (<see cref="UnitRows.RangeImperial"/>): distances, altitude, air
    /// pressure and wind. Unless set on its own it follows the lengths, GMP's rule for the ballistic calculator.</summary>
    public static bool Imperial(UnitSet units) => UnitRows.RangeImperial(units);
    public static UnitDef PressureUnit(UnitSet units) => Imperial(units) ? InHg : HectoPascal;
    public static UnitDef WindUnit(UnitSet units) => Imperial(units) ? Mph : Mps;
    /// <summary>The temperature unit: the powder temperature's, as GMP's calculator shows both temperatures in it.</summary>
    public static UnitDef TemperatureUnit(UnitSet units) => units["pt", Quantity.Temperature];
}
