using System.IO.Compression;
using System.Xml.Linq;
using Grt.Core;

namespace Ogive.Core;

/// <summary>A shot group sheet kept in a load: its tab's hidden ID (it stays through edits and undo), the sheet, and
/// the tab's "Show in report" (GMP's showinreport, which its report and Ogive's card both follow).</summary>
public sealed record SheetInLoad(long Id, string Title, ShotGroupSheet Sheet, bool ShowInReport = true);

/// <summary>One group's figures, from GMP's <see cref="ShotGroupStats"/>: lengths in mm (0 without a scale), and the
/// mean radius, GMP's mean distance of the hits from the group's centre.</summary>
public sealed record GroupFigures(int Count, double EsMm, double SdMm, double MinMm, double MeanMm, double WidthMm, double HeightMm,
    double MeanRadiusMm, double? PoaHorizontalMm, double? PoaVerticalMm, double DistanceM, bool HasScale, ShotGroupScore Score)
{
    /// <summary>The extreme spread in picture pixels: all a sheet without a scale can say (GMP shows it as "n px").</summary>
    public double EsPx { get; init; }
}

/// <summary>How a shot group's figures are written, in the format GMP's shot-group window uses (ShotGroupViewModel.Length,
/// and ShotGroupUnits.MoaText/MilText in Grt.Core): millimetres with two decimals or inches with three, MOA and MIL with
/// three, the extreme spread in pixels with one. GMP's text methods are not called: the format and suffix are copied
/// and written in the user's culture (GMP writes the invariant one), from GMP's own <see cref="ShotGroupUnits.Moa"/> and
/// <see cref="ShotGroupUnits.Mil"/> values.</summary>
public static class ShotGroupText
{
    const double MmPerInch = 25.4;

    public static string Length(double mm, bool imperial, bool unit = true) => imperial
        ? (mm / MmPerInch).ToString("0.000", Loc.Culture) + (unit ? " in" : "")
        : mm.ToString("0.00", Loc.Culture) + (unit ? " mm" : "");

    public static string Moa(double mm, double distanceM) => ShotGroupUnits.Moa(mm, distanceM).ToString("0.000", Loc.Culture) + " MOA";

    public static string Mil(double mm, double distanceM) => ShotGroupUnits.Mil(mm, distanceM).ToString("0.000", Loc.Culture) + " MIL";

    public static string Px(double px) => px.ToString("0.0", Loc.Culture) + " px";
}

/// <summary>One group as the target drawing shows it: its points (normalized to the picture), and its centre and mean
/// radius (normalized to the picture's width) once it has a hit.</summary>
public sealed record TargetGroup(int Index, IReadOnlyList<ShotPoint> Points, double? CenterX, double? CenterY, double MeanRadius);

/// <summary>What the target drawing shows: the sheet's picture (PNG or JPEG bytes), its size, the groups and which
/// one is being edited (-1: none stands out, as on the load card).</summary>
public sealed record TargetPicture(byte[] Data, int Width, int Height, IReadOnlyList<TargetGroup> Groups, int Current)
{
    /// <summary>The group's note boxes, with their pragmas already replaced.</summary>
    public IReadOnlyList<TargetNote> Notes { get; init; } = [];
    /// <summary>The scale's two points being set or shown (normalized); empty when none is drawn.</summary>
    public IReadOnlyList<(double X, double Y)> RefPoints { get; init; } = [];
    /// <summary>Scoring rings, or null when they are off or there is no scale.</summary>
    public TargetRings? Rings { get; init; }
}

/// <summary>A note box on the picture, position and size normalized to it, text as drawn.</summary>
public sealed record TargetNote(double X, double Y, double W, double H, string Text, string ForeColor, string BackColor, double Alpha);

/// <summary>Scoring rings: the centre (normalized), the spacing as a share of the picture's width and the ring count.</summary>
public sealed record TargetRings(double CenterX, double CenterY, double Spacing, int Count);

/// <summary>GMP's shot groups in a load: the sheets are GMP's &lt;shotgroup&gt; appendix tabs, read with
/// <see cref="ShotGroupFile.Sheet"/> and written with <see cref="ShotGroupFile.Element"/> the way GMP's shot group tab
/// writes them, so a load round-trips between Ogive and GMP. A sheet made in Ogive carries a plain target as its
/// picture, with the scale set across it, so GMP's statistics work on it as on a photo.</summary>
public static class ShotGroups
{
    /// <summary>The plain target's width and its size in pixels: 5 px a millimetre.</summary>
    public const double TargetMm = 200;
    public const int TargetPx = 1000;

