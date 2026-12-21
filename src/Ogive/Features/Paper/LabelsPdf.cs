using Ogive.Core;
using Ogive.Features.Card;
using SkiaSharp;

namespace Ogive.Features.Paper;

/// <summary>What one ammo box label holds, every text already in the user's language and units: the load's name (in bold),
/// the lines under it (most needed first: the lines a small label has no room for are the last ones), and the label and
/// value lines its QR code is made of (plain text only; <see cref="AmmoLabelText"/>).</summary>
public sealed record LabelContent(string Title, IReadOnlyList<string> Lines, IReadOnlyList<(string Label, string Value)> QrLines, bool Qr);

/// <summary>A print of labels: <see cref="Count"/> copies of one label in a size, from position <see cref="Start"/>
/// (0-based) on the first sheet, so a sheet used in part is used up.</summary>
public sealed record LabelSheet(string Title, LabelFormat Format, LabelContent Label, int Count, int Start);

/// <summary>How a label was laid out (for the tests): the QR code (null: none, or none fits), the text size in points,
/// how many lines went on, the lowest text and the text's right edge, all in points from the label's corner.</summary>
internal sealed record LabelFit(LabelQr? Qr, double QrX, double QrSide, double TextSize, int Lines, double TextBottom, double TextRight, double Width, double Height);

/// <summary>Ammo box labels as a vector PDF (SkiaSharp's PDF document, as the card): office label
/// sheets on Letter or A4, or one label a page at a label printer's size. Each label has the load, the date it was
/// loaded, the lot, the rifle and a QR code of the load summary as plain text, never a link; its modules are vector
/// squares, so it prints crisp. Text never runs past a label: it goes smaller down to a floor, then the last lines are
/// left off. The preview also outlines the empty places of the sheet; the PDF does not.</summary>
public static class LabelsPdf
{
    /// <summary>The smallest text on a label (points).</summary>
    public const double MinText = 5;

    /// <summary>The smallest size a label's words shrink to so a line fits before it is cut (points).</summary>
    public const double ReadableText = 6.5;

    static double Pt(double mm) => LabelFormats.Points(mm);

    public static int PageCount(LabelSheet sheet) => LabelFormats.Pages(sheet.Format, sheet.Count, sheet.Start);

    // ── output ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Writes the PDF whole or not at all (a new file beside it, then moved over it, as the card).</summary>
    public static void Write(LabelSheet sheet, string path) => CardPdf.Replace(path, file => Write(sheet, file));

    public static byte[] ToBytes(LabelSheet sheet)
    {
        using var ms = new MemoryStream();
        Write(sheet, ms);
        return ms.ToArray();
    }

    static void Write(LabelSheet sheet, Stream to)
    {
        var f = sheet.Format;
        float w = (float)Pt(f.PageWMm), h = (float)Pt(f.PageHMm);
        using var doc = SKDocument.CreatePdf(to, new SKDocumentPdfMetadata
        {
            Title = sheet.Title, Subject = sheet.Label.Title, Creator = "Ogive", Producer = "Ogive", Creation = DateTime.Now, Modified = DateTime.Now,
        });
        int pages = Math.Max(1, PageCount(sheet));
        for (int i = 0; i < pages; i++)
        {
            using (var canvas = doc.BeginPage(w, h)) DrawPage(new PaperInk(canvas), sheet, i, outline: false);
            doc.EndPage();
        }
        doc.Close();
    }

    /// <summary>One page as the PDF draws it, a PNG <paramref name="pixelWidth"/> wide on white paper, with the sheet's
    /// empty places outlined (the sheet's preview).</summary>
    public static byte[] PagePng(LabelSheet sheet, int index, int pixelWidth, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        var f = sheet.Format;
        double w = Pt(f.PageWMm), h = Pt(f.PageHMm);
        index = Math.Clamp(index, 0, Math.Max(0, PageCount(sheet) - 1));
        int pixelHeight = Math.Max(1, (int)Math.Round(pixelWidth * h / w));
        using var surface = SKSurface.Create(new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Rgba8888, SKAlphaType.Premul))
            ?? throw new InvalidOperationException("No surface for the label preview.");
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        canvas.Scale((float)(pixelWidth / w));
        DrawPage(new PaperInk(canvas), sheet, index, outline: true);
        cancel.ThrowIfCancellationRequested();
        canvas.Flush();
        using var picture = surface.Snapshot();
        using var png = picture.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    /// <summary>For the tests: how the label is laid out at its size.</summary>
    internal static LabelFit FitOf(LabelSheet sheet) => DrawLabel(new PaperInk(null), sheet.Label, 0, 0, Pt(sheet.Format.LabelWMm), Pt(sheet.Format.LabelHMm));

