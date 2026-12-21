using Avalonia.Media;
using Ogive.Controls;
using Ogive.Features.Card;
using SkiaSharp;
using Pal = Ogive.Design.Palette;

namespace Ogive.Features.Spreads;

/// <summary>What the printed spreads summary holds, every text already in the user's language and units.</summary>
public sealed record SpreadsSheet(
    string Heading,
    string LoadTitle,
    string ResultHeader,
    string CountsText,
    IReadOnlyList<(string Label, string Value)> Spreads,
    IReadOnlyList<string> StatHeads,
    IReadOnlyList<(string Label, string[] Values)> StatRows,
    HistogramModel VelocityChart,
    HistogramModel PressureChart,
    IReadOnlyList<HistLegend> VelocityLegend,
    IReadOnlyList<HistLegend> PressureLegend,
    string CeilingSource,
    string PastText,
    string PastNote,
    IReadOnlyList<string> Notes,
    string Footer);

/// <summary>The Monte Carlo run on one page, as a vector PDF (SkiaSharp's PDF document, as the card and
/// the test plan): the load, the run (samples, seed, counts), the spreads used, the statistics, both histograms with their
/// lines and legends, the ceiling and the share past it, and the notes (model estimate, not load data). It is always one
/// page: the histograms take the height left over (never below a floor), and every text is cut to its room. The page is
/// 800 layout units across on A4 and Letter alike. Pure Skia, so it is drawn off the screen's thread.</summary>
public static class SpreadsPdf
{
    internal const double PageW = 800;
    internal const double Margin = 48, FooterRoom = 64, ChartFloor = 150, ChartMost = 300;

    static double PageH(CardPaper paper) { var (w, h) = CardPapers.Points(paper); return PageW * h / w; }

    /// <summary>For the tests: the lowest point drawn above the footer, the page height, and the histograms' height.</summary>
    internal static (double Bottom, double Height, double Chart) PageFit(SpreadsSheet sheet, CardPaper paper)
    {
        double h = PageH(paper);
        var painter = new Painter(null, Pal.Light);
        double bottom = painter.Page(sheet, h);
        return (bottom, h, painter.ChartH);
    }

    /// <summary>For the tests: every text the page draws.</summary>
    internal static List<string> PageTexts(SpreadsSheet sheet, CardPaper paper)
    {
        var texts = new List<string>();
        new Painter(null, Pal.Light) { Seen = texts.Add }.Page(sheet, PageH(paper));
        return texts;
    }

    /// <summary>Writes the PDF whole or not at all (a new file beside it, then moved over it, as the card).</summary>
    public static void Write(SpreadsSheet sheet, string path, CardPaper paper) => CardPdf.Replace(path, file => Write(sheet, file, paper));

    public static byte[] ToBytes(SpreadsSheet sheet, CardPaper paper)
    {
        using var ms = new MemoryStream();
        Write(sheet, ms, paper);
        return ms.ToArray();
    }

    static void Write(SpreadsSheet sheet, Stream to, CardPaper paper)
    {
        var (w, h) = CardPapers.Points(paper);
        using var doc = SKDocument.CreatePdf(to, new SKDocumentPdfMetadata
        {
            Title = sheet.Heading, Subject = sheet.LoadTitle, Creator = "Ogive", Producer = "Ogive", Creation = DateTime.Now, Modified = DateTime.Now,
        });
        using (var canvas = doc.BeginPage(w, h))
        {
            canvas.Scale((float)(w / PageW));
            new Painter(canvas, Pal.Light).Page(sheet, PageW * h / w);
        }
        doc.EndPage();
        doc.Close();
    }

    readonly record struct Spec(double Size, FontWeight Weight = FontWeight.Normal, double Spacing = 0);

    /// <summary>Draws the page; with no canvas it only measures (the layout and the tests).</summary>
    sealed class Painter(SKCanvas? c, Pal p)
    {
        public Action<string>? Seen { get; init; }
        public double ChartH { get; private set; }

