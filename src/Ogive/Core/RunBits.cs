using System.Reflection;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>Two engine runs compared to the bit, every output number: each public field of GMP's
/// <see cref="Result"/> (doubles by their bits, so NaN equals NaN and 0 does not equal −0), every field of every point,
/// Ogive's arrays and its numbers beside them, and the other model's run when there is one. Fields GMP adds later are
/// compared too (read by reflection).</summary>
public static class RunBits
{
    static readonly FieldInfo[] ResultFields = typeof(Result).GetFields(BindingFlags.Public | BindingFlags.Instance)
        .Where(f => f.FieldType != typeof(List<ResultPoint>) && f.FieldType != typeof(List<Leak>)).ToArray();
    static readonly FieldInfo[] PointFields = typeof(ResultPoint).GetFields(BindingFlags.Public | BindingFlags.Instance);
    static readonly FieldInfo[] LeakFields = typeof(Leak).GetFields(BindingFlags.Public | BindingFlags.Instance);

    /// <summary>Where the two first differ ("" when they are the same to the bit).</summary>
    public static string Difference(Simulation? a, Simulation? b)
    {
        if (a is null || b is null) return a is null && b is null ? "" : "one run is missing";
        if (Difference(a.Result, b.Result) is { Length: > 0 } r) return r;
        if (!Same(a.ChargeKg, b.ChargeKg) || !Same(a.MaxAllowedBar, b.MaxAllowedBar) || !Same(a.BarrelLengthM, b.BarrelLengthM)
            || !Same(a.ShotStartBar, b.ShotStartBar)) return "the run's charge, limit, barrel or shot start";
        foreach (var (x, y, name) in new[] { (a.TimeMs, b.TimeMs, "time"), (a.PressureBar, b.PressureBar, "pressure"), (a.TravelM, b.TravelM, "travel"),
                     (a.VelocityMs, b.VelocityMs, "velocity"), (a.Burnt, b.Burnt, "burnt") })
            if (!Same(x, y)) return $"Ogive's {name} array";
        return (a.Gordon, b.Gordon) switch
        {
            (null, null) => "",
            ({ } ga, { } gb) => Difference(ga, gb) is { Length: > 0 } g ? "the other model: " + g : "",
            _ => "the other model's run is on one side only",
        };
    }

    public static bool Same(Simulation? a, Simulation? b) => Difference(a, b).Length == 0;

    public static string Difference(Result a, Result b)
    {
        foreach (var f in ResultFields)
            if (!Same(f.GetValue(a), f.GetValue(b))) return "Result." + f.Name;
        if (a.Points.Count != b.Points.Count) return $"the point count ({a.Points.Count} and {b.Points.Count})";
        for (int i = 0; i < a.Points.Count; i++)
            foreach (var f in PointFields)
                if (!Same(f.GetValue(a.Points[i]), f.GetValue(b.Points[i]))) return $"point {i} {f.Name}";
        if (a.Leakage.Count != b.Leakage.Count) return "the leak count";
        for (int i = 0; i < a.Leakage.Count; i++)
            foreach (var f in LeakFields)
                if (!Same(f.GetValue(a.Leakage[i]), f.GetValue(b.Leakage[i]))) return $"leak {i} {f.Name}";
        return "";
    }

    static bool Same(object? x, object? y) => (x, y) switch
    {
        (double a, double b) => Same(a, b),
        (float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b),
        _ => Equals(x, y),
    };

    static bool Same(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);

    static bool Same(double[] a, double[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            if (!Same(a[i], b[i])) return false;
        return true;
    }
}
