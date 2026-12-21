using System.Buffers.Binary;
using SkiaSharp;

namespace Ogive.Core.Privacy;

/// <summary>Takes the GPS position, camera make and model, dates, thumbnails, comments and every
/// other detail a camera or editor writes out of a photo, and keeps its orientation. Shots are marked against the pixels
/// as stored (a shot group's photo is drawn with no orientation applied), so the strip is lossless: the picture's own
/// bytes are copied as they are and only the detail blocks around them go.
/// <list type="bullet">
/// <item>JPEG: every APPn block except JFIF (APP0), the colour profile (APP2 ICC_PROFILE) and Adobe's colour flag (APP14)
/// goes, and so do comments (COM). When the photo had an orientation other than upright, a new Exif block holding only
/// the orientation is written in place of the old one.</item>
/// <item>PNG: the text, time and Exif chunks go (tEXt, zTXt, iTXt, tIME, eXIf); an orientation other than upright is
/// kept as a new eXIf chunk holding only it.</item>
/// <item>WebP: the EXIF and XMP chunks go (and their flags in VP8X); an orientation other than upright is kept.</item>
/// </list>
/// Anything else (a GIF, a BMP, a gallery's spreadsheet) is returned as it is: no detail of that kind is in it. A JPEG,
/// PNG or WebP whose blocks cannot be walked (cut short, damaged) is decoded and encoded again, which writes no details;
/// one that cannot be decoded either is returned as it is, since it cannot be shown as a picture. The same array comes
/// back when there was nothing to take out, so a file with clean photos keeps its bytes.</summary>
public static class PhotoPrivacy
{
    /// <summary>EXIF's orientation tag; 1 is upright.</summary>
    public const ushort OrientationTag = 0x0112;

    /// <summary>The photo without its details (see the class). Never throws for bad input.</summary>
    public static byte[] Strip(byte[] data)
    {
        if (data == null || data.Length < 4) return data ?? [];
        try
        {
            if (IsJpeg(data)) return Jpeg(data) ?? Again(data, SKEncodedImageFormat.Jpeg);
            if (IsPng(data)) return Png(data) ?? Again(data, SKEncodedImageFormat.Png);
            if (IsWebP(data)) return WebP(data) ?? Again(data, SKEncodedImageFormat.Png);
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or InvalidOperationException or OverflowException)
        {
            // a walk that went wrong: fall through to the decode below
            return IsPng(data) || IsWebP(data) ? Again(data, SKEncodedImageFormat.Png) : Again(data, SKEncodedImageFormat.Jpeg);
        }
        return data;
    }

    /// <summary>Whether the photo carries any detail <see cref="Strip"/> would take out (the self-test and the tests use it).</summary>
    public static bool HasDetails(byte[] data) => !ReferenceEquals(Strip(data), data);

    /// <summary>The photo's EXIF orientation, 1 to 8; 1 when it has none or it does not read.</summary>
    public static int Orientation(byte[] data)
    {
        try
        {
            if (IsJpeg(data))
            {
                foreach (var (marker, start, length) in Segments(data) ?? [])
                    if (marker == 0xE1 && IsExif(data, start, length) && TiffOrientation(data.AsSpan(start + 6, length - 6)) is { } o) return o;
            }
            else if (IsPng(data))
            {
                foreach (var (type, start, length) in Chunks(data) ?? [])
                    if (type == "eXIf" && TiffOrientation(data.AsSpan(start, length)) is { } o) return o;
            }
            else if (IsWebP(data))
            {
                foreach (var (type, start, length) in RiffChunks(data) ?? [])
                    if (type == "EXIF" && TiffOrientation(ExifBody(data.AsSpan(start, length))) is { } o) return o;
            }
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException) { }
        return 1;
    }

    public static bool IsJpeg(byte[] d) => d.Length >= 3 && d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF;
    public static bool IsPng(byte[] d) => d.Length >= 8 && d.AsSpan(0, 8).SequenceEqual(PngSignature);
    public static bool IsWebP(byte[] d) => d.Length >= 12 && d[0] == 'R' && d[1] == 'I' && d[2] == 'F' && d[3] == 'F' && d[8] == 'W' && d[9] == 'E' && d[10] == 'B' && d[11] == 'P';

