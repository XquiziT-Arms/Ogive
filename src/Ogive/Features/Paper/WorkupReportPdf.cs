using Ogive.Core;
using Ogive.Features.Card;

namespace Ogive.Features.Paper;

/// <summary>The workup report as a vector PDF on A4 or Letter (SkiaSharp's PDF document, as the
/// card), and a page of it as a PNG for the preview. The pages flow: a table that runs over a page goes on under its
/// heading, a section's title never ends a page. Every page's foot says the numbers are model estimates, not load data.</summary>
public static class WorkupReportPdf
{
    const double M = PaperPages.Margin, W = PaperPages.PageW, Inner = W - 2 * M, Gap = 6;
    static readonly PaperInk Measure = new(null);

    static Avalonia.Media.Color Ink => PaperInk.P.Text;
    static Avalonia.Media.Color Muted => PaperInk.P.TextMuted;

    public static void Write(WorkupReportModel r, string path, CardPaper paper) => CardPdf.Replace(path, s => Write(r, s, paper));

    public static byte[] ToBytes(WorkupReportModel r, CardPaper paper)
    {
        using var ms = new MemoryStream();
        Write(r, ms, paper);
        return ms.ToArray();
    }

    static void Write(WorkupReportModel r, Stream to, CardPaper paper)
    {
        var pages = Paginate(r, paper);
        PaperPages.Write(to, r.Title, r.Subtitle, paper, pages.Count, (ink, i, h) => DrawPage(ink, r, pages, i, h));
    }

    public static int PageCount(WorkupReportModel r, CardPaper paper) => Paginate(r, paper).Count;

    public static byte[] PagePng(WorkupReportModel r, CardPaper paper, int index, int pixelWidth, CancellationToken cancel = default)
    {
        var pages = Paginate(r, paper);
        index = Math.Clamp(index, 0, pages.Count - 1);
        return PaperPages.Png(paper, pixelWidth, (ink, h) => DrawPage(ink, r, pages, index, h), cancel);
    }

    /// <summary>For the tests: every text the report draws, page by page, and the lowest y any piece reaches on each.</summary>
    internal static List<(List<string> Texts, double Bottom, double Height)> Texts(WorkupReportModel r, CardPaper paper)
    {
        var pages = Paginate(r, paper);
        var list = new List<(List<string>, double, double)>();
        double h = PaperPages.PageH(paper);
        for (int i = 0; i < pages.Count; i++)
        {
            var texts = new List<string>();
            DrawPage(new PaperInk(null) { Seen = texts.Add }, r, pages, i, h);
            double bottom = pages[i].Count == 0 ? 0 : pages[i].Max(p => p.Y + p.Item.Height);
            list.Add((texts, bottom, h));
        }
        return list;
    }

    static List<List<(FlowItem Item, double Y)>> Paginate(WorkupReportModel r, CardPaper paper)
    {
        double h = PaperPages.PageH(paper);
        return Flow.Pages(Items(r), M + HeaderHeight(r), M + 34, h - PaperPages.FooterRoom);
    }

    static void DrawPage(PaperInk ink, WorkupReportModel r, List<List<(FlowItem Item, double Y)>> pages, int index, double h)
    {
        if (index == 0) DrawHeader(ink, r);
        else
        {
            ink.Text(PaperInk.Ellipsis(r.Title, Spec.Strong, Inner - 140), M, M, Spec.Strong, Ink);
            ink.Text(r.DateText, W - M, M + 1, Spec.Small, Muted, right: true);
            ink.Line(M, M + 24, W - M, M + 24, PaperInk.P.Border, 0.75);
        }
        foreach (var (item, y) in pages[index]) item.Draw(ink, y);
        PaperPages.Footer(ink, Loc.F("Paper.Report.Footer", r.MadeLine), index, pages.Count, h);
    }

    // ── the heading ──────────────────────────────────────────────────────────────────────────────────────────

    static double HeaderHeight(WorkupReportModel r) =>
        PaperInk.LineHeight(Spec.Micro) + 4 + PaperInk.LineHeight(Spec.Title) + 2 + (r.Subtitle.Length > 0 ? PaperInk.LineHeight(Spec.Body) + 2 : 0)
        + 12 + PaperPages.Pairs(Measure, r.Summary, M, 0, Inner, draw: false) + 14;