        static readonly Spec Title = new(22, FontWeight.SemiBold, -0.3), Body = new(12.5), Strong = new(12.5, FontWeight.SemiBold),
            Small = new(11), Tick = new(9.5), Micro = new(9.5, FontWeight.SemiBold, 0.8);

        const double Inner = PageW - 2 * Margin;

        static SKColor Col(Color k) => new(k.R, k.G, k.B, k.A);

        // ── type (the card's faces: Inter, and the window's fallbacks for other scripts), as the test plan sets it ──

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

        void Text(string text, double x, double y, Spec s, Color colour, bool right = false, bool centre = false)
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

        void Line(double x0, double y0, double x1, double y1, Color colour, double width, double[]? dashes = null)
        {
            if (c == null) return;
            using var paint = new SKPaint { Color = Col(colour), IsAntialias = true, StrokeWidth = (float)width, Style = SKPaintStyle.Stroke };
            using var effect = dashes == null ? null : SKPathEffect.CreateDash(dashes.Select(d => (float)(d * width)).ToArray(), 0);
            paint.PathEffect = effect;
            c.DrawLine((float)x0, (float)y0, (float)x1, (float)y1, paint);
        }

        void Fill(double x, double y, double w, double h, Color colour)
        {
            if (c == null || !(w > 0) || !(h > 0)) return;
            using var paint = new SKPaint { Color = Col(colour), IsAntialias = true, Style = SKPaintStyle.Fill };
            c.DrawRect(new SKRect((float)x, (float)y, (float)(x + w), (float)(y + h)), paint);
        }

        // ── parts ──

        double Heading(SpreadsSheet s, double y)
        {
            Text(Ellipsis(s.Heading.ToUpper(Loc.Culture), Micro, Inner), Margin, y, Micro, p.TextMuted);
            y += LineHeight(Micro) + 6;
            foreach (var l in Wrap(s.LoadTitle, Title, Inner, 2)) { Text(l, Margin, y, Title, p.Text); y += LineHeight(Title); }
            y += 2;
            string run = string.Join(" · ", new[] { s.ResultHeader, s.CountsText }.Where(t => t.Length > 0));
            foreach (var l in Wrap(run, Body, Inner, 2)) { Text(l, Margin, y, Body, p.TextMuted); y += LineHeight(Body); }
            return y + 12;
        }

        double SpreadsUsed(SpreadsSheet s, double y)
        {
            Text(Ellipsis(Loc.T("Spreads.SpreadCaps"), Micro, Inner), Margin, y, Micro, p.TextMuted);
            y += LineHeight(Micro) + 4;
            if (s.Spreads.Count == 0)
            {
                Text(Ellipsis(Loc.T("Spreads.NoSpreadOn"), Body, Inner), Margin, y, Body, p.Text);
                return y + LineHeight(Body) + 12;
            }
            string all = string.Join("   ", s.Spreads.Select(x => $"{x.Label} {x.Value}"));
            foreach (var l in Wrap(all, Body, Inner, 2)) { Text(l, Margin, y, Body, p.Text); y += LineHeight(Body); }
            return y + 12;
        }

        double Stats(SpreadsSheet s, double y)
        {
            int cols = s.StatHeads.Count;
            double labelW = Inner * 0.27, colW = (Inner - labelW) / Math.Max(1, cols);
            for (int i = 0; i < cols; i++)
                Text(Ellipsis(s.StatHeads[i].ToUpper(Loc.Culture), Micro, colW - 6), Margin + labelW + colW * (i + 1) - 4, y, Micro, p.TextMuted, right: true);
            y += LineHeight(Micro) + 5;
            Line(Margin, y, Margin + Inner, y, p.Text, 1);
            double rowH = LineHeight(Body) + 8;
            foreach (var (label, values) in s.StatRows)
            {
                double ty = y + 4;
                Text(Ellipsis(label, Strong, labelW - 8), Margin, ty, Strong, p.Text);
                for (int i = 0; i < cols && i < values.Length; i++)
                    Text(Ellipsis(values[i].Length > 0 ? values[i] : "–", Body, colW - 6), Margin + labelW + colW * (i + 1) - 4, ty, Body, p.Text, right: true);
                y += rowH;
                Line(Margin, y, Margin + Inner, y, p.Border, 0.6);
            }
            return y + 14;
        }

