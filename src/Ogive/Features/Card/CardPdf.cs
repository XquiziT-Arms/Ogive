using Avalonia.Media;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Privacy;
using Ogive.Design;
using SkiaSharp;
using Pal = Ogive.Design.Palette;

namespace Ogive.Features.Card;

/// <summary>The paper a load card is made for.</summary>
public enum CardPaper { A4, Letter }

public static class CardPapers
{
    /// <summary>The page in points (1/72 in).</summary>
    public static (float W, float H) Points(CardPaper p) => p == CardPaper.Letter ? (612f, 792f) : (595.28f, 841.89f);

    public static string Key(CardPaper p) => p == CardPaper.Letter ? "letter" : "a4";

    public static CardPaper Parse(string? key) => string.Equals(key, "letter", StringComparison.OrdinalIgnoreCase) ? CardPaper.Letter : CardPaper.A4;
}

/// <summary>Draws the load card as a true vector PDF: text is text (selectable, searchable, sharp at any size), the
/// curves and the gauge are paths, and the only picture in the file is a shot group's own photo. The card is laid out
/// in the same units and the same type as the on-screen card, and always in the light palette. A4 and US Letter differ
/// only in height: the card keeps its width, and on Letter, where the content is taller than the page, the whole card
/// is scaled down to fit (a dry run measures it first).</summary>
public static class CardPdf
{
    const double PageW = 800;   // layout units across the page; the height follows the paper

    /// <summary>Writes the card to <paramref name="path"/>: to a new file beside it first, which then replaces it (as
    /// GMP's AtomicFile), so a failed write never leaves the old card cut short.</summary>
    public static void Write(LoadCardModel card, string path, CardPaper paper) => Replace(path, file => Write(card, file, paper));