    /// <summary>The load's shot group sheets, in the appendix's order. A tab GMP itself could not read is left out.</summary>
    public static IReadOnlyList<SheetInLoad> Sheets(LoadDocument doc)
    {
        var list = new List<SheetInLoad>();
        foreach (var tab in LoadAppendix.Read(doc).OfType<ShotGroupTab>())
            if (LoadAppendix.Element(doc, tab.Position) is { } e)
            {
                try { list.Add(new(tab.Id, tab.Title, Read(e), tab.ShowInReport)); }
                catch (Exception x) when (x is FormatException or ArgumentException or InvalidOperationException) { }
            }
        return list;
    }

    /// <summary>Each picture's bytes by the base64 text they were read from. A write stores the same bytes as the same
    /// text (GMP's writer keeps the text it read them from), and a snapshot shares the text, so while the picture is
    /// unchanged every read gives the same bytes: the view keeps its decoded bitmap, and the base64 is not decoded on
    /// every click. Weak: an entry goes when the load lets go of the text.</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, byte[]> Decoded = new();

    /// <summary>A sheet as GMP's reader gives it, its picture's bytes the ones read before when the text is the same.</summary>
    static ShotGroupSheet Read(XElement e)
    {
        string? data = e.Element("picture")?.Attribute("data")?.Value;
        if (data is { Length: > 4 } && Decoded.TryGetValue(data, out var bytes))
        {
            var copy = new XElement(e);                       // shares the text; only the copy's data is cut short
            copy.Element("picture")!.SetAttributeValue("data", "AAAA");
            var sheet = ShotGroupFile.Sheet(copy);
            if (sheet.Picture is { } p) return sheet with { Picture = p with { Data = bytes } };
        }
        var read = ShotGroupFile.Sheet(e);
        if (data != null && read.Picture is { } pic) Decoded.AddOrUpdate(data, pic.Data);
        return read;
    }

    /// <summary>A new sheet on the plain target, with one empty group, as GMP's "New shot group" makes it.</summary>
    public static ShotGroupSheet NewSheet(string title, string groupName, double shootDistanceM = 100) => new(title)
    {
        HasFocus = false,
        ShootDistanceM = shootDistanceM,
        Picture = new ShotGroupPicture("target.png", "png", TargetPx, TargetPx, TargetPng()),
        // the scale: across the middle, 80 % of the target's width apart
        Ref1X = 0.1, Ref1Y = 0.5, Ref2X = 0.9, Ref2Y = 0.5, RefDistanceMm = TargetMm * 0.8,
        Groups = [new ShotGroup(groupName)],
    };

    /// <summary>Adds the sheet to the load as a new tab (one undo step); its hidden ID.</summary>
    public static long Add(LoadDocument doc, ShotGroupSheet sheet) => doc.AddAppendixTab(ShotGroupFile.Element(sheet, 0));

    /// <summary>Writes the sheet over its tab (one undo step), as GMP's ElementOf does: the stored tab's name and index,
    /// and the attributes and children the sheet does not hold, are kept. False when the tab is gone.</summary>
    public static bool Write(LoadDocument doc, long id, ShotGroupSheet sheet)
    {
        if (LoadAppendix.Find(doc, id) is not { } live) return false;
        var e = ShotGroupFile.Element(sheet, 0);
        e.Name = live.Tab.Name;
        e.SetAttributeValue("index", (string?)live.Tab.Attribute("index"));
        foreach (var a in live.Tab.Attributes())
            if (e.Attribute(a.Name) is null) e.Add(new XAttribute(a));
        foreach (var c in live.Tab.Elements())
            if (c.Name.LocalName is not ("picture" or "group")) e.Add(new XElement(c));
        doc.SetAppendixTab(live.Position, e);
        return true;
    }

    /// <summary>GMP's "Show in report" box of the tab (<see cref="LoadDocument.SetShowInReport"/>, one undo step). False
    /// when the tab is gone.</summary>
    public static bool SetShowInReport(LoadDocument doc, long id, bool show)
    {
        if (LoadAppendix.Find(doc, id) is not { } live) return false;
        doc.SetShowInReport(live.Position, show);
        return true;
    }

    /// <summary>The group's figures; null without a picture or without a hit.</summary>
    public static GroupFigures? Figures(ShotGroupSheet sheet, ShotGroup g)
    {
        if (ShotGroupStats.Of(sheet, g) is not { } st) return null;
        return new(st.Count, st.EsMm, st.SdMm, st.MinMm, st.MeanMm, st.WidthMm, st.HeightMm, st.MeanRadiusPx * st.MmPerPixel,
            st.PoaHorizontalMm, st.PoaVerticalMm, sheet.ShootDistanceM, st.MmPerPixel > 0, ShotGroupScore.Of(g)) { EsPx = st.EsPx };
    }