    static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    // ── JPEG ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The blocks before the picture data (marker, start of the block's body, body length), ending with the
    /// start of scan; null when they do not walk to one.</summary>
    static List<(byte Marker, int Start, int Length)>? Segments(byte[] d)
    {
        var list = new List<(byte, int, int)>();
        int i = 2;
        while (i + 4 <= d.Length)
        {
            if (d[i] != 0xFF) return null;
            byte marker = d[i + 1];
            if (marker == 0xFF) { i++; continue; }   // fill bytes
            if (marker is 0x01 or (>= 0xD0 and <= 0xD7)) { i += 2; continue; }   // no length
            if (marker == 0xD9) return null;   // the end before any picture
            int length = d[i + 2] << 8 | d[i + 3];
            if (length < 2 || i + 2 + length > d.Length) return null;
            list.Add((marker, i + 4, length - 2));
            if (marker == 0xDA) return list;   // start of scan: the picture data follows
            i += 2 + length;
        }
        return null;
    }

    static bool IsExif(byte[] d, int start, int length) =>
        length >= 14 && d[start] == 'E' && d[start + 1] == 'x' && d[start + 2] == 'i' && d[start + 3] == 'f' && d[start + 4] == 0 && d[start + 5] == 0;

    static bool StartsWith(byte[] d, int start, int length, string tag)
    {
        if (length < tag.Length) return false;
        for (int k = 0; k < tag.Length; k++) if (d[start + k] != tag[k]) return false;
        return true;
    }

    /// <summary>Kept: JFIF (APP0), the colour profile (APP2 "ICC_PROFILE"), Adobe's colour transform (APP14), and every
    /// block that is not an application block or a comment (tables, frame, scan). A JFXX block (a thumbnail: an older copy
    /// of the picture, maybe from before a crop) goes like the rest.</summary>
    static bool KeepJpeg(byte[] d, byte marker, int start, int length) => marker switch
    {
        0xE0 => StartsWith(d, start, length, "JFIF\0"),
        0xE2 => StartsWith(d, start, length, "ICC_PROFILE\0"),
        0xEE => StartsWith(d, start, length, "Adobe"),
        >= 0xE1 and <= 0xEF or 0xFE => false,
        _ => true,
    };

    /// <summary>A JFIF block with a thumbnail in it (its thumbnail width or height not 0).</summary>
    static bool JfifThumbnail(byte[] d, byte marker, int start, int length) =>
        marker == 0xE0 && length >= 14 && StartsWith(d, start, length, "JFIF\0") && (d[start + 12] != 0 || d[start + 13] != 0);

    static byte[]? Jpeg(byte[] d)
    {
        var segments = Segments(d);
        if (segments == null) return null;
        int orientation = 1;
        foreach (var (marker, start, length) in segments)
            if (marker == 0xE1 && IsExif(d, start, length) && TiffOrientation(d.AsSpan(start + 6, length - 6)) is { } o) { orientation = o; break; }
        var dropped = segments.Where(s => !KeepJpeg(d, s.Marker, s.Start, s.Length)).ToList();
        bool thumb = segments.Any(s => JfifThumbnail(d, s.Marker, s.Start, s.Length));
        if (!thumb && dropped.Count == 0 && orientation == 1) return d;
        // already stripped: the one block left over is the orientation block this would write
        if (!thumb && orientation != 1 && dropped.Count == 1 && dropped[0].Marker == 0xE1
            && d.AsSpan(dropped[0].Start, dropped[0].Length).SequenceEqual(ExifBlock(orientation)))
            return d;
        using var o2 = new MemoryStream(d.Length);
        o2.Write(d, 0, 2);   // SOI
        bool wroteExif = orientation == 1;
        foreach (var (marker, start, length) in segments)
        {
            if (!wroteExif && marker != 0xE0)
            {
                WriteSegment(o2, 0xE1, ExifBlock(orientation));   // after JFIF, which has to come first
                wroteExif = true;
            }
            if (!KeepJpeg(d, marker, start, length)) continue;
            if (JfifThumbnail(d, marker, start, length))
            {
                // JFIF without its thumbnail: version, units and density stay, the thumbnail size becomes 0 by 0
                WriteSegment(o2, 0xE0, [.. d.AsSpan(start, 12), 0, 0]);
                continue;
            }
            o2.Write(d, start - 4, length + 4);
        }
        int scanEnd = segments[^1].Start + segments[^1].Length;
        o2.Write(d, scanEnd, d.Length - scanEnd);   // the picture data and the end, as they are
        return o2.ToArray();
    }

