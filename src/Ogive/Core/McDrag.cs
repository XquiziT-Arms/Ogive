using Grt.Engine.Exterior;

namespace Ogive.Core;

/// <summary>Which parts of the bullet's boundary layer are laminar: L/T (laminar nose, turbulent body, McCoy's choice for
/// smooth projectiles under about 20 mm), T/T (turbulent everywhere) and L/L (laminar everywhere, the later PC version's
/// option).</summary>
public enum BoundaryLayer { LaminarTurbulent, TurbulentTurbulent, LaminarLaminar }

/// <summary>The shape McDrag works from. The reference diameter is in mm; every other length is in calibres (that
/// diameter = 1). <see cref="RtR"/> is the head shape: the tangent ogive's radius over the real one (1 tangent, 0 cone,
/// between them a secant ogive). The nose length is the real one, to the meplat. A band of 1 is no band.</summary>
public sealed record McDragInput(double DiameterMm, double Length, double Nose, double RtR, double BoatTail, double BaseDiameter,
    double Meplat, double Band, BoundaryLayer Layer);

/// <summary>One Mach row: the zero-yaw drag coefficient and its parts (head with meplat, skin friction, band, boattail,
/// base) and the base pressure over the free-stream pressure.</summary>
public sealed record McDragRow(double Mach, double Cd0, double Head, double Skin, double Band, double BoatTail, double Base, double BasePressure);

/// <summary>McCoy's MC DRAG (R. L. McCoy, "MC DRAG – A Computer Program for Estimating the Drag Coefficients of
/// Projectiles", BRL Technical Report ARBRL-TR-02293, 1981, US Government work cleared for public release), written here
/// from the report's equations and its FORTRAN listing. It gives the zero-yaw drag coefficient from the shape alone, at
/// sea level and 15 °C, at the report's 24 Mach numbers (0.5 to 4.0). The base pressure is not held at zero (the 1981
/// program doesn't; the report's own tables need that). McCoy gives about 3 % supersonic, 6 % subsonic and up to 11 %
/// near Mach 0.95 (one standard deviation): an estimate of the shape, not a measured curve.</summary>
public static class McDrag
{
    /// <summary>The report's Mach numbers.</summary>
    public static readonly double[] Machs = [0.5, 0.6, 0.7, 0.8, 0.85, 0.9, 0.925, 0.95, 0.975, 1.0, 1.1, 1.2, 1.3, 1.4, 1.5, 1.6, 1.7, 1.8, 2.0, 2.2, 2.5, 3.0, 3.5, 4.0];

    /// <summary>The shape McCoy's correlations were fitted to; outside it the report says to check the head or boattail
    /// drag.</summary>
    public static bool NoseOutsideFit(McDragInput i) => i.Nose < 1 || i.Meplat > 0.5;
    public static bool TailOutsideFit(McDragInput i) => i.BoatTail > 1.5 || i.BaseDiameter < 0.65;

    /// <summary>Null when a size can't make a bullet: no diameter, a nose not shorter than the bullet, a boattail that
    /// leaves no body, a meplat or base wider than the bullet, a head shape outside 0..1.</summary>
    public static string? Problem(McDragInput i)
    {
        static bool Ok(double v) => double.IsFinite(v);
        if (!Ok(i.DiameterMm) || i.DiameterMm <= 0) return "diameter";
        if (!Ok(i.Length) || i.Length <= 0 || i.Length > 20) return "length";
        if (!Ok(i.Nose) || i.Nose <= 0 || i.Nose >= i.Length) return "nose";
        if (!Ok(i.RtR) || i.RtR < 0 || i.RtR > 1) return "rtr";
        if (!Ok(i.BoatTail) || i.BoatTail < 0 || i.BoatTail >= i.Length - i.Nose) return "boattail";
        if (!Ok(i.BaseDiameter) || i.BaseDiameter <= 0 || i.BaseDiameter > 1 + 1e-9 || i.BoatTail == 0 && i.BaseDiameter < 1 - 1e-9) return "base";
        if (!Ok(i.Meplat) || i.Meplat < 0 || i.Meplat >= 1) return "meplat";
        if (!Ok(i.Band) || i.Band < 1 || i.Band > 1.2) return "band";
        return null;
    }

    /// <summary>The table at the report's Mach numbers, or null when <see cref="Problem"/> refuses the shape.</summary>
    public static IReadOnlyList<McDragRow>? Table(McDragInput i) => Problem(i) != null ? null : Machs.Select(m => Row(i, m)).ToList();