    static void DrawHeader(PaperInk ink, WorkupReportModel r)
    {
        double y = M;
        ink.Text(Loc.T("Paper.Report.Kind").ToUpper(Loc.Culture), M, y, Spec.Micro, PaperInk.P.AccentInk);
        ink.Text(r.DateText, W - M, y, Spec.Small, Muted, right: true);
        y += PaperInk.LineHeight(Spec.Micro) + 4;
        ink.Text(PaperInk.Ellipsis(r.Title, Spec.Title, Inner), M, y, Spec.Title, Ink);
        y += PaperInk.LineHeight(Spec.Title) + 2;
        if (r.Subtitle.Length > 0)
        {
            ink.Text(PaperInk.Ellipsis(r.Subtitle, Spec.Body, Inner), M, y, Spec.Body, Muted);
            y += PaperInk.LineHeight(Spec.Body) + 2;
        }
        y += 6;
        ink.Line(M, y, W - M, y, PaperInk.P.Border, 0.75);
        y += 6;
        PaperPages.Pairs(ink, r.Summary, M, y, Inner);
    }

    // ── the pieces ───────────────────────────────────────────────────────────────────────────────────────────

    static FlowItem SectionTitle(string text) =>
        new(PaperInk.LineHeight(Spec.Section) + 16, (ink, y) =>
        {
            ink.Text(PaperInk.Ellipsis(text, Spec.Section, Inner), M, y + 8, Spec.Section, Ink);
        }, KeepWithNext: true);

    static FlowItem Paragraph(string text, Spec spec, Avalonia.Media.Color colour, int maxLines = 12)
    {
        var lines = PaperInk.Wrap(text, spec, Inner, maxLines);
        double lh = PaperInk.LineHeight(spec);
        return new(lines.Count * lh + 4, (ink, y) =>
        {
            for (int i = 0; i < lines.Count; i++) ink.Text(lines[i], M, y + i * lh, spec, colour);
        });
    }

    static FlowItem Banner(string text)
    {
        var lines = PaperInk.Wrap(text, Spec.Strong, Inner - 28, 6);
        double lh = PaperInk.LineHeight(Spec.Strong), head = PaperInk.LineHeight(Spec.Micro) + 4;
        double hgt = 16 + head + lines.Count * lh + 4;
        return new(hgt + 10, (ink, y) =>
        {
            ink.Fill(M, y, Inner, hgt, PaperInk.P.DangerSoft, 6);
            ink.Box(M, y, Inner, hgt, PaperInk.P.Danger, 1.25, 6);
            ink.Text(Loc.T("Workup.StopAndCheck"), M + 14, y + 8, Spec.Micro, PaperInk.P.Danger);
            for (int i = 0; i < lines.Count; i++) ink.Text(lines[i], M + 14, y + 8 + head + i * lh, Spec.Strong, Ink);
        });
    }

    /// <summary>A table's rows: each cell wrapped to its column (two lines at most), with an optional line under the row
    /// across the whole width (a flag), the heading repeated on each page the table runs onto.</summary>
    static IEnumerable<FlowItem> Table(string[] heads, double[] widths, IReadOnlyList<(string[] Cells, string Under, bool Tint, bool Strong)> rows)
    {
        double lhHead = PaperInk.LineHeight(Spec.Micro), lh = PaperInk.LineHeight(Spec.Small);
        var head = new FlowItem(lhHead + 10, (ink, y) =>
        {
            double x = M;
            for (int c = 0; c < heads.Length; c++)
            {
                ink.Text(PaperInk.Ellipsis(heads[c].ToUpper(Loc.Culture), Spec.Micro, widths[c] - 8), x, y + 2, Spec.Micro, Muted);
                x += widths[c];
            }
            ink.Line(M, y + lhHead + 6, W - M, y + lhHead + 6, PaperInk.P.BorderStrong, 0.75);
        });
        yield return head with { KeepWithNext = true };
        foreach (var (cells, under, tint, strong) in rows)
        {
            var wrapped = cells.Select((t, c) => PaperInk.Wrap(t, c == 0 && strong ? Spec.SmallStrong : Spec.Small, widths[c] - 8, 2)).ToList();
            var underLines = under.Length > 0 ? PaperInk.Wrap(under, Spec.SmallStrong, Inner - 8, 2) : [];
            int n = Math.Max(1, wrapped.Max(w => w.Count));
            double hgt = 6 + n * lh + underLines.Count * lh + 6;
            yield return new FlowItem(hgt, (ink, y) =>
            {
                if (tint) ink.Fill(M, y, Inner, hgt, PaperInk.P.DangerSoft);
                double x = M;
                for (int c = 0; c < cells.Length; c++)
                {
                    var spec = c == 0 && strong ? Spec.SmallStrong : Spec.Small;
                    for (int i = 0; i < wrapped[c].Count; i++) ink.Text(wrapped[c][i], x + 2, y + 6 + i * lh, spec, c == 0 ? Ink : Muted);
                    x += widths[c];
                }
                for (int i = 0; i < underLines.Count; i++) ink.Text(underLines[i], M + 2, y + 6 + (n + i) * lh, Spec.SmallStrong, PaperInk.P.Danger);
                ink.Line(M, y + hgt, W - M, y + hgt, PaperInk.P.Border, 0.5);
            }, Head: head);
        }
    }

