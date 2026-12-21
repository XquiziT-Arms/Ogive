using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>A barrel-time node a ladder passes through: where along the ladder (the input's base unit, interpolated
/// between the two steps around it) the lead time from 10 % of peak pressure equals the node's time, GMP's node as
/// <see cref="Obt.Nodes"/> gives it, the node's time there (ms) and GMP's level for it.</summary>
public sealed record LadderNode(ObtNode Node, double Value, double TimeMs, ObtTool.NodeLevel Level)
{
    public string Name => Node.Name;
}

/// <summary>The barrel-time nodes along a ladder, worked out only from GMP's numbers: each step's lead time
/// (<c>Result.BulletLeadTime10Pmax</c>) against Christopher Long's node times for that step's barrel
/// (<see cref="Obt.Nodes"/>, the formula GMP's barrel-time window uses), from node 1 up as that window lists them
/// (<see cref="ObtTool.FirstListedNode"/>), with half nodes when the user's barrel-time choice lists them (GMP's
/// barrel-time window passes its own half-nodes choice to <see cref="Obt.Nodes"/> alone, never to the engine). Between two
/// neighbouring steps that ran, a node is marked where (lead time − node time) changes sign, at the point linear
/// interpolation gives; GMP's own search for a node's charge (<see cref="ObtTool.AdjustCharge"/>) finds the same
/// charge to its 0.01 grain grid (the parity test holds the two together). A step whose shot starts at or above
/// 10 % of its peak pressure is stepped over, since GMP says its lead time means nothing.</summary>
public static class LadderNodes
{
    public static IReadOnlyList<LadderNode> Of(LadderSweep sweep, bool halfNodes = true)
    {
        var marks = new List<LadderNode>();
        var ran = sweep.Points.Where(Timed).ToList();
        for (int i = 1; i < ran.Count; i++)
        {
            var (a, b) = (ran[i - 1], ran[i]);
            double la = a.Sim.Result.BulletLeadTime10Pmax, lb = b.Sim.Result.BulletLeadTime10Pmax;
            var na = Obt.Nodes(a.Sim.BarrelLengthM, la, halfNodes);
            var nb = Obt.Nodes(b.Sim.BarrelLengthM, lb, halfNodes);
            for (int k = 0; k < na.Count && k < nb.Count; k++)
            {
                if (na[k].Number < ObtTool.FirstListedNode) continue;
                double da = la - na[k].Time, db = lb - nb[k].Time;
                double part;
                if (da == 0 && i == 1) part = 0;          // on the first step itself
                else if (db == 0) part = 1;               // on a step: marked once, from the pair it ends
                else if (da * db < 0) part = da / (da - db);
                else continue;
                double value = a.Value + (b.Value - a.Value) * part;
                double time = na[k].Time + (nb[k].Time - na[k].Time) * part;
                marks.Add(new(na[k], value, time, ObtTool.Level(na[k])));
            }
        }
        return marks.OrderBy(m => m.Value).ToList();
    }

    /// <summary>A step whose lead time GMP gives a meaning: it ran, its lead time and barrel are above 0, and its
    /// shot starts under 10 % of its peak pressure (GMP's ComputeOBT check).</summary>
    static bool Timed(LadderPoint p) =>
        p.Valid && p.Sim.Result.BulletLeadTime10Pmax > 0 && p.Sim.BarrelLengthM > 0 && p.Sim.ShotStartBar < 0.1 * p.Sim.Result.MaxPressure;
}
