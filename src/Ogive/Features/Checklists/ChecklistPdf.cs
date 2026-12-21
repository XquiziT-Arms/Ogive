using Avalonia.Media;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Card;
using SkiaSharp;
using Pal = Ogive.Design.Palette;

namespace Ogive.Features.Checklists;

/// <summary>One line of the printed list: a step with its tick box (ticked when the run ticked it), a heading, the powder
/// check (a step with a line for the powder on the bench) or the run's notes.</summary>
public sealed record ChecklistSheetRow(string Text, string Kind, bool Done = false, string Extra = "")
{
    public const string Notes = "notes";
}

/// <summary>What the printed list holds, every text already in the user's language. <see cref="Fields"/> are the date,
/// batch and load: a value printed, or an empty value for a box to fill in by hand.</summary>
public sealed record ChecklistSheet(
    string Title,
    string Subtitle,
    IReadOnlyList<(string Label, string Value)> Fields,
    string Note,
    string Footer,
    IReadOnlyList<ChecklistSheetRow> Rows);

/// <summary>A checklist or one run of it as a vector PDF (SkiaSharp's PDF document, as the card and the test
/// plan). The first page has the date, batch and load boxes (filled for a run, blank for a list to tick by hand), then
/// the steps, each with its tick box; the steps go on over as many pages as they need, a heading never left alone at the
/// foot of a page. Nothing is drawn smaller to fit: the page is 800 layout units across, and a line a page does not hold
/// goes to the next one. Pure Skia, so it is drawn off the screen's thread.</summary>
public static class ChecklistPdf
{
    internal const double PageW = 800;
    internal const double Margin = 48, FooterRoom = 64, BoxSize = 14, StepGap = 9;
    const int MaxStepLines = 4, MaxNoteLines = 12;

    static double PageH(CardPaper paper) { var (w, h) = CardPapers.Points(paper); return PageW * h / w; }

    // ── pages ────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Which rows each page holds: (first row, how many). Always one page at least. A heading whose next line
    /// would not fit under it starts the next page.</summary>
    public static IReadOnlyList<(int From, int Count)> Pages(ChecklistSheet sheet, CardPaper paper)
    {
        var m = new Painter(null, Pal.Light);
        double bottom = PageH(paper) - FooterRoom;
        var pages = new List<(int, int)>();
        int from = 0, n = sheet.Rows.Count;
        double y = m.FirstTop(sheet);
        for (int i = 0; i < n; i++)
        {
            double need = m.RowHeight(sheet.Rows[i]);
            if (sheet.Rows[i].Kind == ChecklistStep.Heading && i + 1 < n) need += m.RowHeight(sheet.Rows[i + 1]);
            if (y + need > bottom + 1e-9 && i > from)
            {
                pages.Add((from, i - from));
                from = i;
                y = m.MoreTop(sheet);
            }
            y += m.RowHeight(sheet.Rows[i]);
        }
        pages.Add((from, n - from));
        return pages;
    }

    public static int PageCount(ChecklistSheet sheet, CardPaper paper) => Pages(sheet, paper).Count;

    /// <summary>For the tests: each page's lowest drawn point and its height.</summary>
    internal static IReadOnlyList<(double Bottom, double Height)> PageFits(ChecklistSheet sheet, CardPaper paper)
    {
        var pages = Pages(sheet, paper);
        double h = PageH(paper);
        return pages.Select((pg, i) => (new Painter(null, Pal.Light).Draw(sheet, i, pages.Count, pg.From, pg.Count, h), h)).ToList();
    }

    /// <summary>For the tests: every text a page draws.</summary>
    internal static List<string> PageTexts(ChecklistSheet sheet, CardPaper paper, int index)
    {
        var pages = Pages(sheet, paper);
        var pg = pages[Math.Clamp(index, 0, pages.Count - 1)];
        var texts = new List<string>();
        new Painter(null, Pal.Light) { Seen = texts.Add }.Draw(sheet, index, pages.Count, pg.From, pg.Count, PageH(paper));
        return texts;
    }

    /// <summary>For the tests: how many tick marks a page draws.</summary>
    internal static int PageTicks(ChecklistSheet sheet, CardPaper paper, int index)
    {
        var pages = Pages(sheet, paper);
        var pg = pages[Math.Clamp(index, 0, pages.Count - 1)];
        int ticks = 0;
        new Painter(null, Pal.Light) { Ticked = () => ticks++ }.Draw(sheet, index, pages.Count, pg.From, pg.Count, PageH(paper));
        return ticks;
    }

    // ── output ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Writes the PDF whole or not at all (a new file beside it, then moved over it, as the card).</summary>
    public static void Write(ChecklistSheet sheet, string path, CardPaper paper) => CardPdf.Replace(path, file => Write(sheet, file, paper));

