using Ext = Grt.Engine.Exterior;

namespace Ogive.Core;

/// <summary>One tested load to rank: its charge (kg), the groups shot with it (pooled, each about its own centre), the
/// chronograph velocities that count for it (m/s; empty when none) and whether its charge lies in a flat stretch the
/// chronograph read told apart (null: no such read).</summary>
public sealed record RankLoad(string Label, double ChargeKg, IReadOnlyList<GroupShots> Groups, IReadOnlyList<double> Velocities,
    bool? InFlatStretch);

/// <summary>Weights set by hand for the four figures; each is 0 or more, and at least one must be above 0.</summary>
public sealed record RankWeights(double MeanRadius, double Vertical, double VelocitySd, double Flat)
{
    public static readonly RankWeights Even = new(1, 1, 1, 1);
    public bool Usable => Ok(MeanRadius) && Ok(Vertical) && Ok(VelocitySd) && Ok(Flat) && MeanRadius + Vertical + VelocitySd + Flat > 0;
    static bool Ok(double w) => double.IsFinite(w) && w >= 0;
}

/// <summary>How a row sits against the first one.</summary>
public enum RankStanding
{
    /// <summary>The first row, and no other row's range overlaps its range.</summary>
    Steadiest,
    /// <summary>Its range overlaps the first row's (for the first row: some other row's overlaps it).</summary>
    CantTellApart,
    /// <summary>Its range lies wholly above the first row's.</summary>
    LessSteady,
    /// <summary>Weights set by hand: no range, so no row is told apart.</summary>
    NoRange,
}

/// <summary>One ranked load. Lengths are at the target distance (m); angles in rad; velocities in m/s.
/// <see cref="Score"/> is the distance-based score (m) with its range, or with weights set by hand the weighted score (0 to 1,
/// no range).</summary>
public sealed record RankRow(RankLoad Load, int Shots, int Groups, int VelocityShots, double MeanRadiusRad, double VerticalRad,
    Estimate MeanRadiusM, Estimate VerticalM, Estimate? VelocitySdMs, Estimate? FromVelocityM, Estimate Score, RankStanding Standing)
{
    public bool Few => Shots < ShotStats.FewShots;
    /// <summary>The width of the score's range (null without one).</summary>
    public double? Width => Score.Low is { } lo && Score.High is { } hi ? hi - lo : null;
}

/// <summary>The ranking as read: the rows (steadiest first), the target distance, whether the velocity figure is in it, whether
/// the flat-stretch figure is in it (weights only), whether the weights set by hand were used, the loads left out (no scale,
/// or no group with two shots or more) and the groups left out for having no charge.</summary>
public sealed record Ranking(IReadOnlyList<RankRow> Rows, double TargetM, bool VelocityUsed, bool FlatUsed, bool ByWeights,
    int LeftOut, int NoCharge)
{
    /// <summary>The first row when it is told apart from every other row; else null (no single row is named).</summary>
    public RankRow? Steadiest => Rows.Count > 1 && Rows[0].Standing == RankStanding.Steadiest ? Rows[0] : null;
}

/// <summary>Ranks the tested loads of a ladder by how steady they shot, from the user's own hits and chronograph velocities.
/// Statistics only: no charge is named as one to load.
/// <para>The distance-based score puts each figure as one length at the target distance D and adds them root-sum-square:
/// S = √(MR_D² + SDy_D² + V_D²). MR_D and SDy_D are the measured mean radius and the SD up and down, taken as angles from
/// the distance they were shot at and carried to D (angle × D). V_D = |dh/dv| × SDv is the vertical the velocity SD adds at
/// D, dh/dv the change of height per unit of muzzle velocity at D at a fixed bore angle, from the trajectory solver. The
/// vertical counts in both MR and SDy on purpose: the velocity's spread shows up and down. The range of S takes every part
/// at the low ends of its 90 % interval, then every part at the high ends (the mean radius with the interval of the pooled
/// σ, the SDs with their chi-square intervals). The velocity figure is used only when every load has two or more
/// velocities.</para>
/// <para>Rows whose ranges overlap the first row's cannot be told apart from it; the first row is named only when none
/// overlaps.</para>
/// <para>With weights set by hand, each figure (mean radius and vertical as angles, the velocity SD, and 0 in a flat stretch
/// or 1 outside one) is scaled 0 to 1 from the smallest to the largest across the loads (all 0 when they are equal) and the
/// score is Σ wᵢ·mᵢ / Σ wᵢ over the figures every load has. Such a score has no range.</para></summary>
public static class LoadRanking
{
    /// <summary>The most a target distance can be (m).</summary>
    public const double MaxTargetM = 5000;
    /// <summary>The velocity step either side of the muzzle velocity that dh/dv is taken over (m/s).</summary>
    public const double VelocityStep = 1.0;

