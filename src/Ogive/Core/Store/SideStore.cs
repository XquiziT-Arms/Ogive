using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Grt.Core;

namespace Ogive.Core.Store;

/// <summary>The base of every side file (brass lots, and later stock and range days). <see cref="Schema"/> is the
/// file's version; <see cref="Extra"/> holds every field this Ogive does not know, so a newer Ogive's fields survive a save
/// by an older one. Records inside a side file derive from <see cref="SideRecord"/> for the same reason.</summary>
public abstract class SideDoc
{
    public int Schema { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>A record inside a side file: its unknown fields are kept like the file's own.</summary>
public abstract class SideRecord
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>One kind of side file: its name (the file is <c>&lt;name&gt;.json</c>), the schema this Ogive writes, a tidy step
/// run after every read (nulls to empty lists, ids given, values held in range) and, optionally, a salvage step that keeps
/// the records that still read from a file that does not read as a whole.</summary>
public sealed record SideKind<T>(string Name, int Schema, Action<T> Tidy, Func<JsonElement, T?>? Salvage = null)
    where T : SideDoc, new();

/// <summary>How a side file was when it was read.</summary>
public enum SideProblem
{
    None,
    /// <summary>The file was missing and its last copy (.bak) read, so the .bak was put back. AtomicFile never removes the
    /// main file, so this is a file someone deleted (or a cleaner did): it is said, not done silently.</summary>
    Restored,
    /// <summary>The file was damaged; it was renamed beside itself and the last good copy (.bak) was used.</summary>
    FromBak,
    /// <summary>The file was damaged and no good .bak was there; what still read was kept, the file renamed beside itself.</summary>
    Salvaged,
    /// <summary>The file was damaged and nothing in it read; it was renamed beside itself and Ogive starts empty.</summary>
    Empty,
    /// <summary>The file could not be opened (locked, no rights) or a damaged one could not be set aside: it is never
    /// written this run.</summary>
    Unreadable,
}

/// <summary>What <see cref="SideStore.Read{T}"/> found.</summary>
/// <summary><paramref name="TooBig"/>: the file was set aside because it was past <see cref="SideStore.MaxBytes"/>,
/// not because it did not read; it is said as too big, never as damaged.</summary>
public sealed record SideRead<T>(T Data, SideProblem Problem, string DamagedCopy, bool TooBig = false) where T : SideDoc
{
    /// <summary>Nothing may be written: the file on disk is the only copy of something Ogive could not read.</summary>
    public bool ReadOnly => Problem == SideProblem.Unreadable;
}

/// <summary>The side-file store. All of Ogive's own data (data GMP has no place for) lives in one folder, the one
/// prefs.json is in (<see cref="AppPaths.DataFolder"/>), one JSON file per kind. A write is atomic (GMP's
/// <see cref="AtomicFile"/>), and the copy it replaces is kept as <c>&lt;name&gt;.json.bak</c>. A damaged file is never
/// written over: it is renamed beside itself (<c>&lt;name&gt;.json.damaged-&lt;time&gt;</c>), the .bak is used when it reads,
/// and the caller says so. No network, ever.</summary>
public sealed class SideStore(string? folder = null)
{
    public string Folder { get; } = folder ?? AppPaths.DataFolder;

    /// <summary>The largest side file read; a real one is far smaller.</summary>
    public const long MaxBytes = 16 << 20;

    public string PathOf(string name) => Path.Combine(Folder, name + ".json");

    // A side file written from outside its open books (a bundle import, a backup restore) is
    // marked here, so a book that read it before reads it again on its next use (see SideBook). Nothing else bumps it.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> Generations = new(BrassLots.PathComparer);

    /// <summary>How often the side file at <paramref name="path"/> was replaced from outside its books this run.</summary>
    public static int GenerationOf(string path) => Generations.TryGetValue(Key(path), out int g) ? g : 0;

    /// <summary>The side file at <paramref name="path"/> was written from outside its books (an import, a restore):
    /// every book open on it reads it again on its next use and starts its undo afresh.</summary>
    public static void Replaced(string path) => Generations.AddOrUpdate(Key(path), 1, (_, g) => g + 1);

    static string Key(string path)
    {
        try { return Path.GetFullPath(path); } catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return path; }
    }
    public static string BakOf(string path) => path + ".bak";

    /// <summary>Tests: writes the body in place of the normal writer, to break a write halfway (a crash mid-write).</summary>
    internal Action<Stream, byte[]>? BodyWriter { get; set; }

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        MaxDepth = 32,
        NumberHandling = JsonNumberHandling.Strict,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 32 };

