using System.Security.Cryptography;
using System.Text;
using Grt.Core;

namespace Ogive.Core.Store;

/// <summary>How a side file points at a load. The load file is never touched (no id is written into a .grtload):
/// the link holds the full path and the load's identity (caliber, bullet, powder and file name) with a fingerprint of it,
/// so a load that was moved can be found again (<see cref="LoadLinks.FindAgain"/>).</summary>
public sealed class LoadLink : SideRecord
{
    public string Path { get; set; } = "";
    public string Caliber { get; set; } = "";
    public string Bullet { get; set; } = "";
    public string Powder { get; set; } = "";
    /// <summary>The file's name without its extension.</summary>
    public string FileName { get; set; } = "";
    public string Fingerprint { get; set; } = "";
}

/// <summary>A load's identity as a link keeps it.</summary>
public sealed record LoadIdentity(string Caliber, string Bullet, string Powder, string FileName)
{
    public string Fingerprint => LoadLinks.Fingerprint(Caliber, Bullet, Powder, FileName);
}

/// <summary>Where a linked load is now.</summary>
public enum LinkState
{
    /// <summary>At its path, with the same identity.</summary>
    Found,
    /// <summary>No load at its path (moved, renamed or deleted): offer "Find it again".</summary>
    Moved,
    /// <summary>A load is at its path, but its caliber, bullet or powder is not the one linked.</summary>
    Changed,
}

/// <summary>Link checks that remember each load file by its path, size and last write: a sheet that fills
/// again does not open and parse an unchanged load each time; a file whose size or write time changed is read again. One per
/// sheet. A check still asks the file system for the size and time.</summary>
public sealed class LinkChecks
{
    readonly Dictionary<string, (long Length, DateTime Written, LoadIdentity? Id)> _seen =
        new(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>Reads a load file's identity (tests count the reads).</summary>
    public Func<string, LoadIdentity?> Reader { get; set; } = LoadLinks.Read;

    /// <summary>As <see cref="LoadLinks.Check"/>, read again only when the file changed.</summary>
    public LinkState Check(LoadLink link)
    {
        var id = IdentityAt(link.Path);
        if (id == null) return LinkState.Moved;
        return id.Fingerprint == LoadLinks.FingerprintOf(link) ? LinkState.Found : LinkState.Changed;
    }

    LoadIdentity? IdentityAt(string path)
    {
        FileInfo info;
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            info = new FileInfo(path);
            if (!info.Exists) { _seen.Remove(path); return null; }
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
        {
            return null;
        }
        if (_seen.TryGetValue(path, out var was) && was.Length == info.Length && was.Written == info.LastWriteTimeUtc) return was.Id;
        var id = Reader(path);
        // only a read that worked is kept: one that failed (a file a sync tool held for a moment) is tried again on the next
        // fill, rather than showing Moved until the file changes
        if (id != null) _seen[path] = (info.Length, info.LastWriteTimeUtc, id);
        else _seen.Remove(path);
        return id;
    }
}

public static class LoadLinks
{
    /// <summary>The fingerprint of a load's identity: the first 16 bytes of a SHA-256 of the four parts, trimmed and
    /// upper-cased (invariant), in hex. "v1" leads, so a later identity can be told apart.</summary>
    public static string Fingerprint(string caliber, string bullet, string powder, string fileName)
    {
        static string N(string s) => s.Trim().ToUpperInvariant();
        string text = string.Join('\n', "v1", N(caliber), N(bullet), N(powder), N(fileName));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0, 16).ToLowerInvariant();
    }

    /// <summary>The identity of the load in a session (as the library card shows it).</summary>
    public static LoadIdentity IdentityOf(LoadSession s) => IdentityOf(s.Doc, s.Path ?? "");