    public static bool TargetOk(double m) => double.IsFinite(m) && m > 0 && m <= MaxTargetM;

    /// <summary>The steps of a ladder as loads: the groups with the same charge pooled. Steps without a charge are left out
    /// (and counted).</summary>
    public static (IReadOnlyList<(double ChargeKg, IReadOnlyList<GroupShots> Groups)> Loads, int NoCharge) Pool(IReadOnlyList<GroupStep> steps)
    {
        int none = steps.Count(s => !(s.ChargeKg > 0));
        var loads = steps.Where(s => s.ChargeKg > 0)
            .GroupBy(s => Math.Round(s.ChargeKg * 1e7))
            .Select(g => (g.First().ChargeKg, (IReadOnlyList<GroupShots>)g.Select(s => s.Shots).ToList()))
            .OrderBy(l => l.ChargeKg).ToList();
        return (loads, none);
    }

    /// <summary>Two charges are the same when they differ by less than a thousandth.</summary>
    public static bool SameCharge(double a, double b) => a > 0 && b > 0 && Math.Abs(a - b) <= 1e-3 * Math.Max(a, b);

    /// <summary>The change of height at <paramref name="targetM"/> per unit of muzzle velocity (m per m/s; its size), for the
    /// shot flown at <paramref name="velocity"/>: the bore angle is the one that zeroes that velocity, and the velocity is
    /// stepped either side of it at that angle. Null when the solver finds no solution or the bullet does not reach the
    /// distance.</summary>
    public static double? DropPerVelocity(DownrangeShot shot, double targetM, double velocity)
    {
        if (!TargetOk(targetM) || !(velocity > 2 * VelocityStep)) return null;
        var at = shot with { MuzzleVelocity = velocity };
        var result = Downrange.Solve(at, [targetM]);
        if (result == null) return null;
        try
        {
            var integ = Downrange.Integrator(at);
            double theta = result.Solution.ZeroAngleRad;
            var up = Downrange.Fly(integ, velocity + VelocityStep, theta, [targetM]);
            var down = Downrange.Fly(integ, velocity - VelocityStep, theta, [targetM]);
            if (up.Count != 1 || down.Count != 1) return null;
            double k = Math.Abs(up[0].Y - down[0].Y) / (2 * VelocityStep);
            return double.IsFinite(k) ? k : null;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; }
    }

    static double Sd(IReadOnlyList<double> v)
    {
        double m = v.Average();
        return Math.Sqrt(v.Sum(x => (x - m) * (x - m)) / (v.Count - 1));
    }

