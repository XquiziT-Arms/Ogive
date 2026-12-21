using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Grt.Core;

namespace Ogive.Core.Store;

/// <summary>load-history.json. Every save of a load is kept: one record per load (named by its link, never in its
/// own file), each version with when it was kept, how (saved, opened, restored, replaced by an import) and the SHA-256 of
/// the file's bytes. The bytes themselves are kept once each, gzipped, as <c>load-history/&lt;hash&gt;.gz</c> beside the
/// side files: two saves with the same bytes share one copy. Nothing is ever written into a .grtload, and nothing leaves
/// the PC.</summary>
public sealed class HistoryFile : SideDoc
{
    public List<LoadVersions> Loads { get; set; } = [];
}

/// <summary>One load's versions, oldest first.</summary>
public sealed class LoadVersions : SideRecord
{
    public LoadLink Load { get; set; } = new();
    public List<LoadVersion> Versions { get; set; } = [];
}

/// <summary>One kept version of a load file.</summary>
public sealed class LoadVersion : SideRecord
{
    public string Id { get; set; } = "";
    /// <summary>When it was kept, ISO 8601 in UTC.</summary>
    public string Saved { get; set; } = "";
    /// <summary>The SHA-256 of the file's bytes, lower-case hex: the name of its kept copy.</summary>
    public string Hash { get; set; } = "";
    public long Bytes { get; set; }
    /// <summary>How it was kept: <see cref="LoadHistory.HowSaved"/>, <see cref="LoadHistory.HowOpened"/>,
    /// <see cref="LoadHistory.HowRestored"/> or <see cref="LoadHistory.HowReplaced"/>.</summary>
    public string How { get; set; } = LoadHistory.HowSaved;
    /// <summary>For a restore: the id of the version it brought back ("" otherwise).</summary>
    public string From { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore]
    public DateTime When => DateTime.TryParse(Saved, System.Globalization.CultureInfo.InvariantCulture,
        System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? t : DateTime.MinValue;
}

public static class LoadHistory
{
    public const string Name = "load-history";
    public const int Schema = 1;
    public const string HowSaved = "saved", HowOpened = "opened", HowRestored = "restored", HowReplaced = "replaced";
    static readonly string[] Hows = [HowSaved, HowOpened, HowRestored, HowReplaced];

    /// <summary>The largest load kept (GMP's own limit on a load it opens).</summary>
    public const long MaxLoadBytes = BoundedFile.MaxBytes;
    /// <summary>The most versions one load keeps in the index, so a hand-made file cannot grow it without end. A real
    /// load's saves stay far below it; past it the oldest go (said in Known gaps).</summary>
    public const int MaxVersions = 5000;

    public static readonly SideKind<HistoryFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<HistoryFile> Open(SideStore store) => new(store, Kind);

    /// <summary>The folder the kept copies are in.</summary>
    public static string BlobFolder(SideStore store) => Path.Combine(store.Folder, Name);
    public static string BlobPath(SideStore store, string hash) => Path.Combine(BlobFolder(store), hash + ".gz");

