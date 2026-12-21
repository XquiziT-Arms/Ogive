using Avalonia.Media;
using Ogive.Controls;
using Ogive.Features.Card;
using SkiaSharp;
using Pal = Ogive.Design.Palette;

namespace Ogive.Features.Explorer;

/// <summary>What the printed trade-off page holds, every text already in the user's language and units.</summary>
public sealed record TradeoffSheet(
    string Heading,
    string LoadTitle,
    string ResultHeader,
    string CountsText,
    TradeChartModel Chart,
    IReadOnlyList<TradeLegend> Legend,
    string AxisKey,
    string CeilingText,
    IReadOnlyList<string> Notes,
    string Footer);

/// <summary>The trade-off chart on one page, as a vector PDF (SkiaSharp's PDF document, as the card
/// and the spreads page): the load, the run, the chart with its lines, markers and ceiling as the screen draws them (a
/// point past the ceiling hollow and dimmed, never left out), the legend with each line's notes, where the ceiling comes
/// from, and the notes (model estimate, not load data). Always one page: the chart takes the height left over (never below
/// a floor) and every text is cut to its room. 800 layout units across on A4 and Letter alike. Pure Skia, so it is drawn off
/// the screen's thread.</summary>
public static class TradeoffPdf
{
    internal const double PageW = 800;
    internal const double Margin = 48, FooterRoom = 64, ChartFloor = 220, ChartMost = 520;

    static double PageH(CardPaper paper) { var (w, h) = CardPapers.Points(paper); return PageW * h / w; }

    /// <summary>For the tests: the lowest point drawn above the footer, the page height, and the chart's height.</summary>
    internal static (double Bottom, double Height, double Chart) PageFit(TradeoffSheet sheet, CardPaper paper)
    {
        double h = PageH(paper);
        var painter = new Painter(null, Pal.Light);
        double bottom = painter.Page(sheet, h);
        return (bottom, h, painter.ChartH);
    }

    /// <summary>For the tests: every text the page draws.</summary>
    internal static List<string> PageTexts(TradeoffSheet sheet, CardPaper paper)
    {
        var texts = new List<string>();
        new Painter(null, Pal.Light) { Seen = texts.Add }.Page(sheet, PageH(paper));
        return texts;
    }

    /// <summary>Writes the PDF whole or not at all (a new file beside it, then moved over it, as the card).</summary>
    public static void Write(TradeoffSheet sheet, string path, CardPaper paper) => CardPdf.Replace(path, file => Write(sheet, file, paper));

    public static byte[] ToBytes(TradeoffSheet sheet, CardPaper paper)
    {
        using var ms = new MemoryStream();
        Write(sheet, ms, paper);
        return ms.ToArray();
    }

    static void Write(TradeoffSheet sheet, Stream to, CardPaper paper)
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

        void Polyline(IReadOnlyList<(double X, double Y)> pts, Color colour, double width, bool dashed, bool dotted = false)
        {
            if (c == null || pts.Count < 2) return;
            using var paint = new SKPaint { Color = Col(colour), IsAntialias = true, StrokeWidth = (float)width, Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Round,
                StrokeCap = dotted ? SKStrokeCap.Round : SKStrokeCap.Butt };
            using var effect = dotted ? SKPathEffect.CreateDash([0.01f, (float)(width * 2.6)], 0) : dashed ? SKPathEffect.CreateDash([6f, 4f], 0) : null;
            paint.PathEffect = effect;
            using var path = new SKPath();
            path.MoveTo((float)pts[0].X, (float)pts[0].Y);
            for (int i = 1; i < pts.Count; i++) path.LineTo((float)pts[i].X, (float)pts[i].Y);
            c.DrawPath(path, paint);
        }

        /// <summary>A line's marker at (x, y): filled, or hollow (the page's colour inside) past the ceiling or on the second axis.</summary>
        void Marker(double x, double y, double r, TradeMarker marker, Color edge, Color? fill)
        {
            if (c == null) return;
            using var path = new SKPath();
            if (marker == TradeMarker.Circle) path.AddCircle((float)x, (float)y, (float)r);
            else
            {
                var shape = TradeGeometry.Shape(marker);
                path.MoveTo((float)(x + shape[0].X * r), (float)(y + shape[0].Y * r));
                for (int i = 1; i < shape.Count; i++) path.LineTo((float)(x + shape[i].X * r), (float)(y + shape[i].Y * r));
                path.Close();
            }
            using var inside = new SKPaint { Color = Col(fill ?? p.Surface), IsAntialias = true, Style = SKPaintStyle.Fill };
            c.DrawPath(path, inside);
            using var line = new SKPaint { Color = Col(edge), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.3f };
            c.DrawPath(path, line);
        }