    /// <summary>Writes <paramref name="path"/> whole or not at all: into a temp file beside it, then moved over it.</summary>
    internal static void Replace(string path, Action<Stream> write)
    {
        string full = Path.GetFullPath(path);
        string tmp = Path.Combine(Path.GetDirectoryName(full)!, "." + Path.GetFileName(full) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp");
        bool moved = false;
        try
        {
            using (var file = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                write(file);
            File.Move(tmp, full, overwrite: true);
            moved = true;
        }
        finally
        {
            if (!moved) try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>A new file name for a card to print: in a folder of its own that only this user can open (made fresh
    /// each time, so a card still open in a viewer is never in the way), under <see cref="TempRoot"/> (Ogive's own temp
    /// folder, cleared at exit and before a profile is sealed; <see cref="TempFiles"/>), with folders from earlier days
    /// cleared. Every sheet's print comes here.</summary>
    public static string PrintPath(string fileName) => PrintPath(fileName, TempRoot());

    /// <summary><see cref="PrintPath(string)"/> under <paramref name="root"/> (tests).</summary>
    internal static string PrintPath(string fileName, string root) => Path.Combine(TempFiles.NewFolder(root, TempFiles.PrintPrefix), fileName);

    /// <summary>Where prints are written: Ogive's own temp folder, <see cref="EntryLink.TempRoot"/>.
    /// The tests point it at their own folder, so no test run leaves cards in the real temp folder.</summary>
    public static Func<string> TempRoot { get; set; } = DefaultTempRoot;

    /// <summary><see cref="TempRoot"/> as Ogive sets it: <see cref="EntryLink.TempRoot"/>, read at each print (so a
    /// portable copy that moves Ogive's temp folder moves the prints too).</summary>
    internal static string DefaultTempRoot() => EntryLink.TempRoot;

    /// <summary>The card as a PDF, in memory.</summary>
    public static byte[] ToBytes(LoadCardModel card, CardPaper paper)
    {
        using var ms = new MemoryStream();
        Write(card, ms, paper);
        return ms.ToArray();
    }

    static void Write(LoadCardModel card, Stream to, CardPaper paper)
    {
        var (w, h) = CardPapers.Points(paper);
        var pages = Pages(card, w, h);
        using var doc = SKDocument.CreatePdf(to, new SKDocumentPdfMetadata
        {
            Title = card.Title, Subject = card.Stamp, Creator = "Ogive", Producer = "Ogive", Creation = DateTime.Now, Modified = DateTime.Now,
        });
        // one image per photo for the whole PDF, at about 300 dpi of the largest size it is printed at: a sheet's photo
        // is drawn in each box of its groups, on any page, and the PDF keeps an image once only when it is the same
        // image (a photo can be 30 MB, a load's photos 60 MiB)
        using var images = new PrintImages(PrintDpi / 72);
        foreach (var page in pages)
        {
            using (var canvas = doc.BeginPage(w, h))
            {
                canvas.Scale((float)(w / page.Width));
                page.Draw(new Painter(canvas, page.Width, page.Width * h / w, Pal.Light, images));
            }
            doc.EndPage();
        }
        doc.Close();
    }

    /// <summary>The resolution a shot group photo is printed at: a larger photo is made smaller for the PDF.</summary>
    internal const double PrintDpi = 300;

    /// <summary>A photo made <paramref name="want"/> pixels wide for print, or its own bytes when it is not much wider (tests).</summary>
    internal static SKImage? PrintImagesMake(byte[] data, int want, out bool own) => PrintImages.Make(data, want, out own, default);

    /// <summary>Every page in layout: the first, then what did not fit it, each scaled to fit as the first is (a long
    /// title or wordy lines can make four boxes too tall for the page; never larger than the first page).</summary>
    static List<(double Width, Action<Painter> Draw)> Pages(LoadCardModel card, double w, double h)
    {
        double width = Fit((pt, _) => pt.Draw(card), w, h);
        var pages = new List<(double, Action<Painter>)> { (width, pt => pt.Draw(card)) };
        foreach (var (ms, groups, notes) in MorePages(card))
            pages.Add((Math.Max(width, Fit((pt, _) => pt.DrawMore(card, ms, groups, notes), w, h)), pt => pt.DrawMore(card, ms, groups, notes)));
        return pages;
    }

    /// <summary>How many pages the card's PDF has.</summary>
    public static int PageCount(LoadCardModel card) => 1 + MorePages(card).Count;

    /// <summary>One page of the card as its PDF draws it, a PNG <paramref name="pixelWidth"/> wide on white paper: the
    /// card sheet's preview. <paramref name="index"/> counts from 0 and is kept within the pages. The sheet
    /// passes its own <paramref name="photos"/>, so a photo is decoded once while it is open, not at each preview, and
    /// a <paramref name="cancel"/> that stops a page nobody will see before its photos are decoded.</summary>
    public static byte[] PagePng(LoadCardModel card, CardPaper paper, int index, int pixelWidth, PrintImages? photos = null, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        var (w, h) = CardPapers.Points(paper);
        var pages = Pages(card, w, h);
        var page = pages[Math.Clamp(index, 0, pages.Count - 1)];
        int pixelHeight = Math.Max(1, (int)Math.Round(pixelWidth * h / w));
        using var surface = SKSurface.Create(new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Rgba8888, SKAlphaType.Premul))
            ?? throw new InvalidOperationException("No surface for the card preview.");
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        canvas.Scale((float)(pixelWidth / page.Width));
        var images = photos ?? new PrintImages(1);
        try
        {
            images.Cancel = cancel;
            page.Draw(new Painter(canvas, page.Width, page.Width * h / w, Pal.Light, images));
        }
        finally
        {
            images.Cancel = default;
            if (photos == null) images.Dispose();
        }
        cancel.ThrowIfCancellationRequested();
        canvas.Flush();
        using var picture = surface.Snapshot();
        using var png = picture.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    /// <summary>The whole card as one PNG, <paramref name="scale"/> pixels for each layout unit (800 across): every page
    /// of the PDF one under the other, each as tall as its content needs and never shorter than the paper's shape, so
    /// no row is cut off by a fixed height (0.11). Pure Skia like the PDF, so it may be written off the screen's
    /// thread.</summary>
    public static byte[] ToPng(LoadCardModel card, CardPaper paper, int scale = 2) => ToPng(card, paper, scale, null);

    /// <param name="seen">For tests: each text drawn, where its line ends (from the top of its page) and its page's height.</param>
    internal static byte[] ToPng(LoadCardModel card, CardPaper paper, int scale, Action<string, double, double>? seen)
    {
        var (w, h) = CardPapers.Points(paper);
        double shape = PageW * h / w;
        var draws = new List<Func<Painter, double>> { pt => pt.Draw(card) };
        foreach (var (ms, groups, notes) in MorePages(card)) draws.Add(pt => pt.DrawMore(card, ms, groups, notes));
        var heights = draws.Select(d => Math.Max(shape, Math.Ceiling(Measure((pt, _) => d(pt), PageW, shape)))).ToList();
        double total = heights.Sum();
        // a surface is limited in size: a card of very many pages is written smaller rather than not at all
        // (at most 16,000 rows at scale 2, about 100 MB, not 30,000)
        while (scale > 1 && total * scale > 16000) scale--;
        int pixelHeight = (int)Math.Min(Math.Ceiling(total * scale), 32000);
        using var surface = SKSurface.Create(new SKImageInfo((int)(PageW * scale), pixelHeight, SKColorType.Rgba8888, SKAlphaType.Premul))
            ?? throw new InvalidOperationException("No surface for the card picture.");
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        canvas.Scale(scale);
        using var images = new PrintImages(scale);
        double top = 0;
        for (int i = 0; i < draws.Count; i++)
        {
            canvas.Save();
            canvas.Translate(0, (float)top);
            canvas.ClipRect(new SKRect(0, 0, (float)PageW, (float)heights[i]));
            double height = heights[i];
            draws[i](new Painter(canvas, PageW, height, Pal.Light, images) { Seen = seen == null ? null : (t, bottom) => seen(t, bottom, height) });
            canvas.Restore();
            top += heights[i];
        }
        canvas.Flush();
        using var picture = surface.Snapshot();
        using var png = picture.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    /// <summary>Every string the PDF's pages draw, as the PDF draws them (a dry run onto a small surface; tests compare
    /// it with what the PNG holds).</summary>
    internal static List<string> PdfTexts(LoadCardModel card, CardPaper paper)
    {
        var (w, h) = CardPapers.Points(paper);
        var texts = new List<string>();
        using var surface = SKSurface.Create(new SKImageInfo(8, 8));
        using var images = new PrintImages(PrintDpi / 72);
        foreach (var page in Pages(card, w, h))
            page.Draw(new Painter(surface.Canvas, page.Width, page.Width * h / w, Pal.Light, images) { Seen = (t, _) => texts.Add(t) });
        return texts;
    }

    /// <summary>Whether a shot group sheet's title is only the box heading's own words ("Shot group").</summary>
    internal static bool SameAsHeading(string title) =>
        title.Trim().Equals(Loc.T("CardExtra.ShotGroup").Trim(), StringComparison.OrdinalIgnoreCase)
        || title.Trim().Equals(Loc.T("CardExtra.ShotGroupCaps").Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The shot group photos of one PDF or of an open card sheet's previews: each made once, at
    /// <c>pixelsPerUnit</c> pixels for each unit of the device (300 dpi on a PDF's points, 1 on a preview's pixels) at
    /// the largest size it is drawn, and kept by its contents (a SHA-256 of the bytes), so the card made again for the
    /// next preview finds it. A photo no larger than that, stored upright, keeps its own bytes, which the PDF
    /// embeds as they are; any other is decoded small (a JPEG decodes at an eighth, a quarter or half its size for
    /// free, a PNG row by row into the small size, never whole) and encoded again (JPEG at 90 for an opaque photo, else
    /// PNG), so the PDF stays smaller than the photo. A photo is drawn as stored, its EXIF orientation not
    /// applied, at every size, as the shot group window shows it and its shots were marked. A photo that
    /// cannot be decoded is none: the card says so in its box.</summary>
    public sealed class PrintImages(double pixelsPerUnit) : IDisposable
    {
        readonly Dictionary<string, (SKImage? Image, int Width, bool Own)> _made = new(StringComparer.Ordinal);
        readonly List<SKImage> _all = [];
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<byte[], string> Hashes = new();

        /// <summary>Stops the page being drawn: checked before each photo is decoded and while it is.</summary>
        internal CancellationToken Cancel { get; set; }
        /// <summary>How many times a photo was decoded to the end (tests: once for a sheet's previews). A decode
        /// stopped by <see cref="Cancel"/> part way is not counted: it kept nothing, so the next page decodes again.</summary>
        internal int Decodes { get; private set; }
        /// <summary>How many photo boxes said "the photo could not be loaded" (tests).</summary>
        internal int NotLoaded { get; set; }

        /// <summary>The photo for a box <paramref name="deviceWidth"/> device units wide.</summary>
        public SKImage? For(byte[] data, double deviceWidth)
        {
            Cancel.ThrowIfCancellationRequested();
            int want = Math.Max(1, (int)Math.Ceiling(deviceWidth * pixelsPerUnit));
            string key = Hashes.GetValue(data, d => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(d)));
            if (_made.TryGetValue(key, out var made) && (made.Image == null || made.Own || made.Width * 1.1 >= want)) return made.Image;
            var image = Make(data, want, out bool own, Cancel);
            Decodes++;
            if (image != null) _all.Add(image);
            _made[key] = (image, image?.Width ?? 0, own);
            return image;
        }

        internal static SKImage? Make(byte[] data, int want, out bool own, CancellationToken cancel = default)
        {
            own = true;
            try
            {
                using var codec = SKCodec.Create(new SKMemoryStream(data));
                if (codec == null) return null;
                var info = codec.Info;
                if (info.Width <= 0 || info.Height <= 0) return null;
                var alpha = info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul;
                bool upright = codec.EncodedOrigin == SKEncodedOrigin.TopLeft;
                bool small = info.Width <= want * 1.15;
                int target = small ? info.Width : want;
                int targetH = small ? info.Height : Math.Max(1, (int)Math.Round(info.Height * (double)want / info.Width));
                SKBitmap? decoded = null;
                try
                {
                    var size = small ? info.Size : codec.GetScaledDimensions((float)want / info.Width);
                    if (size.Width < target || size.Height <= 0) size = info.Size;
                    if (size == info.Size && !small) decoded = Rows(codec, info, target, targetH, alpha, cancel);
                    if (decoded == null)
                    {
                        cancel.ThrowIfCancellationRequested();
                        var decodeInfo = new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, alpha);
                        decoded = new SKBitmap(decodeInfo);
                        var result = codec.GetPixels(decodeInfo, decoded.GetPixels());
                        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) return null;
                    }
                    cancel.ThrowIfCancellationRequested();
                    // the PDF takes the photo's own bytes, so its GPS and camera details go first
                    if (small && upright) return SKImage.FromEncodedData(Ogive.Core.Privacy.PhotoPrivacy.Strip(data));
                    if (decoded.Width != target || decoded.Height != targetH)
                    {
                        var scaled = new SKBitmap(new SKImageInfo(target, targetH, SKColorType.Rgba8888, alpha));
                        if (!decoded.ScalePixels(scaled, new SKSamplingOptions(SKCubicResampler.Mitchell))) { scaled.Dispose(); return null; }
                        decoded.Dispose();
                        decoded = scaled;
                    }
                    using var image = SKImage.FromBitmap(decoded);
                    using var encoded = image.Encode(alpha == SKAlphaType.Opaque ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, 90);
                    if (encoded == null) return null;
                    own = false;
                    return SKImage.FromEncodedData(encoded);
                }
                finally { decoded?.Dispose(); }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { return null; }   // out of memory included: the box says the photo could not be loaded
        }

        /// <summary>A photo the codec cannot decode at a smaller size (a PNG), averaged row by row into
        /// <paramref name="w"/> by <paramref name="h"/> pixels: one row of the photo in memory, never the whole of it
        /// (a 100 megapixel photo is 400 MB decoded). Null when the codec cannot go row by row.</summary>
        static SKBitmap? Rows(SKCodec codec, SKImageInfo info, int w, int h, SKAlphaType alpha, CancellationToken cancel)
        {
            var rowInfo = new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, alpha);
            if (codec.StartScanlineDecode(rowInfo) != SKCodecResult.Success || codec.ScanlineOrder != SKCodecScanlineOrder.TopDown) return null;
            int W = info.Width, H = info.Height;
            var column = new int[W];
            var across = new int[w];
            for (int x = 0; x < W; x++) { column[x] = (int)((long)x * w / W); across[column[x]]++; }
            var row = new byte[W * 4];
            var sums = new long[w * 4];
            var output = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, alpha));
            var pixels = new byte[w * 4];
            int band = 0, rows = 0;
            var handle = System.Runtime.InteropServices.GCHandle.Alloc(row, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                void Flush()
                {
                    if (rows == 0) return;
                    for (int x = 0; x < w; x++)
                    {
                        long n = (long)across[x] * rows;
                        for (int k = 0; k < 4; k++) pixels[x * 4 + k] = (byte)((sums[x * 4 + k] + n / 2) / n);
                    }
                    System.Runtime.InteropServices.Marshal.Copy(pixels, 0, output.GetPixels() + band * output.RowBytes, w * 4);
                    Array.Clear(sums);
                    rows = 0;
                }
                for (int y = 0; y < H; y++)
                {
                    if ((y & 63) == 0) cancel.ThrowIfCancellationRequested();
                    int at = (int)((long)y * h / H);
                    if (at != band) { Flush(); band = at; }
                    if (codec.GetScanlines(handle.AddrOfPinnedObject(), 1, W * 4) != 1) Array.Clear(row);   // a row that is not there is black
                    for (int x = 0; x < W; x++)
                    {
                        int o = column[x] * 4, i = x * 4;
                        sums[o] += row[i]; sums[o + 1] += row[i + 1]; sums[o + 2] += row[i + 2]; sums[o + 3] += row[i + 3];
                    }
                    rows++;
                }
                Flush();
                return output;
            }
            catch { output.Dispose(); throw; }
            finally { handle.Free(); }
        }

        public void Dispose()
        {
            foreach (var image in _all) image.Dispose();
            _all.Clear();
            _made.Clear();
        }
    }

    /// <summary>The pages after the first: a box of summary rows each, then the shot group boxes, a few to a page.</summary>
    public static IReadOnlyList<(CardMeasurements? Rows, IReadOnlyList<CardShotGroup> Groups, IReadOnlyList<CardNote> Notes)> MorePages(LoadCardModel card)
    {
        var pages = new List<(CardMeasurements?, IReadOnlyList<CardShotGroup>, IReadOnlyList<CardNote>)>();
        if (card.Measurements is { } ms) pages.AddRange(ms.Continued.Select(c => ((CardMeasurements?)c, (IReadOnlyList<CardShotGroup>)[], (IReadOnlyList<CardNote>)[])));
        if (card.ShotGroup is { } sg) pages.AddRange(sg.Continued.Chunk(PageGroupBoxes).Select(g => ((CardMeasurements?)null, (IReadOnlyList<CardShotGroup>)g, (IReadOnlyList<CardNote>)[])));
        // the notes always go after the rest, never on the first page: as many as fit, a long one carried on
        if (card.Notes is { Count: > 0 }) pages.AddRange(NotePages(card).Select(n => ((CardMeasurements?)null, (IReadOnlyList<CardShotGroup>)[], (IReadOnlyList<CardNote>)n)));
        return pages;
    }

    /// <summary>The notes laid out on following pages by their measured height: each page takes the
    /// notes that fit it at full size; a note too tall for what is left is cut between lines and carries on at the top of
    /// the next page under its title and "(continued)", so a diary-length note prints over as many pages as it needs at a
    /// readable size, never shrunk. Measured on Letter, the shorter of the two papers, so it fits A4 as well.</summary>
    static List<List<CardNote>> NotePages(LoadCardModel card)
    {
        var (w, h) = CardPapers.Points(CardPaper.Letter);
        double width = PageW, height = PageW * h / w;
        double room = height - Measure((pt, _) => pt.DrawMore(card, null, [], []), width, height);
        double Box(CardNote n) => Measure((pt, _) => pt.NoteHeight(n), width, height) + 16;
        double inner = Painter.NoteInner(width);
        string Join(List<string> lines, int from, int count) => string.Join("\n", lines.Skip(from).Take(count));

        var pages = new List<List<CardNote>>();
        var page = new List<CardNote>();
        double used = 0;
        void Next() { if (page.Count > 0) pages.Add(page); page = []; used = 0; }
        foreach (var note in card.Notes ?? [])
        {
            double need = Box(note);
            if (used + need <= room) { page.Add(note); used += need; continue; }
            if (need <= room) { Next(); page.Add(note); used = need; continue; }
            // too tall for a whole page: cut it between its lines, as many on each page as fit
            var lines = Painter.NoteLines(note.Text, inner);
            string title = note.Title;
            int at = 0;
            // a box grows by one line height per line: measured once per title from one and two lines, so the cut is
            // worked out, not found by measuring the long text again and again
            (string Title, double One, double Step) per = ("", 0, 0);
            int Fits(double left, int most)
            {
                if (per.Title != title || per.One == 0)
                {
                    double one = Box(new(title, "x"));
                    per = (title, one, Box(new(title, "x\nx")) - one);
                }
                int k = per.Step > 0 ? (int)Math.Floor((left - per.One) / per.Step) + 1 : most;
                k = Math.Clamp(k, 0, most);
                // checked against the real measure of the piece (one measure, a page's worth of text)
                while (k > 0 && Box(new(title, Join(lines, at, k))) > left) k--;
                return k;
            }
            while (at < lines.Count)
            {
                double left = room - used;
                // the most lines that fit in what is left of the page
                int lo = Fits(left, lines.Count - at);
                // a few lines at the foot of a page are not worth starting there: begin on the next page
                if (page.Count > 0 && lo < Math.Min(3, lines.Count - at)) { Next(); continue; }
                int take = Math.Max(lo, 1);   // a fresh page always takes a line, so this always ends
                var piece = new CardNote(title, Join(lines, at, take));
                page.Add(piece);
                used += Box(piece);
                at += take;
                if (at < lines.Count) { Next(); title = Loc.F("CardExtra.Continued", note.Title); }
            }
        }
        Next();
        return pages;
    }

    /// <summary>Shot group boxes on a following page.</summary>
    const int PageGroupBoxes = 4;

    /// <summary>The smallest a page is ever drawn: half its size (body type stays near 5 pt on paper). The notes are
    /// laid out so they never need it; a page that would need more runs past its edge rather than become unreadable.</summary>
    internal const double MinScale = 0.5;

    /// <summary>The width of layout that makes a page's content fit the page: the scale only ever shrinks the page, and
    /// never past <see cref="MinScale"/>.</summary>
    static double Fit(Func<Painter, double, double> draw, double w, double h)
    {
        double width = PageW, most = PageW / MinScale;
        for (int i = 0; i < 6 && width < most; i++)
        {
            double height = width * h / w;
            double needed = Measure(draw, width, height);
            if (needed <= height + 0.01) break;
            width = Math.Min(width * Math.Min(needed / height, 1.5) * 1.001, most);
        }
        return width;
    }

    /// <summary>Each page of the PDF: the height its content needs and the height it has, at the scale it is drawn
    /// (for the tests: nothing may run past the page's edge).</summary>
    internal static IReadOnlyList<(double Needed, double Height)> PageFits(LoadCardModel card, CardPaper paper)
    {
        var (w, h) = CardPapers.Points(paper);
        double width = Fit((pt, _) => pt.Draw(card), w, h);
        var list = new List<(double, double)> { (Measure((pt, _) => pt.Draw(card), width, width * h / w), width * h / w) };
        foreach (var (ms, groups, notes) in MorePages(card))
        {
            double mw = Math.Max(width, Fit((pt, _) => pt.DrawMore(card, ms, groups, notes), w, h));
            list.Add((Measure((pt, _) => pt.DrawMore(card, ms, groups, notes), mw, mw * h / w), mw * h / w));
        }
        return list;
    }

    /// <summary>A following page's title as the page prints it, two lines at most of <paramref name="width"/> layout units
    /// (for the tests).</summary>
    internal static IReadOnlyList<string> ContinuedTitle(string title, double width = PageW - 96)
    {
        var s = Painter.TitleSpec;
        return Painter.WrapFor(Painter.Continued(title, s, width, 2), s, width, 2);
    }

    /// <summary>The height the content needs at this width (a dry run into a recording).</summary>
    static double Measure(Func<Painter, double, double> draw, double width, double height)
    {
        using var rec = new SKPictureRecorder();
        using var canvas = rec.BeginRecording(new SKRect(0, 0, (float)width, (float)height * 4));
        return draw(new Painter(canvas, width, height, Pal.Light), width);
    }

    // ── type ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Inter's four weights, from the font package the window uses; a system face when they are not there.</summary>
    internal static class Faces
    {
        static readonly Dictionary<int, SKTypeface> Cache = [];
        static readonly Dictionary<int, SKTypeface?> Fallback = [];

        public static SKTypeface Get(FontWeight weight)
        {
            int key = weight == FontWeight.Bold ? 700 : weight == FontWeight.SemiBold ? 600 : weight == FontWeight.Medium ? 500 : 400;
            lock (Cache)
            {
                if (Cache.TryGetValue(key, out var t)) return t;
                string name = key switch { 700 => "Bold", 600 => "SemiBold", 500 => "Medium", _ => "Regular" };
                SKTypeface? face = null;
                try
                {
                    using var s = Avalonia.Platform.AssetLoader.Open(new Uri($"avares://Avalonia.Fonts.Inter/Assets/Inter-{name}.ttf"));
                    face = SKTypeface.FromStream(s);
                }
                catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException or FileNotFoundException) { }
                face ??= SKTypeface.FromFamilyName("Inter", key >= 600 ? SKFontStyle.Bold : SKFontStyle.Normal) ?? SKTypeface.Default;
                return Cache[key] = face;
            }
        }

        /// <summary>A face that has the character when Inter does not (CJK and the like), by the same list the window uses.</summary>
        public static SKTypeface? For(int codepoint)
        {
            lock (Fallback)
            {
                if (Fallback.TryGetValue(codepoint, out var t)) return t;
                var fm = SKFontManager.Default;
                foreach (var family in Fonts.Fallbacks(Loc.Language))
                    if (fm.MatchCharacter(family, SKFontStyle.Normal, null, codepoint) is { } m && m.ContainsGlyph(codepoint)) return Fallback[codepoint] = m;
                return Fallback[codepoint] = fm.MatchCharacter(codepoint);
            }
        }
    }

    readonly record struct Spec(double Size, FontWeight Weight = FontWeight.Normal, double Spacing = 0);

    /// <summary>How many lines the "photo could not be loaded" note takes, uncut, in a photo box
    /// <paramref name="width"/> wide, in the current language (it is drawn on up to 4).</summary>
    internal static int PhotoNoteLines(double width) =>
        Painter.WrapFor(Loc.T("Card.PhotoNotLoaded"), Painter.PhotoNote(width), width - 12, int.MaxValue).Count;

    // ── the page ─────────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Painter(SKCanvas canvas, double width, double height, Pal p, PrintImages? images = null)
    {
        SKCanvas c = canvas;
        const double Margin = 48;

        /// <summary>Told each line of text drawn and its top (the tests read what the picture holds).</summary>
        /// <summary>For tests: each text drawn and where its line ends, from the top of the page (a text drawn past the
        /// page's clip was "seen" all the same).</summary>
        public Action<string, double>? Seen { get; init; }

        static SKColor Col(Color k) => new(k.R, k.G, k.B, k.A);

        // text sizes the screen card uses
        static readonly Spec Body = new(13), Small = new(12), Micro = new(10.5, FontWeight.SemiBold, 0.9);

        // ── text primitives ──────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The text cut into runs, each in the face that has its characters.</summary>
        static IEnumerable<(string Text, SKTypeface Face)> Runs(string text, SKTypeface main)
        {
            text = Ogive.Core.Format.Plain(text);   // Paper draws a soft hyphen as a hyphen
            var sb = new System.Text.StringBuilder();
            SKTypeface? face = null;
            for (int i = 0; i < text.Length;)
            {
                int cp = char.ConvertToUtf32(text, i);
                int len = char.IsSurrogatePair(text, i) ? 2 : 1;
                var f = cp <= 0x20 || main.ContainsGlyph(cp) ? main : Faces.For(cp) ?? main;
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
            using var f = Font(Faces.Get(s.Weight), s.Size);
            var m = f.Metrics;
            return -m.Ascent + m.Descent + m.Leading;
        }

        static double Width(string text, Spec s)
        {
            double w = 0;
            foreach (var (t, face) in Runs(text, Faces.Get(s.Weight)))
            {
                using var f = Font(face, s.Size);
                w += f.MeasureText(t) + s.Spacing * new System.Globalization.StringInfo(t).LengthInTextElements;
            }
            return w;
        }

        /// <summary>Draws one line with its top-left at (x, y); returns its width.</summary>
        double Text(string text, double x, double y, Spec s, Color colour, bool right = false)
        {
            double w = Width(text, s);
            Seen?.Invoke(text, y + LineHeight(s));
            if (right) x -= w;
            using var paint = new SKPaint { Color = Col(colour), IsAntialias = true };
            double cx = x;
            foreach (var (t, face) in Runs(text, Faces.Get(s.Weight)))
            {
                using var f = Font(face, s.Size);
                var m = f.Metrics;
                float baseline = (float)(y - m.Ascent);
                if (s.Spacing == 0)
                {
                    c.DrawText(t, (float)cx, baseline, SKTextAlign.Left, f, paint);
                    cx += f.MeasureText(t);
                }
                else
                {
                    // letter-spaced: one run of positioned glyphs, so it is still one piece of text in the file
                    var glyphs = f.GetGlyphs(t);
                    var adv = f.GetGlyphWidths(glyphs);
                    var pos = new SKPoint[glyphs.Length];
                    double px = cx;
                    for (int i = 0; i < glyphs.Length; i++) { pos[i] = new((float)px, baseline); px += adv[i] + s.Spacing; }
                    using var b = new SKTextBlobBuilder();
                    b.AddPositionedRun(glyphs, f, pos);
                    using var blob = b.Build();
                    c.DrawText(blob, 0, 0, paint);
                    cx = px;
                }
            }
            return w;
        }

        /// <summary>The text as wrapped lines no wider than <paramref name="max"/>; past <paramref name="maxLines"/> the last one ends in "…".</summary>
        static List<string> Wrap(string text, Spec s, double max, int maxLines = int.MaxValue)
        {
            var lines = new List<string>();
            foreach (var para in (text ?? "").Split('\n'))
            {
                var words = para.Split(' ');
                string line = "";
                void Flush() { lines.Add(line); line = ""; }
                foreach (var word in words)
                {
                    string tryLine = line.Length == 0 ? word : line + " " + word;
                    if (Width(tryLine, s) <= max || line.Length == 0 && Width(word, s) <= max) { line = tryLine; continue; }
                    if (line.Length > 0) Flush();
                    // a word wider than the line (or a language with no spaces) breaks between characters
                    string rest = word;
                    while (Width(rest, s) > max && rest.Length > 1)
                    {
                        int n = 1;
                        while (n < rest.Length && Width(rest[..(n + 1)], s) <= max) n++;
                        lines.Add(rest[..n]);
                        rest = rest[n..];
                    }
                    line = rest;
                }
                Flush();
            }
            if (lines.Count > maxLines)
            {
                lines = lines.Take(maxLines).ToList();
                lines[^1] = Ellipsis(lines[^1] + "…", s, max);
            }
            return lines;
        }

        /// <summary>A following page's title with its "(continued)": the title is cut to fit first, so the mark is never
        /// what the "…" takes.</summary>
        public static string Continued(string title, Spec s, double max, int maxLines)
        {
            static string F(string t) => Loc.F("CardExtra.Continued", t);
            if (Wrap(F(title), s, max).Count <= maxLines) return F(title);
            // the longest cut that fits, found by halving (the lines only grow with the title)
            int lo = 0, hi = title.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (Wrap(F(title[..mid].TrimEnd() + "…"), s, max).Count <= maxLines) lo = mid; else hi = mid - 1;
            }
            return F(title[..lo].TrimEnd() + "…");
        }

        public static List<string> WrapFor(string text, Spec s, double max, int maxLines) => Wrap(text, s, max, maxLines);

        /// <summary>The "photo could not be loaded" note's type for a photo box <paramref name="width"/> wide.</summary>
        public static Spec PhotoNote(double width) => new(Math.Clamp(width / 12, 7, 11), FontWeight.Medium);

        /// <summary>The text cut with "…" so it fits <paramref name="max"/>.</summary>
        static string Ellipsis(string text, Spec s, double max)
        {
            if (Width(text, s) <= max) return text;
            text = text.TrimEnd('…');
            while (text.Length > 0 && Width(text + "…", s) > max) text = text[..^1];
            return text + "…";
        }

        double Lines(IReadOnlyList<string> lines, double x, double y, Spec s, Color colour, double max = 0, bool centre = false)
        {
            double lh = LineHeight(s);
            foreach (var l in lines)
            {
                double dx = centre ? (max - Width(l, s)) / 2 : 0;
                if (l.Length > 0) Text(l, x + dx, y, s, colour);
                y += lh;
            }
            return y;
        }

        // ── shapes ───────────────────────────────────────────────────────────────────────────────────────────────

        void Fill(SKRect r, Color colour, double radius = 0)
        {
            using var paint = new SKPaint { Color = Col(colour), IsAntialias = true };
            if (radius > 0) c.DrawRoundRect(r, (float)radius, (float)radius, paint); else c.DrawRect(r, paint);
        }

        void Stroke(SKRect r, Color colour, double thickness, double radius = 0)
        {
            using var paint = new SKPaint { Color = Col(colour), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)thickness };
            double h = thickness / 2;
            var inner = new SKRect((float)(r.Left + h), (float)(r.Top + h), (float)(r.Right - h), (float)(r.Bottom - h));
            if (radius > 0) c.DrawRoundRect(inner, (float)Math.Max(0, radius - h), (float)Math.Max(0, radius - h), paint); else c.DrawRect(inner, paint);
        }

        void Card(SKRect r)
        {
            Fill(r, p.Surface, 12);
            Stroke(r, p.Border, 1, 12);
        }

        void Line(double x1, double y1, double x2, double y2, Color colour, double thickness, float[]? dash = null, bool round = false)
        {
            using var paint = new SKPaint { Color = Col(colour), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)thickness, StrokeCap = round ? SKStrokeCap.Round : SKStrokeCap.Butt };
            if (dash != null) paint.PathEffect = SKPathEffect.CreateDash(dash, 0);
            c.DrawLine((float)x1, (float)y1, (float)x2, (float)y2, paint);
        }

