using System.Reflection;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>What the weather logs say for a span of time: the mean of the readings in it (or the nearest reading
/// within <see cref="RangeConditions.MatchSlack"/> when none is in it). Numbers in GMP's base units; null when no reading
/// gave that value. The wind direction is null when it swung too widely to give one.</summary>
public sealed record LogConditions(int Readings, bool Nearest, double? AirTempC, double? PressurePa, string PressureKind, double? HumidityPct,
    double? WindSpeedMs, double? WindFromDeg, double? AmmoTempC);

/// <summary>Where a value of a string's conditions came from.</summary>
public enum ConditionSource { None, Typed, Log, Day }

/// <summary>One value and where it came from.</summary>
public readonly record struct ConditionValue(double? Value, ConditionSource Source)
{
    public static readonly ConditionValue None = new(null, ConditionSource.None);
}

/// <summary>A string's conditions, value by value: what the user typed for it, else what a weather log says for its time,
/// else its range day. <see cref="Log"/> is what the logs said (null: no time, or no reading near it).</summary>
public sealed record ResolvedConditions(ConditionValue AirTempC, ConditionValue PressurePa, string PressureKind, ConditionValue HumidityPct,
    ConditionValue WindSpeedMs, ConditionValue WindFromDeg, ConditionValue AmmoTempC, LogConditions? Log)
{
    /// <summary>The powder temperature: the ammunition's, else the air's (as <see cref="RangeDays.PowderTempC"/>).</summary>
    public ConditionValue PowderTempC => AmmoTempC.Value != null ? AmmoTempC : AirTempC;

    public bool Any => AirTempC.Value != null || PressurePa.Value != null || HumidityPct.Value != null || WindSpeedMs.Value != null
        || WindFromDeg.Value != null || AmmoTempC.Value != null;
}

/// <summary>The conditions a measured string was shot in. The public, small API the match
/// round and others call is <see cref="Between"/> (the weather logs over a span of time); <see cref="Resolve"/> lays the
/// string's typed values over the logs and its range day; <see cref="StringPowderTempC"/> is the hook the Spreads and
/// Insights sheets read. Density altitude is GMP's own (<see cref="DensityAltitudeM"/>). Nothing here is ever fetched:
/// there are no internet weather lookups.</summary>
public static class RangeConditions
{
    /// <summary>How far from a string's time a reading may be and still be taken when none is inside it.</summary>
    public static readonly TimeSpan MatchSlack = TimeSpan.FromMinutes(10);

    /// <summary>The weather logs over [<paramref name="from"/>, <paramref name="to"/>] (the meter's wall-clock time): the
    /// mean of every reading in it, or the nearest reading within <see cref="MatchSlack"/> of it; null when there is none.
    /// Station pressure is taken over sea-level pressure when both were logged (Ogive never turns one into the other).</summary>
    public static LogConditions? Between(WeatherLogFile? logs, DateTime from, DateTime to)
    {
        if (logs == null) return null;
        if (to < from) (from, to) = (to, from);
        var inside = new List<WeatherReading>();
        WeatherReading? nearest = null;
        var near = TimeSpan.MaxValue;
        foreach (var l in logs.Logs)
            foreach (var r in l.Readings)
            {
                if (WeatherLogs.TimeOf(r.At) is not { } t) continue;
                if (t >= from && t <= to) { inside.Add(r); continue; }
                var gap = t < from ? from - t : t - to;
                if (gap <= MatchSlack && gap < near) (nearest, near) = (r, gap);
            }
        bool isNearest = inside.Count == 0;
        if (isNearest)
        {
            if (nearest == null) return null;
            inside.Add(nearest);
        }
        static double? Mean(IEnumerable<double?> v)
        {
            var x = v.Where(d => d != null).Select(d => d!.Value).ToList();
            return x.Count > 0 ? x.Average() : null;
        }
        var station = inside.Where(r => r.PressurePa != null && r.PressureKind != RangeDay.SeaLevel).ToList();
        var sea = inside.Where(r => r.PressurePa != null && r.PressureKind == RangeDay.SeaLevel).ToList();
        var pressure = station.Count > 0 ? station : sea;
        return new LogConditions(inside.Count, isNearest,
            Mean(inside.Select(r => r.AirTempC)),
            Mean(pressure.Select(r => r.PressurePa)), station.Count > 0 || sea.Count == 0 ? RangeDay.Station : RangeDay.SeaLevel,
            Mean(inside.Select(r => r.HumidityPct)),
            Mean(inside.Select(r => r.WindSpeedMs)),
            Direction(inside.Where(r => r.WindFromDeg != null).Select(r => r.WindFromDeg!.Value).ToList()),
            Mean(inside.Select(r => r.AmmoTempC)));
    }

    /// <summary>The mean of directions as a vector (so 350° and 10° give 0°), 0 to 360; null when they swing so widely
    /// that the mean says little (the mean vector shorter than half).</summary>
    public static double? Direction(IReadOnlyList<double> degrees)
    {
        if (degrees.Count == 0) return null;
        double x = degrees.Sum(d => Math.Cos(d * Math.PI / 180)) / degrees.Count, y = degrees.Sum(d => Math.Sin(d * Math.PI / 180)) / degrees.Count;
        if (Math.Sqrt(x * x + y * y) < 0.5) return null;
        double deg = Math.Atan2(y, x) * 180 / Math.PI;
        return Math.Round((deg + 360) % 360, 6) % 360;
    }

    /// <summary>A string's span of time: its date with its from and to times (a to earlier than the from runs past midnight;
    /// no to: the from alone). Null without a date and a from time.</summary>
    public static (DateTime From, DateTime To)? Window(StringCondition? c)
    {
        if (c == null || EntryDates.Parse(c.Date) is not { } day || StringConditions.ClockOf(c.From) is not { } a) return null;
        var from = day + a;
        if (StringConditions.ClockOf(c.To) is not { } b) return (from, from);
        var to = day + b;
        if (to < from) to = to.AddDays(1);
        return (from, to);
    }

    /// <summary>A string's conditions value by value: typed, else the logs over its <see cref="Window"/>, else its range day
    /// (<paramref name="day"/>, maybe null). The pressure and its kind come together from one place. The day's ammunition
    /// temperature counts only when it was measured.</summary>
    public static ResolvedConditions Resolve(StringCondition? typed, WeatherLogFile? logs, RangeDay? day)
    {
        var log = Window(typed) is { } w ? Between(logs, w.From, w.To) : null;
        static ConditionValue Pick(double? t, double? l, double? d) =>
            t != null ? new(t, ConditionSource.Typed) : l != null ? new(l, ConditionSource.Log) : d != null ? new(d, ConditionSource.Day) : ConditionValue.None;
        ConditionValue pressure; string kind;
        if (typed?.PressurePa != null) (pressure, kind) = (new(typed.PressurePa, ConditionSource.Typed), typed.PressureKind);
        else if (log?.PressurePa != null) (pressure, kind) = (new(log.PressurePa, ConditionSource.Log), log.PressureKind);
        else if (day?.PressurePa != null) (pressure, kind) = (new(day.PressurePa, ConditionSource.Day), day.PressureKind);
        else (pressure, kind) = (ConditionValue.None, RangeDay.Station);
        return new ResolvedConditions(
            Pick(typed?.AirTempC, log?.AirTempC, day?.AirTempC),
            pressure, kind == RangeDay.SeaLevel ? RangeDay.SeaLevel : RangeDay.Station,
            Pick(typed?.HumidityPct, log?.HumidityPct, day?.HumidityPct),
            Pick(typed?.WindSpeedMs, log?.WindSpeedMs, day?.WindSpeedMs),
            Pick(typed?.WindFromDeg, log?.WindFromDeg, day?.WindFromDeg),
            Pick(typed?.AmmoTempC, log?.AmmoTempC, day?.AmmoTemp == RangeDay.Measured ? day.AmmoTempC : null),
            log);
    }

    /// <summary>The hook the Spreads and Insights sheets read (read only): the powder temperature a string's own
    /// conditions give, typed or from a weather log, when GMP's engine takes it (<see cref="RangeDays.PowderOk"/>); null
    /// when the string has none, so the caller falls back to its range day.</summary>
    public static double? StringPowderTempC(StringConditionsFile? conditions, WeatherLogFile? logs, LoadLink load, MeasuredString s)
    {
        if (StringConditions.Of(conditions, load, s) is not { } c) return null;
        var r = Resolve(c, logs, null);
        return r.PowderTempC.Value is { } t && RangeDays.PowderOk(t) ? t : null;
    }

    // ── density altitude: GMP's ──────────────────────────────────────────────────────────────────────────────

    // GMP's density altitude (Grt.Engine.Exterior.DensityAltitude.Feet: ICAO standard-atmosphere density, Tetens vapour
    // pressure) is internal in Grt.Engine until a GMP feature uses it. GMP first: it is called, never copied, so it is
    // found by reflection once; a test checks it is found and that its answer is GMP's.
    static readonly Func<double, double, double, double>? GmpFeet = FindGmp();

    static Func<double, double, double, double>? FindGmp()
    {
        try
        {
            var m = typeof(Grt.Engine.Units).Assembly.GetType("Grt.Engine.Exterior.DensityAltitude")
                ?.GetMethod("Feet", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, [typeof(double), typeof(double), typeof(double)]);
            return m?.CreateDelegate<Func<double, double, double, double>>();
        }
        catch (Exception e) when (e is ArgumentException or MemberAccessException or AmbiguousMatchException) { return null; }
    }

    /// <summary>GMP's density altitude was found (false only if a GMP update moved it).</summary>
    public static bool DensityAltitudeAvailable => GmpFeet != null;

    /// <summary>Density altitude in metres from the air temperature, the station pressure and the humidity (missing: 0 %),
    /// through GMP's own formula (feet, turned to metres by GMP's foot). Null without both an air temperature and a
    /// station pressure (a sea-level pressure is not the air at the range), or if GMP's formula was not found.</summary>
    public static double? DensityAltitudeM(double? airC, double? pressurePa, string pressureKind, double? humidityPct)
    {
        if (GmpFeet == null || airC is not { } t || pressurePa is not { } p || pressureKind == RangeDay.SeaLevel) return null;
        if (!RangeDays.AirOk(t) || !RangeDays.PressureOk(p)) return null;
        double rh = humidityPct is { } h && RangeDays.HumidityOk(h) ? h / 100 : 0;
        double ft = GmpFeet(t, p, rh);
        return double.IsFinite(ft) ? ft * Grt.Engine.Units.Foot : null;
    }

    public static double? DensityAltitudeM(ResolvedConditions r) =>
        DensityAltitudeM(r.AirTempC.Value, r.PressurePa.Value, r.PressureKind, r.HumidityPct.Value);

    /// <summary>A range day built from a string's conditions, for the sheets that take a day's conditions (Downrange). It
    /// has no id in range-days.json and is never written there.</summary>
    public static RangeDay AsDay(ResolvedConditions r, string id, string date) => new()
    {
        Id = id, Date = date,
        AirTempC = r.AirTempC.Value, PressurePa = r.PressurePa.Value, PressureKind = r.PressureKind, HumidityPct = r.HumidityPct.Value,
        WindSpeedMs = r.WindSpeedMs.Value, WindFromDeg = r.WindFromDeg.Value,
        AmmoTemp = r.AmmoTempC.Value != null ? RangeDay.Measured : RangeDay.SameAsAir, AmmoTempC = r.AmmoTempC.Value,
    };
}
