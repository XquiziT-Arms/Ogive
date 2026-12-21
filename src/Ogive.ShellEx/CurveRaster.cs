namespace Ogive.ShellEx;

/// <summary>A load's pressure curve drawn into 32-bit pixels (BGRA, premultiplied, top row first: what a
/// Windows bitmap takes), without a graphics library, so Explorer's process loads nothing more and the drawing is tested
/// on any system. The curve is filled under and stroked with soft edges; the cartridge's maximum allowed pressure is a
/// dashed line when the load sets one and it fits on the scale.</summary>
public static class CurveRaster
{
    /// <summary>The curve on a card <paramref name="width"/> × <paramref name="height"/> pixels. A load without a curve
    /// draws the card and its frame only.</summary>
    public static byte[] Draw(PreviewData? data, int width, int height, ThumbLook look, bool frame = true)
    {
        width = Math.Clamp(width, 1, 4096);
        height = Math.Clamp(height, 1, 4096);
        var px = new byte[width * height * 4];
        Fill(px, width, height, 0, 0, width, height, look.Card);
        double s = Math.Max(1, Math.Min(width, height) / 96.0);
        if (frame) Frame(px, width, height, look.Frame, Math.Max(1, (int)Math.Round(s)));
        double pad = Math.Round(8 * s);
        double left = pad, right = width - pad, top = pad, bottom = height - pad;
        if (right - left < 4 || bottom - top < 4) return px;
        for (int g = 1; g <= 3; g++)
        {
            int y = (int)Math.Round(top + (bottom - top) * g / 4.0);
            Fill(px, width, height, (int)left, y, (int)right, y + 1, look.Grid);
        }
        if (data is not { HasCurve: true }) return px;
        double t0 = data.TimeMs[0], t1 = data.TimeMs[^1];
        double peak = Math.Max(data.MaxPressureBar, data.PressureBar.Max());
        double scale = Math.Max(peak, data.MaxAllowedBar > 0 && data.MaxAllowedBar < peak * 1.6 ? data.MaxAllowedBar : 0) * 1.08;
        if (!(t1 > t0) || !(scale > 0) || !double.IsFinite(scale)) return px;
        double X(double t) => left + (t - t0) / (t1 - t0) * (right - left);
        double Y(double p) => bottom - Math.Clamp(p, 0, scale) / scale * (bottom - top);
        // the fill: for each column, from the curve down to the base line
        var curveY = new double[width];
        for (int x = 0; x < width; x++) curveY[x] = double.NaN;
        for (int i = 0; i + 1 < data.TimeMs.Length; i++)
        {
            double xa = X(data.TimeMs[i]), xb = X(data.TimeMs[i + 1]), ya = Y(data.PressureBar[i]), yb = Y(data.PressureBar[i + 1]);
            for (int x = Math.Max(0, (int)Math.Ceiling(xa)); x <= Math.Min(width - 1, (int)Math.Floor(xb)); x++)
            {
                double f = xb > xa ? (x - xa) / (xb - xa) : 0;
                double y = ya + (yb - ya) * f;
                curveY[x] = double.IsNaN(curveY[x]) ? y : Math.Min(curveY[x], y);
            }
        }
        for (int x = 0; x < width; x++)
        {
            if (double.IsNaN(curveY[x])) continue;
            int from = (int)Math.Ceiling(curveY[x]);
            Fill(px, width, height, x, from, x + 1, (int)bottom, look.Fill);
        }
        if (data.MaxAllowedBar > 0 && data.MaxAllowedBar <= scale)
        {
            double y = Y(data.MaxAllowedBar);
            double dash = 4 * s;
            var cover = new float[width * height];
            for (double x = left; x < right; x += dash * 2) Line(cover, width, height, x, y, Math.Min(right, x + dash), y, 0.9 * s);
            Paint(px, cover, look.Limit);
        }
        var stroke = new float[width * height];
        for (int i = 0; i + 1 < data.TimeMs.Length; i++)
            Line(stroke, width, height, X(data.TimeMs[i]), Y(data.PressureBar[i]), X(data.TimeMs[i + 1]), Y(data.PressureBar[i + 1]), 1.1 * s);
        Paint(px, stroke, look.Curve);
        return px;
    }

    static void Frame(byte[] px, int w, int h, Argb c, int t)
    {
        Fill(px, w, h, 0, 0, w, t, c);
        Fill(px, w, h, 0, h - t, w, h, c);
        Fill(px, w, h, 0, t, t, h - t, c);
        Fill(px, w, h, w - t, t, w, h - t, c);
    }

    static void Fill(byte[] px, int w, int h, int x0, int y0, int x1, int y1, Argb c)
    {
        x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(w, x1); y1 = Math.Min(h, y1);
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++) Blend(px, (y * w + x) * 4, c, 1);
    }

    /// <summary>A line <paramref name="half"/> pixels either side of its centre, with a one-pixel soft edge, into a
    /// coverage mask: where two segments of one line meet, a pixel is covered once (the larger share), so the joins do
    /// not darken.</summary>
    static void Line(float[] cover, int w, int h, double xa, double ya, double xb, double yb, double half)
    {
        int x0 = Math.Max(0, (int)Math.Floor(Math.Min(xa, xb) - half - 1)), x1 = Math.Min(w - 1, (int)Math.Ceiling(Math.Max(xa, xb) + half + 1));
        int y0 = Math.Max(0, (int)Math.Floor(Math.Min(ya, yb) - half - 1)), y1 = Math.Min(h - 1, (int)Math.Ceiling(Math.Max(ya, yb) + half + 1));
        double dx = xb - xa, dy = yb - ya, len2 = dx * dx + dy * dy;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                double cx = x + 0.5, cy = y + 0.5;
                double t = len2 > 0 ? Math.Clamp(((cx - xa) * dx + (cy - ya) * dy) / len2, 0, 1) : 0;
                double ex = xa + t * dx - cx, ey = ya + t * dy - cy;
                float c = (float)Math.Clamp(half + 0.5 - Math.Sqrt(ex * ex + ey * ey), 0, 1);
                int k = y * w + x;
                if (c > cover[k]) cover[k] = c;
            }
    }

    static void Paint(byte[] px, float[] cover, Argb c)
    {
        for (int k = 0; k < cover.Length; k++) if (cover[k] > 0) Blend(px, k * 4, c, cover[k]);
    }

    /// <summary>Source-over in premultiplied BGRA.</summary>
    static void Blend(byte[] px, int i, Argb c, double cover)
    {
        double a = c.A / 255.0 * cover;
        if (a <= 0) return;
        px[i] = (byte)Math.Round(c.B * a + px[i] * (1 - a));
        px[i + 1] = (byte)Math.Round(c.G * a + px[i + 1] * (1 - a));
        px[i + 2] = (byte)Math.Round(c.R * a + px[i + 2] * (1 - a));
        px[i + 3] = (byte)Math.Round(255 * a + px[i + 3] * (1 - a));
    }
}