        /// <summary>A histogram in a box at (x, y), w by h, as the screen draws it (the same ranges and lines).</summary>
        void Chart(HistogramModel m, double x, double y, double w, double h)
        {
            double left = x + 36, top = y + 18, right = x + w - 6, bottom = y + h - 32;
            double pw = right - left, ph = bottom - top;
            if (!(pw > 20) || !(ph > 20)) return;
            var (x0, x1) = HistogramGeometry.Range(m);
            var (step, rows) = HistogramGeometry.Counts(m);
            double Px(double v, out int off) => left + HistogramGeometry.At(v, x0, x1, out off) * pw;
            double Py(double n) => bottom - n / (rows * step) * ph;
            for (int i = 0; i <= rows; i++)
            {
                double gy = Py(step * i);
                Line(left, gy, right, gy, p.Grid, 0.75);
                Text(Draw.Tick(step * i, step), left - 5, gy - LineHeight(Tick) / 2, Tick, p.TextFaint, right: true);
            }
            var ceiling = m.Marks.FirstOrDefault(k => k.Kind == HistMarkKind.Ceiling && double.IsFinite(k.Value));
            if (ceiling != null)
            {
                double cx = Px(ceiling.Value, out int off);
                if (off <= 0) Fill(cx, top, right - cx, ph, Pal.Mix(p.Danger, 0.08));
            }
            var series = m.Pressure ? p.Pressure : p.Velocity;
            var b = m.Bins;
            for (int i = 0; i < b.Counts.Length; i++)
            {
                if (b.Counts[i] == 0) continue;
                double xa = Px(b.Start + i * b.Width, out _), xb = Px(b.Start + (i + 1) * b.Width, out _), by = Py(b.Counts[i]);
                Fill(xa + 0.4, by, Math.Max(0.4, xb - xa - 0.8), bottom - by, Pal.Mix(series, 0.42));
                Line(xa + 0.4, by, xb - 0.4, by, series, 0.8);
            }
            double vStep = Draw.NiceStep(x1 - x0, Math.Max(3, (int)(pw / 70)));
            foreach (double v in Draw.Ticks(x0, x1, vStep, 1e-9, 64))
            {
                string t = Draw.Tick(v, vStep);
                double tw = Width(t, Tick);
                Text(t, Draw.Within(Px(v, out _) - tw / 2, left - 6, right - tw + 6), bottom + 4, Tick, p.TextFaint);
            }
            string axis = m.AxisName.Length > 0 ? $"{m.AxisName} · {m.Unit}" : m.Unit;
            Text(Ellipsis(axis, Small, pw), left + pw / 2, bottom + 17, Small, p.TextMuted, centre: true);
            foreach (var k in m.Marks.OrderBy(k => k.Kind switch { HistMarkKind.P5 or HistMarkKind.P95 => 0, HistMarkKind.Mean => 1, HistMarkKind.Own => 2, _ => 3 }))
            {
                if (!double.IsFinite(k.Value)) continue;
                double lx = Px(k.Value, out int off);
                if (off != 0 && k.Kind != HistMarkKind.Ceiling) continue;
                var (color, thick, dashes) = HistogramChart.Ink(p, k.Kind, m.Pressure);
                if (off == 0) Line(lx, top, lx, bottom, color, thick * 0.8, dashes);
                else
                {
                    double ex = off < 0 ? left + 2 : right - 2, d = off < 0 ? -1 : 1, ay = top + 7;
                    Line(ex - d * 8, ay, ex, ay, color, 1.5);
                    Line(ex - d * 3.5, ay - 3.5, ex, ay, color, 1.5);
                    Line(ex - d * 3.5, ay + 3.5, ex, ay, color, 1.5);
                }
                if (k.Kind == HistMarkKind.Ceiling && m.CeilingLabel.Length > 0)
                {
                    string t = Ellipsis(m.CeilingLabel, Tick, pw);
                    double tw = Width(t, Tick);
                    double tx = off > 0 ? right - 12 - tw : off < 0 ? left + 12 : lx - tw - 4;
                    if (off == 0 && tx < left) tx = lx + 4;
                    Text(t, Draw.Within(tx, left, right - tw), top - 14, new Spec(9.5, FontWeight.Medium), p.Danger);
                }
            }
        }