    static void WriteSegment(Stream s, byte marker, byte[] body)
    {
        s.WriteByte(0xFF);
        s.WriteByte(marker);
        int length = body.Length + 2;
        s.WriteByte((byte)(length >> 8));
        s.WriteByte((byte)length);
        s.Write(body);
    }

    /// <summary>"Exif\0\0" and a TIFF block with one entry: the orientation.</summary>
    internal static byte[] ExifBlock(int orientation) => [(byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0, .. Tiff(orientation)];

    /// <summary>A big-endian TIFF block whose first IFD holds only the orientation (and no next IFD).</summary>
    internal static byte[] Tiff(int orientation) =>
    [
        (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8,   // header, IFD0 at 8
        0, 1,                                      // one entry
        0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0,   // orientation, SHORT, 1, value
        0, 0, 0, 0,                                // no next IFD
    ];

    /// <summary>The orientation in a TIFF block's first IFD (1..8), or null.</summary>
    internal static int? TiffOrientation(ReadOnlySpan<byte> t)
    {
        if (t.Length < 8) return null;
        bool little = t[0] == 'I' && t[1] == 'I';
        if (!little && !(t[0] == 'M' && t[1] == 'M')) return null;
        static ushort U16(ReadOnlySpan<byte> s, bool little) => little ? BinaryPrimitives.ReadUInt16LittleEndian(s) : BinaryPrimitives.ReadUInt16BigEndian(s);
        if (U16(t[2..], little) != 42) return null;
        uint ifd = little ? BinaryPrimitives.ReadUInt32LittleEndian(t[4..]) : BinaryPrimitives.ReadUInt32BigEndian(t[4..]);
        if (ifd < 8 || ifd > t.Length - 2) return null;
        int count = U16(t[(int)ifd..], little);
        for (int k = 0; k < count && k < 1000; k++)
        {
            int at = (int)ifd + 2 + k * 12;
            if (at + 12 > t.Length) return null;
            if (U16(t[at..], little) != OrientationTag) continue;
            int value = U16(t[(at + 8)..], little);
            return value is >= 1 and <= 8 ? value : null;
        }
        return null;
    }

    // ── PNG ──────────────────────────────────────────────────────────────────────────────────────────────────────

    static readonly HashSet<string> PngDetails = ["tEXt", "zTXt", "iTXt", "tIME", "eXIf"];

    static List<(string Type, int Start, int Length)>? Chunks(byte[] d)
    {
        var list = new List<(string, int, int)>();
        int i = 8;
        while (i + 12 <= d.Length)
        {
            long length = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(i));
            if (length > d.Length - i - 12) return null;
            string type = System.Text.Encoding.ASCII.GetString(d, i + 4, 4);
            list.Add((type, i + 8, (int)length));
            i += 12 + (int)length;
            if (type == "IEND") return list;
        }
        return null;
    }

    static byte[]? Png(byte[] d)
    {
        var chunks = Chunks(d);
        if (chunks == null) return null;
        if (!chunks.Any(c => PngDetails.Contains(c.Type))) return d;
        int orientation = 1;
        foreach (var (type, start, length) in chunks)
            if (type == "eXIf" && TiffOrientation(d.AsSpan(start, length)) is { } o) { orientation = o; break; }
        var mine = Tiff(orientation);
        if (orientation != 1 && chunks.Count(c => PngDetails.Contains(c.Type)) == 1
            && chunks.First(c => PngDetails.Contains(c.Type)) is { Type: "eXIf" } only && d.AsSpan(only.Start, only.Length).SequenceEqual(mine))
            return d;
        using var o2 = new MemoryStream(d.Length);
        o2.Write(PngSignature);
        bool wrote = orientation == 1;
        foreach (var (type, start, length) in chunks)
        {
            if (!wrote && type is "eXIf" or "IDAT")
            {
                WriteChunk(o2, "eXIf", mine);   // before the picture data, where PNG wants it
                wrote = true;
            }
            if (PngDetails.Contains(type)) continue;
            o2.Write(d, start - 8, length + 12);
        }
        return o2.ToArray();
    }

    static void WriteChunk(Stream s, string type, byte[] body)
    {
        Span<byte> head = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(head, (uint)body.Length);
        for (int k = 0; k < 4; k++) head[4 + k] = (byte)type[k];
        s.Write(head);
        s.Write(body);
        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(head[4..], body));
        s.Write(crc);
    }

