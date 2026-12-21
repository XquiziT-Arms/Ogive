using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>One barrel-time node as the timing view lists it.</summary>
public sealed record TimingNode(ObtNode Node, bool Nearest, ObtTool.NodeLevel Level, ObtTool.Powder Toward)
{
    public string Name => Node.Name;
    public double TimeMs => Node.Time;
    /// <summary>How far the load is from the node ("+1.25%"): GMP's number and format, in the language's number style.</summary>
    public string Deviation => (Node.Deviation * 100).ToString("+0.00;-0.00;+0.00", Loc.Culture) + "%";
}

/// <summary>Whether a node that asks for more powder can be reached without coming near the pressure limit.</summary>
public enum NodeReach
{
    /// <summary>Nothing stands in the way (or the node asks for no more powder, or there is no limit).</summary>
    Open,
    /// <summary>The load would be within 10 % of the limit there (or already is).</summary>
    NearLimit,
    /// <summary>The node lies at or past the limit: it cannot be reached under it with this load.</summary>
    PastLimit,
    /// <summary>Not known: the charges looked at end before the node and before the limit.</summary>
    Unknown,
}

/// <summary>A result against the barrel's optimal barrel times, worked out only by GMP's code: Christopher Long's
/// nodes for the barrel length (<see cref="Obt.Nodes"/>), compared with the engine's lead time from 10 % of peak
/// pressure to the muzzle, listed the way GMP's own node window lists them (<see cref="ObtTool.Listed"/>).
/// Half nodes are listed unless switched off, which is how GMP's barrel-time window opens.</summary>
public sealed record BarrelTiming(double LeadMs, IReadOnlyList<TimingNode> Nodes, TimingNode? Nearest, bool ShotStartTooHigh)
{
    public static readonly BarrelTiming None = new(0, [], null, false);

    public static BarrelTiming Of(Simulation sim, bool halfNodes = true)
    {
        if (!sim.HasNumbers) return None;
        var r = sim.Result;
        var (listed, nearest) = ObtTool.Listed(Obt.Nodes(sim.BarrelLengthM, r.BulletLeadTime10Pmax, halfNodes));
        var nodes = listed.Select(n => new TimingNode(n, ReferenceEquals(n, nearest), ObtTool.Level(n),
            nearest == null ? ObtTool.Powder.Same : ObtTool.Direction(n, nearest))).ToList();
        // GMP's ComputeOBT check: the lead time means nothing when the shot starts at or above 10 % of the peak
        return new(r.BulletLeadTime10Pmax, nodes, nodes.FirstOrDefault(n => n.Nearest), sim.ShotStartBar >= 0.1 * r.MaxPressure);
    }

    /// <summary>Where a node stands to the pressure limit, so the timing view never points at more powder when that
    /// would cross the limit or come near it. <paramref name="charges"/> is the load swept over the charge (the
    /// slider's own sweep); more powder shortens the barrel time, so a node whose time is at or under the barrel time
    /// at the limit lies past it. Without a sweep only the load's own level is known.</summary>
    public static NodeReach Reach(TimingNode node, Simulation sim, LadderSweep? charges)
    {
        if (node.Toward != ObtTool.Powder.More || !sim.HasNumbers || sim.MaxAllowedBar <= 0) return NodeReach.Open;
        if (sim.Level == PressureLevel.Over) return NodeReach.PastLimit;
        if (charges is { } sweep)
        {
            if (sweep.StartsAbove(1) || sweep.LeadTimeAt(1) is { } atLimit && node.TimeMs <= atLimit) return NodeReach.PastLimit;
            if (sim.Level == PressureLevel.Near || sweep.StartsAbove(0.9)) return NodeReach.NearLimit;
            if (sweep.LeadTimeAt(0.9) is { } near) return node.TimeMs <= near ? NodeReach.NearLimit : NodeReach.Open;
            // the sweep stays clear of the limit: open as far as it goes
            return sweep.Points.LastOrDefault(p => p.Valid) is { } last && node.TimeMs >= last.Sim.Result.BulletLeadTime10Pmax ? NodeReach.Open : NodeReach.Unknown;
        }
        return sim.Level == PressureLevel.Near ? NodeReach.NearLimit : NodeReach.Unknown;
    }
}
