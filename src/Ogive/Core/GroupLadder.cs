using System.Globalization;
using System.Text.RegularExpressions;
using Grt.Core;

namespace Ogive.Core;

/// <summary>One step of a ladder: a group shot with one charge (kg; 0 when not known).</summary>
public sealed record GroupStep(double ChargeKg, GroupShots Shots);

/// <summary>A step's point of impact, as read: its centre <see cref="Right"/> of and <see cref="Up"/> from the reference
/// (the step's point of aim, or the mean of the steps' centres), each ± the half width of its interval (null: too few
/// shots for one); its extreme spread and mean radius, and <see cref="Shift"/>, how far its centre sits above the
/// previous step's (null for the first, or next to a step without a charge).</summary>
public sealed record GroupLadderRow(double ChargeKg, string Group, int Shots, double Right, double Up, double? RightHalf, double? UpHalf,
    double Es, double MeanRadius, double? Shift);

/// <summary>The ladder as read: the rows by charge, the unit, whether the points of impact are measured from each step's
/// point of aim (else from the mean of the steps' centres), the pooled SDs across and up and their degrees of freedom.</summary>
public sealed record LadderRead(GroupUnit Unit, IReadOnlyList<GroupLadderRow> Rows, bool FromPoa, double? SdX, double? SdY, int Df,
    int LeftOut, double DistanceM);

/// <summary>The ladder target read. Each step's group centre (its point of impact) per charge, from
/// GMP's hits, with a t interval from the SD pooled over the steps (s_p/√n, t on N − G degrees of freedom). The numbers
/// only: nothing here marks a region or names a charge to load.</summary>
public static class GroupLadder
{
    public static LadderRead? Of(IReadOnlyList<GroupStep> steps, double level = ShotStats.Level)
    {
        var (used, unit, leftOut) = GroupStats.Usable(steps.Select(s => s.Shots).ToList());
        var chosen = steps.Where(s => used.Contains(s.Shots)).ToList();
        if (chosen.Count == 0) return null;
        bool fromPoa = chosen.All(s => s.Shots.Poa != null);
        var centres = chosen.Select(s =>
        {
            var h = s.Shots.In(unit);
            return (X: h.Average(p => p.X), Y: h.Average(p => p.Y), Hits: h);
        }).ToList();
        double refX = centres.Average(c => c.X), refY = centres.Average(c => c.Y);

        int n = 0;
        double ssx = 0, ssy = 0;
        foreach (var c in centres)
            foreach (var (x, y) in c.Hits)
            {
                ssx += (x - c.X) * (x - c.X);
                ssy += (y - c.Y) * (y - c.Y);
                n++;
            }
        int df = n - chosen.Count;
        double? sdx = df >= 1 ? Math.Sqrt(ssx / df) : null, sdy = df >= 1 ? Math.Sqrt(ssy / df) : null;
        double t = df >= 1 ? ShotStats.StudentTQuantile(1 - (1 - level) / 2, df) : 0;

        var rows = new List<(double Charge, int Order, GroupLadderRow Row)>();
        for (int i = 0; i < chosen.Count; i++)
        {
            var s = chosen[i];
            var c = centres[i];
            var (rx, ry) = fromPoa ? s.Shots.PoaIn(unit)!.Value : (refX, refY);
            int k = c.Hits.Count;
            double mr = c.Hits.Average(p => Math.Sqrt((p.X - c.X) * (p.X - c.X) + (p.Y - c.Y) * (p.Y - c.Y)));
            rows.Add((s.ChargeKg, i, new GroupLadderRow(s.ChargeKg, s.Shots.Group, k, c.X - rx, c.Y - ry,
                sdx * t / Math.Sqrt(k), sdy * t / Math.Sqrt(k), GroupStats.Extreme(c.Hits), mr, null)));
        }
        // by charge (a step without one after them, in its own order)
        var ordered = rows.OrderBy(r => r.Charge > 0 ? 0 : 1).ThenBy(r => r.Charge > 0 ? r.Charge : 0).ThenBy(r => r.Order)
            .Select(r => r.Row).ToList();
        for (int i = 1; i < ordered.Count; i++)
            if (ordered[i].ChargeKg > 0 && ordered[i - 1].ChargeKg > 0)
                ordered[i] = ordered[i] with { Shift = ordered[i].Up - ordered[i - 1].Up };
        double distance = unit == GroupUnit.Mm ? chosen[0].Shots.DistanceM : 0;
        return new LadderRead(unit, ordered, fromPoa, sdx, sdy, Math.Max(df, 0), leftOut, distance);
    }

    static readonly Regex Number = new(@"\d+(?:[.,]\d+)?", RegexOptions.CultureInvariant);

    /// <summary>The charge a group's name gives (kg): of the numbers in it, each read as grains and as grams, the one
    /// nearest the load's charge (by ratio; the user's unit first on a tie) that lies within half and one and a half times
    /// it; null when none does, or the load has no charge to compare with.</summary>
    public static double? ChargeFromName(string name, double loadChargeKg, bool grainsFirst)
    {
        if (!(loadChargeKg > 0) || !double.IsFinite(loadChargeKg) || string.IsNullOrEmpty(name) || name.Length > 200) return null;
        double? best = null;
        double bestOff = double.MaxValue;
        foreach (Match m in Number.Matches(name))
        {
            if (!double.TryParse(m.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !(v > 0)) continue;
            // Grains and grams to kg with GMP's own units, never a copy of the factor
            double gr = UnitCatalog.Grain.ToBase(v), g = UnitCatalog.Gram.ToBase(v);
            double[] tries = grainsFirst ? [gr, g] : [g, gr];
            foreach (double kg in tries)
            {
                if (!(kg >= loadChargeKg * 0.5 && kg <= loadChargeKg * 1.5)) continue;
                double off = Math.Abs(Math.Log(kg / loadChargeKg));
                if (off < bestOff - 1e-12) { best = kg; bestOff = off; }
            }
        }
        return best;
    }
}