    public static LoadIdentity IdentityOf(LoadDocument doc, string path)
    {
        string T(string section, string name) => doc.Get(section, name) ?? "";
        static string Join(params string[] parts) => string.Join(" ", parts.Where(p => p.Trim().Length > 0).Select(p => p.Trim()));
        return new(T("caliber", "CaliberName").Trim(), Join(T("projectile", "mname"), T("projectile", "pname")),
            Join(T("propellant", "mname"), T("propellant", "pname")), System.IO.Path.GetFileNameWithoutExtension(path));
    }

    /// <summary>A link to a saved load; null for a load not yet saved (it has no path).</summary>
    public static LoadLink? For(LoadSession s) => s.Path is { Length: > 0 } path ? Of(path, IdentityOf(s)) : null;

    public static LoadLink Of(string path, LoadIdentity id) => new()
    {
        Path = System.IO.Path.GetFullPath(path), Caliber = id.Caliber, Bullet = id.Bullet, Powder = id.Powder,
        FileName = id.FileName, Fingerprint = id.Fingerprint,
    };

    /// <summary>Reads a load file's identity with GMP's own reader; null when it is not a load that opens.</summary>
    public static LoadIdentity? Read(string path)
    {
        try
        {
            if (!File.Exists(path) || !GrtLoadFile.IsLoadPath(path) || PlainFile.IsSomethingElse(path)) return null;
            return IdentityOf(GrtLoadFile.Open(path), path);
        }
        catch (Exception e) when (e is not OutOfMemoryException and not StackOverflowException) { return null; }
    }

    /// <summary>The link's fingerprint, worked out again from its parts when it is missing (a hand-written file).</summary>
    public static string FingerprintOf(LoadLink link) =>
        link.Fingerprint.Length > 0 ? link.Fingerprint : Fingerprint(link.Caliber, link.Bullet, link.Powder, link.FileName);

    public static LinkState Check(LoadLink link)
    {
        var id = Read(link.Path);
        if (id == null) return LinkState.Moved;
        return id.Fingerprint == FingerprintOf(link) ? LinkState.Found : LinkState.Changed;
    }

    /// <summary>The same link, pointed at the load as it is now (a load that moved, or whose identity changed and is kept).</summary>
    public static LoadLink Relinked(LoadLink link, string path, LoadIdentity id)
    {
        var to = Of(path, id);
        to.Extra = link.Extra;
        return to;
    }

    /// <summary>The most files looked at by one search, so a search of a large disk ends.</summary>
    public const int MaxFiles = 20000;

    /// <summary>Looks for the linked load in the folders given (and their subfolders): a load file of the same name whose
    /// identity has the link's fingerprint. Only files of that name are opened, so a search is quick. Null when none is
    /// found; the first found otherwise (folders in the order given).</summary>
    public static string? FindAgain(LoadLink link, IEnumerable<string> folders, CancellationToken cancel = default)
    {
        string want = FingerprintOf(link);
        int looked = 0;
        var seen = new HashSet<string>(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 8, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
        foreach (string folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(folder, "*", options); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { continue; }
            var it = files.GetEnumerator();
            while (true)
            {
                cancel.ThrowIfCancellationRequested();
                string file;
                try { if (!it.MoveNext()) break; file = it.Current; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { break; }
                if (++looked > MaxFiles) return null;
                if (!GrtLoadFile.IsLoadPath(file)) continue;
                if (!string.Equals(System.IO.Path.GetFileNameWithoutExtension(file).Trim(), link.FileName.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                if (!seen.Add(System.IO.Path.GetFullPath(file))) continue;
                if (Read(file) is { } id && id.Fingerprint == want) return System.IO.Path.GetFullPath(file);
            }
        }
        return null;
    }

    /// <summary>Where to look first for a moved load: the folder it was in and the one above it.</summary>
    public static IEnumerable<string> NearFolders(LoadLink link)
    {
        string? dir = null;
        try { dir = System.IO.Path.GetDirectoryName(link.Path); } catch (ArgumentException) { }
        for (int i = 0; i < 2 && !string.IsNullOrEmpty(dir); i++)
        {
            yield return dir;
            dir = System.IO.Path.GetDirectoryName(dir);
        }
    }
}
