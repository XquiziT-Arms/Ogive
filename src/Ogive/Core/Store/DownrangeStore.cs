using System.Text.Json;
using Grt.Core;

namespace Ogive.Core.Store;

/// <summary>Downrange.json. The Downrange sheet's inputs for each load: the sight height, zero and rows, the air
/// and wind, the drag table and BC, and the range day whose powder temperature gives the muzzle velocity. A load is named by
/// its link (<see cref="LoadLink"/>), never in its own file; nothing is ever written into a .grtload. No trajectory is
/// kept: GMP's solver flies it again from the load.</summary>
public sealed class DownrangeFile : SideDoc
{
    public List<LoadDownrange> Loads { get; set; } = [];
}

/// <summary>A load's downrange inputs, all in SI (m, °C, Pa, %, m/s, degrees), as GMP's ballistic calculator keeps its own
/// (<see cref="BallisticCalcState"/>).</summary>
public sealed class LoadDownrange : SideRecord
{
    public LoadLink Load { get; set; } = new();
    public double SightHeightM { get; set; }
    public double ZeroRangeM { get; set; }
    public double RangeStartM { get; set; }
    public double RangeStepM { get; set; }
    public double RangeMaxM { get; set; }
    public double TemperatureC { get; set; }
    /// <summary>The station pressure comes from <see cref="AltitudeM"/> (GMP's standard atmosphere) instead of
    /// <see cref="PressurePa"/>.</summary>
    public bool UseAltitude { get; set; }
    public double PressurePa { get; set; }
    public double AltitudeM { get; set; }
    public double HumidityPct { get; set; }
    public double WindSpeedMs { get; set; }
    /// <summary>Where the wind comes from, clockwise from 12 o'clock (0 = head wind, 90 = from the right): GMP's.</summary>
    public double WindFromDeg { get; set; }
    /// <summary>The drag table: <see cref="DownrangeStore.G1"/>, <see cref="DownrangeStore.G7"/>, "" for GMP's own choice
    /// (G7 when the load has a G7 BC), or <see cref="DownrangeStore.Shape"/> for the bullet's own drag curve from
    /// its kept shape. Anything else reads as "".</summary>
    public string Drag { get; set; } = "";
    /// <summary>A BC the user typed for the table (lb/in²); 0 for the load's own.</summary>
    public double Bc { get; set; }
    /// <summary>The range day (its id) whose powder temperature the muzzle velocity is run at; "" for the load's own.</summary>
    public string Day { get; set; } = "";
    /// <summary>The scope (its id in optics.json) whose clicks the dope card shows; "" for none.</summary>
    public string Scope { get; set; } = "";
    /// <summary>GMP's aerodynamic jump is on (GMP's calculator's "Aerodynamic jump"): the crosswind's
    /// vertical shift is added to the drop and elevation. Off by default; a file without it reads as off.</summary>
    public bool AeroJump { get; set; }
    /// <summary>The barrel's rifling turns to the left (GMP's "Right-hand twist" unticked); false, GMP's default, is
    /// a right-hand twist, so a file without it reads as right-hand.</summary>
    public bool LeftTwist { get; set; }
    /// <summary>The drag trued from the user's own speeds or drops (null: none). Kept here, with the load's
    /// downrange inputs; the load and the database keep their own BC. <see cref="Drag"/> = <see cref="DownrangeStore.Trued"/>
    /// flies it.</summary>
    public TruedDrag? Trued { get; set; }
}

/// <summary>A drag trued from what was measured. <see cref="Drag"/> is the table it is for
/// (<see cref="DownrangeStore.G1"/>, <see cref="DownrangeStore.G7"/> or <see cref="DownrangeStore.Shape"/>) and
/// <see cref="Value"/> its BC (lb/in²), or for a shape curve the scale on its drag. <see cref="Method"/> is
/// <see cref="DownrangeStore.Speeds"/> or <see cref="DownrangeStore.Drops"/>, <see cref="Date"/> the day it was found
/// (yyyy-MM-dd). The points it came from are kept to show again: distance (m) and speed (m/s), or range (m) and drop (an
/// angle in radians for <see cref="Unit"/> moa or mil, else m under the line of sight); <see cref="MuzzleVelocity"/> is the
/// speed a drop truing was flown from (m/s; 0 for speeds). <see cref="Day"/> is the range day chosen when it was found.</summary>
public sealed class TruedDrag
{
    public string Drag { get; set; } = "";
    public double Value { get; set; }
    public string Method { get; set; } = "";
    public string Date { get; set; } = "";
    public string Unit { get; set; } = "";
    public double MuzzleVelocity { get; set; }
    public List<TruedPoint> Points { get; set; } = [];
    public string Day { get; set; } = "";
}