    static uint[]? _crcTable;

    /// <summary>PNG's chunk checksum (CRC-32 over the type and the body), as the PNG standard gives it.</summary>
    static uint Crc32(ReadOnlySpan<byte> type, ReadOnlySpan<byte> body)
    {
        var table = _crcTable ??= MakeTable();
        uint c = 0xFFFFFFFF;
        foreach (byte b in type) c = table[(c ^ b) & 0xFF] ^ (c >> 8);
        foreach (byte b in body) c = table[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFF;

        static uint[] MakeTable()
        {
            var t = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
                t[n] = c;
            }
            return t;
        }
    }

    // ── WebP ─────────────────────────────────────────────────────────────────────────────────────────────────────

    static List<(string Type, int Start, int Length)>? RiffChunks(byte[] d)
    {
        var list = new List<(string, int, int)>();
        int i = 12;
        while (i + 8 <= d.Length)
        {
            long length = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(i + 4));
            long padded = length + (length & 1);
            if (length > d.Length - i - 8) return null;
            list.Add((System.Text.Encoding.ASCII.GetString(d, i, 4), i + 8, (int)length));
            i += 8 + (int)Math.Min(padded, d.Length - i - 8);
        }
        return i == d.Length || i == d.Length + 1 ? list : null;
    }

    /// <summary>A WebP EXIF chunk's TIFF block (some writers put "Exif\0\0" in front of it).</summary>
    static ReadOnlySpan<byte> ExifBody(ReadOnlySpan<byte> chunk) =>
        chunk.Length >= 6 && chunk[0] == 'E' && chunk[1] == 'x' && chunk[2] == 'i' && chunk[3] == 'f' && chunk[4] == 0 && chunk[5] == 0 ? chunk[6..] : chunk;

    static byte[]? WebP(byte[] d)
    {
        var chunks = RiffChunks(d);
        if (chunks == null) return null;
        if (!chunks.Any(c => c.Type is "EXIF" or "XMP ")) return d;
        int orientation = 1;
        foreach (var (type, start, length) in chunks)
            if (type == "EXIF" && TiffOrientation(ExifBody(d.AsSpan(start, length))) is { } o) { orientation = o; break; }
        var mine = Tiff(orientation);
        if (orientation != 1 && chunks.Count(c => c.Type is "EXIF" or "XMP ") == 1
            && chunks.First(c => c.Type is "EXIF" or "XMP ") is { Type: "EXIF" } only && d.AsSpan(only.Start, only.Length).SequenceEqual(mine))
            return d;
        using var o2 = new MemoryStream(d.Length);
        o2.Write(d, 0, 12);
        foreach (var (type, start, length) in chunks)
        {
            if (type == "XMP ") continue;
            if (type == "EXIF")
            {
                if (orientation != 1) WriteRiff(o2, "EXIF", mine);
                continue;
            }
            if (type == "VP8X" && length >= 1)
            {
                var flags = d.AsSpan(start, length).ToArray();
                flags[0] = (byte)(flags[0] & ~0x04);   // no XMP
                flags[0] = orientation != 1 ? (byte)(flags[0] | 0x08) : (byte)(flags[0] & ~0x08);
                WriteRiff(o2, "VP8X", flags);
                continue;
            }
            WriteRiff(o2, type, d.AsSpan(start, length).ToArray());
        }
        var bytes = o2.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)(bytes.Length - 8));
        return bytes;
    }

    static void WriteRiff(Stream s, string type, byte[] body)
    {
        Span<byte> head = stackalloc byte[8];
        for (int k = 0; k < 4; k++) head[k] = (byte)type[k];
        BinaryPrimitives.WriteUInt32LittleEndian(head[4..], (uint)body.Length);
        s.Write(head);
        s.Write(body);
        if ((body.Length & 1) != 0) s.WriteByte(0);
    }

    // ── a file whose blocks do not walk ──────────────────────────────────────────────────────────────────────────

    /// <summary>Decoded and encoded again (an encode writes no details); the same pixels as stored, no orientation applied.
    /// The bytes as they are when it cannot be decoded at all.</summary>
    static byte[] Again(byte[] data, SKEncodedImageFormat format)
    {
        try
        {
            using var bitmap = SKBitmap.Decode(data);
            if (bitmap == null) return data;
            using var encoded = bitmap.Encode(format, 92);
            return encoded?.ToArray() ?? data;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return data; }
    }
}