    /// <summary>The drawing of a sheet; null without a picture.</summary>
    public static TargetPicture? Picture(ShotGroupSheet sheet, int current)
    {
        if (sheet.Picture is not { Width: > 0, Height: > 0 } pic) return null;
        var groups = sheet.Groups.Select((g, i) =>
        {
            var st = ShotGroupStats.Of(sheet, g);
            return new TargetGroup(i, g.Points, st?.CenterX / pic.Width, st?.CenterY / pic.Height, st is null ? 0 : st.MeanRadiusPx / pic.Width);
        }).ToList();
        return new(pic.Data, pic.Width, pic.Height, groups, current);
    }

    /// <summary>The most a photo may weigh and the rings a target scores: ten, as a paper target has.</summary>
    public const long MaxPhotoBytes = 30_000_000;
    /// <summary>The most pixels a photo may have (100 megapixels, beyond any camera a target is shot with).</summary>
    public const long MaxPhotoPixels = 100_000_000;
    /// <summary>The most a load may weigh with all its photos. GMP and Ogive open a load of at most 64 MiB
    /// (<see cref="BoundedFile.MaxBytes"/>); 4 MiB are kept for what the load gains later (notes, a card's extras).</summary>
    public const long MaxLoadBytes = BoundedFile.MaxBytes - (4L << 20);

    /// <summary>How long a picture's bytes are as base64, the way a load stores them.</summary>
    public static long Base64Length(long bytes) => (bytes + 2) / 3 * 4;

    /// <summary>About how many bytes the load takes as a file: every name, value and text as UTF-8, with the markup and
    /// indents around them (a little more than GMP's writer gives, never less by much).</summary>
    public static long FileSize(LoadDocument doc)
    {
        long total = 64;
        void Add(System.Xml.Linq.XElement e, int depth)
        {
            int name = e.Name.LocalName.Length;
            total += 2 * depth + 2 * name + 7;
            foreach (var a in e.Attributes()) total += a.Name.LocalName.Length + 4 + Utf8(a.Value);
            foreach (var node in e.Nodes())
                if (node is System.Xml.Linq.XElement child) Add(child, depth + 1);
                else if (node is System.Xml.Linq.XText t) total += Utf8(t.Value);
        }
        if (doc.Snapshot().Root is { } root) Add(root, 0);
        return total;
    }

    // an escaped character (&amp;, &quot;) is a few bytes more; values that hold many are short
    static long Utf8(string s) => System.Text.Encoding.UTF8.GetByteCount(s) + s.Count(c => c is '&' or '<' or '>' or '"') * 5L;

    /// <summary>The load stays one GMP and Ogive can open with this photo on this sheet in place of its old one.</summary>
    public static bool Fits(LoadDocument doc, ShotGroupSheet sheet, ShotGroupPicture pic) =>
        FileSize(doc) - (sheet.Picture is { } old ? Base64Length(old.Data.Length) : 0) + Base64Length(pic.Data.Length) <= MaxLoadBytes;
    public const int RingCount = 10;