        /// <summary>A legend under a chart: swatch, words and value, one line each; returns its height.</summary>
        double Legend(IReadOnlyList<HistLegend> items, double x, double y, double w, bool measure)
        {
            double lh = LineHeight(Small) + 3;
            if (measure) return items.Count * lh;
            foreach (var it in items)
            {
                var (color, thick, dashes) = HistogramChart.Ink(p, it.Kind, it.Pressure);
                Line(x + 6, y + 1, x + 6, y + lh - 3, color, thick * 0.8, dashes);
                double vw = Width(it.Value, Small);
                Text(Ellipsis(it.Label, Small, w - vw - 30), x + 16, y, Small, p.TextMuted);
                Text(it.Value, x + w, y, Small, p.Text, right: true);
                y += lh;
            }
            return items.Count * lh;
        }

        double Ceiling(SpreadsSheet s, double y, bool measure)
        {
            double start = y;
            foreach (var l in Wrap(s.CeilingSource, Body, Inner, 2)) { if (!measure) Text(l, Margin, y, Body, p.Text); y += LineHeight(Body); }
            foreach (var l in Wrap(s.PastText, Strong, Inner, 2)) { if (!measure) Text(l, Margin, y, Strong, p.Text); y += LineHeight(Strong); }
            foreach (var l in Wrap(s.PastNote, Small, Inner, 2)) { if (!measure) Text(l, Margin, y, Small, p.TextMuted); y += LineHeight(Small); }
            return y - start + 10;
        }

        double NotesH(SpreadsSheet s) => s.Notes.Sum(n => Wrap(n, Small, Inner, 3).Count * LineHeight(Small) + 3);

        void Notes(SpreadsSheet s, double y)
        {
            foreach (var n in s.Notes)
            {
                foreach (var l in Wrap(n, Small, Inner, 3)) { Text(l, Margin, y, Small, p.TextMuted); y += LineHeight(Small); }
                y += 3;
            }
        }

        void Footer(SpreadsSheet s, double h)
        {
            double y = h - Margin + 6;
            string page = Core.Profiles.ProfileStamp.Page(Loc.F("Sturdy.PageOf", 1, 1));   // The profile on the print
            double room = Inner - Width(page, Small) - 24;
            Text(Ellipsis(s.Footer, Small, room), Margin, y, Small, p.TextFaint);
            Text(page, Margin + Inner, y, Small, p.TextFaint, right: true);
        }

        /// <summary>Draws the page; returns the lowest point drawn above the footer.</summary>
        public double Page(SpreadsSheet s, double h)
        {
            double y = Stats(s, SpreadsUsed(s, Heading(s, Margin)));
            double gap = 24, colW = (Inner - gap) / 2;
            double legendH = Math.Max(Legend(s.VelocityLegend, 0, 0, colW, true), Legend(s.PressureLegend, 0, 0, colW, true));
            double after = 10 + legendH + 12 + Ceiling(s, 0, true) + NotesH(s);
            double room = h - FooterRoom - y - after;
            ChartH = Math.Clamp(room, ChartFloor, ChartMost);
            Chart(s.VelocityChart, Margin, y, colW, ChartH);
            Chart(s.PressureChart, Margin + colW + gap, y, colW, ChartH);
            y += ChartH + 10;
            Legend(s.VelocityLegend, Margin, y, colW, false);
            Legend(s.PressureLegend, Margin + colW + gap, y, colW, false);
            y += legendH + 12;
            y += Ceiling(s, y, false);
            Notes(s, y);
            y += NotesH(s);
            Footer(s, h);
            return y;
        }
    }
}