    /// <summary>For the tests: every text a page draws, and the labels on it.</summary>
    internal static (List<string> Texts, int Labels) PageTexts(LabelSheet sheet, int index)
    {
        var texts = new List<string>();
        int n = DrawPage(new PaperInk(null) { Seen = texts.Add }, sheet, index, false);
        return (texts, n);
    }

    // ── the page ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Draws a page's labels; returns how many.</summary>
    static int DrawPage(PaperInk ink, LabelSheet sheet, int page, bool outline)
    {
        var f = sheet.Format;
        int start = Math.Clamp(sheet.Start, 0, f.PerPage - 1), drawn = 0;
        double lw = Pt(f.LabelWMm), lh = Pt(f.LabelHMm);
        for (int slot = 0; slot < f.PerPage; slot++)
        {
            int n = page * f.PerPage + slot - start;
            var (xm, ym) = f.Corner(slot);
            double x = Pt(xm), y = Pt(ym);
            bool here = n >= 0 && n < sheet.Count;
            if (outline && f.Media == LabelMedia.Sheet)
                ink.Box(x, y, lw, lh, here ? PaperInk.P.Border : PaperInk.P.Grid, 0.5, Math.Min(6, lh / 8), dashed: !here);
            if (!here) continue;
            DrawLabel(ink, sheet.Label, x, y, lw, lh);
            drawn++;
        }
        return drawn;
    }

    /// <summary>One label at (x, y), w by h points.</summary>
    static LabelFit DrawLabel(PaperInk ink, LabelContent label, double x, double y, double w, double h)
    {
        double pad = Math.Clamp(Math.Min(w, h) * 0.08, 3, 12);
        double side = Math.Max(0, Math.Min(h - 2 * pad, w * 0.42));
        LabelQr? qr = label.Qr && side > 0 ? AmmoLabelText.Fit(label.QrLines, side * 25.4 / 72) : null;
        double qrX = x + w - pad - side;
        if (qr != null)
        {
            double module = side / (qr.Size + 2 * AmmoLabelText.QuietModules);
            double quiet = AmmoLabelText.QuietModules * module;
            ink.Qr(qr.Modules, qrX + quiet, y + (h - side) / 2 + quiet, module);
        }
        double textX = x + pad, textW = w - 2 * pad - (qr != null ? side + pad * 0.6 : 0), avail = h - 2 * pad;
        var lines = new List<string> { label.Title };
        lines.AddRange(label.Lines.Where(l => l.Trim().Length > 0));
        lines.RemoveAll(l => l.Trim().Length == 0);
        // The profile on every label; last, after the label's own lines, so on a small label it
        // is the line that gives way (the lines are cut from the end) and never one the user typed
        if (Core.Profiles.ProfileStamp.Line is { Length: > 0 } profile) lines.Add(profile);
        double perUnit = PaperInk.LineHeight(Spec.Body.Sized(10)) / 10, maxBody = Math.Clamp(Math.Min(w, h) / 7.5, 6.5, 16);
        int take = lines.Count;
        double size = MinText;
        for (; take >= 1; take--)
        {
            size = Math.Min(maxBody, avail / (perUnit * (take + 0.15)));
            if (size >= MinText) break;
        }
        if (take < 1) { take = 1; size = MinText; }
        // a smaller size before a cut word: the widest line fits down to a readable size, longer lines end in "…"
        double widest = 0;
        for (int i = 0; i < take; i++)
            widest = Math.Max(widest, PaperInk.Width(lines[i], i == 0 ? Spec.Strong.Sized(size * 1.15) : Spec.Body.Sized(size)));
        if (widest > textW && textW > 0) size = Math.Max(Math.Min(size, ReadableText), size * textW / widest);
        var body = Spec.Body.Sized(size);
        var title = Spec.Strong.Sized(size * 1.15);
        double total = PaperInk.LineHeight(title) + (take - 1) * PaperInk.LineHeight(body);
        double ty = y + Math.Max(pad, (h - total) / 2), right = 0;
        for (int i = 0; i < take; i++)
        {
            var spec = i == 0 ? title : body;
            string t = PaperInk.Ellipsis(lines[i], spec, textW);
            ink.Text(t, textX, ty, spec, i == 0 ? PaperInk.P.Text : PaperInk.P.TextMuted);
            right = Math.Max(right, PaperInk.Width(t, spec));
            ty += PaperInk.LineHeight(spec);
        }
        return new(qr, qrX - x, qr != null ? side : 0, size, take, ty - y, pad + right, w, h);
    }
}