    public static byte[] ToBytes(ChecklistSheet sheet, CardPaper paper)
    {
        using var ms = new MemoryStream();
        Write(sheet, ms, paper);
        return ms.ToArray();
    }

    static void Write(ChecklistSheet sheet, Stream to, CardPaper paper)
    {
        var (w, h) = CardPapers.Points(paper);
        var pages = Pages(sheet, paper);
        using var doc = SKDocument.CreatePdf(to, new SKDocumentPdfMetadata
        {
            Title = sheet.Title, Subject = sheet.Subtitle, Creator = "Ogive", Producer = "Ogive", Creation = DateTime.Now, Modified = DateTime.Now,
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
    public static byte[] PagePng(ChecklistSheet sheet, CardPaper paper, int index, int pixelWidth, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        var (w, h) = CardPapers.Points(paper);
        var pages = Pages(sheet, paper);
        index = Math.Clamp(index, 0, pages.Count - 1);
        int pixelHeight = Math.Max(1, (int)Math.Round(pixelWidth * h / w));
        using var surface = SKSurface.Create(new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Rgba8888, SKAlphaType.Premul))
            ?? throw new InvalidOperationException("No surface for the checklist preview.");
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
        public Action? Ticked { get; init; }

        static readonly Spec Title = new(24, FontWeight.SemiBold, -0.3), Body = new(13), Strong = new(13.5, FontWeight.SemiBold),
            Small = new(11.5), Micro = new(10, FontWeight.SemiBold, 0.8);

        const double Inner = PageW - 2 * Margin;
        const double TextX = Margin + BoxSize + 12;
        const double TextW = PageW - Margin - TextX;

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

        void Line(double x0, double y0, double x1, double y1, Color colour, double width)
        {
            if (c == null) return;
            using var paint = new SKPaint { Color = Col(colour), IsAntialias = true, StrokeWidth = (float)width, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
            c.DrawLine((float)x0, (float)y0, (float)x1, (float)y1, paint);
        }

        void Box(double x, double y, double w, double h, Color colour, double width = 1, float round = 4)
        {
            if (c == null) return;
            using var paint = new SKPaint { Color = Col(colour), IsAntialias = true, StrokeWidth = (float)width, Style = SKPaintStyle.Stroke };
            c.DrawRoundRect(new SKRoundRect(new SKRect((float)x, (float)y, (float)(x + w), (float)(y + h)), round), paint);
        }

        void Tick(double x, double y)
        {
            Ticked?.Invoke();
            Line(x + 3, y + BoxSize * 0.55, x + BoxSize * 0.42, y + BoxSize - 3.2, p.Text, 1.8);
            Line(x + BoxSize * 0.42, y + BoxSize - 3.2, x + BoxSize - 2.5, y + 3, p.Text, 1.8);
        }

        // ── parts ──

        /// <summary>The page heading and title; returns the y below them.</summary>
        double Heading(ChecklistSheet s, bool more, double y)
        {
            Text(Loc.T("Checklists.Pdf.Heading").ToUpper(Loc.Culture), Margin, y, Micro, p.TextMuted);
            y += LineHeight(Micro) + 6;
            if (more)
            {
                Text(Ellipsis(Loc.F("CardExtra.Continued", s.Title), Strong, Inner), Margin, y, Strong, p.Text);
                return y + LineHeight(Strong) + 14;
            }
            foreach (var l in Wrap(s.Title, Title, Inner, 2)) { Text(l, Margin, y, Title, p.Text); y += LineHeight(Title); }
            y += 2;
            if (s.Subtitle.Length > 0) { Text(Ellipsis(s.Subtitle, Body, Inner), Margin, y, Body, p.TextMuted); y += LineHeight(Body); }
            return y + 14;
        }

        /// <summary>The date, batch and load: three boxes side by side, the value printed in each or left to fill in.</summary>
        double Fields(ChecklistSheet s, double y)
        {
            if (s.Fields.Count == 0) return y;
            const double gap = 14, boxH = 30;
            int n = s.Fields.Count;
            double[] share = n == 3 ? [0.24, 0.28, 0.48] : Enumerable.Repeat(1.0 / n, n).ToArray();
            double avail = Inner - gap * (n - 1), x = Margin, lh = LineHeight(Micro);
            for (int i = 0; i < n; i++)
            {
                double w = avail * share[i];
                var (label, value) = s.Fields[i];
                Text(Ellipsis(label.ToUpper(Loc.Culture), Micro, w), x, y, Micro, p.TextMuted);
                Box(x, y + lh + 4, w, boxH, p.BorderStrong);
                if (value.Length > 0) Text(Ellipsis(value, Body, w - 16), x + 8, y + lh + 4 + (boxH - LineHeight(Body)) / 2, Body, p.Text);
                x += w + gap;
            }
            y += lh + 4 + boxH + 12;
            if (s.Note.Length > 0)
                foreach (var l in Wrap(s.Note, Small, Inner, 2)) { Text(l, Margin, y, Small, p.TextMuted); y += LineHeight(Small); }
            return y + 10;
        }

        /// <summary>How tall a line of the list is drawn.</summary>
        public double RowHeight(ChecklistSheetRow r) => r.Kind switch
        {
            ChecklistStep.Heading => 14 + Wrap(r.Text, Strong, Inner, 2).Count * LineHeight(Strong) + 8,
            ChecklistSheetRow.Notes => 14 + LineHeight(Micro) + 6 + Wrap(r.Text, Body, Inner, MaxNoteLines).Count * LineHeight(Body) + 6,
            _ => Math.Max(BoxSize, Wrap(r.Text, Body, TextW, MaxStepLines).Count * LineHeight(Body))
                 + (r.Kind == ChecklistStep.Powder ? LineHeight(Small) + 18 : 0) + StepGap,
        };

        double Row(ChecklistSheetRow r, double y)
        {
            double h = RowHeight(r);
            switch (r.Kind)
            {
                case ChecklistStep.Heading:
                {
                    double ty = y + 14;
                    foreach (var l in Wrap(r.Text, Strong, Inner, 2)) { Text(l, Margin, ty, Strong, p.Text); ty += LineHeight(Strong); }
                    Line(Margin, ty + 3, Margin + Inner, ty + 3, p.Border, 0.8);
                    break;
                }
                case ChecklistSheetRow.Notes:
                {
                    double ty = y + 14;
                    Text(Loc.T("Checklists.Pdf.Notes").ToUpper(Loc.Culture), Margin, ty, Micro, p.TextMuted);
                    ty += LineHeight(Micro) + 6;
                    foreach (var l in Wrap(r.Text, Body, Inner, MaxNoteLines)) { Text(l, Margin, ty, Body, p.Text); ty += LineHeight(Body); }
                    break;
                }
                default:
                {
                    double lh = LineHeight(Body), boxY = y + Math.Max(0, (lh - BoxSize) / 2);
                    Box(Margin, boxY, BoxSize, BoxSize, p.TextMuted, 1.1, 2.5f);
                    if (r.Done) Tick(Margin, boxY);
                    double ty = y;
                    foreach (var l in Wrap(r.Text, Body, TextW, MaxStepLines)) { Text(l, TextX, ty, Body, p.Text); ty += lh; }
                    if (r.Kind == ChecklistStep.Powder)
                    {
                        ty += 6;
                        string label = Loc.T("Checklists.Pdf.PowderOnBench");
                        Text(Ellipsis(label, Small, TextW * 0.45), TextX, ty + 2, Small, p.TextMuted);
                        double lx = TextX + Math.Min(Width(label, Small), TextW * 0.45) + 10;
                        if (r.Extra.Length > 0) Text(Ellipsis(r.Extra, Strong, PageW - Margin - lx), lx, ty, Strong, p.Text);
                        else Line(lx, ty + LineHeight(Small) + 2, Math.Min(PageW - Margin, lx + 260), ty + LineHeight(Small) + 2, p.BorderStrong, 0.8);
                    }
                    break;
                }
            }
            return y + h;
        }

        void Footer(ChecklistSheet s, int index, int pages, double h)
        {
            double y = h - Margin + 6;
            string page = Core.Profiles.ProfileStamp.Page(Loc.F("Sturdy.PageOf", index + 1, pages));   // The profile on the print
            double room = Inner - Width(page, Small) - 24;
            Text(Ellipsis(s.Footer, Small, room), Margin, y, Small, p.TextFaint);
            Text(page, Margin + Inner, y, Small, p.TextFaint, right: true);
        }

        public double FirstTop(ChecklistSheet s) => Fields(s, Heading(s, false, Margin));
        public double MoreTop(ChecklistSheet s) => Heading(s, true, Margin);

        /// <summary>Draws page <paramref name="index"/>; returns the lowest point drawn above the footer.</summary>
        public double Draw(ChecklistSheet s, int index, int pages, int from, int count, double h)
        {
            double y = index == 0 ? FirstTop(s) : MoreTop(s);
            for (int i = from; i < from + count && i < s.Rows.Count; i++) y = Row(s.Rows[i], y);
            Footer(s, index, pages, h);
            return y;
        }
    }
}
