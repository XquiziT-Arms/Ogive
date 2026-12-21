using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>One input that differs between two states of a load, and what changing it alone does to the earlier
/// one: the differences in muzzle velocity (m/s) and peak pressure (bar). <see cref="HasNumbers"/> is false when GMP
/// gives no result with this change alone: the share is then 0 and left out of every sum.</summary>
public sealed record ChangeShare(FieldDef Field, double From, double To, double VelocityMs, double PressureBar, bool HasNumbers = true);

/// <summary>Why two states of a load differ: each changed input's own share, the part GMP's re-fit of the burn rate
/// makes (BNP1 mode, a powder with no BNP1 entry: S1; 0 otherwise), and what is left over when the shares are
/// added up (inputs work together, so the sum is close to the whole but rarely equal to it).</summary>
public sealed record Explanation(IReadOnlyList<ChangeShare> Shares, double TotalVelocityMs, double TotalPressureBar,
    double RefitVelocityMs = 0, double RefitPressureBar = 0)
{
    public double RestVelocityMs => TotalVelocityMs - RefitVelocityMs - Shares.Where(s => s.HasNumbers).Sum(s => s.VelocityMs);
    public double RestPressureBar => TotalPressureBar - RefitPressureBar - Shares.Where(s => s.HasNumbers).Sum(s => s.PressureBar);
}

/// <summary>"What changed": the inputs that differ between a pinned variant and the load now, each run alone on the
/// pinned load through the same engine call as everything else (<see cref="Simulation.Run"/>). It describes how the
/// simulation answers; it proposes nothing.</summary>
public static class Explain
{
    /// <summary>The inputs whose number follows from another (GMP's links): they are tried after the one they
    /// follow, so a seating depth that moved because the bullet got longer is not counted twice.</summary>
    static IEnumerable<FieldDef> Ordered()
    {
        FieldDef[] first = [Fields.BulletLength, Fields.CaseLength, Fields.SeatingDepth, Fields.Oal];
        return first.Concat(Fields.All.Where(f => !first.Contains(f)));
    }

    static bool Same(double a, double b) => Math.Abs(a - b) <= 1e-9 * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b)));

    /// <summary>The inputs that differ, in the order they are tried. An input that only followed another is left out.</summary>
    public static IReadOnlyList<(FieldDef Field, double From, double To, XDocument Alone)> Changes(XDocument then, XDocument now)
    {
        var a = new LoadDocument(new XDocument(then));
        var b = new LoadDocument(new XDocument(now));
        var list = new List<(FieldDef, double, double, XDocument)>();
        var covered = new HashSet<FieldDef>();
        foreach (var f in Ordered())
        {
            double from = LoadEdit.GetBase(a, f), to = LoadEdit.GetBase(b, f);
            if (Same(from, to) || covered.Contains(f)) continue;
            var alone = new LoadDocument(new XDocument(then));
            LoadEdit.CopyFrom(alone, b, f);   // the later load's own number, not one bit off it (I4)
            foreach (var g in Fields.All)
                if (g != f && !Same(LoadEdit.GetBase(a, g), LoadEdit.GetBase(b, g)) && Same(LoadEdit.GetBase(alone, g), LoadEdit.GetBase(b, g)))
                    covered.Add(g);
            list.Add((f, from, to, alone.Snapshot()));
        }
        return list;
    }

    /// <summary>Runs each changed input alone on the earlier load. <paramref name="then"/> and <paramref name="now"/>
    /// are the two results already on screen, so the totals agree with them. Sorted by the size of the velocity share;
    /// an input GMP gives no result for alone keeps its place at the end, with no numbers.
    /// In BNP1 mode the shares run with the earlier load's burn rate (<see cref="LadderSweep.Pinned"/>). For a powder
    /// with no BNP1 entry GMP's store seeds the burn rate at each load (charge included), so the later load on screen
    /// has a burn rate of its own: the later load is also run on the pinned burn rate, and the difference between the
    /// screen and that run is the re-fit's own part, so "acting together" holds only what the inputs make
    /// together. With a powder that has its entry the two runs are the same and the re-fit is 0.</summary>
    public static Explanation Of(XDocument thenLoad, Simulation then, XDocument nowLoad, Simulation now, Settings settings,
        CancellationToken ct = default)
    {
        double dv = now.Result.MuzzleVelocity - then.Result.MuzzleVelocity, dp = now.Result.MaxPressure - then.Result.MaxPressure;
        if (!then.HasNumbers || !now.HasNumbers) return new([], 0, 0);
        // in BNP1 mode every single change runs with the pinned load's own burn rate, as the ladders do
        var with = LadderSweep.Pinned(thenLoad, settings);
        var shares = new List<ChangeShare>();
        foreach (var (field, from, to, alone) in Changes(thenLoad, nowLoad))
        {
            ct.ThrowIfCancellationRequested();
            var sim = Simulation.Run(alone, with);
            shares.Add(sim.HasNumbers
                ? new(field, from, to, sim.Result.MuzzleVelocity - then.Result.MuzzleVelocity, sim.Result.MaxPressure - then.Result.MaxPressure)
                : new(field, from, to, 0, 0, HasNumbers: false));
        }
        double rv = 0, rp = 0;
        if (settings.Model == InteriorModel.Bnp1)
        {
            ct.ThrowIfCancellationRequested();
            var pinned = Simulation.Run(nowLoad, with);
            if (pinned.HasNumbers)
            {
                rv = now.Result.MuzzleVelocity - pinned.Result.MuzzleVelocity;
                rp = now.Result.MaxPressure - pinned.Result.MaxPressure;
            }
        }
        return new(shares.OrderByDescending(s => s.HasNumbers).ThenByDescending(s => Math.Abs(s.VelocityMs))
            .ThenByDescending(s => Math.Abs(s.PressureBar)).ToList(), dv, dp, rv, rp);
    }
}
