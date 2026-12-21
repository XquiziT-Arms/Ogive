using Avalonia.Media;
using Ogive.Core;
using Ogive.Features.Card;
using SkiaSharp;
using Pal = Ogive.Design.Palette;

namespace Ogive.Features.Plan;

/// <summary>One row of the tally grid: the shot's place in the firing order, its charge as shown and which of that
/// charge's shots it is. <see cref="NewCharge"/>: the charge changes here (a plan in sequence draws a firmer rule).</summary>
public sealed record PlanSheetRow(int Number, string Charge, string Shot, bool NewCharge);

/// <summary>What the printed plan holds, every text already in the user's language and units.</summary>
public sealed record PlanSheet(
    string Title,
    string LoadTitle,
    IReadOnlyList<(string Label, string Value)> Summary,
    string OrderText,
    string CountText,
    string VelocityHead,
    string Footer,
    IReadOnlyList<PlanSheetRow> Rows);

/// <summary>The range test plan as a vector PDF (SkiaSharp's PDF document, as the load card). The first page has
/// the load summary, blank date, rifle and conditions boxes to fill in by hand, the order (with its seed) and the tally
/// grid; the grid goes on over as many pages as it needs, each with its heading again. Nothing is ever drawn smaller to
/// fit: the page is always 800 layout units across (body type near 10 pt on A4 and Letter alike), and the rows a page
/// does not hold go to the next one. Pure Skia, so it is drawn off the screen's thread.</summary>
public static class PlanPdf
{
    internal const double PageW = 800;
    internal const double Margin = 48, RowH = 26, FooterRoom = 64;

    /// <summary>The grid's columns, as fractions of the page's inner width: #, charge, shot, velocity, notes.</summary>
    static readonly double[] Columns = [0.065, 0.2, 0.11, 0.2, 0.425];

    static double PageH(CardPaper paper) { var (w, h) = CardPapers.Points(paper); return PageW * h / w; }

    // ── pages ────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Which rows each page holds: (first row, how many). Always one page at least.</summary>
    public static IReadOnlyList<(int From, int Count)> Pages(PlanSheet sheet, CardPaper paper)
    {
        double h = PageH(paper), bottom = h - FooterRoom;
        int first = Math.Max(1, (int)Math.Floor((bottom - new Painter(null, Pal.Light).FirstTop(sheet)) / RowH + 1e-9));
        int more = Math.Max(1, (int)Math.Floor((bottom - new Painter(null, Pal.Light).MoreTop(sheet)) / RowH + 1e-9));
        var pages = new List<(int, int)>();
        int at = 0, n = sheet.Rows.Count;
        pages.Add((0, Math.Min(first, n)));
        at = Math.Min(first, n);
        while (at < n) { int take = Math.Min(more, n - at); pages.Add((at, take)); at += take; }
        return pages;
    }

    public static int PageCount(PlanSheet sheet, CardPaper paper) => Pages(sheet, paper).Count;

    /// <summary>For the tests: each page's lowest drawn point and its height (nothing may run into the footer or past the edge).</summary>
    internal static IReadOnlyList<(double Bottom, double Height)> PageFits(PlanSheet sheet, CardPaper paper)
    {
        var pages = Pages(sheet, paper);
        double h = PageH(paper);
        return pages.Select((pg, i) => (new Painter(null, Pal.Light).Draw(sheet, i, pages.Count, pg.From, pg.Count, h), h)).ToList();
    }

    /// <summary>For the tests: every text a page draws.</summary>
    internal static List<string> PageTexts(PlanSheet sheet, CardPaper paper, int index)
    {
        var pages = Pages(sheet, paper);
        var pg = pages[Math.Clamp(index, 0, pages.Count - 1)];
        var texts = new List<string>();
        new Painter(null, Pal.Light) { Seen = texts.Add }.Draw(sheet, index, pages.Count, pg.From, pg.Count, PageH(paper));
        return texts;
    }

    // ── output ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Writes the PDF whole or not at all (a new file beside it, then moved over it, as the card).</summary>
    public static void Write(PlanSheet sheet, string path, CardPaper paper) => CardPdf.Replace(path, file => Write(sheet, file, paper));

    public static byte[] ToBytes(PlanSheet sheet, CardPaper paper)
    {
        using var ms = new MemoryStream();
        Write(sheet, ms, paper);
        return ms.ToArray();
    }

    static void Write(PlanSheet sheet, Stream to, CardPaper paper)
    {
        var (w, h) = CardPapers.Points(paper);
        var pages = Pages(sheet, paper);
        using var doc = SKDocument.CreatePdf(to, new SKDocumentPdfMetadata
        {
            Title = sheet.Title, Subject = sheet.LoadTitle, Creator = "Ogive", Producer = "Ogive", Creation = DateTime.Now, Modified = DateTime.Now,
        });
        for (int i = 0; i < pages.Count; i++)
        {
            using (var canvas = doc.BeginPage(w, h))
            {
                canvas.Scale((float)(w / PageW));
                new Painter(canvas, Pal.Light).Draw(sheet, i, pages.Count, pages[i].From, pages[i].Count, PageW * h / w);
            }
            doc.EndPage();
        }
        doc.Close();
    }

