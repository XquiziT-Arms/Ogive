using Avalonia.Media;
using Ogive.Features.Card;
using SkiaSharp;
using Pal = Ogive.Design.Palette;

namespace Ogive.Features.Downrange;

/// <summary>What the printed dope card holds, every text already in the user's language and units.</summary>
public sealed record DownrangeSheet(
    string Heading,
    string LoadTitle,
    string VelocityLine,
    IReadOnlyList<string> Conditions,
    string ZeroText,
    string TransonicText,
    IReadOnlyList<string> Heads,
    IReadOnlyList<string[]> Rows,
    IReadOnlyList<bool> Subsonic,
    string SpreadHeading,
    string SpreadSummary,
    IReadOnlyList<string> SpreadHeads,
    IReadOnlyList<string[]> SpreadRows,
    IReadOnlyList<string> Notes,
    string Footer);

/// <summary>The dope card, as a vector PDF (SkiaSharp's PDF document, as the card and the spreads
/// summary): the load, the muzzle velocity and where it comes from, the conditions, the trajectory table (its head repeated
/// on every page, rows below Mach 1 shaded), the vertical spread when one was run, and the notes (model estimate, not load
/// data, no hold advice). It runs onto as many pages as the rows need, each with "page n of m". The page is 800 layout
/// units across on A4 and Letter alike. Pure Skia, so it is drawn off the screen's thread.</summary>
public static class DownrangePdf
{
    internal const double PageW = 800;
    internal const double Margin = 48, FooterRoom = 64;

    static double PageH(CardPaper paper) { var (w, h) = CardPapers.Points(paper); return PageW * h / w; }

    /// <summary>For the tests: the lowest point drawn above the footer on each page, and the page height.</summary>
    internal static (IReadOnlyList<double> Bottoms, double Height) PageFit(DownrangeSheet sheet, CardPaper paper)
    {
        double h = PageH(paper);
        var painter = new Painter(Pal.Light);
        painter.Flow(sheet, h, null, 0);
        return (painter.Bottoms, h);
    }

    /// <summary>For the tests: every text the pages draw, in order.</summary>
    internal static List<string> PageTexts(DownrangeSheet sheet, CardPaper paper)
    {
        var texts = new List<string>();
        double h = PageH(paper);
        int total = new Painter(Pal.Light).Flow(sheet, h, null, 0);
        new Painter(Pal.Light) { Seen = texts.Add }.Flow(sheet, h, null, total);
        return texts;
    }

    /// <summary>Writes the PDF whole or not at all (a new file beside it, then moved over it, as the card).</summary>
    public static void Write(DownrangeSheet sheet, string path, CardPaper paper) => CardPdf.Replace(path, file => Write(sheet, file, paper));

    public static byte[] ToBytes(DownrangeSheet sheet, CardPaper paper)
    {
        using var ms = new MemoryStream();
        Write(sheet, ms, paper);
        return ms.ToArray();
    }

    static void Write(DownrangeSheet sheet, Stream to, CardPaper paper)
    {
        var (w, h) = CardPapers.Points(paper);
        double ph = PageW * h / w;
        int total = new Painter(Pal.Light).Flow(sheet, ph, null, 0);
        using var doc = SKDocument.CreatePdf(to, new SKDocumentPdfMetadata
        {
            Title = sheet.Heading, Subject = sheet.LoadTitle, Creator = "Ogive", Producer = "Ogive", Creation = DateTime.Now, Modified = DateTime.Now,
        });
        bool open = false;
        SKCanvas Next()
        {
            if (open) doc.EndPage();
            var canvas = doc.BeginPage(w, h);
            canvas.Scale((float)(w / PageW));
            open = true;
            return canvas;
        }
        new Painter(Pal.Light).Flow(sheet, ph, Next, total);
        if (open) doc.EndPage();
        doc.Close();
    }

    readonly record struct Spec(double Size, FontWeight Weight = FontWeight.Normal, double Spacing = 0);

    /// <summary>Lays the pages out; with no page source it only measures (the page count and the tests).</summary>
    sealed class Painter(Pal p)
    {
        SKCanvas? c;
        Func<SKCanvas>? _next;
        int _page, _total;
        double _h;

        public Action<string>? Seen { get; init; }
        public List<double> Bottoms { get; } = [];

