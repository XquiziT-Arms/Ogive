using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ogive.Core.Store;

/// <summary>A load's goal-seek inputs in explorer.json: what the charge search aims at (a muzzle
/// velocity or a peak pressure, each kept when the other is picked) and the barrel-time node the seating search aims at.
/// No result is kept: a search runs again from the load.</summary>
public sealed class ExplorerSeek
{
    public const string ByVelocity = "velocity", ByPressure = "pressure";

    /// <summary>"velocity" or "pressure".</summary>
    public string Target { get; set; } = ByVelocity;
    /// <summary>The target muzzle velocity, m/s; 0 for none typed.</summary>
    public double Velocity { get; set; }
    /// <summary>The target peak pressure, bar; 0 for none typed.</summary>
    public double Pressure { get; set; }
    /// <summary>The node picked (GMP's node number, N.5 for a half node); 0 for none (the load's nearest is shown).</summary>
    public double Node { get; set; }
    /// <summary>Fields this version does not know (a later Ogive's), kept through every write.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

public static class ExplorerSeeks
{
    /// <summary>The highest velocity kept, m/s: a slip is held without overflowing anything.</summary>
    public const double MaxVelocity = 5000;
    /// <summary>The nodes GMP's barrel-time window can list (from node 1 up to its last, 25).</summary>
    public const double FirstNode = 1, LastNode = 25;

    /// <summary>No nulls, a known target, every number finite and in range, a node GMP lists (whole or half) or 0.</summary>
    public static void Tidy(ExplorerSeek s)
    {
        // a kind this version does not know stays as it is (a later Ogive's); every use reads it as velocity
        s.Target = string.IsNullOrEmpty(s.Target) ? ExplorerSeek.ByVelocity : s.Target;
        s.Velocity = double.IsFinite(s.Velocity) ? Math.Clamp(s.Velocity, 0, MaxVelocity) : 0;
        s.Pressure = double.IsFinite(s.Pressure) ? Math.Clamp(s.Pressure, 0, Explorer.MaxCeilingBar) : 0;
        s.Node = double.IsFinite(s.Node) && s.Node >= FirstNode && s.Node <= LastNode && s.Node * 2 == Math.Round(s.Node * 2) ? s.Node : 0;
    }

    /// <summary>A record that does not read as a whole: the parts that do.</summary>
    public static ExplorerSeek? Salvage(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        var s = new ExplorerSeek();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "target": s.Target = p.Value.GetString() ?? ExplorerSeek.ByVelocity; break;
                    case "velocity": s.Velocity = p.Value.GetDouble(); break;
                    case "pressure": s.Pressure = p.Value.GetDouble(); break;
                    case "node": s.Node = p.Value.GetDouble(); break;
                    default: (s.Extra ??= [])[p.Name] = p.Value.Clone(); break;
                }
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { }
        }
        return s;
    }

    /// <summary>A copy (a copied load gets its own record).</summary>
    public static ExplorerSeek? Copy(ExplorerSeek? s) => s == null ? null
        : new ExplorerSeek { Target = s.Target, Velocity = s.Velocity, Pressure = s.Pressure, Node = s.Node,
            Extra = s.Extra == null ? null : new Dictionary<string, JsonElement>(s.Extra) };
}