    /// <summary>One page as the PDF draws it, a PNG <paramref name="pixelWidth"/> wide on white paper (the sheet's preview).</summary>
    public static byte[] PagePng(PlanSheet sheet, CardPaper paper, int index, int pixelWidth, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        var (w, h) = CardPapers.Points(paper);
        var pages = Pages(sheet, paper);
        index = Math.Clamp(index, 0, pages.Count - 1);
        int pixelHeight = Math.Max(1, (int)Math.Round(pixelWidth * h / w));
        using var surface = SKSurface.Create(new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Rgba8888, SKAlphaType.Premul))
            ?? throw new InvalidOperationException("No surface for the plan preview.");
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        canvas.Scale((float)(pixelWidth / PageW));
        new Painter(canvas, Pal.Light).Draw(sheet, index, pages.Count, pages[index].From, pages[index].Count, PageW * h / w);
        cancel.ThrowIfCancellationRequested();
        canvas.Flush();
        using var picture = surface.Snapshot();
        using var png = picture.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    // ── the page ─────────────────────────────────────────────────────────────────────────────────────────────

    readonly record struct Spec(double Size, FontWeight Weight = FontWeight.Normal, double Spacing = 0);

    /// <summary>Draws a page; with no canvas it only measures (the paging and the tests).</summary>
    sealed class Painter(SKCanvas? c, Pal p)
    {
        public Action<string>? Seen { get; init; }

        static readonly Spec Title = new(24, FontWeight.SemiBold, -0.3), Body = new(13), Strong = new(13, FontWeight.SemiBold),
            Small = new(11.5), Micro = new(10, FontWeight.SemiBold, 0.8);

        const double Inner = PageW - 2 * Margin;

        static SKColor Col(Color k) => new(k.R, k.G, k.B, k.A);

        // ── type (the card's faces: Inter, and the window's fallbacks for other scripts) ──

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

