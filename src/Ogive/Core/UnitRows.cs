using Grt.Core;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>One line of the Units panel: a group of quantities that switch together between their imperial and metric
/// units, and the symbols its two buttons show.</summary>
public sealed record UnitRow(string Id, string ImperialText, string MetricText)
{
    /// <summary>The row's name in the words (<c>Units.Row.&lt;id&gt;</c>).</summary>
    public string NameKey => "Units.Row." + Id;
}

/// <summary>Each unit its own switch, as Gordon's Reloading Tool lets every unit be picked (Ogive's first public
/// feature request). The top bar's Imperial and Metric set every row but the case capacity; the Units panel sets one
/// row. Display only: every value stays in GMP's base units, only the unit it is shown in changes. Built on GMP's
/// <see cref="UnitSet.PerQuantity"/>.
/// <para>What a person who never chose gets is today's: a row not in the saved choices follows the all-switch
/// (<see cref="Prefs.Imperial"/>), and the case capacity is grains of water in both systems, as it always
/// was.</para></summary>
public static class UnitRows
{
    public const string Length = "length", Weight = "weight", Density = "density", Velocity = "velocity", Pressure = "pressure", Energy = "energy",
        Temperature = "temperature", Capacity = "capacity", GunWeight = "gunweight", Recoil = "recoil", Range = "range";

    /// <summary>The key the range row rides on in a <see cref="UnitSet"/> (inch: yards, feet, inHg and mph; millimetre:
    /// metres, hPa and m/s). Set only when the range row differs from the length row; without it range follows length,
    /// GMP's own rule for its ballistic calculator.</summary>
    public const string RangeKey = "ogive.range";

    static string L(UnitDef u) => Format.Label(u);

    /// <summary>The rows in the panel's order, each with the symbols it shows.</summary>
    public static IReadOnlyList<UnitRow> All { get; } =
    [
        new(Length, L(UnitCatalog.Inch), L(UnitCatalog.Millimetre)),
        new(Weight, L(UnitCatalog.Grain), L(UnitCatalog.Gram)),
        new(Density, L(UnitCatalog.PoundPerCubicFoot), L(UnitCatalog.KilogramPerCubicMetre)),
        new(Velocity, L(UnitCatalog.FootPerSecond), L(UnitCatalog.MetrePerSecond)),
        new(Pressure, L(UnitCatalog.Psi), L(UnitCatalog.Bar)),
        new(Energy, L(UnitCatalog.FootPound), L(UnitCatalog.Joule)),
        new(Temperature, L(UnitCatalog.Fahrenheit), L(UnitCatalog.Celsius)),
        new(Capacity, L(UnitCatalog.GrainH2O), L(UnitCatalog.CubicCentimetre)),
        new(GunWeight, L(UnitCatalog.Pound), L(UnitCatalog.Kilogram)),
        new(Recoil, L(UnitCatalog.PoundForceSecond) + ", " + L(UnitCatalog.PoundForce), L(UnitCatalog.NewtonSecond) + ", " + L(UnitCatalog.Newton)),
        new(Range, "yd, ft, " + L(RangeDays.InHg) + ", " + L(RangeDays.Mph), "m, " + L(RangeDays.HectoPascal) + ", " + L(RangeDays.Mps)),
    ];

    public static bool Known(string id) => All.Any(r => r.Id == id);

    /// <summary>Whether <paramref name="row"/> shows its imperial unit: the saved choice, else the all-switch; the case
    /// capacity, else grains of water (its "imperial" side).</summary>
    public static bool Of(string row, bool imperial, IReadOnlyDictionary<string, bool>? rows) =>
        rows != null && rows.TryGetValue(row, out var v) ? v : row == Capacity || imperial;

    /// <summary>The display units for the all-switch, the saved rows and the fields given their own unit (a click on a
    /// field's unit, as in Gordon's: key to unit symbol, put over the rows with GMP's <see cref="UnitSet.With"/>). Every
    /// row as the all-switch, with the capacity in grains of water and no field of its own, gives GMP's
    /// <see cref="UnitSet.Imperial"/> or <see cref="UnitSet.Metric"/> itself.</summary>
    public static UnitSet Build(bool imperial, IReadOnlyDictionary<string, bool>? rows, IReadOnlyDictionary<string, string>? fields = null)
    {
        var set = Rows(imperial, rows);
        foreach (var (key, symbol) in fields ?? new Dictionary<string, string>())
            if (!string.IsNullOrWhiteSpace(key) && UnitCatalog.Find(symbol) is { } unit) set = set.With(key, unit);
        return set;
    }

