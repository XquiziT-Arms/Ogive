using Grt.Core;

namespace Ogive.Core;

/// <summary>A change between can on and can off, measured: the difference of the two means (on
/// minus off), its standard error, Welch's degrees of freedom and the <see cref="ShotStats.Level"/> interval. No number
/// under 2 shots on either side; <see cref="Few"/> under <see cref="ShotStats.FewShots"/> on either side.</summary>
public sealed record Shift(int NOn, int NOff, double? Diff, double? Se, double? Low, double? High, double? Df)
{
    public bool HasNumber => Diff != null;
    public bool Few => NOn < ShotStats.FewShots || NOff < ShotStats.FewShots;
    /// <summary>The interval leaves out zero: the measured change is not only scatter, at this level.</summary>
    public bool ClearOfZero => Low is { } lo && High is { } hi && (lo > 0 || hi < 0);
    public static readonly Shift None = new(0, 0, null, null, null, null, null);
}

/// <summary>The mean of one set of values (first-round shifts), with its standard error and the <see cref="ShotStats.Level"/>
/// t interval. No interval under 2 values; <see cref="Few"/> under <see cref="ShotStats.FewShots"/>.</summary>
public sealed record MeanShift(int N, double? Mean, double? Se, double? Low, double? High)
{
    public bool Few => N < ShotStats.FewShots;
    public static readonly MeanShift None = new(0, null, null, null, null);
}

/// <summary>A measured string of the open load: its name (as <see cref="MeasuredSpread.Strings"/> gives it), the velocities
/// that count (m/s, in shot order) and the rounds fired (every shot, excluded ones too: each went through the can).</summary>
public sealed record CanString(MeasuredString S, IReadOnlyList<double> Velocities, int Fired);

/// <summary>A shot group of the open load: its sheet's title, which sheet of that title, its place, its name, and its
/// hits in MIL right of and above its point of aim (the picture's centre when it has none). <see cref="Scaled"/> is false
/// when the sheet has no scale or no distance: the hits are then not in MIL and the group is left out.</summary>
public sealed record CanGroup(string Sheet, int TitleIndex, int Group, string Name, IReadOnlyList<(double Right, double Up)> HitsMil, bool Scaled, bool FromPoa);

/// <summary>The velocity change at one charge mass.</summary>
public sealed record VelocityShift(double MassKg, Shift Shift);

/// <summary>The point-of-impact change, up and right (MIL), and the groups left out for want of a scale.</summary>
public sealed record PoiShift(Shift Up, Shift Right, int Unscaled);

public static class SuppressorStats
{
    /// <summary>Welch's two-sample comparison of <paramref name="on"/> against <paramref name="off"/>: d = x̄on − x̄off,
    /// SE = √(s²on/non + s²off/noff), df = SE⁴ / ((s²on/non)²/(non−1) + (s²off/noff)²/(noff−1)), interval d ± t(1−α/2; df)·SE.
    /// Both sets alike (SE 0): the interval is d itself, df non + noff − 2.</summary>
    public static Shift Welch(IReadOnlyList<double> on, IReadOnlyList<double> off, double level = ShotStats.Level)
    {
        var a = on.Where(double.IsFinite).ToList();
        var b = off.Where(double.IsFinite).ToList();
        int n1 = a.Count, n2 = b.Count;
        if (n1 < 2 || n2 < 2) return new(n1, n2, null, null, null, null, null);
        double m1 = a.Average(), m2 = b.Average();
        double s1 = a.Sum(x => (x - m1) * (x - m1)) / (n1 - 1), s2 = b.Sum(x => (x - m2) * (x - m2)) / (n2 - 1);
        double v1 = s1 / n1, v2 = s2 / n2, se = Math.Sqrt(v1 + v2), d = m1 - m2;
        if (!double.IsFinite(se) || !double.IsFinite(d)) return new(n1, n2, null, null, null, null, null);
        double df = se > 0 ? (v1 + v2) * (v1 + v2) / (v1 * v1 / (n1 - 1) + v2 * v2 / (n2 - 1)) : n1 + n2 - 2;
        if (!(df > 0) || !double.IsFinite(df)) df = n1 + n2 - 2;
        double half = se > 0 ? ShotStats.StudentTQuantile(1 - (1 - level) / 2, df) * se : 0;
        return new(n1, n2, d, se, d - half, d + half, df);
    }

    /// <summary>The mean of <paramref name="values"/> with SE = s/√n and the interval x̄ ± t(1−α/2; n−1)·SE (none under 2).</summary>
    public static MeanShift Mean(IReadOnlyList<double> values, double level = ShotStats.Level)
    {
        var v = values.Where(double.IsFinite).ToList();
        int n = v.Count;
        if (n == 0) return MeanShift.None;
        double m = v.Average();
        if (n < 2) return new(n, m, null, null, null);
        double s = Math.Sqrt(v.Sum(x => (x - m) * (x - m)) / (n - 1)), se = s / Math.Sqrt(n);
        double half = se > 0 ? ShotStats.StudentTQuantile(1 - (1 - level) / 2, n - 1) * se : 0;
        return new(n, m, se, m - half, m + half);
    }

    /// <summary>The first shot against the rest: the first value minus the mean of the others. Needs 3 values or more (so
    /// "the rest" is more than one shot); null otherwise.</summary>
    public static double? FirstShot(IReadOnlyList<double> values) =>
        values.Count >= 3 && values.All(double.IsFinite) ? values[0] - values.Skip(1).Average() : null;

