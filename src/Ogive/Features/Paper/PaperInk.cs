using Avalonia.Media;
using Ogive.Features.Card;
using SkiaSharp;
using Pal = Ogive.Design.Palette;

namespace Ogive.Features.Paper;

/// <summary>A text style of the paper pages: size (layout units), weight and letter spacing.</summary>
internal readonly record struct Spec(double Size, FontWeight Weight = FontWeight.Normal, double Spacing = 0)
{
    public static readonly Spec Title = new(24, FontWeight.SemiBold, -0.3), Body = new(13), Strong = new(13, FontWeight.SemiBold),
        Small = new(11.5), SmallStrong = new(11.5, FontWeight.SemiBold), Micro = new(10, FontWeight.SemiBold, 0.8), Section = new(15, FontWeight.SemiBold);

    public Spec Sized(double size) => this with { Size = size };
}

/// <summary>The pen of the paper pages (labels, workup report, binder): the card's faces (Inter, and
/// the window's fallbacks for other scripts), text, lines, boxes and pictures on a Skia canvas; with no canvas it only
/// measures (the paging and the tests). Always the light palette: paper is white.</summary>
internal sealed class PaperInk(SKCanvas? c)
{
    public Action<string>? Seen { get; init; }
    public static readonly Pal P = Pal.Light;
    public bool Drawing => c != null;

    static SKColor Col(Color k) => new(k.R, k.G, k.B, k.A);

    static IEnumerable<(string Text, SKTypeface Face)> Runs(string text, SKTypeface main)
    {
        text = Ogive.Core.Format.Plain(text);   // Paper draws a soft hyphen as a hyphen
        var sb = new System.Text.StringBuilder();
        SKTypeface? face = null;
        for (int i = 0; i < text.Length;)
        {
            int cp = char.ConvertToUtf32(text, i);
            int len = char.IsSurrogatePair(text, i) ? 2 : 1;
            var f = cp <= 0x20 || main.ContainsGlyph(cp) ? main : CardPdf.Faces.For(cp) ?? main;
            if (face != null && !ReferenceEquals(f, face) && sb.Length > 0) { yield return (sb.ToString(), face); sb.Clear(); }
            face = f;
            sb.Append(text, i, len);
            i += len;
        }
        if (sb.Length > 0 && face != null) yield return (sb.ToString(), face);
    }