        static readonly Spec Title = new(22, FontWeight.SemiBold, -0.3), Body = new(12.5), Strong = new(12.5, FontWeight.SemiBold),
            Small = new(11), Cell = new(11), Head = new(9, FontWeight.SemiBold), Micro = new(9.5, FontWeight.SemiBold, 0.8);

        const double Inner = PageW - 2 * Margin;

        static SKColor Col(Color k) => new(k.R, k.G, k.B, k.A);

        // ── type (the card's faces: Inter, and the window's fallbacks for other scripts), as the spreads summary sets it ──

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

        static double LineHeight(Spec s)
        {
            using var f = Font(CardPdf.Faces.Get(s.Weight), s.Size);
            var m = f.Metrics;
            return -m.Ascent + m.Descent + m.Leading;
        }

        static double Width(string text, Spec s)
        {
            double w = 0;
            foreach (var (t, face) in Runs(text, CardPdf.Faces.Get(s.Weight)))
            {
                using var f = Font(face, s.Size);
                w += f.MeasureText(t) + s.Spacing * new System.Globalization.StringInfo(t).LengthInTextElements;
            }
            return w;
        }

        void Text(string text, double x, double y, Spec s, Color colour, bool right = false)
        {
            if (text.Length == 0) return;
            Seen?.Invoke(text);
            if (c == null) return;
            if (right) x -= Width(text, s);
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

        static string Ellipsis(string text, Spec s, double max)
        {
            if (Width(text, s) <= max) return text;
            while (text.Length > 0 && Width(text + "…", s) > max) text = text[..^1];
            return text + "…";
        }

        static List<string> Wrap(string text, Spec s, double max, int maxLines)
        {
            var lines = new List<string>();
            string line = "";
            foreach (var word in (text ?? "").Replace('\n', ' ').Split(' '))
            {
                string tryLine = line.Length == 0 ? word : line + " " + word;
                if (Width(tryLine, s) <= max) { line = tryLine; continue; }
                if (line.Length > 0) lines.Add(line);
                string rest = word;
                while (rest.Length > 1 && Width(rest, s) > max && lines.Count <= maxLines)
                {
                    int n = 1;
                    while (n < rest.Length && Width(rest[..(n + 1)], s) <= max) n++;
                    lines.Add(rest[..n]);
                    rest = rest[n..];
                }
                line = rest;
            }
            lines.Add(line);
            if (lines.Count > maxLines) { lines = lines.Take(maxLines).ToList(); lines[^1] += "…"; }
            return lines.Select(l => Ellipsis(l, s, max)).ToList();
        }

        void Line(double x0, double y0, double x1, double y1, Color colour, double width)
        {
            if (c == null) return;
            using var paint = new SKPaint { Color = Col(colour), IsAntialias = true, StrokeWidth = (float)width, Style = SKPaintStyle.Stroke };
            c.DrawLine((float)x0, (float)y0, (float)x1, (float)y1, paint);
        }

        void Fill(double x, double y, double w, double h, Color colour)
        {
            if (c == null || !(w > 0) || !(h > 0)) return;
            using var paint = new SKPaint { Color = Col(colour), IsAntialias = true, Style = SKPaintStyle.Fill };
            c.DrawRect(new SKRect((float)x, (float)y, (float)(x + w), (float)(y + h)), paint);
        }

        // ── pages ──

        double Bottom => _h - FooterRoom;

        void Begin()
        {
            _page++;
            c = _next?.Invoke();
        }

        void End(DownrangeSheet s, double y)
        {
            Bottoms.Add(y);
            double fy = _h - Margin + 6;
            string page = Core.Profiles.ProfileStamp.Page(Loc.F("Sturdy.PageOf", _page, Math.Max(_total, _page)));   // The profile on the print
            double room = Inner - Width(page, Small) - 24;
            Text(Ellipsis(s.Footer, Small, room), Margin, fy, Small, p.TextFaint);
            Text(page, Margin + Inner, fy, Small, p.TextFaint, right: true);
        }

        /// <summary>Ends the page and starts the next when <paramref name="need"/> does not fit under <paramref name="y"/>;
        /// a page after the first starts with the load's name, small.</summary>
        double Room(DownrangeSheet s, double y, double need)
        {
            if (y + need <= Bottom) return y;
            End(s, y);
            Begin();
            y = Margin;
            Text(Ellipsis($"{s.Heading} · {s.LoadTitle}", Small, Inner), Margin, y, Small, p.TextMuted);
            return y + LineHeight(Small) + 10;
        }

        double Heading(DownrangeSheet s, double y)
        {
            Text(Ellipsis(s.Heading.ToUpper(Loc.Culture), Micro, Inner), Margin, y, Micro, p.TextMuted);
            y += LineHeight(Micro) + 6;
            foreach (var l in Wrap(s.LoadTitle, Title, Inner, 2)) { Text(l, Margin, y, Title, p.Text); y += LineHeight(Title); }
            y += 4;
            foreach (var l in Wrap(s.VelocityLine, Strong, Inner, 2)) { Text(l, Margin, y, Strong, p.Text); y += LineHeight(Strong); }
            y += 2;
            foreach (var t in s.Conditions)
                foreach (var l in Wrap(t, Body, Inner, 2)) { Text(l, Margin, y, Body, p.TextMuted); y += LineHeight(Body); }
            foreach (var t in new[] { s.ZeroText, s.TransonicText })
                foreach (var l in Wrap(t, Body, Inner, 2)) { Text(l, Margin, y, Body, p.Text); y += LineHeight(Body); }
            return y + 12;
        }

        /// <summary>A table: the head (wrapped to two lines, right-aligned), repeated on each page, and the rows.</summary>
        double Table(DownrangeSheet s, double y, IReadOnlyList<string> heads, IReadOnlyList<string[]> rows, IReadOnlyList<bool>? shaded)
        {
            int cols = Math.Max(1, heads.Count);
            double colW = Inner / cols, headH = 2 * LineHeight(Head) + 6, rowH = LineHeight(Cell) + 5;
            double DrawHead(double y0)
            {
                for (int i = 0; i < heads.Count; i++)
                {
                    var lines = Wrap(heads[i], Head, colW - 6, 2);
                    double ly = y0 + (2 - lines.Count) * LineHeight(Head);
                    foreach (var l in lines) { Text(l, Margin + colW * (i + 1) - 3, ly, Head, p.TextMuted, right: true); ly += LineHeight(Head); }
                }
                y0 += headH;
                Line(Margin, y0, Margin + Inner, y0, p.Text, 1);
                return y0;
            }
            y = DrawHead(Room(s, y, headH + rowH));
            for (int r = 0; r < rows.Count; r++)
            {
                double ny = Room(s, y, rowH);
                if (ny != y) y = DrawHead(ny);
                if (shaded != null && r < shaded.Count && shaded[r]) Fill(Margin, y, Inner, rowH, p.Grid);
                var cells = rows[r];
                for (int i = 0; i < cols && i < cells.Length; i++)
                    Text(Ellipsis(cells[i].Length > 0 ? cells[i] : "–", Cell, colW - 6), Margin + colW * (i + 1) - 3, y + 2.5, i == 0 ? new Spec(11, FontWeight.SemiBold) : Cell, p.Text, right: true);
                y += rowH;
                Line(Margin, y, Margin + Inner, y, p.Border, 0.5);
            }
            return y + 14;
        }

        double Para(DownrangeSheet s, double y, string text, Spec spec, Color colour, int maxLines)
        {
            if (text.Length == 0) return y;
            var lines = Wrap(text, spec, Inner, maxLines);
            y = Room(s, y, lines.Count * LineHeight(spec));
            foreach (var l in lines) { Text(l, Margin, y, spec, colour); y += LineHeight(spec); }
            return y;
        }

        /// <summary>Lays out (and with a page source draws) every page; returns how many there are.</summary>
        public int Flow(DownrangeSheet s, double h, Func<SKCanvas>? next, int total)
        {
            _h = h;
            _next = next;
            _total = total;
            Begin();
            double y = Heading(s, Margin);
            y = Table(s, y, s.Heads, s.Rows, s.Subsonic);
            if (s.SpreadRows.Count > 0)
            {
                y = Room(s, y, LineHeight(Micro) + LineHeight(Body) + 60);
                Text(Ellipsis(s.SpreadHeading.ToUpper(Loc.Culture), Micro, Inner), Margin, y, Micro, p.TextMuted);
                y += LineHeight(Micro) + 4;
                y = Para(s, y, s.SpreadSummary, Body, p.Text, 3) + 6;
                y = Table(s, y, s.SpreadHeads, s.SpreadRows, null);
            }
            foreach (var n in s.Notes) y = Para(s, y, n, Small, p.TextMuted, 4) + 3;
            End(s, y);
            return _page;
        }
    }
}
