using System.Globalization;
using Grt.Core;

namespace Ogive.Core;

/// <summary>The case outline a wildcat changes, in mm, read from a caliber entry's CIP columns as GMP's
/// cartridge drawing reads them (<c>CartridgeDrawing.Build</c>): the body runs from the extractor end (E, or the rim R
/// when that is longer) at diameter P1 up to the shoulder's foot L1 at P2, the shoulder up to the neck's foot L2 at H1,
/// the neck up to the mouth L3 at H2; G1 is the bullet at the mouth and alpha the shoulder's full included angle. L6
/// is the cartridge's length.</summary>
public sealed record WildcatCase(double Base, double L1, double L2, double L3, double L6, double P1, double P2,
    double H1, double H2, double G1, double Alpha)
{
    /// <summary>The columns a wildcat works out again, in the order <see cref="Columns"/> lists their values.</summary>
    public static readonly string[] Names = ["L1", "L2", "L3", "L6", "P2", "H1", "H2", "G1", "alpha"];

    public IReadOnlyList<double> Columns => [L1, L2, L3, L6, P2, H1, H2, G1, Alpha];

    /// <summary>The brass's thickness at the neck, taken for the whole wall when the inside is worked out.</summary>
    public double Wall => Math.Max(0, (H2 - G1) / 2);

    public double NeckLength => L3 - L2;

    /// <summary>The outline from a caliber's columns, or null when a value the wildcat needs is missing or the values
    /// do not make a bottleneck case (each part above the last, the neck under the shoulder, an angle under 180°).</summary>
    public static WildcatCase? Of(Func<string, string> column)
    {
        double V(string n) => Number(column(n));
        double e = V("E"), r = V("R");
        var s = new WildcatCase(Math.Max(e, r), V("L1"), V("L2"), V("L3"), V("L6"), V("P1"), V("P2"),
            V("H1"), V("H2"), V("G1"), V("alpha"));
        return s.IsBottleneck ? s : null;
    }

    public bool IsBottleneck =>
        Base >= 0 && L1 > Base && L2 > L1 && L3 > L2 && P1 > 0 && P2 > H1 && P2 <= P1 + 1e-9 && H1 > G1 && H2 >= G1 && G1 > 0
        && Alpha > 0 && Alpha < 180;

    /// <summary>The room inside up to the mouth, in mm³, from the body's foot (the part below it, web and head, is the
    /// same for the case and every wildcat made from it, so it drops out of a difference). Frustums of the outline less
    /// the neck's wall.</summary>
    public double Inside
    {
        get
        {
            double t = Wall;
            double R(double d) => Math.Max(0, d / 2 - t);
            return Frustum(L1 - Base, R(P1), R(P2)) + Frustum(L2 - L1, R(P2), R(H1)) + Frustum(L3 - L2, R(H1), R(H2));
        }
    }

    static double Frustum(double h, double r1, double r2) => h <= 0 ? 0 : Math.PI * h / 3 * (r1 * r1 + r1 * r2 + r2 * r2);

    /// <summary>A stored number as GMP's caliber designer reads it (<c>CaliberDesign.Number</c>).</summary>
    public static double Number(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : Grt.Engine.GrtLoad.Val(text);
}

/// <summary>What the user asks of the wildcat, lengths in mm and the angle in degrees: shorten the case, a new bullet
/// diameter (neck up or down), a new shoulder angle and shoulder diameter (improved style). Null keeps the parent's.</summary>
public sealed record WildcatChange(double ShortenBy = 0, double? Bullet = null, double? Alpha = null, double? ShoulderDiameter = null);

/// <summary>A new case from a parent caliber in GMP's database, and its capacity worked out from the
/// geometry. Nothing here knows a pressure: the user's maximum is typed in and only stored as given.</summary>
public static class Wildcat
{
    /// <summary>The shortest neck and body part kept, mm: below it the change is refused.</summary>
    public const double MinPart = 0.5;

    /// <summary>The wildcat's outline, or the key of why it can't be made (the string key under <c>Wildcat.</c>). Done
    /// in the order a case is formed: cut to length, then the neck sized, then the shoulder fire-formed. Each step moves
    /// only what it must, and as a difference from the parent's own values, so a parent whose drawing values do not
    /// quite agree with each other is not redrawn where nothing was asked.</summary>
    public static (WildcatCase? Shape, string? Problem) Make(WildcatCase parent, WildcatChange change)
    {
        var s = parent;
        if (change.ShortenBy is < 0 or double.NaN) return (null, "Wildcat.Problem.Shorten");
        if (change.ShortenBy > 0)
        {
            double d = change.ShortenBy, l1 = s.L1 - d;
            if (l1 - s.Base < MinPart) return (null, "Wildcat.Problem.TooShort");
            // the shoulder's foot slides down the body's taper
            double p2 = s.P1 + (s.P2 - s.P1) * (l1 - s.Base) / (s.L1 - s.Base);
            s = s with { L1 = l1, L2 = s.L2 - d, L3 = s.L3 - d, L6 = s.L6 > 0 ? s.L6 - d : 0, P2 = p2 };
        }
        if (change.Bullet is { } g1 && Math.Abs(g1 - s.G1) > 1e-9)
        {
            if (!(g1 > 0)) return (null, "Wildcat.Problem.Bullet");
            double d = g1 - s.G1, h1 = s.H1 + d;
            if (h1 >= s.P2) return (null, "Wildcat.Problem.NeckTooWide");
            // the shoulder keeps its foot and angle; it ends where it meets the new neck
            double l2 = s.L2 + (s.H1 - h1) / 2 / Tan(s.Alpha);
            if (s.L3 - l2 < MinPart) return (null, "Wildcat.Problem.NoNeck");
            s = s with { G1 = g1, H1 = h1, H2 = s.H2 + d, L2 = l2 };
        }
        double alpha = change.Alpha ?? s.Alpha, p2New = change.ShoulderDiameter ?? s.P2;
        if (Math.Abs(alpha - s.Alpha) > 1e-9 || Math.Abs(p2New - s.P2) > 1e-9)
        {
            if (!(alpha > 0 && alpha < 180)) return (null, "Wildcat.Problem.Angle");
            if (p2New > s.P1 + 1e-9) return (null, "Wildcat.Problem.ShoulderOverBody");
            if (p2New <= s.H1) return (null, "Wildcat.Problem.ShoulderUnderNeck");
            // the neck stays: the shoulder's foot moves to meet the new angle and diameter
            double l1 = s.L1 + (s.P2 - s.H1) / 2 / Tan(s.Alpha) - (p2New - s.H1) / 2 / Tan(alpha);
            if (l1 - s.Base < MinPart) return (null, "Wildcat.Problem.TooShort");
            s = s with { Alpha = alpha, P2 = p2New, L1 = l1 };
        }
        return s.IsBottleneck ? (s, null) : (null, "Wildcat.Problem.NotACase");
    }

    static double Tan(double fullAngle) => Math.Tan(fullAngle / 2 * Math.PI / 180);

    /// <summary>The wildcat's capacity in grains H2O, as an estimate: the parent's own capacity (V) plus the room the
    /// changes add or take. Null when the parent has no capacity to start from. Never a measured figure.</summary>
    public static double? Estimate(WildcatCase parent, double parentGrains, WildcatCase wildcat)
    {
        if (!(parentGrains > 0)) return null;
        double grains = parentGrains + Grains(wildcat.Inside - parent.Inside);
        return grains > 0 ? grains : null;
    }

    /// <summary>mm³ as grains H2O, GMP's factor (<see cref="UnitCatalog.GrainH2O"/>).</summary>
    public static double Grains(double mm3) => UnitCatalog.GrainH2O.FromBase(mm3 * 1e-9);

    /// <summary>The capacity the entry gets: a measured one always wins over the estimate.</summary>
    public static (double? Grains, bool Measured) Capacity(double? estimate, double? measured) =>
        measured is > 0 ? (measured, true) : (estimate, false);

    /// <summary>Columns a wildcat can't keep from its parent: its names and papers, the pressures (the user's maximum
    /// is theirs to enter) and the lengths the drawing has but the wildcat does not work out. The chamber (c_…) goes too;
    /// see <see cref="KeptBore"/>.</summary>
    public static readonly string[] Cleared =
        ["altname", "standard", "ciporigin", "cipdate", "ciprevdate", "cippdf", "Pmax", "PK", "PE", "EE",
         "L4", "L5", "L3G", "G2", "S", "M", "origin", "status"];

    /// <summary>The bore's columns, kept while the bullet is the parent's: the barrel is the same.</summary>
    public static readonly string[] KeptBore = ["c_Q", "c_Z", "c_F", "c_b_", "c_N", "c_u_"];

    /// <summary>The wildcat as a user caliber entry, built with GMP's own caliber designer (<see cref="CaliberDesign"/>)
    /// from the parent's entry: only the columns the wildcat changes are written, the rest keep the parent's text. The
    /// maximum pressure is the user's (bar), or blank. Saved with <see cref="Save"/>.</summary>
    public static UserEntry Entry(UserEntry parent, WildcatCase before, WildcatCase after, string name, double? grains,
        double? pmaxBar, string note)
    {
        var d = new CaliberDesign(parent);
        foreach (var c in Cleared) if (d.Get(c).Length > 0) d.Set(c, "");
        bool sameBore = Math.Abs(after.G1 - before.G1) < 1e-9;
        foreach (var c in DbEntry.Columns["caliber"])
            if (c.StartsWith("c_", StringComparison.Ordinal) && !(sameBore && KeptBore.Contains(c)) && d.Get(c).Length > 0) d.Set(c, "");
        d.Set("cipname", name.Trim());
        for (int i = 0; i < WildcatCase.Names.Length; i++)
            if (Math.Abs(after.Columns[i] - before.Columns[i]) > 1e-9) d.SetNumber(WildcatCase.Names[i], Math.Round(after.Columns[i], 3));
        d.Set("V", grains is > 0 ? LoadDocument.Format(Math.Round(grains.Value, 1)) : "");
        if (pmaxBar is > 0) d.SetNumber("Pmax", Math.Round(pmaxBar.Value, 2));
        d.Set("descr", note);
        return d.Entry;
    }

    /// <summary>The case's outline as GMP's cartridge drawing lays it out (<see cref="CartridgeDrawing.Layout"/>), in mm:
    /// each part (neck, shoulder, body, rim…) a polygon of (distance from the head, distance from the axis). Laid out
    /// large, so GMP's whole-pixel rounding is a few hundredths of a mm; the bullet is left out. Empty when GMP draws
    /// nothing for the values.</summary>
    public static IReadOnlyList<IReadOnlyList<(double Z, double R)>> Outline(Func<string, string?> column)
    {
        var pic = CartridgeDrawing.Layout(column, 1600, 4000, new DrawingOptions(false, false, false, Title: false));
        if (pic.CentreLine is not { } axis || !(pic.Scale > 0)) return [];
        double head = axis.B.Y, k = pic.Scale, x0 = pic.CentreX;
        return pic.Parts.Where(p => p.Role == PartRole.Case)
            .Select(p => (IReadOnlyList<(double, double)>)p.Outline.Select(pt => ((head - pt.Y) / k, (pt.X - x0) / k)).ToList())
            .ToList();
    }

    /// <summary>Adds the entry to the user's database through GMP's <see cref="UserDb.Add"/>, with the library's names
    /// taken so it never hides one of GMP's.</summary>
    public static UserEntry Save(UserDb user, UserEntry entry, ReloadingDb? library) =>
        user.Add("caliber", entry, library != null ? UserEntries.LibraryKeys(library, "caliber", entry.Get("cipname").Trim()) : []);
}
