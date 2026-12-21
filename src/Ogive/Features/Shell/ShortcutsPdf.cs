using Avalonia.Media;
using Ogive.Core;
using Ogive.Features.Card;
using SkiaSharp;
using Pal = Ogive.Design.Palette;

namespace Ogive.Features.Shell;

/// <summary>The keyboard sheet on paper, as a vector PDF (SkiaSharp's PDF document, as the
/// card and the checklists). The title, then each group's heading and its lines: what the keys do on the left, the keys
/// in boxes on the right, as the sheet draws them. The lines the sheet's filter keeps are the lines printed. A group's
/// heading never stands alone at the foot of a page; nothing is drawn smaller to fit (the page is 800 layout units
/// across). Pure Skia, so it is drawn off the screen's thread.</summary>
public static class ShortcutsPdf
{
    internal const double PageW = 800;
    const double Margin = 48, FooterRoom = 56, KeysW = 230, KeyPad = 7, KeyGap = 5, RowGap = 7;

    /// <summary>One row of the page: a group's heading, a line with its keys, or a note line (a line with no keys).</summary>
    public sealed record Row(string Text, IReadOnlyList<string> Keys, bool Heading);

    public static IReadOnlyList<Row> Rows(IReadOnlyList<ShortcutGroup> groups) =>
        groups.Where(g => g.Lines.Count > 0)
              .SelectMany(g => new[] { new Row(g.Title, [], true) }.Concat(g.Lines.Select(l => new Row(l.Text, l.Keys, false))))
              .ToList();

    static double PageH(CardPaper paper) { var (w, h) = CardPapers.Points(paper); return PageW * h / w; }