    const double ChartH = 230;

    /// <summary>The model's velocity at each charge (a line) and the measured mean with its SD (dots and bars).</summary>
    static FlowItem Chart(WorkupReportModel r)
    {
        var pts = r.Compare;
        return new(ChartH + 34, (ink, y) =>
        {
            double left = M + 56, right = W - M - 10, top = y + 10, bottom = y + ChartH - 24;
            var xs = pts.Select(p => p.ChargeShown).ToList();
            var ys = pts.SelectMany(p => new[] { p.ModelShown, p.MeanShown - (p.SdShown ?? 0), p.MeanShown + (p.SdShown ?? 0) }).Where(v => v is { } d && double.IsFinite(d)).Select(v => v!.Value).ToList();
            if (xs.Count == 0 || ys.Count == 0) return;
            double x0 = xs.Min(), x1 = xs.Max(), y0 = ys.Min(), y1 = ys.Max();
            if (x1 - x0 < 1e-9) { x0 -= 0.5; x1 += 0.5; }
            double span = Math.Max(y1 - y0, Math.Max(10, y1 * 0.01));
            y0 -= span * 0.12; y1 += span * 0.12;
            double X(double v) => left + (v - x0) / (x1 - x0) * (right - left);
            double Y(double v) => bottom - (v - y0) / (y1 - y0) * (bottom - top);
            foreach (var t in PaperPages.Ticks(y0, y1, 5))
            {
                ink.Line(left, Y(t), right, Y(t), PaperInk.P.Grid, 0.5);
                ink.Text(Format.Number(t, 0), left - 6, Y(t) - 6, Spec.Small, Muted, right: true);
            }
            ink.Line(left, bottom, right, bottom, PaperInk.P.BorderStrong, 0.75);
            foreach (var t in xs.Distinct().OrderBy(v => v))
            {
                ink.Line(X(t), bottom, X(t), bottom + 4, PaperInk.P.BorderStrong, 0.75);
                ink.Text(t.ToString(r.ChargeUnit == "gr" ? "0.0#" : "0.00#", Loc.Culture), X(t), bottom + 6, Spec.Small, Muted, centre: true);
            }
            ink.Text(r.SpeedUnit, left - 6, top - 14, Spec.Small, Muted, right: true);
            ink.Text(r.ChargeUnit, right, bottom + 6 + PaperInk.LineHeight(Spec.Small), Spec.Small, Muted, right: true);
            var model = pts.Where(p => p.ModelShown != null).OrderBy(p => p.ChargeShown).Select(p => (X(p.ChargeShown), Y(p.ModelShown!.Value))).ToList();
            ink.Path(model, PaperInk.P.Accent, 2);
            foreach (var (mx, my) in model) ink.Circle(mx, my, 2.5, PaperInk.P.Accent, 1, filled: true);
            foreach (var p in pts.Where(p => p.MeanShown != null))
            {
                double cx = X(p.ChargeShown), cy = Y(p.MeanShown!.Value);
                if (p.SdShown is { } sd && sd > 0)
                {
                    ink.Line(cx, Y(p.MeanShown.Value - sd), cx, Y(p.MeanShown.Value + sd), PaperInk.P.Velocity, 1.25);
                    ink.Line(cx - 4, Y(p.MeanShown.Value - sd), cx + 4, Y(p.MeanShown.Value - sd), PaperInk.P.Velocity, 1.25);
                    ink.Line(cx - 4, Y(p.MeanShown.Value + sd), cx + 4, Y(p.MeanShown.Value + sd), PaperInk.P.Velocity, 1.25);
                }
                ink.Circle(cx, cy, 3.5, PaperInk.P.Velocity, 1, filled: true);
            }
            // the legend
            double ly = y + ChartH + 2, lx = left;
            ink.Line(lx, ly + 7, lx + 18, ly + 7, PaperInk.P.Accent, 2);
            string a = Loc.T("Paper.Report.LegendModel");
            ink.Text(a, lx + 24, ly, Spec.Small, Muted);
            lx += 24 + PaperInk.Width(a, Spec.Small) + 24;
            ink.Circle(lx + 6, ly + 7, 3.5, PaperInk.P.Velocity, 1, filled: true);
            ink.Line(lx + 6, ly + 1, lx + 6, ly + 13, PaperInk.P.Velocity, 1.25);
            ink.Text(Loc.T("Paper.Report.LegendMeasured"), lx + 18, ly, Spec.Small, Muted);
        });
    }