/// <summary>One measured point of a trued drag (see <see cref="TruedDrag"/>).</summary>
public sealed class TruedPoint
{
    public double RangeM { get; set; }
    public double Value { get; set; }
}

public static class DownrangeStore
{
    public const string Name = "downrange";
    public const int Schema = 1;
    public const string G1 = "g1", G7 = "g7", Shape = "shape";
    /// <summary>The drag choice that flies the record's <see cref="LoadDownrange.Trued"/>, and its methods and
    /// drop units.</summary>
    public const string Trued = "trued", Speeds = "speeds", Drops = "drops";
    public static readonly IReadOnlyList<string> DropUnits = ["moa", "mil", "in", "cm"];
    /// <summary>The most points a truing keeps.</summary>
    public const int MaxPoints = 10;
    /// <summary>The highest BC kept (lb/in²): a slip is held without overflowing anything.</summary>
    public const double MaxBc = 10;

    public static readonly SideKind<DownrangeFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<DownrangeFile> Open(SideStore store) => new(store, Kind);

    /// <summary>GMP's calculator's defaults for the units: a 1.5 in sight, zeroed at 100 m (100 yd), rows every 100 out to
    /// 1000, ICAO air, no wind.</summary>
    public static BallisticCalcState Defaults(bool imperial) => BallisticCalcState.Default(imperial) with
    {
        WindClock = false, SpinDrift = false, AeroJump = false, Coriolis = false, InclinationDeg = 0, PowderTempCorrection = false,
    };

    /// <summary>A new record for a load from the defaults.</summary>
    public static LoadDownrange FromState(BallisticCalcState s) => new()
    {
        SightHeightM = s.SightHeightM, ZeroRangeM = s.ZeroRangeM, RangeStartM = s.RangeStartM, RangeStepM = s.RangeStepM,
        RangeMaxM = s.RangeMaxM, TemperatureC = s.TemperatureC, UseAltitude = s.UseAltitude, PressurePa = s.PressurePa,
        AltitudeM = s.AltitudeM, HumidityPct = s.HumidityPct, WindSpeedMs = s.WindSpeedMs, WindFromDeg = s.WindDirectionDeg,
        AeroJump = s.AeroJump, LeftTwist = !s.TwistRightHand,
    };

    /// <summary>The record as GMP's calculator's state (a point mass: no spin drift, Coriolis or incline; the aerodynamic jump
    /// and the twist's hand as the record has them), every value in GMP's own ranges
    /// (<see cref="BallisticCalcState.Checked"/>).</summary>
    public static BallisticCalcState ToState(LoadDownrange r, bool imperial)
    {
        var d = Defaults(imperial);
        return (d with
        {
            SightHeightM = r.SightHeightM, ZeroRangeM = r.ZeroRangeM, RangeStartM = r.RangeStartM, RangeStepM = r.RangeStepM,
            RangeMaxM = r.RangeMaxM, TemperatureC = r.TemperatureC, UseAltitude = r.UseAltitude, PressurePa = r.PressurePa,
            AltitudeM = r.AltitudeM, HumidityPct = r.HumidityPct, WindSpeedMs = r.WindSpeedMs, WindDirectionDeg = r.WindFromDeg,
            AeroJump = r.AeroJump, TwistRightHand = !r.LeftTwist,
        }).Checked(d);
    }

    public static void CopyTo(LoadDownrange from, LoadDownrange to)
    {
        (to.SightHeightM, to.ZeroRangeM, to.RangeStartM, to.RangeStepM, to.RangeMaxM) = (from.SightHeightM, from.ZeroRangeM, from.RangeStartM, from.RangeStepM, from.RangeMaxM);
        (to.TemperatureC, to.UseAltitude, to.PressurePa, to.AltitudeM, to.HumidityPct) = (from.TemperatureC, from.UseAltitude, from.PressurePa, from.AltitudeM, from.HumidityPct);
        (to.WindSpeedMs, to.WindFromDeg, to.Drag, to.Bc, to.Day) = (from.WindSpeedMs, from.WindFromDeg, from.Drag, from.Bc, from.Day);
        to.Scope = from.Scope;
        (to.AeroJump, to.LeftTwist) = (from.AeroJump, from.LeftTwist);
        to.Trued = CopyOf(from.Trued);
    }

