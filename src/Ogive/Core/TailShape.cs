using Grt.Core;

namespace Ogive.Core;

/// <summary>A point of the tail drawing: X across the bullet from its axis, Y up from the base, both in the unit the
/// sizes are given in.</summary>
public readonly record struct TailPoint(double X, double Y);

/// <summary>A dimension line of the drawing (A, B or L) with the letter that names it.</summary>
public sealed record TailMark(string Letter, TailPoint From, TailPoint To);

/// <summary>What the tail sheet draws: the bullet's rear with its outline, the cavity of a hollow base (if any) and the
/// dimension lines. All numbers in the one unit of the inputs; <see cref="Width"/> and <see cref="Height"/> are the
/// extent of everything drawn (marks included) so a view can scale it to fit.</summary>
public sealed record TailDrawing(IReadOnlyList<TailPoint> Body, IReadOnlyList<TailPoint>? Cavity, IReadOnlyList<TailMark> Marks,
    double MinX, double MaxX, double MinY, double MaxY)
{
    public double Width => MaxX - MinX;
    public double Height => MaxY - MinY;
}

/// <summary>The inputs of the tail sheet as the drawing takes them (null = empty or not a number).</summary>
public sealed record TailPicture(TailCard Card, double? D, double? L, double? A, double? B)
{
    public TailDrawing Drawing => TailShape.Build(Card, D, L, A, B);
}

/// <summary>The shape of GMP's four tail cards, worked out from the inputs so the drawing follows them as they are
/// typed. The sizes mean what GMP's tail assistant says: hollowbase: A the cavity's mouth at the base, B its top, L
/// its depth; semi-spherical: A across the mouth, L the height; boattail: A where the taper starts, B at the base,
/// L the taper's length. A size that is not (yet) a usable number leaves that part out; the drawing never throws.</summary>
public static class TailShape
{
    /// <summary>The shape for a card and the bullet's diameter <paramref name="d"/> with the sizes L, A and B (null
    /// when a box is empty or not a number).</summary>
    public static TailDrawing Build(TailCard card, double? d, double? l, double? a, double? b)
    {
        // a size so huge that the drawing's scaling would overflow it is no more usable than an infinite one
        static double? Pos(double? v) => v is > 0 and < 1e12 ? v : null;
        (d, l, a, b) = (Pos(d), Pos(l), Pos(a), Pos(b));
        bool usesB = TailAssist.UsesB(card);
        // the sizes the card needs, all usable and (for B) below A
        bool ok = card != TailCard.Flatbase && l != null && a != null && (!usesB || (b != null && b < a));
        double dia = d ?? a ?? 1;
        double w = card switch
        {
            TailCard.Boattail => ok ? a!.Value : dia,   // GMP's picture: the body is A wide where the taper starts
            TailCard.Flatbase => dia,
            _ => ok ? Math.Max(dia, a!.Value * 1.06) : dia,
        };
        double depth = ok ? l!.Value : 0;
        double cap = 0.95 * dia, straight = depth + 0.55 * dia;   // the nose is hinted by a rounded end, not drawn to scale
        double top = straight;

        var body = new List<TailPoint>();
        void Cap()
        {
            const int n = 20;
            for (int i = 0; i <= n; i++)
            {
                double t = Math.PI * i / n;   // from the right edge over the top to the left edge
                body.Add(new(w / 2 * Math.Cos(t), top + cap * Math.Sin(t)));
            }
        }
        List<TailPoint>? cavity = null;
        var marks = new List<TailMark>();
        double inset = 0.14 * dia;

        if (card == TailCard.Boattail && ok)
        {
            double wa = a!.Value, wb = b!.Value;
            body.Add(new(wb / 2, 0));
            body.Add(new(wa / 2, depth));
            top = straight;
            Cap();
            body.Add(new(-wa / 2, depth));
            body.Add(new(-wb / 2, 0));
            marks.Add(new("A", new(-wa / 2, depth), new(wa / 2, depth)));
            marks.Add(new("B", new(-wb / 2, -inset), new(wb / 2, -inset)));
            marks.Add(new("L", new(w / 2 + inset, 0), new(w / 2 + inset, depth)));
        }
        else
        {
            body.Add(new(w / 2, 0));
            Cap();
            body.Add(new(-w / 2, 0));
            if (ok && card == TailCard.Hollowbase)
            {
                double wa = a!.Value, wb = b!.Value;
                cavity = [new(wa / 2, 0), new(wb / 2, depth), new(-wb / 2, depth), new(-wa / 2, 0)];
                marks.Add(new("A", new(-wa / 2, -inset), new(wa / 2, -inset)));
                marks.Add(new("B", new(-wb / 2, depth), new(wb / 2, depth)));
                marks.Add(new("L", new(w / 2 + inset, 0), new(w / 2 + inset, depth)));
            }
            else if (ok && card == TailCard.HollowbaseRound)
            {
                double wa = a!.Value;
                cavity = [];
                const int n = 24;
                for (int i = 0; i <= n; i++)
                {
                    double t = Math.PI * i / n;
                    cavity.Add(new(wa / 2 * Math.Cos(t), depth * Math.Sin(t)));
                }
                marks.Add(new("A", new(-wa / 2, -inset), new(wa / 2, -inset)));
                marks.Add(new("L", new(w / 2 + inset, 0), new(w / 2 + inset, depth)));
            }
        }

        double minX = -w / 2, maxX = w / 2, minY = 0, maxY = top + cap;
        foreach (var m in marks)
            foreach (var p in new[] { m.From, m.To })
            {
                minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
                minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
            }
        return new(body, cavity, marks, minX, maxX, minY, maxY);
    }
}
