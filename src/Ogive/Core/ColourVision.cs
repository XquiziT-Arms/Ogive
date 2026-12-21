namespace Ogive.Core;

/// <summary>The three common colour vision types a chart colour is checked against.</summary>
public enum Vision { Normal, Protanopia, Deuteranopia, Tritanopia }

/// <summary>How a colour looks to someone with one of the three common colour vision types,
/// after Machado, Oliveira and Fernandes (2009) at full severity, worked in linear RGB; and how far apart two colours
/// look (CIEDE2000 in CIELAB, D65). The tests check every chart's series colours with it, and the Accessibility page
/// previews the palette through it.</summary>
public static class ColourVision
{
    static readonly double[][] Protan = [[0.152286, 1.052583, -0.204868], [0.114503, 0.786281, 0.099216], [-0.003882, -0.048116, 1.051998]];
    static readonly double[][] Deutan = [[0.367322, 0.860646, -0.227968], [0.280085, 0.672501, 0.047413], [-0.011820, 0.042940, 0.968881]];
    static readonly double[][] Tritan = [[1.255528, -0.076749, -0.178779], [-0.078411, 0.930809, 0.147602], [0.004733, 0.691367, 0.303900]];

    public static IReadOnlyList<Vision> All { get; } = [Vision.Normal, Vision.Protanopia, Vision.Deuteranopia, Vision.Tritanopia];

    static double Linear(byte v)
    {
        double s = v / 255.0;
        return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    static byte Gamma(double l)
    {
        l = Math.Clamp(l, 0, 1);
        double s = l <= 0.0031308 ? l * 12.92 : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055;
        return (byte)Math.Round(s * 255);
    }

    static (double R, double G, double B) SimulateLinear(byte r, byte g, byte b, Vision v)
    {
        double lr = Linear(r), lg = Linear(g), lb = Linear(b);
        var m = v switch { Vision.Protanopia => Protan, Vision.Deuteranopia => Deutan, Vision.Tritanopia => Tritan, _ => null };
        if (m == null) return (lr, lg, lb);
        return (Math.Clamp(m[0][0] * lr + m[0][1] * lg + m[0][2] * lb, 0, 1),
                Math.Clamp(m[1][0] * lr + m[1][1] * lg + m[1][2] * lb, 0, 1),
                Math.Clamp(m[2][0] * lr + m[2][1] * lg + m[2][2] * lb, 0, 1));
    }

    /// <summary>An sRGB colour as it looks with the given vision type, back in sRGB.</summary>
    public static (byte R, byte G, byte B) Simulate(byte r, byte g, byte b, Vision v)
    {
        var (lr, lg, lb) = SimulateLinear(r, g, b, v);
        return (Gamma(lr), Gamma(lg), Gamma(lb));
    }

    /// <summary>CIELAB (D65) of an sRGB colour as seen with the given vision type.</summary>
    public static (double L, double A, double B) Lab(byte r, byte g, byte b, Vision v = Vision.Normal)
    {
        var (lr, lg, lb) = SimulateLinear(r, g, b, v);
        double x = (0.4124564 * lr + 0.3575761 * lg + 0.1804375 * lb) / 0.95047;
        double y = 0.2126729 * lr + 0.7151522 * lg + 0.0721750 * lb;
        double z = (0.0193339 * lr + 0.1191920 * lg + 0.9503041 * lb) / 1.08883;
        static double F(double t) => t > 216.0 / 24389 ? Math.Cbrt(t) : (24389.0 / 27 * t + 16) / 116;
        double fx = F(x), fy = F(y), fz = F(z);
        return (116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz));
    }

    /// <summary>CIEDE2000 colour difference: about 1 is just noticeable, 10 and more reads as a different colour.</summary>
    public static double DeltaE((double L, double A, double B) p, (double L, double A, double B) q)
    {
        static double Rad(double d) => d * Math.PI / 180;
        static double Deg(double r) => r * 180 / Math.PI;
        double c1 = Math.Sqrt(p.A * p.A + p.B * p.B), c2 = Math.Sqrt(q.A * q.A + q.B * q.B), cb = (c1 + c2) / 2;
        double g = 0.5 * (1 - Math.Sqrt(Math.Pow(cb, 7) / (Math.Pow(cb, 7) + Math.Pow(25, 7))));
        double a1 = (1 + g) * p.A, a2 = (1 + g) * q.A;
        double c1p = Math.Sqrt(a1 * a1 + p.B * p.B), c2p = Math.Sqrt(a2 * a2 + q.B * q.B);
        double h1 = (Deg(Math.Atan2(p.B, a1)) + 360) % 360, h2 = (Deg(Math.Atan2(q.B, a2)) + 360) % 360;
        double dl = q.L - p.L, dc = c2p - c1p, dh;
        if (c1p * c2p == 0) dh = 0;
        else
        {
            dh = h2 - h1;
            if (dh > 180) dh -= 360;
            else if (dh < -180) dh += 360;
        }
        double dH = 2 * Math.Sqrt(c1p * c2p) * Math.Sin(Rad(dh / 2));
        double lbp = (p.L + q.L) / 2, cbp = (c1p + c2p) / 2, hbp;
        if (c1p * c2p == 0) hbp = h1 + h2;
        else if (Math.Abs(h1 - h2) <= 180) hbp = (h1 + h2) / 2;
        else if (h1 + h2 < 360) hbp = (h1 + h2 + 360) / 2;
        else hbp = (h1 + h2 - 360) / 2;
        double t = 1 - 0.17 * Math.Cos(Rad(hbp - 30)) + 0.24 * Math.Cos(Rad(2 * hbp)) + 0.32 * Math.Cos(Rad(3 * hbp + 6)) - 0.20 * Math.Cos(Rad(4 * hbp - 63));
        double dth = 30 * Math.Exp(-Math.Pow((hbp - 275) / 25, 2));
        double rc = 2 * Math.Sqrt(Math.Pow(cbp, 7) / (Math.Pow(cbp, 7) + Math.Pow(25, 7)));
        double sl = 1 + 0.015 * (lbp - 50) * (lbp - 50) / Math.Sqrt(20 + (lbp - 50) * (lbp - 50));
        double sc = 1 + 0.045 * cbp, sh = 1 + 0.015 * cbp * t;
        double rt = -Math.Sin(Rad(2 * dth)) * rc;
        return Math.Sqrt(Math.Pow(dl / sl, 2) + Math.Pow(dc / sc, 2) + Math.Pow(dH / sh, 2) + rt * (dc / sc) * (dH / sh));
    }

    /// <summary>How far apart two sRGB colours look with the given vision type.</summary>
    public static double Apart((byte R, byte G, byte B) x, (byte R, byte G, byte B) y, Vision v) =>
        DeltaE(Lab(x.R, x.G, x.B, v), Lab(y.R, y.G, y.B, v));
}