    /// <summary>A trued drag's own copy (null for none).</summary>
    public static TruedDrag? CopyOf(TruedDrag? t) => t == null ? null : new()
    {
        Drag = t.Drag, Value = t.Value, Method = t.Method, Date = t.Date, Unit = t.Unit, MuzzleVelocity = t.MuzzleVelocity,
        Points = (t.Points ?? []).Where(p => p != null).Select(p => new TruedPoint { RangeM = p.RangeM, Value = p.Value }).ToList(), Day = t.Day,
    };

    /// <summary>A trued drag as it reads: a known table, a value in range (a BC up to <see cref="MaxBc"/>, a shape
    /// scale from 0.05 to 20), a known method, and only points that read; else null (none).</summary>
    public static TruedDrag? Checked(TruedDrag? t)
    {
        if (t == null || t.Drag is not (G1 or G7 or Shape) || t.Method is not (Speeds or Drops)) return null;
        if (!double.IsFinite(t.Value) || !(t.Value > 0) || t.Value > (t.Drag == Shape ? 20 : MaxBc) || t.Drag == Shape && t.Value < 0.05) return null;
        var c = CopyOf(t)!;
        c.Date ??= "";
        c.Day ??= "";
        c.Unit = c.Method == Drops && DropUnits.Contains(c.Unit ?? "") ? c.Unit! : c.Method == Drops ? "moa" : "";
        c.MuzzleVelocity = double.IsFinite(c.MuzzleVelocity) && c.MuzzleVelocity > 0 && c.MuzzleVelocity < 3000 ? c.MuzzleVelocity : 0;
        c.Points = c.Points.Where(p => double.IsFinite(p.RangeM) && p.RangeM >= 0 && p.RangeM <= 5000 && double.IsFinite(p.Value)
            && Math.Abs(p.Value) < 5000).Take(MaxPoints).ToList();
        return c;
    }

    public static LoadDownrange Copy(LoadDownrange r)
    {
        var c = new LoadDownrange { Load = r.Load };
        CopyTo(r, c);
        return c;
    }

    /// <summary>After every read: no nulls, every number in GMP's calculator's range (one that is not takes the metric
    /// default), a known drag table, one record per load path (the last).</summary>
    public static void Tidy(DownrangeFile f)
    {
        f.Loads = (f.Loads ?? []).Where(l => l != null).ToList();
        var d = Defaults(false);
        foreach (var l in f.Loads)
        {
            l.Load ??= new();
            l.Load.Path ??= ""; l.Load.Caliber ??= ""; l.Load.Bullet ??= ""; l.Load.Powder ??= ""; l.Load.FileName ??= ""; l.Load.Fingerprint ??= "";
            var s = ToState(l, false);
            (l.SightHeightM, l.ZeroRangeM, l.RangeStartM, l.RangeStepM, l.RangeMaxM) = (s.SightHeightM, s.ZeroRangeM, s.RangeStartM, s.RangeStepM, s.RangeMaxM);
            (l.TemperatureC, l.PressurePa, l.AltitudeM, l.HumidityPct) = (s.TemperatureC, s.PressurePa, s.AltitudeM, s.HumidityPct);
            (l.WindSpeedMs, l.WindFromDeg) = (s.WindSpeedMs, s.WindDirectionDeg);
            l.Trued = Checked(l.Trued);
            l.Drag = l.Drag is G1 or G7 or Shape || l.Drag == Trued && l.Trued != null ? l.Drag : "";
            l.Bc = double.IsFinite(l.Bc) && l.Bc > 0 && l.Bc <= MaxBc ? l.Bc : 0;
            l.Day ??= "";
            l.Scope ??= "";
        }
        f.Loads = f.Loads.Where(l => l.Load.Path.Length > 0)
            .GroupBy(l => l.Load.Path, BrassLots.PathComparer).Select(g => g.Last()).ToList();
    }