    static SKFont Font(SKTypeface face, double size) => new(face, (float)size) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias, LinearMetrics = true };

    public static double LineHeight(Spec s)
    {
        using var f = Font(CardPdf.Faces.Get(s.Weight), s.Size);
        var m = f.Metrics;
        return -m.Ascent + m.Descent + m.Leading;
    }

    public static double Width(string text, Spec s)
    {
        double w = 0;
        foreach (var (t, face) in Runs(text, CardPdf.Faces.Get(s.Weight)))
        {
            using var f = Font(face, s.Size);
            w += f.MeasureText(t) + s.Spacing * new System.Globalization.StringInfo(t).LengthInTextElements;
        }
        return w;
    }

    public void Text(string text, double x, double y, Spec s, Color colour, bool right = false, bool centre = false)
    {
        if (text.Length == 0) return;
        Seen?.Invoke(text);
        if (c == null) return;
        if (right) x -= Width(text, s);
        else if (centre) x -= Width(text, s) / 2;
        using var paint = new SKPaint { Color = Col(colour), IsAntialias = true };
        double cx = x;
        foreach (var (t, face) in Runs(text, CardPdf.Faces.Get(s.Weight)))
        {
            using var f = Font(face, s.Size);
            float baseline = (float)(y - f.Metrics.Ascent);
            if (s.Spacing == 0) { c.DrawText(t, (float)cx, baseline, SKTextAlign.Left, f, paint); cx += f.MeasureText(t); continue; }
            var glyphs = f.GetGlyphs(t);
            var adv = f.GetGlyphWidths(glyphs);
            var pos = new SKPoint[glyphs.Length];
            for (int i = 0; i < glyphs.Length; i++) { pos[i] = new((float)cx, baseline); cx += adv[i] + s.Spacing; }
            using var b = new SKTextBlobBuilder();
            b.AddPositionedRun(glyphs, f, pos);
            using var blob = b.Build();
            c.DrawText(blob, 0, 0, paint);
        }
    }

    public static string Ellipsis(string text, Spec s, double max)
    {
        if (Width(text, s) <= max) return text;
        while (text.Length > 0 && Width(text + "…", s) > max) text = text[..^1];
        if (text.Length > 0 && char.IsHighSurrogate(text[^1])) text = text[..^1];
        return text + "…";
    }

    /// <summary>The text in lines no wider than <paramref name="max"/>, at most <paramref name="maxLines"/> (the last cut with "…").</summary>
    public static List<string> Wrap(string text, Spec s, double max, int maxLines)
    {
        var lines = new List<string>();
        foreach (var para in (text ?? "").Replace("\r", "").Split('\n'))
        {
            string line = "";
            foreach (var word in para.Split(' '))
            {
                string tryLine = line.Length == 0 ? word : line + " " + word;
                if (Width(tryLine, s) <= max) { line = tryLine; continue; }
                if (line.Length > 0) lines.Add(line);
                // a word wider than the line (or a language without spaces) breaks between characters
                string rest = word;
                while (rest.Length > 1 && Width(rest, s) > max && lines.Count <= maxLines)
                {
                    int n = 1;
                    while (n < rest.Length && Width(rest[..(n + 1)], s) <= max) n++;
                    if (n < rest.Length && char.IsHighSurrogate(rest[n - 1])) n = Math.Max(1, n - 1);
                    lines.Add(rest[..n]);
                    rest = rest[n..];
                }
                line = rest;
            }
            lines.Add(line);
            if (lines.Count > maxLines) break;
        }
        if (lines.Count > maxLines) { lines = lines.Take(maxLines).ToList(); lines[^1] += "…"; }
        return lines.Select(l => Ellipsis(l, s, max)).ToList();
    }

    public void Line(double x0, double y0, double x1, double y1, Color colour, double width, bool dashed = false)
    {
        if (c == null) return;
        using var paint = new SKPaint { Color = Col(colour), IsAntialias = true, StrokeWidth = (float)width, Style = SKPaintStyle.Stroke };
        if (dashed) paint.PathEffect = SKPathEffect.CreateDash([3f, 3f], 0);
        c.DrawLine((float)x0, (float)y0, (float)x1, (float)y1, paint);
    }

    public void Box(double x, double y, double w, double h, Color colour, double width = 1, double radius = 4, bool dashed = false)
    {
        if (c == null) return;
        using var paint = new SKPaint { Color = Col(colour), IsAntialias = true, StrokeWidth = (float)width, Style = SKPaintStyle.Stroke };
        if (dashed) paint.PathEffect = SKPathEffect.CreateDash([3f, 3f], 0);
        c.DrawRoundRect(new SKRoundRect(new SKRect((float)x, (float)y, (float)(x + w), (float)(y + h)), (float)radius), paint);
    }

    public void Fill(double x, double y, double w, double h, Color colour, double radius = 0)
    {
        if (c == null) return;
        using var paint = new SKPaint { Color = Col(colour), IsAntialias = radius > 0, Style = SKPaintStyle.Fill };
        var r = new SKRect((float)x, (float)y, (float)(x + w), (float)(y + h));
        if (radius > 0) c.DrawRoundRect(new SKRoundRect(r, (float)radius), paint);
        else c.DrawRect(r, paint);
    }

    public void Circle(double x, double y, double r, Color colour, double width, bool filled = false, bool dashed = false)
    {
        if (c == null) return;
        using var paint = new SKPaint { Color = Col(colour), IsAntialias = true, StrokeWidth = (float)width, Style = filled ? SKPaintStyle.Fill : SKPaintStyle.Stroke };
        if (dashed) paint.PathEffect = SKPathEffect.CreateDash([2f, 2f], 0);
        c.DrawCircle((float)x, (float)y, (float)r, paint);
    }

    /// <summary>A polyline through the points.</summary>
    public void Path(IReadOnlyList<(double X, double Y)> points, Color colour, double width)
    {
        if (c == null || points.Count < 2) return;
        using var paint = new SKPaint { Color = Col(colour), IsAntialias = true, StrokeWidth = (float)width, Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Round };
        using var path = new SKPath();
        path.MoveTo((float)points[0].X, (float)points[0].Y);
        foreach (var (x, y) in points.Skip(1)) path.LineTo((float)x, (float)y);
        c.DrawPath(path, paint);
    }

    /// <summary>A QR code's dark modules as filled squares (vector: crisp at any size), at (x, y), <paramref name="module"/> each.</summary>
    public void Qr(bool[,] modules, double x, double y, double module)
    {
        if (c == null) return;
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = false, Style = SKPaintStyle.Fill };
        using var path = new SKPath();
        int n = modules.GetLength(0);
        for (int r = 0; r < n; r++)
            for (int col = 0; col < n;)
            {
                if (!modules[r, col]) { col++; continue; }
                int run = col;
                while (run < n && modules[r, run]) run++;
                path.AddRect(new SKRect((float)(x + col * module), (float)(y + r * module), (float)(x + run * module), (float)(y + (r + 1) * module)));
                col = run;
            }
        c.DrawPath(path, paint);
    }

    /// <summary>A photo fitted inside the box (its sides kept), decoded no larger than needed; false when it does not decode.</summary>
    public bool Picture(byte[] data, double x, double y, double w, double h, int pixels)
    {
        if (c == null) return true;
        var image = CardPdf.PrintImagesMake(data, pixels, out bool own);
        if (image == null) return false;
        try
        {
            double s = Math.Min(w / image.Width, h / image.Height);
            double iw = image.Width * s, ih = image.Height * s;
            var dest = new SKRect((float)(x + (w - iw) / 2), (float)(y + (h - ih) / 2), (float)(x + (w + iw) / 2), (float)(y + (h + ih) / 2));
            c.DrawImage(image, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            return true;
        }
        finally { if (own) image.Dispose(); }
    }
}

