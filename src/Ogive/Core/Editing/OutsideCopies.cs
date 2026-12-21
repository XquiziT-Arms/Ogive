using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Grt.Core;

namespace Ogive.Core.Editing;

/// <summary>Never a silent overwrite of a file another program changed. Before Ogive writes a file
/// it last read or wrote itself, the file's hash is checked; when it differs, the file as it is now is kept beside it
/// ("&lt;name&gt;.outside-&lt;time&gt;") and <see cref="Kept"/> tells the shell, which says so. The write then goes ahead.</summary>
public static class OutsideCopies
{
    /// <summary>A copy was kept: the words to say (any thread).</summary>
    public static event Action<string>? Kept;

    internal static void Tell(string text) => Kept?.Invoke(text);

    /// <summary>A noted hash that matches no file (a recovered draft made when its file's hash could not
    /// be taken), so the next save asks.</summary>
    public const string NotKnown = "not-known";

    /// <summary>The file's SHA-256 (hex), or null when there is no file or it cannot be read.</summary>
    public static string? Hash(string file, long maxBytes)
    {
        try
        {
            if (!File.Exists(file)) return null;
            return Convert.ToHexString(SHA256.HashData(BoundedFile.ReadAllBytes(file, maxBytes)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FileTooLargeException) { return null; }
    }

    /// <summary>Copies the file to a free "&lt;file&gt;.outside-&lt;time&gt;" name and gives that name. Throws IOException when
    /// no copy could be made (the caller then does not write).</summary>
    public static string Keep(string file)
    {
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        for (int i = 0; i < 100; i++)
        {
            string copy = $"{file}.outside-{stamp}" + (i == 0 ? "" : $"-{i}");
            if (File.Exists(copy)) continue;
            try { File.Copy(file, copy); return copy; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (File.Exists(copy)) continue;
                throw new IOException("A file changed outside Ogive could not be kept before writing: " + file, e);
            }
        }
        throw new IOException("No free name to keep a file changed outside Ogive: " + file);
    }

    // ── GMP's BNP1 powder file ────────────────────────────────────────────────────────────────────────────────

    sealed class Watch(string file)
    {
        public readonly string File = file;
        public readonly object Gate = new();
        public string? Hash;
    }

    static readonly ConditionalWeakTable<Bnp1PowderStore, Watch> Watches = new();
    const long Bnp1MaxBytes = 64L << 20;

    /// <summary>Notes GMP's BNP1 store's file as it is now, and again after each of the store's own saves.</summary>
    public static void WatchBnp1(Bnp1PowderStore store, string file)
    {
        var w = new Watch(Path.GetFullPath(file)) { Hash = Hash(file, Bnp1MaxBytes) };
        Watches.AddOrUpdate(store, w);
        store.Changed += () => { lock (w.Gate) w.Hash = Hash(w.File, Bnp1MaxBytes); };
    }

    /// <summary>Before Ogive asks GMP's store to write (a burn rate saved, a fit's Ba, an undo): when the file changed outside
    /// since it was read (GMP itself, or a sync tool), a copy is kept and the shell is told. GMP's store then writes as it
    /// always does. No copy when the store is not watched (tests' own stores). When the copy cannot be
    /// made, the shell is told and an IOException stops the write (every caller turns it into its "could not be saved"
    /// message), as a side file's and a load's save do; the noted hash stays, so the next try asks again. N3: a file that is
    /// there but cannot be hashed counts as changed.</summary>
    public static void BeforeBnp1Write(Bnp1PowderStore store)
    {
        if (!Watches.TryGetValue(store, out var w)) return;
        string copy;
        lock (w.Gate)
        {
            string? now = Hash(w.File, Bnp1MaxBytes);
            if (now == null ? !File.Exists(w.File) : now == w.Hash) return;
            try { copy = Keep(w.File); }
            catch (IOException e)
            {
                Trouble.Log("bnp1 outside copy", e);
                Tell(Loc.F("Editing.OutsideNotKept", Path.GetFileName(w.File), Trouble.Reason(e)));
                throw;
            }
            w.Hash = now;
        }
        Tell(Loc.F("Editing.Bnp1OutsideKept", Path.GetFileName(copy)));
    }

    /// <summary>Whether a file is not the one noted (<paramref name="noted"/>, null for none): a file
    /// that is there but cannot be hashed (locked, unreadable, grown past the limit) counts as changed; only a missing file
    /// is quiet.</summary>
    public static bool Changed(string file, string? noted, long maxBytes, out string? now)
    {
        now = Hash(file, maxBytes);
        return now == null ? File.Exists(file) : now != noted;
    }
}