    /// <summary>A photo as GMP's shot group picture: the file's own bytes, its type and its size from the image itself
    /// (PNG or JPEG only). The error is a language key; null when the picture is fine.</summary>
    public static (ShotGroupPicture? Picture, string? Error) ReadPhoto(string path)
    {
        byte[] data;
        try
        {
            // GMP's bounded read: the size is checked on the open file, and a device or pipe can't be read without end
            data = BoundedFile.ReadAllBytes(path, MaxPhotoBytes);
        }
        catch (FileTooLargeException) { return (null, "Group.PhotoTooBig"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (null, "Group.PhotoUnreadable"); }
        return ReadPhoto(data, System.IO.Path.GetFileName(path));
    }

    /// <summary>The same checks on a picture's bytes (a pasted one has no file).</summary>
    public static (ShotGroupPicture? Picture, string? Error) ReadPhoto(byte[] data, string name)
    {
        if (data.LongLength > MaxPhotoBytes) return (null, "Group.PhotoTooBig");
        try
        {
            using var codec = SkiaSharp.SKCodec.Create(new MemoryStream(data));
            if (codec == null || codec.Info.Width <= 0 || codec.Info.Height <= 0) return (null, "Group.PhotoUnreadable");
            var type = codec.EncodedFormat switch
            {
                SkiaSharp.SKEncodedImageFormat.Jpeg => "jpeg",
                SkiaSharp.SKEncodedImageFormat.Png => "png",
                _ => "",
            };
            if (type.Length == 0) return (null, "Group.PhotoType");
            // a small file may declare a huge picture; every full decode would then try a huge allocation
            if (codec.Info.Width > 65535 || codec.Info.Height > 65535 || (long)codec.Info.Width * codec.Info.Height > MaxPhotoPixels)
                return (null, "Group.PhotoTooBig");
            // The GPS position, camera and dates go before it is kept (orientation stays; the pixels are not touched)
            data = Privacy.PhotoPrivacy.Strip(data);
            return (new ShotGroupPicture(name, type, codec.Info.Width, codec.Info.Height, data), null);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return (null, "Group.PhotoUnreadable"); }
    }

    /// <summary>The sheet on a new picture: the shots and notes stay (they are normalized), the scale starts over because
    /// the new picture's size and distances are not the old one's.</summary>
    public static ShotGroupSheet WithPhoto(ShotGroupSheet sheet, ShotGroupPicture pic) => sheet with
    {
        Picture = pic, Ref1X = 0.1, Ref1Y = 0.5, Ref2X = 0.9, Ref2Y = 0.5, RefDistanceMm = 0,
        Groups = sheet.Groups.Select(g => g with { Reference = null }).ToList(),
    };

    /// <summary>The sheet's scale set on the group: two points on the picture (normalized) a known distance apart.</summary>
    public static ShotGroupSheet WithScale(ShotGroupSheet sheet, int groupIndex, (double X, double Y) a, (double X, double Y) b, double distanceMm) =>
        sheet.WithReference(groupIndex, new ShotReference(a.X, a.Y, b.X, b.Y, distanceMm));

    /// <summary>One shot moved to (x, y), normalized and kept on the picture.</summary>
    public static ShotGroup MoveShot(ShotGroup g, int index, double x, double y) => index < 0 || index >= g.Points.Count ? g :
        g with { Points = g.Points.Select((p, i) => i == index ? p with { X = Math.Clamp(x, 0, 1), Y = Math.Clamp(y, 0, 1) } : p).ToList() };

    /// <summary>The group's note boxes as drawn, their ~~Group.…~~ pragmas replaced as GMP does.</summary>
    public static IReadOnlyList<TargetNote> NoteBoxes(ShotGroupSheet sheet, ShotGroup g, bool imperial)
    {
        var st = ShotGroupStats.Of(sheet, g);
        return g.Notes.Select(n => new TargetNote(n.X, n.Y, n.W, n.H, ShotGroupStats.Pragmas(n.Text, sheet, g, st, imperial), n.ForeColor, n.BackColor, n.Alpha)).ToList();
    }

    /// <summary>A new note, stacked below the ones already there.</summary>
    public static ShotNote NewNote(ShotGroup g, string text) => new(0.04, Math.Min(0.04 + 0.13 * g.Notes.Count, 0.8), 0.46, 0.11) { Text = text };

    /// <summary>The scoring rings at the point of aim, else the picture's centre; null without a scale.</summary>
    public static TargetRings? Rings(ShotGroupSheet sheet, ShotGroup? g, double spacingMm)
    {
        double mmpp = sheet.MmPerPixelOf(g);
        if (sheet.Picture is not { Width: > 0 } pic || !(mmpp > 0) || !(spacingMm > 0)) return null;
        var (cx, cy) = RingCentre(g);
        return new(cx, cy, spacingMm / mmpp / pic.Width, RingCount);
    }

    static (double X, double Y) RingCentre(ShotGroup? g) => g?.Poa is { } p ? (p.X, p.Y) : (0.5, 0.5);

    /// <summary>The group's shots scored by the rings (a ring every <paramref name="spacingMm"/>, 10 inside the first,
    /// 0 outside the tenth), written to GMP's per-shot score. Flyers are scored too; the point of aim is not.</summary>
    public static ShotGroup? ScoreByRings(ShotGroupSheet sheet, ShotGroup g, double spacingMm)
    {
        double mmpp = sheet.MmPerPixelOf(g);
        if (sheet.Picture is not { Width: > 0, Height: > 0 } pic || !(mmpp > 0) || !(spacingMm > 0)) return null;
        var (cx, cy) = RingCentre(g);
        string Score(ShotPoint p)
        {
            double dx = (p.X - cx) * pic.Width * mmpp, dy = (p.Y - cy) * pic.Height * mmpp;
            int ring = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) / spacingMm - 1e-9));
            return ring > RingCount ? "0" : (11 - ring).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return g with { Points = g.Points.Select(p => p.PointOfAim ? p : p with { Score = Score(p) }).ToList() };
    }

    /// <summary>The index of the group's point nearest (x, y), normalized, within <paramref name="reach"/> of the
    /// picture's width; -1 when none is that close.</summary>
    public static int Nearest(ShotGroupSheet sheet, ShotGroup g, double x, double y, double reach)
    {
        double aspect = sheet.Picture is { Width: > 0, Height: > 0 } pic ? (double)pic.Height / pic.Width : 1;
        int best = -1;
        double bestD = reach;
        for (int i = 0; i < g.Points.Count; i++)
        {
            double dx = g.Points[i].X - x, dy = (g.Points[i].Y - y) * aspect;
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d <= bestD) (best, bestD) = (i, d);
        }
        return best;
    }

    /// <summary>A point typed as millimetres right of and above the picture's centre, normalized to the picture; null
    /// when the sheet has no picture or no scale.</summary>
    public static ShotPoint? FromMm(ShotGroupSheet sheet, ShotGroup? g, double rightMm, double upMm)
    {
        double mmpp = sheet.MmPerPixelOf(g);
        if (sheet.Picture is not { Width: > 0, Height: > 0 } pic || !(mmpp > 0)) return null;
        return new ShotPoint(0.5 + rightMm / mmpp / pic.Width, 0.5 - upMm / mmpp / pic.Height);
    }

    /// <summary>The point as millimetres right of and above the picture's centre (0 without a scale).</summary>
    public static (double RightMm, double UpMm) ToMm(ShotGroupSheet sheet, ShotGroup? g, ShotPoint p)
    {
        double mmpp = sheet.MmPerPixelOf(g);
        if (sheet.Picture is not { } pic || !(mmpp > 0)) return (0, 0);
        return ((p.X - 0.5) * pic.Width * mmpp, (0.5 - p.Y) * pic.Height * mmpp);
    }

    // ── the plain target: a PNG drawn here, no imaging library ───────────────────────────────────────────────────

    /// <summary>A grey 8-bit PNG: a 10 mm grid, rings every 10 mm, a dark bull of 20 mm radius and a cross.</summary>
    public static byte[] TargetPng()
    {
        const int n = TargetPx;
        const double pxPerMm = TargetPx / TargetMm;
        var raw = new byte[(n + 1) * n];
        for (int y = 0; y < n; y++)
        {
            int row = y * (n + 1);
            raw[row] = 0;   // no filter
            double my = (y + 0.5 - n / 2.0) / pxPerMm;
            for (int x = 0; x < n; x++)
            {
                double mx = (x + 0.5 - n / 2.0) / pxPerMm;
                double r = Math.Sqrt(mx * mx + my * my);
                double ring = Math.Abs(r - Math.Round(r / 10) * 10);
                bool onGrid = Math.Abs(mx - Math.Round(mx / 10) * 10) < 0.12 || Math.Abs(my - Math.Round(my / 10) * 10) < 0.12;
                bool onRing = r > 5 && r <= 100.3 && ring < 0.25;
                bool cross = (Math.Abs(mx) < 0.15 || Math.Abs(my) < 0.15) && r < 100;
                byte v = r <= 20
                    ? (onRing || cross ? (byte)235 : (byte)38)
                    : onRing ? (byte)40 : cross ? (byte)150 : onGrid ? (byte)222 : (byte)250;
                raw[row + 1 + x] = v;
            }
        }
        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var head = new byte[13];
        BigEndian(head, 0, n);
        BigEndian(head, 4, n);
        head[8] = 8;   // bit depth; colour type 0 (grey), deflate, no filter, no interlace
        Chunk(png, "IHDR", head);
        using (var packed = new MemoryStream())
        {
            using (var z = new ZLibStream(packed, CompressionLevel.SmallestSize, true)) z.Write(raw);
            Chunk(png, "IDAT", packed.ToArray());
        }
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    static void BigEndian(byte[] b, int at, int v) { b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v; }

    static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        BigEndian(len, 0, data.Length);
        s.Write(len);
        var body = new byte[4 + data.Length];
        System.Text.Encoding.ASCII.GetBytes(type, 0, 4, body, 0);
        data.CopyTo(body, 4);
        s.Write(body);
        var crc = new byte[4];
        BigEndian(crc, 0, (int)Crc(body));
        s.Write(crc);
    }

    static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(i =>
    {
        uint c = (uint)i;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    static uint Crc(byte[] b)
    {
        uint c = 0xFFFFFFFFu;
        foreach (byte x in b) c = CrcTable[(c ^ x) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