    /// <summary>The side file as it reads now, for a check that only looks and holds no book: null when
    /// it is missing, damaged or cannot be read. Nothing is written, set aside or put back; its own sheet does that.</summary>
    public T? PeekGood<T>(SideKind<T> kind) where T : SideDoc, new()
    {
        try
        {
            string file = PathOf(kind.Name);
            if (!File.Exists(file)) return null;
            return Load(kind, BoundedFile.ReadAllBytes(file, MaxBytes), out var data, out _) == Outcome.Good ? data : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FileTooLargeException) { return null; }
    }

    public SideRead<T> Read<T>(SideKind<T> kind) where T : SideDoc, new()
    {
        string file = PathOf(kind.Name);
        try
        {
            if (!File.Exists(file))
            {
                // the main file is gone but its last copy reads: put it back and say so. A write never removes the main file
                // (AtomicFile renames over it), so this is a delete by the user or a cleaner; keeping the data and saying so
                // loses nothing (what is not wanted can be deleted on the sheet, as one undo step)
                if (File.Exists(BakOf(file)) && TryLoad(kind, BakOf(file), out var fromBak, out _) == Outcome.Good)
                {
                    Restore(file, BakOf(file));
                    return new(fromBak!, SideProblem.Restored, "");
                }
                return new(Fresh(kind), SideProblem.None, "");
            }
            var outcome = TryLoad(kind, file, out var data, out var salvaged);
            switch (outcome)
            {
                case Outcome.Good: return new(data!, SideProblem.None, "");
                case Outcome.Unreadable: return new(ReadOnlyCopy(kind, file), SideProblem.Unreadable, "");
            }
            // damaged (or too big to read): set it aside first; when that cannot be done it is the only copy and is left alone
            bool tooBig = outcome == Outcome.TooBig;
            string? aside = SetAside(file, tooBig);
            if (aside == null) return new(ReadOnlyCopy(kind, file), SideProblem.Unreadable, "");
            string bak = BakOf(file);
            if (File.Exists(bak))
            {
                switch (TryLoad(kind, bak, out var good, out _))
                {
                    case Outcome.Good:
                        Restore(file, bak);
                        return new(good!, SideProblem.FromBak, aside, tooBig);
                    case Outcome.Damaged or Outcome.TooBig:
                        SetAside(bak);   // a damaged .bak is not written over either
                        break;
                }
            }
            if (salvaged != null) return new(salvaged, SideProblem.Salvaged, aside);
            return new(Fresh(kind), SideProblem.Empty, aside, tooBig);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Trouble.Log("side file " + kind.Name, e);
            return new(Fresh(kind), SideProblem.Unreadable, "");
        }
    }