    static FlowItem PhotoRow(IReadOnlyList<ReportPhoto> photos)
    {
        double w = (Inner - 16) / 2, ph = 250, cap = PaperInk.LineHeight(Spec.Small) + 4;
        return new(ph + cap + 14, (ink, y) =>
        {
            for (int i = 0; i < photos.Count; i++)
            {
                double x = M + i * (w + 16);
                ink.Box(x, y, w, ph, PaperInk.P.Border, 0.75, 4);
                if (!ink.Picture(photos[i].Data, x + 4, y + 4, w - 8, ph - 8, 900))
                    ink.Text(Loc.T("Card.PhotoNotLoaded"), x + w / 2, y + ph / 2 - 6, Spec.Small, Muted, centre: true);
                ink.Text(PaperInk.Ellipsis(photos[i].Caption, Spec.Small, w), x, y + ph + 4, Spec.Small, Muted);
            }
        });
    }

    static List<FlowItem> Items(WorkupReportModel r)
    {
        var items = new List<FlowItem>();
        if (r.Banner.Length > 0) items.Add(Banner(r.Banner));
        items.Add(SectionTitle(Loc.T("Paper.Report.Status")));
        foreach (var line in r.Status) items.Add(Paragraph(line, Spec.Body, Ink, 4));
        items.Add(Paragraph(Loc.T("Paper.Report.Rules") + ": " + r.Rules, Spec.Small, Muted, 4));

        items.Add(SectionTitle(Loc.T("Paper.Report.Ladder")));
        if (r.Rows.Count == 0) items.Add(Paragraph(Loc.T("Workup.NoSteps"), Spec.Body, Muted));
        else
            items.AddRange(Table(
                [Loc.T("Plan.Pdf.Charge"), Loc.T("Paper.Report.ColModelSpeed"), Loc.T("Paper.Report.ColModelPressure"), Loc.T("Paper.Report.ColStatus"), Loc.T("Paper.Report.ColLogged"), Loc.T("Paper.Report.ColSigns")],
                [98, 86, 92, 112, 176, 140],
                r.Rows.Select(x => (new[] { (x.Picked ? "● " : "") + x.Charge, x.ModelSpeed, x.ModelPressure, x.Status, x.Logged, x.Signs }, x.Flag, x.Flagged, x.Picked || x.Confirm)).ToList()));

        items.Add(SectionTitle(Loc.T("Paper.Report.SimVsMeasured")));
        if (r.Compare.Count == 0) items.Add(Paragraph(Loc.T("Paper.Report.NothingToCompare"), Spec.Body, Muted));
        else
        {
            items.AddRange(Table(
                [Loc.T("Plan.Pdf.Charge"), Loc.T("Paper.Report.ColModelSpeed"), Loc.T("Paper.Report.ColMeasured"), Loc.T("Paper.Report.ColDifference")],
                [120, 120, 344, 120],
                r.Compare.Select(x => (new[] { x.Charge, x.Model, x.Measured, x.Difference }, "", false, false)).ToList()));
            if (r.Compare.Any(p => p.ModelShown != null || p.MeanShown != null)) items.Add(Chart(r));
        }
        items.Add(Paragraph(r.ModelNote, Spec.Small, Muted, 6));

        items.Add(SectionTitle(Loc.T("Paper.Report.Signs")));
        if (r.Strings.Count == 0) items.Add(Paragraph(Loc.T("Workup.NoShots"), Spec.Body, Muted));
        foreach (var s in r.Strings)
        {
            items.Add(new(PaperInk.LineHeight(Spec.Strong) + 6, (ink, y) => ink.Text(PaperInk.Ellipsis(s.Title, Spec.Strong, Inner), M, y + 4, Spec.Strong, Ink), KeepWithNext: true));
            if (s.Flag.Length > 0) items.Add(Paragraph(s.Flag, Spec.SmallStrong, PaperInk.P.Danger, 2));
            foreach (var shot in s.Shots) items.Add(Paragraph(shot, Spec.Small, Muted, 3));
            if (s.Note.Length > 0) items.Add(Paragraph(Loc.T("Plan.Pdf.Notes") + ": " + s.Note, Spec.Small, Muted, 3));
        }

        if (r.Photos.Count > 0)
        {
            items.Add(SectionTitle(Loc.T("Paper.Report.Photos")));
            foreach (var pair in r.Photos.Chunk(2)) items.Add(PhotoRow(pair));
        }
        items.Add(new(Gap, (_, _) => { }));
        items.Add(Paragraph(Loc.T("Workup.NotAdvice"), Spec.SmallStrong, Ink, 4));
        return items;
    }
}