/// <summary>A piece of a flowing page: its height and how to draw it at a y. <see cref="KeepWithNext"/>: never the last
/// thing on a page (a section's title); <see cref="Head"/>: drawn again first when the piece starts a page (a table's heading).</summary>
internal sealed record FlowItem(double Height, Action<PaperInk, double> Draw, bool KeepWithNext = false, FlowItem? Head = null);

/// <summary>How the flowing pages (the workup report) break: pieces go down the page until the next does not
/// fit, then on the next page under its heading. Nothing is ever drawn smaller to fit.</summary>
internal static class Flow
{
    public static List<List<(FlowItem Item, double Y)>> Pages(IReadOnlyList<FlowItem> items, double firstTop, double moreTop, double bottom)
    {
        var pages = new List<List<(FlowItem, double)>> { new() };
        double y = firstTop;
        bool fresh = true;
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            double need = it.Height;
            if (it.KeepWithNext && i + 1 < items.Count) need += items[i + 1].Height + (items[i + 1].Head?.Height ?? 0);
            if (!fresh && y + need > bottom)
            {
                pages.Add(new());
                y = moreTop;
                fresh = true;
            }
            if (fresh && it.Head != null)
            {
                pages[^1].Add((it.Head, y));
                y += it.Head.Height;
            }
            pages[^1].Add((it, y));
            y += it.Height;
            fresh = false;
        }
        return pages;
    }
}

/// <summary>The pages of the workup report and the binder: 800 layout units across on A4 or Letter (body type
/// near 10 pt on both), written as one vector PDF or drawn as a PNG for the preview.</summary>
internal static class PaperPages
{
    public const double PageW = 800, Margin = 48, FooterRoom = 64;

    public static double PageH(CardPaper paper) { var (w, h) = CardPapers.Points(paper); return PageW * h / w; }

    /// <summary>Layout units in a millimetre on the paper.</summary>
    public static double PerMm(CardPaper paper) => PageW / CardPapers.Points(paper).W * 72 / 25.4;

