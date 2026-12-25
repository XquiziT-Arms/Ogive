using Grt.Core;

namespace Ogive.Core;

/// <summary>A point of the bullet drawing: X along the axis from the base, Y out from the axis, in the unit of the sizes.</summary>
public readonly record struct BulletPoint(double X, double Y);

/// <summary>A length marked along the bullet (from X to X) with its words; <see cref="Row"/> 0 is next to the bullet,
/// higher rows further below it.</summary>
public sealed record BulletDim(string Label, double From, double To, int Row);

/// <summary>What the bullet drawing shows: the outline (base to tip along the top, back along the bottom), the bearing
/// surface (from, to), the comparator datum where the base to ogive ends (null when not measured), the length marks, and
/// whether a part of the shape had to be estimated. All in the unit of the sizes.</summary>
public sealed record BulletOutline(IReadOnlyList<BulletPoint> Body, double BearingFrom, double BearingTo, double? DatumX, double DatumY,
    IReadOnlyList<BulletDim> Dims, double Length, double Diameter, bool Estimated)
{
    public int Rows => Dims.Count == 0 ? 0 : Dims.Max(d => d.Row) + 1;
    /// <summary>The words by the diameter, drawn at the base ("" for none).</summary>
    public string DiameterLabel { get; init; } = "";
}

/// <summary>The words of the drawing's marks (the view model formats them in the shown unit).</summary>
public sealed record BulletLabels(string Length = "", string Bto = "", string Bearing = "", string Diameter = "");

/// <summary>The bullet drawn to scale from its sizes: the load's diameter and tail (GMP's tail card,
/// <c>TailAssist.CardFor</c>), and the lengths the user measured (overall, base to ogive, bearing surface), else the load's
/// own length. The tail and the bearing surface are drawn as they are; the nose is a tangent ogive to the length, a picture
/// of the length rather than of the real curve. A bearing surface not measured is estimated (and said to be).</summary>
public static class BulletShape
{
    public static BulletOutline? Build(double diameter, double length, int tailType, double tailL, double tailA, double tailB,
        double? bearing, double? bto, BulletLabels? labels = null)
    {
        static bool Ok(double v) => double.IsFinite(v) && v > 0 && v < 1e6;
        if (!Ok(diameter) || !Ok(length) || length < diameter * 0.5) return null;
        labels ??= new();
        double r = diameter / 2;
        var card = TailAssist.CardFor(tailType, tailA, tailB);
        // a boattail is drawn when its sizes make one: a taper shorter than the bullet, the base narrower than where it starts
        // (the base is the smaller of the card's two diameters, as GMP's seated-volume sum takes it)
        double baseD = Math.Min(tailA, tailB);
        bool boat = card == TailCard.Boattail && Ok(tailL) && tailL < length * 0.5 && Ok(baseD) && baseD < diameter;
        double tail = boat ? tailL : 0, baseR = boat ? baseD / 2 : r;
        double room = length - tail;
        bool estimated = false;
        double bear;
        if (bearing is { } b && Ok(b) && b < room * 0.95) bear = b;
        else
        {
            estimated = true;
            bear = bto is { } o && Ok(o) && o - tail > 0.2 * room ? Math.Min(o - tail - 0.1 * diameter, room * 0.9) : 0.4 * room;
            bear = Math.Max(bear, 0.1 * room);
        }
        double x1 = tail + bear, ogive = length - x1;
        double tip = 0.06 * r;   // a small meplat
        double rho = (r * r + ogive * ogive) / (2 * r);   // the tangent ogive's radius
        // x from where the ogive starts: the full radius there (tangent to the bearing surface), falling to the tip
        double Ogive(double x) => Math.Max(tip, Math.Sqrt(Math.Max(0, rho * rho - x * x)) - (rho - r));

        var top = new List<BulletPoint> { new(0, baseR) };
        if (boat) top.Add(new(tail, r));
        top.Add(new(x1, r));
        const int n = 32;
        for (int i = 1; i <= n; i++)
        {
            double x = ogive * i / n;
            top.Add(new(x1 + x, Ogive(x)));
        }
        var body = new List<BulletPoint>(top.Count * 2 + 2) { new(0, 0) };
        body.AddRange(top);
        body.Add(new(length, 0));
        for (int i = top.Count - 1; i >= 0; i--) body.Add(new(top[i].X, -top[i].Y));

        double? datum = bto is { } d && Ok(d) && d < length ? d : null;
        double datumY = datum is { } dx ? dx <= x1 ? r : Ogive(dx - x1) : 0;
        var dims = new List<BulletDim>();
        int row = 0;
        if (labels.Bearing.Length > 0) dims.Add(new(labels.Bearing, tail, x1, row++));
        if (datum is { } dd && labels.Bto.Length > 0) dims.Add(new(labels.Bto, 0, dd, row++));
        if (labels.Length.Length > 0) dims.Add(new(labels.Length, 0, length, row));
        return new(body, tail, x1, datum, datumY, dims, length, diameter, estimated) { DiameterLabel = labels.Diameter };
    }

    /// <summary>The bullet as McDrag sees it, all sizes in one unit: a boattail of <paramref name="tail"/> to
    /// the base diameter, the body, and a nose of <paramref name="nose"/> to a meplat of <paramref name="meplat"/>, its
    /// curve the head shape <paramref name="rtr"/> (1 tangent ogive, 0 cone, between them a secant ogive). Marks: the
    /// nose, the boattail and the length, when their words are given. Null when the sizes make no bullet.</summary>
    public static BulletOutline? Drag(double diameter, double length, double tail, double baseD, double nose, double meplat, double rtr,
        string lengthLabel = "", string noseLabel = "", string tailLabel = "", string diameterLabel = "")
    {
        static bool Ok(double v) => double.IsFinite(v) && v > 0 && v < 1e6;
        if (!Ok(diameter) || !Ok(length) || !Ok(nose) || nose >= length || !double.IsFinite(rtr) || rtr < 0 || rtr > 1) return null;
        if (!double.IsFinite(meplat) || meplat < 0 || meplat >= diameter) return null;
        bool boat = Ok(tail) && Ok(baseD) && baseD < diameter && tail < length - nose;
        double t = boat ? tail : 0, r = diameter / 2, baseR = boat ? baseD / 2 : r;
        double x1 = length - nose;
        var (_, pointed) = McDrag.Ogive(nose / diameter, meplat / diameter, rtr);
        var top = new List<BulletPoint> { new(0, baseR) };
        if (boat) top.Add(new(t, r));
        top.Add(new(x1, r));
        const int n = 40;
        for (int i = 1; i <= n; i++)
        {
            double x = nose * i / n;
            top.Add(new(x1 + x, Math.Max(meplat / 2, McDrag.OgiveRadiusAt(x / diameter, pointed, rtr) * diameter)));
        }
        if (meplat > 0) top.Add(new(length, meplat / 2));
        var body = new List<BulletPoint>(top.Count * 2 + 2) { new(0, 0) };
        body.AddRange(top);
        if (meplat <= 0) body.Add(new(length, 0));
        for (int i = top.Count - 1; i >= 0; i--) body.Add(new(top[i].X, -top[i].Y));
        var dims = new List<BulletDim>();
        if (noseLabel.Length > 0) dims.Add(new(noseLabel, x1, length, 0));
        if (boat && tailLabel.Length > 0) dims.Add(new(tailLabel, 0, t, 0));
        if (lengthLabel.Length > 0) dims.Add(new(lengthLabel, 0, length, 1));
        return new(body, t, x1, null, 0, dims, length, diameter, false) { DiameterLabel = diameterLabel };
    }
}