        void Dot(double x, double y, double r, Color fill) { using var paint = new SKPaint { Color = Col(fill), IsAntialias = true }; c.DrawCircle((float)x, (float)y, (float)r, paint); }

        void Ring(double x, double y, double r, Color colour, double thickness, float[]? dash = null)
        {
            using var paint = new SKPaint { Color = Col(colour), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)thickness };
            if (dash != null) paint.PathEffect = SKPathEffect.CreateDash(dash, 0);
            c.DrawCircle((float)x, (float)y, (float)r, paint);
        }

        /// <summary>An icon (24-unit line drawing, stroked 1.6 with round ends) with its top-left at (x, y).</summary>
        void Icon(string name, double x, double y, double size, Color colour)
        {
            using var path = SKPath.ParseSvgPathData(Icons.Data(name));
            if (path == null) return;
            using var paint = new SKPaint { Color = Col(colour), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.6f, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
            c.Save();
            c.Translate((float)x, (float)y);
            c.Scale((float)(size / 24));
            c.DrawPath(path, paint);
            c.Restore();
        }

        void Logo(double x, double y, double size)
        {
            c.Save();
            c.Translate((float)x, (float)y);
            c.Scale((float)(size / 24));
            using (var curve = SKPath.ParseSvgPathData(Icons.MarkCurve))
            using (var paint = new SKPaint { Color = Col(Pal.Mix(p.Accent, 0.6)), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, StrokeCap = SKStrokeCap.Round })
                c.DrawPath(curve, paint);
            using (var arch = SKPath.ParseSvgPathData(Icons.MarkArch))
            using (var paint = new SKPaint { Color = Col(p.Accent), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.2f, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round })
                c.DrawPath(arch, paint);
            c.Restore();
        }

        Color Tone(string tone) => tone switch
        {
            "ok" => p.Ok, "warn" => p.Warn, "danger" => p.Danger, "accent" => p.AccentInk, "faint" => p.TextFaint, _ => p.TextMuted,
        };

        Color ToneSoft(string tone) => tone switch
        {
            "ok" => p.OkSoft, "warn" => p.WarnSoft, "danger" => p.DangerSoft, "accent" => p.AccentSoft, _ => p.Raised,
        };

        /// <summary>A card around content that is not yet drawn: the content is recorded first, so the box can be as tall as
        /// it turns out, then the box goes down and the content over it. <paramref name="content"/> gets the inner left, top
        /// and width and returns its bottom.</summary>
        double Boxed(double x, double y, double w, double padL, double padT, double padR, double padB, Func<double, double, double, double> content)
        {
            var saved = c;
            using var rec = new SKPictureRecorder();
            c = rec.BeginRecording(new SKRect(-2000, -2000, (float)width + 2000, (float)height * 8));
            double end;
            try { end = content(x + 1 + padL, y + 1 + padT, w - 2 - padL - padR); }
            finally { c = saved; }
            using var pic = rec.EndRecording();
            double bottom = end + padB + 1;
            Card(new SKRect((float)x, (float)y, (float)(x + w), (float)bottom));
            c.DrawPicture(pic);
            return bottom;
        }

        // ── the card ─────────────────────────────────────────────────────────────────────────────────────────────

        public static readonly Spec TitleSpec = new(26, FontWeight.SemiBold, -0.4);

        /// <summary>The page's top: the logo, the stamp, the title and subtitle; the y below it. A following page of the
        /// PDF has the title marked "(continued)" and no subtitle.</summary>
        double Header(LoadCardModel m, double cw, bool more)
        {
            Fill(new SKRect(0, 0, (float)width, (float)height * 4), p.Surface);
            double y = 40;

            // who made it, and the stamp
            var stamp = new Spec(12, FontWeight.Bold, 1.2);
            double stampW = Width(m.Stamp, stamp) + 24 + 3, stampH = LineHeight(stamp) + 12 + 3;
            double rowH = Math.Max(26, stampH);
            var name = new Spec(17, FontWeight.SemiBold);
            Logo(Margin, y + (rowH - 26) / 2, 26);
            Text("Ogive", Margin + 26 + 8, y + (rowH - LineHeight(name)) / 2, name, p.Text);
            var box = new SKRect((float)(Margin + cw - stampW), (float)(y + (rowH - stampH) / 2), (float)(Margin + cw), (float)(y + (rowH + stampH) / 2));
            Stroke(box, p.Danger, 1.5, 6);
            Text(m.Stamp, box.Left + 1.5 + 12, box.Top + 1.5 + 6, stamp, p.Danger);
            y += rowH + 26;

            // title and subtitle
            var title = TitleSpec;
            y = Lines(Wrap(more ? Continued(m.Title, title, cw, 2) : m.Title, title, cw, 2), Margin, y, title, p.Text) + 6;
            var sub = new Spec(13.5);
            if (m.Subtitle.Length > 0 && !more) y = Lines(Wrap(m.Subtitle, sub, cw, 2), Margin, y, sub, p.TextMuted);
            y += 22;
            return y;
        }


        /// <summary>Draws the whole card; returns the height its content needs (the page's, or more when it does not fit).</summary>
        public double Draw(LoadCardModel m)
        {
            double cw = width - 2 * Margin;
            double y = Header(m, cw, false);

            y = Result(m, Margin, y, cw) + 16;
            y = Curves(m, Margin, y, cw);
            if (m.HasExtras) y = Extras(m, Margin, y + 16, cw);
            y += 20;
            y = Inputs(m, Margin, y, cw);
            return Foot(m, y, cw);
        }

        /// <summary>A following page: the boxes that did not fit the first (the summary's rows, or shot group boxes), under
        /// the same head and above the same foot, so the stripe's notice is on every page.</summary>
        public double DrawMore(LoadCardModel m, CardMeasurements? ms, IReadOnlyList<CardShotGroup> groups, IReadOnlyList<CardNote> notes)
        {
            double cw = width - 2 * Margin;
            double y = Header(m, cw, true);
            if (ms != null) y = Measurements(ms, Margin, y, cw) + 16;
            foreach (var g in groups) y = ShotGroup(g, Margin, y, 440) + 16;
            foreach (var n in notes) y = NoteBox(n, Margin, y, cw) + 16;
            return Foot(m, y + 4, cw);
        }

        /// <summary>Which model, which build, which day, and the stripe: at the foot of the page; returns the height the page
        /// needs.</summary>
        double Foot(LoadCardModel m, double y, double cw)
        {
            var date = Small;
            double dateW = Width(m.DateText, date);
            var left = Wrap(m.ModelLine, Small, cw - dateW - 16);
            var made = Wrap(m.MadeLine, Small, cw - dateW - 16);
            double gridH = Math.Max((left.Count + made.Count) * LineHeight(Small) + 2, LineHeight(date));
            double modelH = 2 + 8 + gridH + 14;
            var foot = new Spec(12.5, FontWeight.SemiBold);
            var footLines = Wrap(m.Footer, foot, cw);
            double stripeH = 22 + footLines.Count * LineHeight(foot);
            double needed = y + modelH + stripeH;
            double top = Math.Max(y, height - stripeH - modelH);
            Fill(new SKRect((float)Margin, (float)top, (float)(Margin + cw), (float)(top + 2)), p.Accent);
            double ly = top + 2 + 8;
            ly = Lines(left, Margin, ly, Small, p.Text);
            Lines(made, Margin, ly + 2, Small, p.TextMuted);
            Text(m.DateText, Margin + cw, top + 2 + 8, date, p.TextMuted, right: true);
            double sy = Math.Max(height - stripeH, top + modelH);
            Fill(new SKRect(0, (float)sy, (float)width, (float)(sy + stripeH)), p.Text);
            Lines(footLines, Margin, sy + 11, foot, p.Surface, cw, centre: true);
            return needed;
        }

        /// <summary>The result card: the three figures, the gauge, and the four lesser figures; its bottom.</summary>
        double Result(LoadCardModel m, double x, double y, double cw) => Boxed(x, y, cw, 22, 18, 22, 16, (ix, iy, inner) =>
        {
            const double gaugeCol = 96 + 8;
            double rest = inner - gaugeCol, unit = rest / 3.25;
            double[] colW = [unit * 1.3, unit, unit * 0.95];
            var value = new Spec(30, FontWeight.SemiBold, -0.6);
            var unitSpec = new Spec(13);
            double valueH = LineHeight(value), unitH = LineHeight(unitSpec);
            const double rowH = 96;

            // a figure's caption, with the dot in the chart's colour; returns the bottom
            double Caption(string text, double cx, double cy, double w, Color? dot)
            {
                double lx = cx;
                if (dot is { } d) { Dot(cx + 4, cy + 3 + 4, 4, d); lx += 15; }
                return Lines(Wrap(text, Micro, w - (lx - cx)), lx, cy, Micro, p.TextFaint);
            }
            double Figure(string text, string unitText, double cx, double cy)
            {
                double w = Text(text, cx, cy, value, p.Text);
                if (unitText.Length > 0) Text(unitText, cx + w + 6, cy + valueH - unitH - 6, unitSpec, p.TextMuted);
                return cy + valueH;
            }

            // muzzle velocity
            double fy = Caption(Loc.T("Canvas.MuzzleVelocityCaps"), ix, iy, colW[0] - 10, p.Velocity) + 4;
            double next = Figure(m.VelocityText, m.VelocityUnit, ix, fy) + 4;
            Lines(Wrap(m.EnergyText, Small, colW[0] - 10), ix, next, Small, p.TextMuted);

            // peak pressure and its level
            double cx1 = ix + colW[0];
            fy = Caption(Loc.T("Canvas.PeakPressureCaps"), cx1, iy, colW[1] - 10, p.Accent) + 4;
            next = Figure(m.PressureText, m.PressureUnit, cx1, fy) + 4;
            var chipText = new Spec(11.5, FontWeight.Medium);
            double tw = Width(m.LevelText, chipText), chipH = Math.Max(12, LineHeight(chipText)) + 8;
            Fill(new SKRect((float)cx1, (float)next, (float)(cx1 + 9 + 12 + 6 + tw + 11), (float)(next + chipH)), ToneSoft(m.LevelTone), chipH / 2);
            Icon(m.LevelIcon, cx1 + 9, next + (chipH - 12) / 2, 12, Tone(m.LevelTone));
            Text(m.LevelText, cx1 + 9 + 12 + 6, next + (chipH - LineHeight(chipText)) / 2, chipText, Tone(m.LevelTone));

            // the limit
            double cx2 = cx1 + colW[1];
            fy = Caption(Loc.T("Card.PressureLimitCaps"), cx2, iy, colW[2], null) + 4;
            next = Figure(m.LimitText, m.HasLimit ? m.PressureUnit : "", cx2, fy) + 4;
            Lines(Wrap(Loc.T("Card.TheCartridgesLimit"), Small, colW[2]), cx2, next, Small, p.TextMuted);

            // the gauge, with its figure in the middle
            double gx = ix + rest + 8, gy = iy + (rowH - 96) / 2;
            Gauge(m, gx + 48, gy + 48, 96);
            var pct = new Spec(17, FontWeight.SemiBold);
            var of = new Spec(11);
            double by = gy + 48 - (LineHeight(pct) + LineHeight(of)) / 2;
            Text(m.PercentText, gx + 48 - Width(m.PercentText, pct) / 2, by, pct, p.Text);
            string ofText = Loc.T("Canvas.OfLimit");
            Text(ofText, gx + 48 - Width(ofText, of) / 2, by + LineHeight(pct), of, p.TextMuted);

            // the rule, and the four lesser figures
            double ry = iy + rowH + 14;
            Fill(new SKRect((float)ix, (float)ry, (float)(ix + inner), (float)(ry + 1)), p.Border);
            double sy = ry + 1 + 12;
            var stat = new Spec(20, FontWeight.SemiBold, -0.4);
            double q = inner / 4, bottom = sy;
            (string Cap, string Val, string Unit)[] stats =
            [
                (Loc.T("Canvas.ChargeCaps"), m.ChargeText, m.ChargeUnit), (Loc.T("Canvas.CaseFillCaps"), m.FillText, "%"),
                (Loc.T("Canvas.BurntCaps"), m.BurntText, "%"), (Loc.T("Canvas.BarrelTimeCaps"), m.BarrelTimeText, "ms"),
            ];
            for (int i = 0; i < 4; i++)
            {
                double sx = ix + q * i;
                double vy = Lines(Wrap(stats[i].Cap, Micro, q - 4), sx, sy, Micro, p.TextFaint) + 3;
                double w = Text(stats[i].Val, sx, vy, stat, p.Text);
                // the percent sign sits where the language puts it (U13): "62.4 %", but "62.4%" in Japanese
                // review, N3: any space before the sign (fr has a no-break space) keeps the wide gap
                string pc = Loc.T("Common.Percent");
                int sign = pc.IndexOf('%');
                double gap = stats[i].Unit == "%" && !(sign > 0 && char.IsWhiteSpace(pc[sign - 1])) ? 1 : 4;
                Text(stats[i].Unit, sx + w + gap, vy + LineHeight(stat) - LineHeight(Small) - 3, Small, p.TextMuted);
                bottom = Math.Max(bottom, vy + LineHeight(stat));
            }
            return bottom;
        });

        void Gauge(LoadCardModel m, double cx, double cy, double size)
        {
            const double start = 135, sweep = 270, span = PressureGauge.Span, th = 8;
            double r = size / 2 - th / 2 - 2;
            double Angle(double ratio) => start + sweep * Math.Clamp(ratio / span, 0, 1);
            void Arc(double from, double to, Color colour, double thickness)
            {
                using var path = new SKPath();
                path.AddArc(new SKRect((float)(cx - r), (float)(cy - r), (float)(cx + r), (float)(cy + r)), (float)from, (float)(to - from));
                using var paint = new SKPaint { Color = Col(colour), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)thickness, StrokeCap = SKStrokeCap.Round };
                c.DrawPath(path, paint);
            }
            Arc(Angle(0), Angle(span), p.Border, th);
            if (m.Level == PressureLevel.Unknown) return;
            Arc(Angle(1.03), Angle(span), Pal.Mix(p.Danger, 0.35), th);
            var tone = m.Level switch { PressureLevel.Over => p.Danger, PressureLevel.Near => p.Warn, _ => p.Ok };
            if (m.Ratio > 0.004)
            {
                Arc(Angle(0), Angle(m.Ratio), Pal.Mix(tone, 0.22), th + 8);
                Arc(Angle(0), Angle(m.Ratio), tone, th);
            }
            double a = Angle(1) * Math.PI / 180, half = th * 0.5;
            Line(cx + Math.Cos(a) * (r - half), cy + Math.Sin(a) * (r - half), cx + Math.Cos(a) * (r + half), cy + Math.Sin(a) * (r + half), p.Text, 2);
        }

        // ── the curves ───────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>The two chart cards side by side; the bottom of the taller.</summary>
        double Curves(LoadCardModel m, double x, double y, double cw)
        {
            double w = (cw - 16) / 2;
            double b1 = Chart(Loc.T("Canvas.Pressure"), m.PressureCaption, m.PressureChart, m.CurveHeight, x, y, w);
            double b2 = Chart(Loc.T("Canvas.Velocity"), m.VelocityCaption, m.VelocityChart, m.CurveHeight, x + w + 16, y, w);
            return Math.Max(b1, b2);
        }

        double Chart(string title, string caption, ChartModel model, double chartH, double x, double y, double w) => Boxed(x, y, w, 14, 12, 10, 6, (ix, iy, inner) =>
        {
            var head = new Spec(13, FontWeight.SemiBold);
            double hw = Text(title, ix + 4, iy, head, p.Text);
            Text(caption, ix + 4 + hw + 8, iy + (LineHeight(head) - LineHeight(Small)) / 2, Small, p.TextMuted);
            double top = iy + LineHeight(head) + 6;
            DrawChart(model, ix, top, inner, chartH);
            return top + chartH;
        });

        /// <summary>One curve over a quiet grid, as the screen draws it without the pointer: limit line, the curve with its
        /// soft fill, the peak ring and the marks.</summary>
        void DrawChart(ChartModel m, double x, double y, double w, double h)
        {
            if (m.X.Length < 2) return;
            // the lines' words go outside the plot on the right, as on the screen
            var lab = new Spec(10.5, FontWeight.Medium);
            var bandWords = m.Bands is null || w < 260 ? new List<string>()
                : [PressureBands.LineLabel(PressureBands.Low), PressureBands.LineLabel(PressureBands.High), m.LimitLabel];
            double rightPad = bandWords.Count == 0 ? 14 : Math.Min(w * 0.3, bandWords.Max(t => Width(t, lab)) + 14);
            var plot = new SKRect((float)(x + 46), (float)(y + 10), (float)(x + w - rightPad), (float)(y + h - 26));
            double pw = plot.Width, ph = plot.Height;
            var (xs, ys) = CurveChart.Resample(m.X, m.Y, 180);
            double xMax = m.X[^1] > 0 ? m.X[^1] : 1, yHigh = m.Y.Max();
            foreach (var o in m.Overlays) if (o.X.Length > 0) { xMax = Math.Max(xMax, o.X[^1]); yHigh = Math.Max(yHigh, o.Y.Max()); }
            if (m.Limit is { } lim) yHigh = Math.Max(yHigh, lim);
            double yMax = m.YMax ?? CurveChart.Top(yHigh);
            double Px(double v) => plot.Left + v / xMax * pw;
            double Py(double v) => plot.Bottom - v / yMax * ph;
            var chartFont = new Spec(10.5);

            double yStep = Ogive.Controls.Draw.NiceStep(yMax, 4);
            foreach (double v in Ogive.Controls.Draw.Ticks(0, yMax, yStep, yStep * 0.01, 32))
            {
                double gy = Math.Round(Py(v)) + 0.5;
                Line(plot.Left, gy, plot.Right, gy, p.Grid, 1);
                string t = Ogive.Controls.Draw.Tick(v, yStep);
                Text(t, plot.Left - 8, gy - LineHeight(chartFont) / 2, chartFont, p.TextFaint, right: true);
            }
            double xStep = Ogive.Controls.Draw.NiceStep(xMax, Math.Max(3, (int)(pw / 90)));
            foreach (double v in Ogive.Controls.Draw.Ticks(0, xMax, xStep, xStep * 0.01, 64))
            {
                bool last = v + xStep > xMax + xStep * 0.01 && m.XUnit.Length > 0;
                string t = last ? Ogive.Controls.Draw.Tick(v, xStep) + " " + m.XUnit : Ogive.Controls.Draw.Tick(v, xStep);
                double tx = Math.Clamp(Px(v) - Width(t, chartFont) / 2, plot.Left, plot.Right - Width(t, chartFont));
                Text(t, tx, plot.Bottom + 7, chartFont, p.TextFaint);
            }

            var tone = CurveChart.ToneColor(p, m.Tone);

            // the pressure colours behind the curve, dashed lines at Pmax −25 %, −15 % and the limit, their words outside
            if (m.Bands is { } bands && bands.Limit <= yMax)
            {
                c.Save();
                c.ClipRect(plot);
                var stops = bands.Stops;
                for (int i = 1; i < stops.Count; i++)
                {
                    var (a, b) = (stops[i - 1], stops[i]);
                    if (b.Value <= a.Value) continue;
                    float ya = (float)Py(a.Value), yb = (float)Py(b.Value);
                    using var paint = new SKPaint { IsAntialias = true };
                    paint.Shader = SKShader.CreateLinearGradient(new SKPoint(0, ya), new SKPoint(0, yb),
                        [Col(PressureBands.WithAlpha(a.Color, a.Alpha)), Col(PressureBands.WithAlpha(b.Color, b.Alpha))], SKShaderTileMode.Clamp);
                    c.DrawRect(new SKRect(plot.Left, Math.Min(ya, yb), plot.Right, Math.Max(ya, yb)), paint);
                }
                Fill(new SKRect(plot.Left, plot.Top, plot.Right, (float)Math.Max(plot.Top, Py(bands.Limit))), PressureBands.WithAlpha(PressureBands.Red, 0.32));
                c.Restore();
                var lines = bands.Lines;
                for (int i = 0; i < lines.Count; i++)
                {
                    double ly = Math.Round(Py(lines[i])) + 0.5;
                    if (ly < plot.Top || ly > plot.Bottom) continue;
                    if (i == 2) Line(plot.Left, ly, plot.Right, ly, Pal.Mix(p.Danger, 0.9), 1.2, [5, 4]);
                    else Line(plot.Left, ly, plot.Right, ly, Pal.Mix(p.Text, 0.45), 1, [4, 4]);
                }
                if (bandWords.Count > 0)
                {
                    var tops = CurveChart.LabelTops(lines.Select(v => Py(v)).ToList(), LineHeight(lab), plot.Top - 6, plot.Bottom);
                    for (int i = 0; i < bandWords.Count; i++) Text(bandWords[i], plot.Right + 6, tops[i], lab, i == 2 ? p.Danger : p.TextMuted);
                }
            }

            c.Save();
            c.ClipRect(new SKRect(plot.Left - 1, plot.Top - 2, plot.Right + 1, plot.Bottom + 1));
            SKPath Poly(double[] px, double[] py, bool close)
            {
                var path = new SKPath();
                path.MoveTo((float)Px(px[0]), (float)Py(py[0]));
                for (int i = 1; i < px.Length; i++) path.LineTo((float)Px(px[i]), (float)Py(py[i]));
                if (close) { path.LineTo((float)Px(px[^1]), plot.Bottom); path.LineTo((float)Px(px[0]), plot.Bottom); path.Close(); }
                return path;
            }
            foreach (var o in m.Overlays)
            {
                if (o.X.Length < 2) continue;
                bool other = o.ColorIndex == ChartOverlay.Other;
                using var path = Poly(o.X, o.Y, false);
                using var paint = new SKPaint
                {
                    Color = Col(p.Pin(o.ColorIndex)), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = other ? 1.9f : 1.6f,
                    StrokeJoin = SKStrokeJoin.Round, StrokeCap = other ? SKStrokeCap.Round : SKStrokeCap.Butt,
                    PathEffect = SKPathEffect.CreateDash(other ? [1f, 2.4f] : [4f, 3f], 0),
                };
                c.DrawPath(path, paint);
            }
            using (var area = Poly(xs, ys, true))
            using (var shader = SKShader.CreateLinearGradient(new SKPoint(0, plot.Top), new SKPoint(0, plot.Bottom),
                [Col(Pal.Mix(tone, 0.30)), Col(Pal.Mix(tone, 0.02))], SKShaderTileMode.Clamp))
            using (var paint = new SKPaint { Shader = shader, IsAntialias = true })
                c.DrawPath(area, paint);
            using (var line = Poly(xs, ys, false))
            {
                using (var glow = new SKPaint { Color = Col(Pal.Mix(tone, 0.18)), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 6, StrokeJoin = SKStrokeJoin.Round })
                    c.DrawPath(line, glow);
                using var paint = new SKPaint { Color = Col(tone), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.2f, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
                c.DrawPath(line, paint);
            }
            c.Restore();

            // the marks: a dotted line, a dot on the curve, a label that steps down when the one before is in its way
            if (m.Marks.Count > 0)
            {
                var rightEdge = new double[3];
                Array.Fill(rightEdge, double.NegativeInfinity);
                var shown = m.Marks.Where(k => k.X >= xs[0] && k.X <= xs[^1]).OrderBy(k => k.X).ToList();
                foreach (var mark in shown)
                {
                    double mx = Math.Round(Px(mark.X)) + 0.5;
                    Line(mx, plot.Top, mx, plot.Bottom, Pal.Mix(p.Text, 0.30), 1, [2, 3]);
                }
                var markFont = new Spec(10.5, FontWeight.Medium);
                foreach (var mark in shown)
                {
                    int i = Math.Clamp((int)Math.Round((mark.X - xs[0]) / (xs[^1] - xs[0]) * 179), 0, 179);
                    double mx = Math.Round(Px(mark.X)) + 0.5, lw = Width(mark.Label, markFont), lh = LineHeight(markFont);
                    bool leftSide = mx + 5 + lw > plot.Right;
                    double lx = leftSide ? mx - 5 - lw : mx + 5;
                    int row = Array.FindIndex(rightEdge, e => lx > e + 6);
                    if (row < 0) row = 2;
                    rightEdge[row] = lx + lw;
                    double ly = plot.Top + 3 + row * (lh + 2);
                    Fill(new SKRect((float)(lx - 3), (float)(ly - 1), (float)(lx + lw + 3), (float)(ly + lh + 1)), p.Surface, 3);
                    Text(mark.Label, lx, ly, markFont, p.TextMuted);
                    Dot(Px(xs[i]), Py(ys[i]), 3, p.Surface);
                    Ring(Px(xs[i]), Py(ys[i]), 3 - 0.8, tone, 1.6);
                }
            }
            if (m.MarkPeak)
            {
                int k = 0;
                for (int i = 1; i < ys.Length; i++) if (ys[i] > ys[k]) k = i;
                double px = Px(xs[k]), py = Py(ys[k]);
                Dot(px, py, 7, Pal.Mix(tone, 0.25));
                Dot(px, py, 3.5, p.Surface);
                Ring(px, py, 3.5 - 1, tone, 2);
            }
        }

        // ── measurements and the shot group ──────────────────────────────────────────────────────────────────────

        double Extras(LoadCardModel m, double x, double y, double cw)
        {
            double bottom = y;
            double sgW = m.ShotGroupWidth;
            if (m.Measurements is { } ms)
            {
                double mw = m.HasShotGroup ? cw - 16 - sgW : cw;
                bottom = Math.Max(bottom, Measurements(ms, x, y, mw));
            }
            if (m.ShotGroup is { } sg)
                bottom = Math.Max(bottom, ShotGroup(sg, x + (m.ShotGroupColumn == 1 ? cw - sgW : 0), y, sgW));
            return bottom;
        }

        double Measurements(CardMeasurements ms, double x, double y, double w) => Boxed(x, y, w, 14, 10, 14, 8, (ix, iy, inner) =>
        {
            bool pres = ms.HasPressure;
            double pressW = pres ? 56 : 0;
            // right edges of the columns: charge unit, n, velocity, SD, ES, pressure
            double e6 = ix + inner, e5 = e6 - pressW, e4 = e5 - 38, e3 = e4 - 38, e2 = e3 - 50, e1 = e2 - 24, e0 = e1 - 52;
            double nameMax = e0 - ix - 8;
            double ty = Lines(Wrap(Loc.T("CardExtra.MeasurementsCaps"), Micro, inner), ix, iy, Micro, p.TextFaint) + 4;
            var head = new Spec(11);
            void Row(string a, string b, string n, string v, string sd, string es, string pr, Spec s, Color ca, Color cb, Color cn, Color cv, bool fillName = false)
            {
                Text(Ellipsis(a, s, nameMax), ix, ty, s, ca);
                Text(b, e1, ty, s, cb, right: true);
                Text(n, e2, ty, s, cn, right: true);
                Text(v, e3, ty, s, cv, right: true);
                Text(sd, e4, ty, s, p.TextMuted == cv ? cv : p.Text, right: true);
                Text(es, e5, ty, s, p.TextMuted == cv ? cv : p.Text, right: true);
                if (pres) Text(pr, e6, ty, s, p.TextMuted == cv ? cv : p.Text, right: true);
            }
            Row(Loc.T("CardExtra.Charge"), ms.ChargeUnit, "n", ms.VelocityUnit, Loc.T("CardExtra.Sd"), Loc.T("CardExtra.Es"), ms.PressureUnit, head,
                p.TextMuted, p.TextMuted, p.TextMuted, p.TextMuted);
            ty += LineHeight(head) + 2;
            Fill(new SKRect((float)ix, (float)ty, (float)(ix + inner), (float)(ty + 1)), p.BorderStrong);
            ty += 1;
            var body = new Spec(12);
            var medium = new Spec(12, FontWeight.Medium);
            foreach (var r in ms.Rows)
            {
                ty += 3;
                Text(Ellipsis(r.Name, body, nameMax), ix, ty, body, p.Text);
                Text(r.Charge, e1, ty, medium, p.Text, right: true);
                Text(r.Shots, e2, ty, body, p.TextMuted, right: true);
                Text(r.Velocity, e3, ty, medium, p.Text, right: true);
                Text(r.Sd, e4, ty, body, p.Text, right: true);
                Text(r.Es, e5, ty, body, p.Text, right: true);
                if (pres) Text(r.Pressure, e6, ty, body, p.Text, right: true);
                ty += LineHeight(body) + 3;
                Fill(new SKRect((float)ix, (float)ty, (float)(ix + inner), (float)(ty + 1)), p.Border);
                ty += 1;
            }
            if (ms.HasMore) ty = Lines([Ellipsis(ms.MoreText, Small, inner)], ix, ty + 3, Small, p.TextMuted);
            var note = new Spec(10.5);
            return Lines(Wrap(Loc.T("CardExtra.MeasuredNote"), note, inner), ix, ty + 3, note, p.TextMuted);
        });

        /// <summary>One note: its title (three lines at most), then its text as written, line breaks kept.</summary>
        double NoteBox(CardNote n, double x, double y, double w) => Boxed(x, y, w, NotePad, 12, NotePad, 12, (ix, iy, inner) =>
        {
            var strong = new Spec(13, FontWeight.SemiBold);
            double ty = Lines(Wrap(n.Title, strong, inner, 3), ix, iy, strong, p.Text) + 4;
            return n.Text.Length == 0 ? ty : Lines(Wrap(n.Text, Body, inner), ix, ty, Body, p.TextMuted);
        });

        const double NotePad = 14;

        /// <summary>The height of a note's box on a following page (for laying the notes out).</summary>
        public double NoteHeight(CardNote n) => NoteBox(n, Margin, 0, width - 2 * Margin);

        /// <summary>The width a note's text wraps to on a page <paramref name="pageWidth"/> layout units across.</summary>
        public static double NoteInner(double pageWidth) => pageWidth - 2 * Margin - 2 - 2 * NotePad;

        /// <summary>A note's text as the box wraps it: the lines it can be cut between.</summary>
        public static List<string> NoteLines(string text, double inner) => Wrap(text, Body, inner);

        double ShotGroup(CardShotGroup sg, double x, double y, double w) => Boxed(x, y, w, 12, 10, 12, 10, (ix, iy, inner) =>
        {
            const double tgt = 128;
            Target(sg.Picture, ix, iy, tgt);
            double tx = ix + tgt + 12, tw = inner - tgt - 12;
            double ty = Lines(Wrap(Loc.T("CardExtra.ShotGroupCaps"), Micro, tw), tx, iy, Micro, p.TextFaint) + 2;
            var strong = new Spec(12, FontWeight.SemiBold);
            // a sheet still called by its default name would only say the heading again
            if (!SameAsHeading(sg.Title)) ty = Lines([Ellipsis(sg.Title, strong, tw)], tx, ty, strong, p.Text) + 2;
            var small = new Spec(11);
            ty = Lines([Ellipsis(sg.Distance, small, tw)], tx, ty, small, p.TextMuted) + 4;
            var nameSpec = new Spec(11.5, FontWeight.Medium);
            foreach (var l in sg.Lines)
            {
                double w1 = Text(Ellipsis(l.Name, nameSpec, Math.Min(120, tw)), tx, ty, nameSpec, p.Text);
                Text(l.Shots, tx + w1 + 6, ty + LineHeight(nameSpec) - LineHeight(small), small, p.TextMuted);
                ty += LineHeight(nameSpec);
                ty = Lines(Wrap(l.Es, small, tw), tx, ty, small, p.Text);
                ty = Lines(Wrap(l.MeanRadius, small, tw), tx, ty, small, p.Text) + 5;
            }
            return Math.Max(iy + tgt, ty - 5);
        });

        /// <summary>The target: the photo (or plain target), rings, shots and notes, in a square of <paramref name="size"/>.</summary>
        void Target(TargetPicture pic, double x, double y, double size)
        {
            double s = Math.Min(size / pic.Width, size / pic.Height);
            double fw = pic.Width * s, fh = pic.Height * s;
            var f = new SKRect((float)(x + (size - fw) / 2), (float)y, (float)(x + (size - fw) / 2 + fw), (float)(y + fh));
            // a dry run that measures the page (no images) draws no photo: nothing is decoded to find a height
            if (images is not null)
            {
                var m = c.TotalMatrix;   // layout units to the device's: points on a PDF page, pixels on a preview
                var image = pic.Data.Length > 0 ? images.For(pic.Data, f.Width * Math.Sqrt(m.ScaleX * m.ScaleX + m.SkewY * m.SkewY)) : null;
                if (image != null) c.DrawImage(image, f, new SKSamplingOptions(SKCubicResampler.Mitchell));
                else
                {
                    Fill(f, p.Raised);
                    if (pic.Data.Length > 0)
                    {
                        // never a silent blank: a photo that is in the load but cannot be decoded says so
                        images.NotLoaded++;
                        var note = PhotoNote(f.Width);
                        double inner = f.Width - 12;
                        var lines = Wrap(Loc.T("Card.PhotoNotLoaded"), note, inner, 4);
                        Lines(lines, f.Left + 6, f.Top + (f.Height - lines.Count * LineHeight(note)) / 2, note, p.TextMuted, inner, centre: true);
                    }
                }
            }
            Stroke(f, p.BorderStrong, 1);
            SKPoint At(double nx, double ny) => new((float)(f.Left + nx * f.Width), (float)(f.Top + ny * f.Height));
            double r = Math.Clamp(f.Width / 110, 3, 7);
            c.Save();
            c.ClipRect(f);
            if (pic.Rings is { } rings)
            {
                var c0 = At(rings.CenterX, rings.CenterY);
                for (int k = 1; k <= rings.Count; k++)
                {
                    double rad = rings.Spacing * k * f.Width;
                    Ring(c0.X, c0.Y, rad, Pal.Mix(p.Accent, 0.75), 1);
                    var ringFont = new Spec(10);
                    string label = (11 - k).ToString();
                    Text(label, c0.X + rad - rings.Spacing * f.Width / 2 - Width(label, ringFont) / 2, c0.Y - LineHeight(ringFont) - 1, ringFont, Pal.Mix(p.Accent, 0.9));
                }
            }
            foreach (var g in pic.Groups.OrderBy(g => g.Index == pic.Current ? 1 : 0))
            {
                bool strong = pic.Current < 0 || g.Index == pic.Current;
                var colour = p.Pin(g.Index);
                double alpha = strong ? 1 : 0.45;
                if (strong && g.CenterX is { } cx && g.CenterY is { } cy && g.MeanRadius > 0)
                {
                    var c1 = At(cx, cy);
                    Ring(c1.X, c1.Y, g.MeanRadius * f.Width, Pal.Mix(colour, 0.85), 1.4, [4, 3]);
                    Line(c1.X - 5, c1.Y, c1.X + 5, c1.Y, colour, 1.4);
                    Line(c1.X, c1.Y - 5, c1.X, c1.Y + 5, colour, 1.4);
                }
                foreach (var sp in g.Points)
                {
                    var pt = At(sp.X, sp.Y);
                    if (sp.PointOfAim)
                    {
                        Ring(pt.X, pt.Y, r * 1.6, Pal.Mix(p.Accent, alpha), 2);
                        Line(pt.X - r * 2.4, pt.Y, pt.X + r * 2.4, pt.Y, Pal.Mix(p.Accent, alpha), 2);
                        Line(pt.X, pt.Y - r * 2.4, pt.X, pt.Y + r * 2.4, Pal.Mix(p.Accent, alpha), 2);
                    }
                    else if (sp.Flyer) Ring(pt.X, pt.Y, r, Pal.Mix(p.Danger, alpha), 2);
                    else
                    {
                        Dot(pt.X, pt.Y, r, Pal.Mix(colour, alpha));
                        Ring(pt.X, pt.Y, r - 0.6, Pal.Mix(p.Surface, 0.9 * alpha), 1.2);
                    }
                }
            }
            foreach (var n in pic.Notes)
            {
                var box = new SKRect((float)(f.Left + n.X * f.Width), (float)(f.Top + n.Y * f.Height), (float)(f.Left + (n.X + n.W) * f.Width), (float)(f.Top + (n.Y + n.H) * f.Height));
                Color Hex(string t, Color fb) => Color.TryParse(t, out var k) ? k : fb;
                var back = Hex(n.BackColor, p.Accent);
                Fill(box, Color.FromArgb((byte)Math.Round(255 * Math.Clamp(n.Alpha, 0, 1) * back.A / 255.0), back.R, back.G, back.B));
                var ns = new Spec(12);
                c.Save();
                c.ClipRect(box);
                Lines(Wrap(n.Text, ns, Math.Max(10, box.Width - 8)), box.Left + 4, box.Top + 2, ns, Hex(n.ForeColor, p.AccentText));
                c.Restore();
            }
            c.Restore();
        }

        // ── what the load is made of ─────────────────────────────────────────────────────────────────────────────

        double Inputs(LoadCardModel m, double x, double y, double cw)
        {
            double colW = (cw - 32) / 2;
            double Column(IReadOnlyList<CardGroup> groups, double cx)
            {
                double gy = y;
                foreach (var g in groups) gy = Group(g, cx, gy, colW) + 16;
                return gy;
            }
            return Math.Max(Column(m.Left, x), Column(m.Right, x + colW + 32)) - 16;
        }

        double Group(CardGroup g, double x, double y, double w)
        {
            y = Lines(Wrap(g.Title, Micro, w), x, y, Micro, p.TextFaint);
            if (g.HasName)
            {
                var nameSpec = new Spec(13.5, FontWeight.SemiBold);
                y = Lines(Wrap(g.Name, nameSpec, w, 2), x, y + 3, nameSpec, p.Text);
            }
            y += 5;
            Fill(new SKRect((float)x, (float)y, (float)(x + w), (float)(y + 1)), p.BorderStrong);
            y += 1;
            var label = new Spec(12.5);
            var value = new Spec(12.5, FontWeight.Medium);
            var unit = new Spec(11.5);
            foreach (var r in g.Rows)
            {
                y += 5;
                double unitRight = x + w, valueRight = unitRight - 48 - 6;
                double vw = Width(r.Value, value);
                Text(Ellipsis(r.Label, label, valueRight - vw - 8 - x), x, y, label, p.TextMuted);
                Text(r.Value, valueRight, y, value, p.Text, right: true);
                Text(r.Unit, x + w - 48, y + (LineHeight(label) - LineHeight(unit)) / 2, unit, p.TextMuted);
                y += LineHeight(label) + 5;
                Fill(new SKRect((float)x, (float)y, (float)(x + w), (float)(y + 1)), p.Border);
                y += 1;
            }
            return y;
        }
    }
}