    /// <summary>One row, at any Mach from 0.5 to 5 (the report's limits); the branch edges are the program's own.</summary>
    public static McDragRow Row(McDragInput i, double m)
    {
        double lt = i.Length, ln = i.Nose, rtr = i.RtR, lbt = i.BoatTail, db = i.BaseDiameter, dm = i.Meplat;
        double ta = (1 - dm) / ln;                                   // the nose's thickness ratio, the meplat taken off
        double m2 = m * m;
        double re = 23296.3 * m * lt * i.DiameterMm;                 // Reynolds number at sea level, 15 °C (Eq. 17)
        double ret = 0.4343 * Math.Log(re);
        double cft = 0.455 / Math.Pow(ret, 2.58) * Math.Pow(1 + 0.21 * m2, -0.32);   // turbulent (Eq. 13)
        double cfl = 1.328 / Math.Sqrt(re) * Math.Pow(1 + 0.12 * m2, -0.12);         // laminar (Eq. 12)
        double dum = 1 + (0.333 + 0.02 / (ln * ln)) * rtr;
        double swn = 1.5708 * ln * dum * (1 + 1 / (8 * ln * ln));    // the nose's wetted area
        double swcyl = 3.1416 * (lt - ln);                           // the rest, the boattail taken as cylinder
        double sw = swn + swcyl;
        double nose = i.Layer == BoundaryLayer.TurbulentTurbulent ? cft : cfl;
        double body = i.Layer == BoundaryLayer.LaminarLaminar ? cfl : cft;
        double cdsf = (1.2732 * sw * nose * swn + 1.2732 * sw * body * swcyl) / sw;   // Eq. 11

        double chi = (m2 - 1) / (2.4 * m2);
        double ptp = m <= 1 ? Math.Pow(1 + 0.2 * m2, 3.5) : Math.Pow(1.2 * m2, 3.5) * Math.Pow(6 / (7 * m2 - 1), 2.5);
        double cmep = 1.122 * (ptp - 1) * dm * dm / m2;
        double cdhm = m <= 0.91 ? 0 : m >= 1.41 ? 0.85 * cmep : (0.254 + 2.88 * chi) * cmep;   // the meplat

        double pb2 = m < 1 ? 1 / (1 + 0.1875 * m2 + 0.0531 * m2 * m2) : 1 / (1 + 0.2477 * m2 + 0.0345 * m2 * m2);
        double pb4 = (1 + 0.09 * m2 * (1 - Math.Exp(ln - lt))) * (1 + 0.25 * m2 * (1 - db));   // Eq. 18, as the program has it
        double pb = pb2 * pb4;
        double cdb = 1.4286 * (1 - pb) * db * db / m2;               // Eq. 19

        double cdbnd = m < 0.95 ? Math.Pow(m, 12.5) * (i.Band - 1) : (0.21 + 0.28 / m2) * (i.Band - 1);

        double cdh, cdbt;
        if (m <= 1)
        {
            cdbt = lbt <= 0 || m <= 0.85 ? 0 : TransonicTail(lbt, db) * (1 / (0.564 + 1250 * chi * chi));
            double xmc = Math.Pow(1 + 0.552 * Math.Pow(ta, 0.8), -0.5);   // critical Mach (Eq. 8)
            double cdht = m <= xmc ? 0 : 0.368 * Math.Pow(ta, 1.8) + 1.6 * ta * chi;
            cdh = cdht + cdhm;
        }
        else
        {
            double be2 = m2 - 1, be = Math.Sqrt(be2), ze = be;
            double ssmc = 1 + 0.368 * Math.Pow(ta, 1.85);
            if (m < ssmc) ze = Math.Sqrt(ssmc * ssmc - 1);
            double c1 = 0.7156 - 0.5313 * rtr + 0.595 * rtr * rtr, c2 = 0.0796 + 0.0779 * rtr,
                c3 = 1.587 + 0.049 * rtr, c4 = 0.1122 + 0.1658 * rtr;
            double cdht = (c1 - c2 * ta * ta) / (ze * ze) * Math.Pow(ta * ze, c3 + c4 * ta);
            cdh = cdht + cdhm;
            if (lbt <= 0) cdbt = 0;
            else if (m <= 1.1) cdbt = TransonicTail(lbt, db) * (1.774 - 9.3 * chi);
            else
            {
                double tb = (1 - db) / (2 * lbt);
                double bb = 0.85 / be;
                double aa2 = 5 * ta / (6 * be) + Math.Pow(0.5 * ta, 2) - 0.7435 / m2 * Math.Pow(ta * m, 1.6);
                double aa1 = (1 - 0.6 * rtr / m) * aa2;
                double exl = Math.Exp(-1.1952 / m * (lt - ln - lbt));
                double xxm = (2.4 * m2 * m2 - 4 * be2) * tb * tb / (2 * be2 * be2);
                double aa = aa1 * exl - xxm + 2 * tb / be;
                double rb = 1 / bb;
                double exbt = Math.Exp(-bb * lbt);
                double aab = 1 - exbt + 2 * tb * (exbt * (lbt + rb) - rb);
                cdbt = 4 * aa * tb * aab * rb;
            }
        }
        double cd0 = cdh + cdsf + cdbnd + cdbt + cdb;
        return new(m, cd0, cdh, cdsf, cdbnd, cdbt, cdb, pb);
    }