        // ── parts ──

        double Heading(TradeoffSheet s, double y)
        {
            Text(Ellipsis(s.Heading.ToUpper(Loc.Culture), Micro, Inner), Margin, y, Micro, p.TextMuted);
            y += LineHeight(Micro) + 6;
            foreach (var l in Wrap(s.LoadTitle, Title, Inner, 2)) { Text(l, Margin, y, Title, p.Text); y += LineHeight(Title); }
            y += 2;
            string run = string.Join(" · ", new[] { s.ResultHeader, s.CountsText }.Where(t => t.Length > 0));
            foreach (var l in Wrap(run, Body, Inner, 2)) { Text(l, Margin, y, Body, p.TextMuted); y += LineHeight(Body); }
            return y + 12;
        }

        /// <summary>The chart in a box at (x, y), w by h, as the screen draws it (the same ranges, inks and ceiling).</summary>
        void Chart(TradeChartModel m, double x, double y, double w, double h)
        {
            bool second = m.HasY2;
            double left = x + 52, top = y + 22, right = x + w - (second ? 52 : 8), bottom = y + h - 34;
            double pw = right - left, ph = bottom - top;
            if (!(pw > 40) || !(ph > 40)) return;
            var (x0, x1) = TradeGeometry.XRange(m);
            var (y0, ys) = TradeGeometry.YAxis(m, 1);
            var (z0, zs) = second ? TradeGeometry.YAxis(m, 2) : (0, 1);
            int rows = TradeGeometry.Rows;
            double Px(double v) => left + TradeGeometry.At(v, x0, x1) * pw;
            double Py(double v, int axis) => axis == 2
                ? bottom - TradeGeometry.At(v, z0, z0 + rows * zs) * ph
                : bottom - TradeGeometry.At(v, y0, y0 + rows * ys) * ph;
            for (int i = 0; i <= rows; i++)
            {
                double gy = bottom - ph * i / rows;
                Line(left, gy, right, gy, p.Grid, 0.75);
                Text(Draw.Tick(y0 + ys * i, ys), left - 5, gy - LineHeight(Tick) / 2, Tick, p.TextFaint, right: true);
                if (second) Text(Draw.Tick(z0 + zs * i, zs), right + 5, gy - LineHeight(Tick) / 2, Tick, p.TextFaint);
            }
            double xStep = Draw.NiceStep(x1 - x0, Math.Max(3, (int)(pw / 80)));
            foreach (double v in Draw.Ticks(x0, x1, xStep, 1e-9, 64))
            {
                string t = Draw.Tick(v, xStep);
                double tw = Width(t, Tick);
                double gx = Px(v);
                Line(gx, bottom, gx, bottom + 3, p.TextFaint, 0.75);
                Text(t, Draw.Within(gx - tw / 2, left - 6, right - tw + 6), bottom + 5, Tick, p.TextFaint);
            }
            string xAxis = m.XName.Length > 0 ? $"{m.XName} · {m.XUnit}" : m.XUnit;
            Text(Ellipsis(xAxis, Small, pw), left + pw / 2, bottom + 18, Small, p.TextMuted, centre: true);
            string yAxis = m.YName.Length > 0 ? $"{m.YName} · {m.YUnit}" : m.YUnit;
            Text(Ellipsis(yAxis, Small, pw / (second ? 2.2 : 1)), left, top - 18, Small, p.TextMuted);
            if (second)
            {
                string y2 = $"— — {m.Y2Name} · {m.Y2Unit}";
                Text(Ellipsis(y2, Small, pw / 2.2), right, top - 18, Small, p.TextMuted, right: true);
            }
            if (m.HasCeiling)
            {
                double cy = Py(m.Ceiling, m.CeilingAxis);
                Fill(left, top, pw, cy - top, Ogive.Controls.TradeGeometry.Wash(p));
                Line(left, cy, right, cy, p.Danger, 1.4, [5 / 1.4, 4 / 1.4]);
                if (m.CeilingLabel.Length > 0)
                {
                    string t = Ellipsis(m.CeilingLabel, Tick, pw / 2);
                    double tw = Width(t, Tick);
                    double ty = cy - LineHeight(Tick) - 2;
                    if (ty < top) ty = cy + 2;
                    Text(t, right - tw - 6, ty, new Spec(9.5, FontWeight.Medium), p.Danger);
                }
            }
            foreach (int axis in second ? new[] { 1, 2 } : new[] { 1 })
            {
                foreach (var line in m.Lines)
                {
                    var (ink, marker) = TradeGeometry.Ink(p, axis == 2 && line.Ink2 is { } i2 ? i2 : line.Ink);
                    var pts = line.Points;
                    for (int i = 1; i < pts.Count; i++)
                    {
                        double ya = axis == 2 ? pts[i - 1].Y2 : pts[i - 1].Y, yb = axis == 2 ? pts[i].Y2 : pts[i].Y;
                        if (!double.IsFinite(ya) || !double.IsFinite(yb)) continue;
                        bool past = pts[i - 1].Past || pts[i].Past;   // past the ceiling: dotted, full colour (2.0 access, A2)
                        Polyline([(Px(pts[i - 1].X), Py(ya, axis)), (Px(pts[i].X), Py(yb, axis))], ink, axis == 2 ? 1.3 : 1.8, axis == 2, past);
                    }
                    foreach (var pt in pts)
                    {
                        double v = axis == 2 ? pt.Y2 : pt.Y;
                        if (!double.IsFinite(v)) continue;
                        bool hollow = pt.Past || axis == 2;
                        Marker(Px(pt.X), Py(v, axis), 3.4, marker, ink, hollow ? null : ink);
                        if (pt.Past)
                        {
                            double cx = Px(pt.X), cyy = Py(v, axis), k = 2.7;
                            Line(cx - k, cyy - k, cx + k, cyy + k, ink, 1.1);
                            Line(cx - k, cyy + k, cx + k, cyy - k, ink, 1.1);
                        }
                    }
                }
            }
        }

