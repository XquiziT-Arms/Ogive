using Grt.Core;
using SkiaSharp;

namespace Ogive.Core;

/// <summary>A powder's two pictures, kept the way GMP keeps them (<see cref="PropellantPhoto"/>: the Picture is
/// <c>imageUuid</c>, the Detail picture <c>imageDetailUuid</c>; one of GMP's own pictures is named by its uuid, the
/// user's own is a nested JPEG in the powder's user entry). GMP's JPEG-only rule and size limits are kept: a file is
/// read with GMP's bounded reader, a picture that is not a JPEG is encoded as one at GMP's quality 92 (copied from
/// <c>GalleryImages.ToJpeg</c> in GMP's App, which Ogive does not compile), and what is stored must still fit GMP's
/// user-file reader (<see cref="BoundedFile.MaxBytes"/>).</summary>
public static class EntryPhotos
{
    public static readonly string[] Tags = [PropellantPhoto.Picture, PropellantPhoto.Detail];

    /// <summary>Largest picture file taken (GMP takes up to 100 MB; a powder file must stay readable, so less).</summary>
    public const long MaxFileBytes = 30_000_000;
    /// <summary>Largest picture, from its header (GMP's <c>GalleryImages.MaxPixels</c>).</summary>
    public const long MaxPixels = 100_000_000;
    /// <summary>The powder file may not grow past this: GMP's reader stops at <see cref="BoundedFile.MaxBytes"/>.</summary>
    public const long FileBudget = BoundedFile.MaxBytes - (2L << 20);
    public const int JpegQuality = 92;   // GMP's GalleryImages.JpegQuality

    /// <summary>The picture file as GMP's JPEG: bytes and file name (with ".jpg", as GMP names it). The error is a
    /// language key (<c>Entries.Pic.TooBig</c>, <c>Entries.Pic.NotAPicture</c>); null when the picture is fine.</summary>
    public static (byte[]? Jpeg, string Name, string? Error) Read(string path)
    {
        string name = System.IO.Path.GetFileName(path);
        byte[] data;
        try { data = BoundedFile.ReadAllBytes(path, MaxFileBytes); }
        catch (FileTooLargeException) { return (null, name, "Entries.Pic.TooBig"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (null, name, "Entries.Pic.Unreadable"); }
        var (jpeg, error) = ToJpeg(data);
        if (jpeg != null) jpeg = Privacy.PhotoPrivacy.Strip(jpeg);   // No GPS or camera details kept (orientation stays)
        return (jpeg, System.IO.Path.ChangeExtension(name, ".jpg"), error);
    }

    /// <summary>GMP's <c>GalleryImages.ToJpeg</c>: JPEG bytes as they are, any other picture encoded as JPEG 92 on white.</summary>
    public static (byte[]? Jpeg, string? Error) ToJpeg(byte[] data)
    {
        if (data.Length == 0) return (null, "Entries.Pic.NotAPicture");
        try
        {
            using var codec = SKCodec.Create(new MemoryStream(data));
            if (codec == null || codec.Info.Width <= 0 || codec.Info.Height <= 0) return (null, "Entries.Pic.NotAPicture");
            if ((long)codec.Info.Width * codec.Info.Height > MaxPixels) return (null, "Entries.Pic.TooBig");
            // Decoded once, whole, before it is taken: a JPEG with a good header and a damaged
            // body never goes into the user's GMP database
            using var bitmap = DecodeWhole(codec);
            if (bitmap == null) return (null, "Entries.Pic.NotAPicture");
            if (codec.EncodedFormat == SKEncodedImageFormat.Jpeg) return (data, null);
            using var flat = new SKBitmap(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Opaque);
            using (var c = new SKCanvas(flat)) { c.Clear(SKColors.White); c.DrawBitmap(bitmap, 0, 0); }
            using var encoded = flat.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
            return encoded == null ? (null, "Entries.Pic.NotAPicture") : (encoded.ToArray(), null);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return (null, "Entries.Pic.NotAPicture"); }
    }

    /// <summary>Every pixel of the picture, or null when any part of it cannot be decoded (cut short, damaged).</summary>
    static SKBitmap? DecodeWhole(SKCodec codec)
    {
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var bitmap = new SKBitmap();
        if (!bitmap.TryAllocPixels(info) || codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success)
        {
            bitmap.Dispose();
            return null;
        }
        return bitmap;
    }

    /// <summary>How much a nested picture adds to the user file: its data, written the way GMP writes a value
    /// (percent-encoded base64).</summary>
    public static long StoredSize(UserEntry? picture) => picture == null ? 0 : Uri.EscapeDataString(picture.Get("data")).Length + 400;

    /// <summary>How much an entry's nested pictures add to its table file (what a copy of it adds).</summary>
    public static long ChildrenSize(UserEntry entry) => entry.Children.Sum(c => StoredSize(c.Entry));

    /// <summary>Whether the table's file stays inside <see cref="FileBudget"/> when it grows by <paramref name="growth"/>
    /// bytes. Shrinking always fits; a file whose size can't be told counts as empty (writing it says what is wrong).</summary>
    public static bool Fits(UserDb user, string table, long growth) => growth <= 0 || FileLength(user, table) + growth <= FileBudget;

    static long FileLength(UserDb user, string table)
    {
        try { var file = new FileInfo(user.PathOf(table)); return file.Exists ? file.Length : 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>The picture as shown, or null: the user's own, else GMP's by uuid. A missing library picture is null.</summary>
    public static byte[]? Data(UserEntry entry, string tag, ReloadingDb? library) => PropellantPhoto.Get(entry, tag, library);

    /// <summary>Where a picture comes from: "own" (nested in the entry), "library" (GMP's, by uuid) or "none".</summary>
    public static string Source(UserEntry entry, string tag) =>
        entry.Child(tag) != null ? "own" : entry.Get(PropellantPhoto.UuidVar(tag)).Trim().Length > 0 ? "library" : "none";
}