    // the boattail's transonic factor before the Mach term (the program's T3 × B4 × 2)
    static double TransonicTail(double lbt, double db)
    {
        double tb = (1 - db) / (2 * lbt);
        double tb23 = 2 * tb * tb + tb * tb * tb;
        double ebt = Math.Exp(-2 * lbt);
        double bbt = 1 - ebt + 2 * tb * (ebt * (lbt + 0.5) - 0.5);
        return 2 * tb23 * bbt;
    }

    /// <summary>The ballistic coefficient against a standard curve at one Mach: the sectional density (lb/in²) over the
    /// form factor (this Cd over the standard's). Null when either drag is not positive.</summary>
    public static double? Bc(double cd, double mach, DragTable standard, double massKg, double diameterM)
    {
        double cdStd = standard.Cd(mach);
        if (!(cd > 0) || !(cdStd > 0) || !(massKg > 0) || !(diameterM > 0)) return null;
        double sd = massKg / 0.45359237 / Math.Pow(diameterM / 0.0254, 2);
        double bc = sd * cdStd / cd;
        return double.IsFinite(bc) ? bc : null;
    }

    /// <summary>The ogive's radius in calibres for a nose of <paramref name="nose"/> calibres to a meplat of
    /// <paramref name="meplat"/> and head shape <paramref name="rtr"/> (as McCoy defines it: the tangent ogive's radius for
    /// the nose run out to a point, over the real radius). Infinite for a cone. Worked by halving: the pointed length
    /// whose truncation at the meplat leaves the nose given.</summary>
    public static (double Radius, double PointedLength) Ogive(double nose, double meplat, double rtr)
    {
        if (rtr <= 1e-9) return (double.PositiveInfinity, meplat >= 1 ? nose : nose / (1 - meplat));
        double lo = nose, hi = nose * 20 + 5;
        for (int k = 0; k < 200; k++)
        {
            double mid = (lo + hi) / 2;
            if (Truncated(mid, meplat, rtr) > nose) hi = mid; else lo = mid;
        }
        double lp = (lo + hi) / 2;
        return ((lp * lp + 0.25) / rtr, lp);
    }

    /// <summary>The radius (calibres) of an ogive of pointed length <paramref name="pointed"/> and the head shape, at
    /// <paramref name="x"/> from the shoulder.</summary>
    public static double OgiveRadiusAt(double x, double pointed, double rtr)
    {
        if (rtr <= 1e-9) return 0.5 * (1 - x / pointed);   // a cone
        double big = (pointed * pointed + 0.25) / rtr;
        var (cx, cy) = Centre(pointed, big);
        double dx = x - cx;
        return Math.Sqrt(Math.Max(0, big * big - dx * dx)) + cy;
    }

    // the length of the nose once cut at the meplat
    static double Truncated(double pointed, double meplat, double rtr)
    {
        double rm = meplat / 2;
        if (rm <= 0) return pointed;
        double lo = 0, hi = pointed;
        for (int k = 0; k < 200; k++)
        {
            double mid = (lo + hi) / 2;
            if (OgiveRadiusAt(mid, pointed, rtr) > rm) lo = mid; else hi = mid;
        }
        return (lo + hi) / 2;
    }

    // the circle through the shoulder (0, ½) and the point (L, 0), of radius R, centre below the axis
    static (double X, double Y) Centre(double l, double r)
    {
        double c = Math.Sqrt(l * l + 0.25);
        double h = Math.Sqrt(Math.Max(0, r * r - c * c / 4));
        return (l / 2 - h * 0.5 / c, 0.25 - h * l / c);
    }
}