        const double LegendRow = 18;

        double LegendH(TradeoffSheet s) => Math.Ceiling(s.Legend.Count / 2.0) * LegendRow;

        void Legend(TradeoffSheet s, double y)
        {
            double colW = (Inner - 24) / 2;
            for (int i = 0; i < s.Legend.Count; i++)
            {
                var it = s.Legend[i];
                double x = Margin + (i % 2) * (colW + 24), ly = y + (i / 2) * LegendRow;
                var (ink, marker) = TradeGeometry.Ink(p, it.Ink);
                double my = ly + LineHeight(Small) / 2;
                Line(x, my, x + 22, my, ink, 1.8);
                Marker(x + 11, my, 3.4, marker, ink, ink);
                double nw = it.HasNote ? Math.Min(Width(it.Note, Small), colW * 0.5) : 0;
                Text(Ellipsis(it.Name, Strong, colW - 30 - nw - 8), x + 30, ly, new Spec(11, FontWeight.SemiBold), p.Text);
                if (it.HasNote) Text(Ellipsis(it.Note, Small, colW * 0.5), x + colW, ly, Small, p.TextMuted, right: true);
            }
        }

        double After(TradeoffSheet s, double y, bool measure)
        {
            double start = y;
            foreach (var l in Wrap(s.AxisKey, Small, Inner, 2)) { if (!measure) Text(l, Margin, y, Small, p.TextMuted); y += LineHeight(Small); }
            foreach (var l in Wrap(s.CeilingText, Body, Inner, 3)) { if (!measure) Text(l, Margin, y, Body, p.Text); y += LineHeight(Body); }
            y += 8;
            foreach (var n in s.Notes)
            {
                foreach (var l in Wrap(n, Small, Inner, 3)) { if (!measure) Text(l, Margin, y, Small, p.TextMuted); y += LineHeight(Small); }
                y += 3;
            }
            return y - start;
        }

        void Footer(TradeoffSheet s, double h)
        {
            double y = h - Margin + 6;
            string page = Core.Profiles.ProfileStamp.Page(Loc.F("Sturdy.PageOf", 1, 1));   // The profile on the print
            double room = Inner - Width(page, Small) - 24;
            Text(Ellipsis(s.Footer, Small, room), Margin, y, Small, p.TextFaint);
            Text(page, Margin + Inner, y, Small, p.TextFaint, right: true);
        }

        /// <summary>Draws the page; returns the lowest point drawn above the footer.</summary>
        public double Page(TradeoffSheet s, double h)
        {
            double y = Heading(s, Margin);
            double legendH = LegendH(s);
            double after = 10 + legendH + 12 + After(s, 0, true);
            ChartH = Math.Clamp(h - FooterRoom - y - after, ChartFloor, ChartMost);
            Chart(s.Chart, Margin, y, Inner, ChartH);
            y += ChartH + 10;
            Legend(s, y);
            y += legendH + 12;
            y += After(s, y, false);
            Footer(s, h);
            return y;
        }
    }
}