    /// <summary>Which rows each page holds: (first row, how many). Always one page at least.</summary>
    public static IReadOnlyList<(int From, int Count)> Pages(string title, IReadOnlyList<Row> rows, CardPaper paper)
    {
        var m = new Painter(null, Pal.Light);
        double bottom = PageH(paper) - FooterRoom, y = m.Top(title, false);
        var pages = new List<(int, int)>();
        int from = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            double need = m.RowHeight(rows[i]);
            if (rows[i].Heading && i + 1 < rows.Count) need += m.RowHeight(rows[i + 1]);
            if (y + need > bottom + 1e-9 && i > from) { pages.Add((from, i - from)); from = i; y = m.Top(title, true); }
            y += m.RowHeight(rows[i]);
        }
        pages.Add((from, rows.Count - from));
        return pages;
    }

    /// <summary>For the tests: every text the pages draw, page by page.</summary>
    internal static List<List<string>> PageTexts(string title, IReadOnlyList<ShortcutGroup> groups, CardPaper paper)
    {
        var rows = Rows(groups);
        var pages = Pages(title, rows, paper);
        return pages.Select((pg, i) =>
        {
            var seen = new List<string>();
            new Painter(null, Pal.Light) { Seen = seen.Add }.Draw(title, rows, i, pages.Count, pg.From, pg.Count, PageH(paper));
            return seen;
        }).ToList();
    }

    /// <summary>For the tests: each page's lowest drawn point and its height.</summary>
    internal static IReadOnlyList<(double Bottom, double Height)> PageFits(string title, IReadOnlyList<ShortcutGroup> groups, CardPaper paper)
    {
        var rows = Rows(groups);
        var pages = Pages(title, rows, paper);
        double h = PageH(paper);
        return pages.Select((pg, i) => (new Painter(null, Pal.Light).Draw(title, rows, i, pages.Count, pg.From, pg.Count, h), h)).ToList();
    }

    /// <summary>Writes the PDF whole or not at all.</summary>
    public static void Write(string title, IReadOnlyList<ShortcutGroup> groups, string path, CardPaper paper) =>
        CardPdf.Replace(path, file => Write(title, groups, file, paper));

    public static byte[] ToBytes(string title, IReadOnlyList<ShortcutGroup> groups, CardPaper paper)
    {
        using var ms = new MemoryStream();
        Write(title, groups, ms, paper);
        return ms.ToArray();
    }

    static void Write(string title, IReadOnlyList<ShortcutGroup> groups, Stream to, CardPaper paper)
    {
        var (w, h) = CardPapers.Points(paper);
        var rows = Rows(groups);
        var pages = Pages(title, rows, paper);
        using var doc = SKDocument.CreatePdf(to, new SKDocumentPdfMetadata { Title = title, Creator = "Ogive", Producer = "Ogive", Creation = DateTime.Now, Modified = DateTime.Now });
        for (int i = 0; i < pages.Count; i++)
        {
            using (var canvas = doc.BeginPage(w, h))
            {
                canvas.Scale((float)(w / PageW));
                new Painter(canvas, Pal.Light).Draw(title, rows, i, pages.Count, pages[i].From, pages[i].Count, PageW * h / w);
            }
            doc.EndPage();
        }
        doc.Close();
    }

    readonly record struct Spec(double Size, FontWeight Weight = FontWeight.Normal, double Spacing = 0);

    /// <summary>Draws a page; with no canvas it only measures (the paging and the tests).</summary>
    sealed class Painter(SKCanvas? c, Pal p)
    {
        public Action<string>? Seen { get; init; }

        static readonly Spec Title = new(24, FontWeight.SemiBold), Body = new(13), Strong = new(14, FontWeight.SemiBold),
            Key = new(12, FontWeight.SemiBold), Small = new(10.5);

        const double Inner = PageW - 2 * Margin, TextW = Inner - KeysW - 16;
        const int MaxLines = 3;

        static SKColor Col(Color k) => new(k.R, k.G, k.B, k.A);

        static IEnumerable<(string Text, SKTypeface Face)> Runs(string text, SKTypeface main)
        {
            text = Format.Plain(text);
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
            foreach (var (t, face) in Runs(text, CardPdf.Faces.Get(s.Weight))) { using var f = Font(face, s.Size); w += f.MeasureText(t); }
            return w;
        }

        void Text(string text, double x, double y, Spec s, Color colour)
        {
            if (text.Length == 0) return;
            Seen?.Invoke(text);
            if (c == null) return;
            using var paint = new SKPaint { Color = Col(colour), IsAntialias = true };
            double cx = x;
            foreach (var (t, face) in Runs(text, CardPdf.Faces.Get(s.Weight)))
            {
                using var f = Font(face, s.Size);
                c.DrawText(t, (float)cx, (float)(y - f.Metrics.Ascent), SKTextAlign.Left, f, paint);
                cx += f.MeasureText(t);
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
            foreach (var word in (text ?? "").Split(' '))
            {
                string tryLine = line.Length == 0 ? word : line + " " + word;
                if (Width(tryLine, s) <= max) { line = tryLine; continue; }
                if (line.Length > 0) lines.Add(line);
                string rest = word;   // a word wider than the line, or a language without spaces, breaks between characters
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

        /// <summary>The keys of a line in rows no wider than the keys' column (a long chord takes two rows).</summary>
        static List<List<string>> KeyRows(IReadOnlyList<string> keys)
        {
            var rows = new List<List<string>> { new() };
            double x = 0;
            foreach (var k in keys)
            {
                double w = Width(k, Key) + 2 * KeyPad;
                if (x > 0 && x + w > KeysW) { rows.Add([]); x = 0; }
                rows[^1].Add(k);
                x += w + KeyGap;
            }
            return rows;
        }

        static double KeyH => LineHeight(Key) + 6;

        public double RowHeight(Row r)
        {
            if (r.Heading) return 12 + LineHeight(Strong) + 6;
            double text = Wrap(r.Text, Body, r.Keys.Count == 0 ? Inner : TextW, MaxLines).Count * LineHeight(Body);
            double keys = r.Keys.Count == 0 ? 0 : KeyRows(r.Keys).Count * (KeyH + 3) - 3;
            return Math.Max(text, keys) + RowGap;
        }

        /// <summary>The page's head (the title, or "continued" on the later pages); returns the y below it.</summary>
        public double Top(string title, bool more)
        {
            double y = Margin;
            if (more) { Text(Ellipsis(Loc.F("CardExtra.Continued", title), Strong, Inner), Margin, y, Strong, p.Text); return y + LineHeight(Strong) + 10; }
            foreach (var l in Wrap(title, Title, Inner, 2)) { Text(l, Margin, y, Title, p.Text); y += LineHeight(Title); }
            return y + 8;
        }

        /// <summary>Draws a page; returns its lowest drawn point.</summary>
        public double Draw(string title, IReadOnlyList<Row> rows, int page, int pages, int from, int count, double pageH)
        {
            if (c != null) c.Clear(SKColors.White);
            double y = Top(title, page > 0), low = y;
            for (int i = from; i < from + count; i++)
            {
                var r = rows[i];
                double h = RowHeight(r);
                if (r.Heading)
                {
                    Text(Ellipsis(r.Text, Strong, Inner), Margin, y + 12, Strong, p.Text);
                    Rule(y + 12 + LineHeight(Strong) + 2);
                }
                else
                {
                    double tw = r.Keys.Count == 0 ? Inner : TextW;
                    var colour = r.Keys.Count == 0 ? p.TextMuted : p.Text;
                    double ty = y;
                    foreach (var l in Wrap(r.Text, Body, tw, MaxLines)) { Text(l, Margin, ty, Body, colour); ty += LineHeight(Body); }
                    double ky = y;
                    foreach (var kr in KeyRows(r.Keys))
                    {
                        double kx = PageW - Margin - kr.Sum(k => Width(k, Key) + 2 * KeyPad) - KeyGap * (kr.Count - 1);
                        foreach (var k in kr)
                        {
                            double kw = Width(k, Key) + 2 * KeyPad;
                            KeyBox(kx, ky - 2, kw, KeyH);
                            Text(k, kx + KeyPad, ky + 1, Key, p.Text);
                            kx += kw + KeyGap;
                        }
                        ky += KeyH + 3;
                    }
                }
                y += h;
                low = y;
            }
            if (pages > 1)
            {
                string foot = Loc.F("Sturdy.PageOf", page + 1, pages);
                Text(foot, Margin, pageH - FooterRoom + 20, Small, p.TextMuted);
                low = Math.Max(low, pageH - FooterRoom + 20 + LineHeight(Small));
            }
            return low;
        }

        void Rule(double y)
        {
            if (c == null) return;
            using var paint = new SKPaint { Color = Col(p.Border), IsAntialias = true, StrokeWidth = 1, Style = SKPaintStyle.Stroke };
            c.DrawLine((float)Margin, (float)y, (float)(PageW - Margin), (float)y, paint);
        }

        void KeyBox(double x, double y, double w, double h)
        {
            if (c == null) return;
            using var paint = new SKPaint { Color = Col(p.BorderStrong), IsAntialias = true, StrokeWidth = 1, Style = SKPaintStyle.Stroke };
            c.DrawRoundRect(new SKRoundRect(new SKRect((float)x, (float)y, (float)(x + w), (float)(y + h)), 4), paint);
        }
    }

}