    /// <summary>The rows alone, without the fields' own units.</summary>
    public static UnitSet Rows(bool imperial, IReadOnlyDictionary<string, bool>? rows)
    {
        bool Is(string r) => Of(r, imperial, rows);
        bool length = Is(Length), weight = Is(Weight), density = Is(Density), velocity = Is(Velocity), pressure = Is(Pressure), energy = Is(Energy),
            temperature = Is(Temperature), grainsOfWater = Is(Capacity), gun = Is(GunWeight), recoil = Is(Recoil), range = Is(Range);
        var set = UnitSet.PerQuantity(q => q switch
        {
            Quantity.Length or Quantity.Area => length,
            Quantity.Mass => weight,
            // Pc and Pcd have their own row, so grains for the charge leave them as they were
            Quantity.Density => density,
            Quantity.Velocity => velocity,
            Quantity.Pressure => pressure,
            Quantity.Energy => energy,
            Quantity.Temperature => temperature,
            Quantity.GunMass => gun,
            Quantity.Impulse or Quantity.Force => recoil,
            // the case capacity fields (casevol, Vb) show grains of water in both systems (GMP's key defaults); any other
            // volume (a designed case's powder chamber) keeps the unit it had: cm³ with metric lengths, grains of water
            // with imperial ones. cm³ in the capacity row puts every volume in cm³.
            Quantity.Volume => grainsOfWater && length,
            _ => imperial,
        });
        if (!grainsOfWater) set = set.With("casevol", UnitCatalog.CubicCentimetre).With("Vb", UnitCatalog.CubicCentimetre);
        if (range != length) set = set.With(RangeKey, range ? UnitCatalog.Inch : UnitCatalog.Millimetre);
        return set;
    }

    /// <summary>Whether a field of <paramref name="q"/> has a unit to click to: the quantity has more than one.</summary>
    public static bool Switchable(Quantity q) => UnitCatalog.For(q).Skip(1).Any();

    /// <summary>The fields' own units after a click on <paramref name="key"/>'s unit: GMP's <see cref="UnitSet.Cycle"/>, its
    /// next unit of <paramref name="q"/>. A field that comes back to the unit its row gives has no unit of its own again.
    /// The values never change, only the unit they show in.</summary>
    public static Dictionary<string, string> Cycle(string key, Quantity q, bool imperial, IReadOnlyDictionary<string, bool>? rows,
        IReadOnlyDictionary<string, string>? fields)
    {
        var next = UnitCatalog.Next(Build(imperial, rows, fields)[key, q]);
        var own = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in fields ?? new Dictionary<string, string>()) own[k] = v;
        if (Rows(imperial, rows)[key, q] == next) own.Remove(key);
        else own[key] = next.Symbol;
        return own;
    }

    /// <summary>Lengths in inches: cartridge sizes, group sizes, sight heights and drops.</summary>
    public static bool LengthImperial(UnitSet units) => units[Quantity.Length] == UnitCatalog.Inch;

    /// <summary>The range row: yards, feet, inHg and mph rather than metres, hPa and m/s (distances, altitude, air pressure,
    /// wind). Follows the length row unless it was set on its own.</summary>
    public static bool RangeImperial(UnitSet units) =>
        units.Chosen(RangeKey, Quantity.Length) is { } r ? r == UnitCatalog.Inch : LengthImperial(units);

    /// <summary>The rows the units show, read back from a set (the panel's buttons, the tests).</summary>
    public static bool Shows(UnitSet units, string row) => row switch
    {
        Length => LengthImperial(units),
        Weight => units[Quantity.Mass] == UnitCatalog.Grain,
        Density => units[Quantity.Density] == UnitCatalog.PoundPerCubicFoot,
        Velocity => units[Quantity.Velocity] == UnitCatalog.FootPerSecond,
        Pressure => units[Quantity.Pressure] == UnitCatalog.Psi,
        Energy => units[Quantity.Energy] == UnitCatalog.FootPound,
        Temperature => units[Quantity.Temperature] == UnitCatalog.Fahrenheit,
        Capacity => units["casevol", Quantity.Volume] == UnitCatalog.GrainH2O,
        GunWeight => units[Quantity.GunMass] == UnitCatalog.Pound,
        Recoil => units[Quantity.Impulse] == UnitCatalog.PoundForceSecond,
        Range => RangeImperial(units),
        _ => throw new ArgumentOutOfRangeException(nameof(row), row, null),
    };
}