    public static string HashOf(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    internal static bool IsHash(string? s) => s is { Length: 64 } && s.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>After every read: no nulls, only versions with a proper hash and a known kind, ids given and unique, one
    /// record per load path (versions of two records for one path joined), each in the order kept.</summary>
    public static void Tidy(HistoryFile f)
    {
        f.Loads = (f.Loads ?? []).Where(l => l != null).ToList();
        foreach (var l in f.Loads)
        {
            l.Load ??= new();
            l.Load.Path ??= ""; l.Load.Caliber ??= ""; l.Load.Bullet ??= ""; l.Load.Powder ??= ""; l.Load.FileName ??= ""; l.Load.Fingerprint ??= "";
            l.Versions = (l.Versions ?? []).Where(v => v != null).ToList();
            foreach (var v in l.Versions)
            {
                v.Id ??= ""; v.Saved ??= ""; v.Hash = (v.Hash ?? "").Trim().ToLowerInvariant(); v.From ??= "";
                v.How = Hows.Contains(v.How) ? v.How : HowSaved;
                v.Bytes = Math.Clamp(v.Bytes, 0, MaxLoadBytes);
            }
            l.Versions = l.Versions.Where(v => IsHash(v.Hash)).ToList();
        }
        f.Loads = f.Loads.Where(l => l.Load.Path.Length > 0)
            .GroupBy(l => l.Load.Path, BrassLots.PathComparer)
            .Select(g => { var last = g.Last(); last.Versions = g.SelectMany(x => x.Versions).ToList(); return last; })
            .ToList();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var l in f.Loads)
        {
            l.Versions = l.Versions.OrderBy(v => v.When).ToList();   // stable: same times keep their order
            if (l.Versions.Count > MaxVersions) l.Versions.RemoveRange(0, l.Versions.Count - MaxVersions);
            foreach (var v in l.Versions)
                if (v.Id.Length == 0 || v.Id.Length > 64 || !ids.Add(v.Id)) { v.Id = NewId(); ids.Add(v.Id); }
        }
        f.Loads = f.Loads.Where(l => l.Versions.Count > 0).ToList();
    }

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];