    /// <summary>A file that does not read as a whole: keeps every load's record that reads on its own (and of a record whose
    /// one part is broken, the parts that read).</summary>
    static DownrangeFile? Salvage(JsonElement root)
    {
        var f = new DownrangeFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (!root.TryGetProperty("loads", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
            if (SalvageLoad(item) is { } one) f.Loads.Add(one);
        return f.Loads.Count > 0 ? f : null;
    }

    static LoadDownrange? SalvageLoad(JsonElement item)
    {
        try { return item.Deserialize<LoadDownrange>(SideStore.Json); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var l = new LoadDownrange();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "load": l.Load = p.Value.Deserialize<LoadLink>(SideStore.Json) ?? new(); break;
                    case "sightHeightM": l.SightHeightM = p.Value.GetDouble(); break;
                    case "zeroRangeM": l.ZeroRangeM = p.Value.GetDouble(); break;
                    case "rangeStartM": l.RangeStartM = p.Value.GetDouble(); break;
                    case "rangeStepM": l.RangeStepM = p.Value.GetDouble(); break;
                    case "rangeMaxM": l.RangeMaxM = p.Value.GetDouble(); break;
                    case "temperatureC": l.TemperatureC = p.Value.GetDouble(); break;
                    case "useAltitude": l.UseAltitude = p.Value.GetBoolean(); break;
                    case "pressurePa": l.PressurePa = p.Value.GetDouble(); break;
                    case "altitudeM": l.AltitudeM = p.Value.GetDouble(); break;
                    case "humidityPct": l.HumidityPct = p.Value.GetDouble(); break;
                    case "windSpeedMs": l.WindSpeedMs = p.Value.GetDouble(); break;
                    case "windFromDeg": l.WindFromDeg = p.Value.GetDouble(); break;
                    case "drag": l.Drag = p.Value.GetString() ?? ""; break;
                    case "bc": l.Bc = p.Value.GetDouble(); break;
                    case "day": l.Day = p.Value.GetString() ?? ""; break;
                    case "scope": l.Scope = p.Value.GetString() ?? ""; break;
                    case "aeroJump": l.AeroJump = p.Value.GetBoolean(); break;
                    case "leftTwist": l.LeftTwist = p.Value.GetBoolean(); break;
                    case "trued": l.Trued = p.Value.Deserialize<TruedDrag>(SideStore.Json); break;
                }
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { }
        }
        return l;
    }

    /// <summary>A load's record: found by its path, or else by its identity (the load was moved); null when none.</summary>
    public static LoadDownrange? LoadOf(DownrangeFile f, LoadLink load)
    {
        var byPath = f.Loads.FirstOrDefault(l => BrassLots.PathComparer.Equals(l.Load.Path, load.Path));
        if (byPath != null) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        var same = f.Loads.Where(l => LoadLinks.FingerprintOf(l.Load) == fp).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    /// <summary>The record to change for a load (inside SideBook.Change), made from <paramref name="fresh"/> when there is
    /// none; a copy of a load still at its old path gets its own record, a moved load's record is pointed at where it is now
    /// (as <see cref="Explorer.For(ExplorerFile, LoadLink)"/>).</summary>
    public static LoadDownrange For(DownrangeFile f, LoadLink load, Func<LoadDownrange> fresh) => For(f, load, fresh, File.Exists);

    internal static LoadDownrange For(DownrangeFile f, LoadLink load, Func<LoadDownrange> fresh, Func<string, bool> exists)
    {
        var id = new LoadIdentity(load.Caliber, load.Bullet, load.Powder, load.FileName);
        var l = LoadOf(f, load);
        if (l == null)
        {
            l = fresh();
            l.Load = LoadLinks.Relinked(load, load.Path, id);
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

    /// <summary>A range day's conditions written into a record, as far as the day has them: the air temperature, the
    /// pressure (only a station pressure: a sea-level one is not what the bullet flies through, and is not converted), the
    /// humidity and the wind. Returns whether the day's pressure was left out for being a sea-level one.</summary>
    public static bool TakeDay(LoadDownrange r, RangeDay d)
    {
        if (d.AirTempC is { } t && double.IsFinite(t) && t > -100 && t < 100) r.TemperatureC = t;
        bool seaLevel = false;
        if (d.PressurePa is { } p && RangeDays.PressureOk(p))
        {
            if (d.PressureKind == RangeDay.SeaLevel) seaLevel = true;
            else { r.PressurePa = p; r.UseAltitude = false; }
        }
        if (d.HumidityPct is { } h && RangeDays.HumidityOk(h)) r.HumidityPct = h;
        if (d.WindSpeedMs is { } w && RangeDays.WindOk(w)) r.WindSpeedMs = w;
        if (d.WindFromDeg is { } wd && RangeDays.DirectionOk(wd)) r.WindFromDeg = wd;
        r.Day = d.Id;
        return seaLevel;
    }
}