    /// <summary>The open load's measured strings, with each one's counted velocities and rounds fired.</summary>
    public static IReadOnlyList<CanString> Strings(LoadDocument doc)
    {
        var sheets = Measurements.Sheets(doc);
        var list = new List<CanString>();
        foreach (var s in MeasuredSpread.Strings(doc))
        {
            var sheet = sheets.FirstOrDefault(x => x.Position == s.SheetPosition);
            if (sheet == null || s.Charge < 0 || s.Charge >= sheet.Charges.Count) continue;
            var c = sheet.Charges[s.Charge];
            list.Add(new(s, ShotStats.Velocities(c), c.Shots.Count));
        }
        return list;
    }

    /// <summary>The open load's shot groups, each with its hits in MIL from its point of aim (GMP's sheet scale and
    /// distance; <see cref="ShotGroupUnits.Mil"/>).</summary>
    public static IReadOnlyList<CanGroup> Groups(LoadDocument doc)
    {
        var list = new List<CanGroup>();
        var titles = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var s in ShotGroups.Sheets(doc))
        {
            int titleIndex = titles.GetValueOrDefault(s.Title);
            titles[s.Title] = titleIndex + 1;
            var sheet = s.Sheet;
            for (int i = 0; i < sheet.Groups.Count; i++)
            {
                var g = sheet.Groups[i];
                double dist = sheet.ShootDistanceM;
                bool scaled = sheet.Picture is { Width: > 0, Height: > 0 } && sheet.MmPerPixelOf(g) > 0 && double.IsFinite(sheet.MmPerPixelOf(g))
                    && double.IsFinite(dist) && dist > 0;
                var hits = new List<(double, double)>();
                bool fromPoa = g.Poa != null;
                if (scaled)
                {
                    var (ar, au) = g.Poa is { } poa ? ShotGroups.ToMm(sheet, g, poa) : (0.0, 0.0);
                    foreach (var p in g.Hits)
                    {
                        var (r, u) = ShotGroups.ToMm(sheet, g, p);
                        hits.Add((ShotGroupUnits.Mil(r - ar, dist), ShotGroupUnits.Mil(u - au, dist)));
                    }
                }
                list.Add(new(s.Title, titleIndex, i, g.Name, hits, scaled, fromPoa));
            }
        }
        return list;
    }

    /// <summary>The velocity change for <paramref name="can"/>: at each charge mass, every velocity of the strings tagged
    /// with it against every velocity of the strings tagged <c>off</c>, pooled across sheets and days (Welch). A mass
    /// with no string on one side has no row; strings without a charge mass are left out and counted.</summary>
    public static (IReadOnlyList<VelocityShift> Rows, int NoMass) Velocity(IEnumerable<(CanString S, string Tag)> tagged, string can, string off = "off")
    {
        var on = new List<(double Mass, IReadOnlyList<double> V)>();
        var offs = new List<(double Mass, IReadOnlyList<double> V)>();
        int noMass = 0;
        foreach (var (s, tag) in tagged)
        {
            if (tag != can && tag != off) continue;
            if (!(s.S.MassKg > 0)) { noMass++; continue; }
            (tag == can ? on : offs).Add((s.S.MassKg, s.Velocities));
        }
        // masses within MeasuredSpread.SameMassKg are one charge
        var masses = new List<double>();
        foreach (double m in on.Concat(offs).Select(x => x.Mass).OrderBy(x => x))
            if (masses.Count == 0 || m - masses[^1] > MeasuredSpread.SameMassKg) masses.Add(m);
        var rows = new List<VelocityShift>();
        foreach (double m in masses)
        {
            bool Near(double x) => Math.Abs(x - m) <= MeasuredSpread.SameMassKg;
            var a = on.Where(x => Near(x.Mass)).SelectMany(x => x.V).ToList();
            var b = offs.Where(x => Near(x.Mass)).SelectMany(x => x.V).ToList();
            if (a.Count == 0 || b.Count == 0) continue;
            rows.Add(new(m, Welch(a, b)));
        }
        return (rows, noMass);
    }

    /// <summary>The point-of-impact change for <paramref name="can"/>: every hit of the groups tagged with it against every
    /// hit of the groups tagged <c>off</c>, each hit from its own group's point of aim in MIL (so groups at different
    /// distances pool), up and right apart (Welch). The plain mean of the hits, not GMP's weighted group centre.</summary>
    public static PoiShift Poi(IEnumerable<(CanGroup G, string Tag)> tagged, string can, string off = "off")
    {
        var on = new List<(double Right, double Up)>();
        var offs = new List<(double Right, double Up)>();
        int unscaled = 0;
        foreach (var (g, tag) in tagged)
        {
            if (tag != can && tag != off) continue;
            if (!g.Scaled) { unscaled++; continue; }
            (tag == can ? on : offs).AddRange(g.HitsMil);
        }
        return new(Welch(on.Select(h => h.Up).ToList(), offs.Select(h => h.Up).ToList()),
            Welch(on.Select(h => h.Right).ToList(), offs.Select(h => h.Right).ToList()), unscaled);
    }

    /// <summary>A group's first hit against the rest, in MIL (right, up): the first hit minus the mean of the others. Needs
    /// 3 hits or more; null otherwise.</summary>
    public static (double Right, double Up)? FirstHit(CanGroup g) =>
        g.Scaled && FirstShot(g.HitsMil.Select(h => h.Right).ToList()) is { } r && FirstShot(g.HitsMil.Select(h => h.Up).ToList()) is { } u ? (r, u) : null;
}