    static HistoryFile? Salvage(JsonElement root)
    {
        var f = new HistoryFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (!root.TryGetProperty("loads", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var one = new LoadVersions();
            try { if (item.TryGetProperty("load", out var link)) one.Load = link.Deserialize<LoadLink>(SideStore.Json) ?? new(); }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { continue; }
            if (item.TryGetProperty("versions", out var vs) && vs.ValueKind == JsonValueKind.Array)
                foreach (var v in vs.EnumerateArray())
                {
                    try { if (v.Deserialize<LoadVersion>(SideStore.Json) is { } kept) one.Versions.Add(kept); }
                    catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
                }
            if (one.Versions.Count > 0) f.Loads.Add(one);
        }
        return f.Loads.Count > 0 ? f : null;
    }

    // ── the kept copies ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Keeps the bytes as <c>&lt;hash&gt;.gz</c> (atomically, GMP's <see cref="AtomicFile"/>), unless a good copy is
    /// there already. Throws the file problem when it could not be written.</summary>
    public static string Put(SideStore store, byte[] bytes)
    {
        string hash = HashOf(bytes);
        string path = BlobPath(store, hash);
        if (File.Exists(path) && Get(store, hash) != null) return hash;
        Directory.CreateDirectory(BlobFolder(store));
        AtomicFile.Write(path, s =>
        {
            using var gz = new GZipStream(s, CompressionLevel.Optimal, leaveOpen: true);
            gz.Write(bytes);
        });
        return hash;
    }

    /// <summary>The kept bytes of a version; null when the copy is missing, damaged, too large or not the bytes its hash
    /// names (nothing is thrown: a calm "this version's copy is missing or damaged" is said instead).</summary>
    public static byte[]? Get(SideStore store, string hash)
    {
        if (!IsHash(hash)) return null;
        try
        {
            string path = BlobPath(store, hash);
            if (!File.Exists(path)) return null;
            byte[] packed = BoundedFile.ReadAllBytes(path, MaxLoadBytes);
            byte[]? bytes = Unzip(packed, MaxLoadBytes);
            return bytes != null && HashOf(bytes) == hash ? bytes : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Gunzips at most <paramref name="max"/> bytes; null when there is more (a zip bomb) or it does not read.</summary>
    internal static byte[]? Unzip(byte[] packed, long max)
    {
        try
        {
            using var gz = new GZipStream(new MemoryStream(packed), CompressionMode.Decompress);
            using var output = new MemoryStream();
            byte[] buffer = new byte[81920];
            int n;
            while ((n = gz.Read(buffer)) > 0)
            {
                if (output.Length + n > max) return null;
                output.Write(buffer, 0, n);
            }
            return output.ToArray();
        }
        catch (Exception e) when (e is InvalidDataException or IOException or NotSupportedException) { return null; }
    }

    // ── keeping a version ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The record of the load at <paramref name="path"/>: by path first, else (a load that moved) the one record
    /// with the same fingerprint whose path no longer holds a file. Null when none.</summary>
    public static LoadVersions? Find(HistoryFile f, string path, string? fingerprint = null)
    {
        string full = Full(path);
        var byPath = f.Loads.FirstOrDefault(l => BrassLots.PathComparer.Equals(l.Load.Path, full));
        if (byPath != null || string.IsNullOrEmpty(fingerprint)) return byPath;
        var moved = f.Loads.Where(l => LoadLinks.FingerprintOf(l.Load) == fingerprint && !File.Exists(l.Load.Path)).ToList();
        return moved.Count == 1 ? moved[0] : null;
    }

    static string Full(string path)
    {
        try { return Path.GetFullPath(path); } catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return path; }
    }

    /// <summary>Keeps the bytes of the load file at <paramref name="path"/> as a new version of it (<paramref name="how"/>).
    /// A save, an open or a replace (the copy kept before a restore or an import writes over the file) whose bytes are the
    /// latest version's adds nothing (the same file kept twice); a restore always adds one. Returns the version kept (null when nothing was added); throws the file problem when the copy
    /// or the index could not be written.</summary>
    public static LoadVersion? Keep(SideBook<HistoryFile> book, SideStore store, string path, byte[] bytes, LoadIdentity id,
        string how, string from = "", DateTime? now = null)
    {
        if (bytes.LongLength > MaxLoadBytes) return null;
        string full = Full(path);
        string hash = HashOf(bytes);
        var record = Find(book.Data, full, id.Fingerprint);
        if (how is not HowRestored && record?.Versions.LastOrDefault()?.Hash == hash
            && BrassLots.PathComparer.Equals(record.Load.Path, full) && LoadLinks.FingerprintOf(record.Load) == id.Fingerprint)
            return null;
        Put(store, bytes);
        var version = new LoadVersion
        {
            Id = NewId(), Saved = (now ?? DateTime.UtcNow).ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            Hash = hash, Bytes = bytes.LongLength, How = how, From = from,
        };
        string? oldPath = record?.Load.Path;
        if (!book.Change(f =>
            {
                var r = oldPath != null ? f.Loads.FirstOrDefault(l => BrassLots.PathComparer.Equals(l.Load.Path, oldPath)) : null;
                if (r == null) f.Loads.Add(r = new LoadVersions());
                r.Load = r.Load.Path.Length > 0 ? LoadLinks.Relinked(r.Load, full, id) : LoadLinks.Of(full, id);
                if (r.Versions.LastOrDefault() is { } last && last.Hash == hash && how is not HowRestored) return;
                r.Versions.Add(version);
            }, out var problem))
            throw problem ?? new IOException("The load history could not be written.");
        return version;
    }

    /// <summary>Reads a version's bytes as a load with GMP's own reader (written to a scratch file beside the kept copies,
    /// removed at once). Null when the copy is missing or damaged or is not a load that opens.</summary>
    public static LoadDocument? OpenVersion(SideStore store, LoadVersion v, string extension = ".grtload")
    {
        var bytes = Get(store, v.Hash);
        return bytes == null ? null : OpenBytes(store.Folder, bytes, extension);
    }

    /// <summary>Opens bytes as a load with GMP's own reader, through a scratch file in <paramref name="folder"/>.</summary>
    public static LoadDocument? OpenBytes(string folder, byte[] bytes, string extension = ".grtload")
    {
        string scratch = Path.Combine(folder, ".ogive-open-" + Guid.NewGuid().ToString("N")[..8] + (GrtLoadFile.IsLoadPath("x" + extension) ? extension : GrtLoadFile.Extension));
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(scratch, bytes);
            return GrtLoadFile.Open(scratch);
        }
        catch (Exception e) when (e is not OutOfMemoryException and not StackOverflowException) { return null; }
        finally
        {
            try { File.Delete(scratch); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