    public static void Write(Stream to, string title, string subject, CardPaper paper, int pages, Action<PaperInk, int, double> draw)
    {
        var (w, h) = CardPapers.Points(paper);
        using var doc = SKDocument.CreatePdf(to, new SKDocumentPdfMetadata
        {
            Title = title, Subject = subject, Creator = "Ogive", Producer = "Ogive", Creation = DateTime.Now, Modified = DateTime.Now,
        });
        for (int i = 0; i < Math.Max(1, pages); i++)
        {
            using (var canvas = doc.BeginPage(w, h))
            {
                canvas.Scale((float)(w / PageW));
                draw(new PaperInk(canvas), i, PageW * h / w);
            }
            doc.EndPage();
        }
        doc.Close();
    }

    public static byte[] Png(CardPaper paper, int pixelWidth, Action<PaperInk, double> draw, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var (w, h) = CardPapers.Points(paper);
        int pixelHeight = Math.Max(1, (int)Math.Round(pixelWidth * h / w));
        using var surface = SKSurface.Create(new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Rgba8888, SKAlphaType.Premul))
            ?? throw new InvalidOperationException("No surface for the paper preview.");
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        canvas.Scale((float)(pixelWidth / PageW));
        draw(new PaperInk(canvas), PageW * h / w);
        cancel.ThrowIfCancellationRequested();
        canvas.Flush();
        using var picture = surface.Snapshot();
        using var png = picture.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    /// <summary>The footer: a line on the left, "page x of y" on the right.</summary>
    public static void Footer(PaperInk ink, string text, int index, int pages, double h, double left = Margin)
    {
        double y = h - Margin + 6, inner = PageW - Margin - left;
        string page = Ogive.Core.Profiles.ProfileStamp.Page(Ogive.Core.Loc.F("Sturdy.PageOf", index + 1, pages));   // The profile on the print
        double room = inner - PaperInk.Width(page, Spec.Small) - 24;
        ink.Text(PaperInk.Ellipsis(text, Spec.Small, room), left, y, Spec.Small, PaperInk.P.TextFaint);
        ink.Text(page, PageW - Margin, y, Spec.Small, PaperInk.P.TextFaint, right: true);
    }

    /// <summary>Label and value pairs in two columns; returns the height.</summary>
    public static double Pairs(PaperInk ink, IReadOnlyList<(string Label, string Value)> pairs, double x, double y, double inner, bool draw = true)
    {
        double col = (inner - 24) / 2, lh = Math.Max(PaperInk.LineHeight(Spec.Small), PaperInk.LineHeight(Spec.Body)) + 4;
        double labelW = Math.Min(col * 0.42, pairs.Select(p => PaperInk.Width(p.Label, Spec.Small)).DefaultIfEmpty(0).Max() + 10);
        if (draw)
            for (int i = 0; i < pairs.Count; i++)
            {
                var (label, value) = pairs[i];
                double cx = x + (i % 2) * (col + 24), top = y + (i / 2) * lh;
                ink.Text(PaperInk.Ellipsis(label, Spec.Small, labelW - 8), cx, top + 1.5, Spec.Small, PaperInk.P.TextMuted);
                ink.Text(PaperInk.Ellipsis(value, Spec.Body, col - labelW), cx + labelW, top, Spec.Body, PaperInk.P.Text);
            }
        return (pairs.Count + 1) / 2 * lh;
    }

    /// <summary>Round numbers for an axis from lo to hi: about <paramref name="count"/> of them.</summary>
    public static List<double> Ticks(double lo, double hi, int count)
    {
        if (!(hi > lo)) return [lo];
        double raw = (hi - lo) / Math.Max(1, count), mag = Math.Pow(10, Math.Floor(Math.Log10(raw))), step = mag;
        foreach (var m in new[] { 1, 2, 2.5, 5, 10 }) { step = m * mag; if (step >= raw) break; }
        var list = new List<double>();
        for (double v = Math.Ceiling(lo / step) * step; v <= hi + step * 1e-9; v += step) list.Add(Math.Round(v / step) * step);
        return list;
    }
}