    /// <summary>What <see cref="Read{T}"/> would give, found without renaming, restoring or writing
    /// anything (a bundle reads every kind this way, so it holds what the sheets would show). Missing with a .bak that reads:
    /// Restored, the .bak's. Damaged: FromBak, the .bak's when it reads; else Salvaged, what still reads; else Empty. Not
    /// openable (another program holds it): Unreadable, the .bak's when it reads, else none. <c>FromBak</c> is true when the
    /// records are the .bak's.</summary>
    public (T Data, SideProblem Problem, bool FromBak) Peek<T>(SideKind<T> kind) where T : SideDoc, new()
    {
        string file = PathOf(kind.Name), bak = BakOf(file);
        try
        {
            T? Bak() => File.Exists(bak) && TryLoad(kind, bak, out var b, out _) == Outcome.Good ? b : null;
            if (!File.Exists(file))
                return Bak() is { } restored ? (restored, SideProblem.Restored, true) : (Fresh(kind), SideProblem.None, false);
            switch (TryLoad(kind, file, out var data, out var salvaged))
            {
                case Outcome.Good: return (data!, SideProblem.None, false);
                case Outcome.Unreadable:
                    return Bak() is { } held ? (held, SideProblem.Unreadable, true) : (Fresh(kind), SideProblem.Unreadable, false);
            }
            if (Bak() is { } good) return (good, SideProblem.FromBak, true);
            return salvaged != null ? (salvaged, SideProblem.Salvaged, false) : (Fresh(kind), SideProblem.Empty, false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Trouble.Log("side file " + kind.Name, e);
            return (Fresh(kind), SideProblem.Unreadable, false);
        }
    }

    /// <summary>Writes the file atomically; the copy on disk before it becomes the .bak. Throws the file problem when it
    /// could not be written (the old file is then untouched). A newer schema read from the file is kept, never lowered.
    /// Returns the name a damaged file found on disk was set aside as ("" when none was).</summary>
    public string Write<T>(SideKind<T> kind, T data) where T : SideDoc, new()
    {
        string file = PathOf(kind.Name);
        data.Schema = Math.Max(data.Schema, kind.Schema);
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(data, Json);
        // A file this size would not read back (it would be set aside as too big at the next read, its
        // records gone from the sheet): it is refused before anything on disk is touched, and the change is undone
        if (body.LongLength > MaxBytes) throw new SideFileTooBigException(file, MaxBytes);
        Directory.CreateDirectory(Folder);
        string aside = "";
        if (File.Exists(file))
        {
            byte[]? old;
            bool tooBig = false;
            try { old = BoundedFile.ReadAllBytes(file, MaxBytes); }
            catch (FileTooLargeException) { old = null; tooBig = true; }   // too big to read, as a read finds it
            // the same check a read makes: a file that is JSON but does not read (a field of the wrong type) is damaged too,
            // and must not become the .bak in place of the last good copy
            if (old != null && Load(kind, old, out _, out _) == Outcome.Good) AtomicFile.WriteAllBytes(BakOf(file), old);
            else aside = SetAside(file, tooBig) ?? throw new IOException("A damaged side file could not be set aside: " + file);
        }
        AtomicFile.Write(file, s => { if (BodyWriter != null) BodyWriter(s, body); else s.Write(body); });
        return aside;
    }

    /// <summary>Reads a single file in a side file's shape (an exported lot): the same checks, nothing renamed or written.
    /// Null when it does not read.</summary>
    public static T? ReadOne<T>(SideKind<T> kind, string path) where T : SideDoc, new()
    {
        // A file that is not there (a feature not used yet) answers at once, as the book path does; the
        // retry below is for a file that is there and held for a moment
        if (!File.Exists(path)) return null;
        try { return TryLoad(kind, path, out var data, out _) == Outcome.Good ? data : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>Writes a single file in a side file's shape (an export), atomically.</summary>
    public static void WriteOne<T>(SideKind<T> kind, T data, string path) where T : SideDoc, new()
    {
        data.Schema = Math.Max(data.Schema, kind.Schema);
        AtomicFile.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(data, Json));
    }

    /// <summary>A deep copy through the file's own shape (for undo snapshots and exports).</summary>
    public static T Copy<T>(T data) where T : SideDoc, new() =>
        JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(data, Json), Json) ?? new T();

    enum Outcome { Good, Damaged, Unreadable, TooBig }

    /// <summary>A copy set aside for being past <see cref="MaxBytes"/> (named <c>.too-big-</c>, not
    /// <c>.damaged-</c>).</summary>
    public static bool IsTooBigCopy(string path) => Path.GetFileName(path).Contains(".too-big-", StringComparison.Ordinal);

    static T Fresh<T>(SideKind<T> kind) where T : SideDoc, new()
    {
        var t = new T { Schema = kind.Schema };
        kind.Tidy(t);
        return t;
    }

    static Outcome TryLoad<T>(SideKind<T> kind, string file, out T? data, out T? salvaged) where T : SideDoc, new()
    {
        data = salvaged = null;
        byte[]? bytes = null;
        for (int attempt = 0; bytes == null; attempt++)
        {
            try { bytes = BoundedFile.ReadAllBytes(file, MaxBytes); }
            catch (FileTooLargeException) { return Outcome.TooBig; }
            // gone (or its folder gone) between the check and the read: waiting will not bring it back
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return Outcome.Unreadable; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 2) return Outcome.Unreadable;
                Thread.Sleep(80);   // a scanner or sync tool may hold it for a moment
            }
        }
        return Load(kind, bytes, out data, out salvaged);
    }

    /// <summary>Reads a side file's bytes as <see cref="Read{T}"/> does: Good (with the data, tidied) or Damaged (with what
    /// <see cref="SideKind{T}.Salvage"/> kept, if anything).</summary>
    static Outcome Load<T>(SideKind<T> kind, byte[] bytes, out T? data, out T? salvaged) where T : SideDoc, new()
    {
        data = salvaged = null;
        string text;
        try
        {
            using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            text = reader.ReadToEnd();
        }
        catch (DecoderFallbackException) { return Outcome.Damaged; }
        JsonDocument doc;
        try { doc = JsonDocument.Parse(text, Lenient); }
        catch (JsonException) { return Outcome.Damaged; }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return Outcome.Damaged;
            try
            {
                data = doc.RootElement.Deserialize<T>(Json);
                if (data == null) return Outcome.Damaged;
                kind.Tidy(data);
                return Outcome.Good;
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or NotSupportedException or ArgumentException or FormatException)
            {
                data = null;
                try
                {
                    salvaged = kind.Salvage?.Invoke(doc.RootElement);
                    if (salvaged != null) kind.Tidy(salvaged);
                }
                catch (Exception e2) when (e2 is JsonException or InvalidOperationException or NotSupportedException or ArgumentException or FormatException)
                {
                    salvaged = null;
                }
                return Outcome.Damaged;
            }
        }
    }

    /// <summary>Whether a side file's bytes read as its kind, the check <see cref="Read{T}"/> makes
    /// (an import checks every file with it before it writes anything).</summary>
    public static bool Reads<T>(SideKind<T> kind, byte[] bytes) where T : SideDoc, new() =>
        Load(kind, bytes, out _, out _) == Outcome.Good;

    // an unreadable main file: show the .bak if it reads (nothing is written this run either way)
    static T ReadOnlyCopy<T>(SideKind<T> kind, string file) where T : SideDoc, new() =>
        File.Exists(BakOf(file)) && TryLoad(kind, BakOf(file), out var bak, out _) == Outcome.Good ? bak! : Fresh(kind);

    static void Restore(string file, string bak)
    {
        try { AtomicFile.WriteAllBytes(file, BoundedFile.ReadAllBytes(bak, MaxBytes)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("restoring " + file, e); }
    }

    /// <summary>Renames a damaged file beside itself under a name not yet taken; null when it could not be renamed.</summary>
    static string? SetAside(string file, bool tooBig = false)
    {
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        for (int i = 0; i < 100; i++)
        {
            string aside = $"{file}.{(tooBig ? "too-big" : "damaged")}-{stamp}" + (i == 0 ? "" : $"-{i}");
            if (File.Exists(aside)) continue;
            try { File.Move(file, aside); return aside; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (File.Exists(aside)) continue;   // taken between the check and the move
                Trouble.Log("setting aside " + file, e);
                return null;
            }
        }
        return null;
    }
}

/// <summary>A side file that would be past <see cref="SideStore.MaxBytes"/> is not written (it would not read
/// back). An IOException, so a book's change is undone and the reason given (<see cref="Trouble"/>: too big).</summary>
public sealed class SideFileTooBigException(string path, long maxBytes)
    : IOException($"The side file would be larger than {maxBytes} bytes and is not written: {path}");