        /// <summary>The text in lines no wider than <paramref name="max"/>, at most <paramref name="maxLines"/> (the last cut with "…").</summary>
        static List<string> Wrap(string text, Spec s, double max, int maxLines)
        {
            var lines = new List<string>();
            string line = "";
            foreach (var word in (text ?? "").Replace('\n', ' ').Split(' '))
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

        void Box(double x, double y, double w, double h, Color colour, double width = 1)
        {
            if (c == null) return;
            using var paint = new SKPaint { Color = Col(colour), IsAntialias = true, StrokeWidth = (float)width, Style = SKPaintStyle.Stroke };
            c.DrawRoundRect(new SKRoundRect(new SKRect((float)x, (float)y, (float)(x + w), (float)(y + h)), 4), paint);
        }

        // ── parts ──

        /// <summary>The page heading and title; returns the y below them.</summary>
        double Heading(PlanSheet s, bool more, double y)
        {
            Text(Loc.T("Plan.Pdf.Heading").ToUpper(Loc.Culture), Margin, y, Micro, p.TextMuted);
            y += LineHeight(Micro) + 6;
            if (more)
            {
                Text(Ellipsis(Loc.F("CardExtra.Continued", s.Title), Strong, Inner), Margin, y, Strong, p.Text);
                return y + LineHeight(Strong) + 14;
            }
            foreach (var l in Wrap(s.Title, Title, Inner, 2)) { Text(l, Margin, y, Title, p.Text); y += LineHeight(Title); }
            y += 2;
            if (s.LoadTitle.Length > 0) { Text(Ellipsis(s.LoadTitle, Body, Inner), Margin, y, Body, p.TextMuted); y += LineHeight(Body); }
            return y + 14;
        }

        /// <summary>The load summary in two columns of label and value.</summary>
        double Summary(PlanSheet s, double y)
        {
            double col = (Inner - 24) / 2, lh = Math.Max(LineHeight(Small), LineHeight(Body)) + 4;
            double labelW = Math.Min(col * 0.42, s.Summary.Select(x => Width(x.Label, Small)).DefaultIfEmpty(0).Max() + 10);
            for (int i = 0; i < s.Summary.Count; i++)
            {
                var (label, value) = s.Summary[i];
                double x = Margin + (i % 2) * (col + 24), top = y + (i / 2) * lh;
                Text(Ellipsis(label, Small, labelW - 8), x, top + 1.5, Small, p.TextMuted);
                Text(Ellipsis(value, Body, col - labelW), x + labelW, top, Body, p.Text);
            }
            return y + (s.Summary.Count + 1) / 2 * lh + (s.Summary.Count > 0 ? 12 : 0);
        }

        /// <summary>The boxes filled in by hand: date and rifle, then the conditions with three lines to write on.</summary>
        double Blanks(double y)
        {
            double gap = 16, dateW = Inner * 0.32, rifleW = Inner - dateW - gap, lh = LineHeight(Micro);
            Text(Loc.T("Plan.Pdf.Date").ToUpper(Loc.Culture), Margin, y, Micro, p.TextMuted);
            Text(Loc.T("Plan.Pdf.Rifle").ToUpper(Loc.Culture), Margin + dateW + gap, y, Micro, p.TextMuted);
            y += lh + 4;
            Box(Margin, y, dateW, 30, p.BorderStrong);
            Box(Margin + dateW + gap, y, rifleW, 30, p.BorderStrong);
            y += 30 + 12;
            Text(Loc.T("Plan.Pdf.Conditions").ToUpper(Loc.Culture), Margin, y, Micro, p.TextMuted);
            y += lh + 4;
            const double condH = 84;
            Box(Margin, y, Inner, condH, p.BorderStrong);
            for (int i = 1; i < 3; i++) Line(Margin + 10, y + i * condH / 3, Margin + Inner - 10, y + i * condH / 3, p.Border, 0.75);
            return y + condH + 16;
        }

        /// <summary>The order (with its seed) and how many shots.</summary>
        double Order(PlanSheet s, double y)
        {
            foreach (var l in Wrap(s.OrderText, Strong, Inner, 2)) { Text(l, Margin, y, Strong, p.Text); y += LineHeight(Strong); }
            if (s.CountText.Length > 0) { Text(Ellipsis(s.CountText, Small, Inner), Margin, y + 1, Small, p.TextMuted); y += LineHeight(Small) + 1; }
            return y + 10;
        }

        double[] ColumnX()
        {
            var xs = new double[Columns.Length + 1];
            xs[0] = Margin;
            for (int i = 0; i < Columns.Length; i++) xs[i + 1] = xs[i] + Columns[i] * Inner;
            return xs;
        }

        /// <summary>The grid's heading row.</summary>
        double GridHead(PlanSheet s, double y)
        {
            var xs = ColumnX();
            string[] heads = [Loc.T("Plan.Pdf.Number"), Loc.T("Plan.Pdf.Charge"), Loc.T("Plan.Pdf.Shot"), s.VelocityHead, Loc.T("Plan.Pdf.Notes")];
            for (int i = 0; i < heads.Length; i++)
                Text(Ellipsis(heads[i].ToUpper(Loc.Culture), Micro, xs[i + 1] - xs[i] - 12), xs[i] + 6, y, Micro, p.TextMuted);
            y += LineHeight(Micro) + 6;
            Line(Margin, y, Margin + Inner, y, p.Text, 1.2);
            return y;
        }

        /// <summary>The rows: number, charge and shot printed, velocity and notes left blank to write in.</summary>
        double Grid(PlanSheet s, int from, int count, double y)
        {
            var xs = ColumnX();
            double top = y, pad = (RowH - LineHeight(Body)) / 2;
            for (int r = from; r < from + count && r < s.Rows.Count; r++)
            {
                var row = s.Rows[r];
                if (r > from) Line(Margin, y, Margin + Inner, y, row.NewCharge ? p.TextMuted : p.Border, row.NewCharge ? 1 : 0.6);
                Text(row.Number.ToString(Loc.Culture), xs[1] - 8, y + pad, Body, p.TextMuted, right: true);
                Text(Ellipsis(row.Charge, Strong, xs[2] - xs[1] - 12), xs[1] + 6, y + pad, Strong, p.Text);
                Text(Ellipsis(row.Shot, Body, xs[3] - xs[2] - 12), xs[2] + 6, y + pad, Body, p.Text);
                y += RowH;
            }
            if (count > 0)
            {
                Line(Margin, y, Margin + Inner, y, p.TextMuted, 1);
                // the writing columns stand apart
                for (int i = 3; i < xs.Length - 1; i++) Line(xs[i], top, xs[i], y, p.Border, 0.6);
            }
            return y;
        }

        void Footer(PlanSheet s, int index, int pages, double h)
        {
            double y = h - Margin + 6;
            string page = Core.Profiles.ProfileStamp.Page(Loc.F("Sturdy.PageOf", index + 1, pages));   // The profile on the print
            double room = Inner - Width(page, Small) - 24;
            Text(Ellipsis(s.Footer, Small, room), Margin, y, Small, p.TextFaint);
            Text(page, Margin + Inner, y, Small, p.TextFaint, right: true);
        }

        public double FirstTop(PlanSheet s) => GridHead(s, Order(s, Blanks(Summary(s, Heading(s, false, Margin)))));
        public double MoreTop(PlanSheet s) => GridHead(s, Heading(s, true, Margin));

        /// <summary>Draws page <paramref name="index"/>; returns the lowest point drawn above the footer.</summary>
        public double Draw(PlanSheet s, int index, int pages, int from, int count, double h)
        {
            double y = index == 0 ? FirstTop(s) : MoreTop(s);
            y = Grid(s, from, count, y);
            Footer(s, index, pages, h);
            return y;
        }
    }
}