    /// <summary>The ranking of <paramref name="loads"/> at <paramref name="targetM"/>. <paramref name="dropPerVelocity"/> gives
    /// dh/dv at the target for a load's mean velocity (null: not known, and the velocity figure is left out for all).
    /// <paramref name="weights"/>: the weights set by hand (null: the distance-based score). Null with fewer than two loads
    /// that can be ranked, or a target distance out of range.</summary>
    public static Ranking? Of(IReadOnlyList<RankLoad> loads, double targetM, Func<double, double?>? dropPerVelocity,
        RankWeights? weights = null, int noCharge = 0, double level = ShotStats.Level)
    {
        if (!TargetOk(targetM)) return null;
        if (weights is { Usable: false }) return null;
        int leftOut = 0;
        var parts = new List<(RankLoad Load, GroupSpread Spread, double PerUnit)>();
        foreach (var l in loads)
        {
            var spread = GroupStats.Of(l.Groups, level);
            // an angle per unit of the spread: mm at a known distance, or MIL (mm per m); pixels can't be carried
            double perUnit = spread?.Unit switch
            {
                GroupUnit.Mm when spread.DistanceM > 0 => 1 / (1000 * spread.DistanceM),
                GroupUnit.Mil => 1.0 / 1000,
                _ => 0,
            };
            if (spread == null || perUnit == 0 || spread.Df < 1) { leftOut++; continue; }
            parts.Add((l, spread, perUnit));
        }
        if (parts.Count < 2) return null;

        // the velocity figure: every load has two velocities or more (and, for the score, a dh/dv)
        bool velocities = parts.All(p => p.Load.Velocities.Count >= 2);
        var k = new double?[parts.Count];
        if (velocities && weights == null)
        {
            for (int i = 0; i < parts.Count; i++)
                k[i] = dropPerVelocity?.Invoke(parts[i].Load.Velocities.Average());
            velocities = k.All(x => x is { } v && double.IsFinite(v));
        }

        var rows = new List<RankRow>();
        for (int i = 0; i < parts.Count; i++)
        {
            var (l, s, f) = parts[i];
            double mrRad = s.MeanRadius * f, sdyRad = s.SdY.Value * f;
            double ratioLo = s.Sigma.Value > 0 && s.Sigma.Low is { } sl ? sl / s.Sigma.Value : 1;
            double ratioHi = s.Sigma.Value > 0 && s.Sigma.High is { } sh ? sh / s.Sigma.Value : 1;
            var mr = new Estimate(mrRad * targetM, mrRad * targetM * ratioLo, mrRad * targetM * ratioHi);
            var sdy = s.SdY.Times(f * targetM);
            Estimate? sdv = null, fromV = null;
            if (velocities)
            {
                double sd = Sd(l.Velocities);
                var (lo, hi) = ShotStats.SdInterval(sd, l.Velocities.Count, level);
                sdv = new Estimate(sd, lo, hi);
                if (k[i] is { } kk) fromV = sdv.Value.Times(kk);
            }
            Estimate score;
            if (weights == null)
            {
                double Rss(Func<Estimate, double?> end) =>
                    Math.Sqrt(Sq(end(mr)) + Sq(end(sdy)) + (fromV is { } fv ? Sq(end(fv)) : 0));
                score = new Estimate(Rss(e => e.Value), Rss(e => e.Low ?? e.Value), Rss(e => e.High ?? e.Value));
            }
            else score = new Estimate(0, null, null);
            rows.Add(new RankRow(l, s.Shots, s.Groups, l.Velocities.Count, mrRad, sdyRad, mr, sdy, sdv, fromV, score, RankStanding.NoRange));
        }

        bool flat = false;
        if (weights != null)
        {
            flat = rows.All(r => r.Load.InFlatStretch.HasValue);
            var figures = new List<(double W, double[] M)>
            {
                (weights.MeanRadius, rows.Select(r => r.MeanRadiusRad).ToArray()),
                (weights.Vertical, rows.Select(r => r.VerticalRad).ToArray()),
            };
            if (velocities) figures.Add((weights.VelocitySd, rows.Select(r => r.VelocitySdMs!.Value.Value).ToArray()));
            if (flat) figures.Add((weights.Flat, rows.Select(r => r.Load.InFlatStretch == true ? 0.0 : 1.0).ToArray()));
            double total = figures.Sum(x => x.W);
            if (!(total > 0)) return null;
            var scaled = figures.Select(x => (x.W, M: Scale(x.M))).ToList();
            for (int i = 0; i < rows.Count; i++)
            {
                double sum = scaled.Sum(x => x.W * x.M[i]);
                rows[i] = rows[i] with { Score = new Estimate(sum / total, null, null) };
            }
        }

        rows = rows.OrderBy(r => r.Score.Value).ThenBy(r => r.Load.ChargeKg).ThenBy(r => r.Load.Label, StringComparer.Ordinal).ToList();
        if (weights == null) rows = Standings(rows);
        return new Ranking(rows, targetM, velocities, flat, weights != null, leftOut, noCharge);
    }

    static double Sq(double? v) => v is { } x ? x * x : 0;

    /// <summary>Each figure scaled 0 to 1 from its smallest to its largest (all 0 when they are equal).</summary>
    static double[] Scale(double[] m)
    {
        double lo = m.Min(), hi = m.Max();
        return hi > lo ? m.Select(x => (x - lo) / (hi - lo)).ToArray() : m.Select(_ => 0.0).ToArray();
    }

    static bool Overlap(Estimate a, Estimate b) =>
        a.Low is not { } al || a.High is not { } ah || b.Low is not { } bl || b.High is not { } bh || (al <= bh && bl <= ah);

    /// <summary>The standing of each row against the first: overlapping ranges can't be told apart.</summary>
    static List<RankRow> Standings(List<RankRow> rows)
    {
        var top = rows[0];
        var list = new List<RankRow>(rows.Count);
        bool anyOverlap = false;
        for (int i = 1; i < rows.Count; i++)
        {
            bool o = Overlap(top.Score, rows[i].Score);
            anyOverlap |= o;
            list.Add(rows[i] with { Standing = o ? RankStanding.CantTellApart : RankStanding.LessSteady });
        }
        list.Insert(0, top with { Standing = anyOverlap ? RankStanding.CantTellApart : RankStanding.Steadiest });
        return list;
    }
}
