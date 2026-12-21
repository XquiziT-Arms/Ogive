using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

namespace Ogive.Core.Privacy;

/// <summary>The copies Ogive writes for another program to read, a print's PDF for the
/// printer or viewer and Synthesis' list for the browser. Each goes in a new folder of its own, which only this user can
/// open, under Ogive's own temp folder (<see cref="EntryLink.TempRoot"/>, never the system temp folder itself), named
/// with its prefix and this process's id. They go when Ogive ends (ProcessExit) and at <see cref="Clear"/>, which a
/// profile's seal runs first so no plain copy stays beside a locked profile. Folders older than a day go at the next
/// new folder, as before (a backstop for a run that ended without its exit handler), and so do the ones earlier
/// versions left in the system temp folder. Only folders with these prefixes are ever deleted.</summary>
public static class TempFiles
{
    public const string PrintPrefix = "Ogive-print-", BrowserPrefix = "Ogive-browser-";
    static readonly string[] Prefixes = [PrintPrefix, BrowserPrefix];
    static readonly ConcurrentDictionary<string, byte> Roots = new(StringComparer.Ordinal);
    static int _hooked;

    /// <summary>How many times the exit handler was added (tests: once, however many copies are made).</summary>
    internal static int Hooks;

    /// <summary>Every root a copy was made under in this run, and Ogive's own temp folder.</summary>
    internal static IReadOnlyCollection<string> KnownRoots => Roots.Keys.Append(Full(EntryLink.TempRoot)).Distinct().ToList();

    /// <summary>A new, empty folder for one copy, under <paramref name="root"/>, named <paramref name="prefix"/>, this
    /// process's id and a random part. Folders of the same kind older than a day are cleared first.</summary>
    public static string NewFolder(string root, string prefix)
    {
        if (Array.IndexOf(Prefixes, prefix) < 0) throw new ArgumentException("not a temp copy prefix", nameof(prefix));
        if (Interlocked.Exchange(ref _hooked, 1) == 0)
        {
            Interlocked.Increment(ref Hooks);
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Clear();   // best effort: a viewer may still hold one
        }
        root = Full(root);
        Roots.TryAdd(root, 0);
        CreatePrivate(root);
        Sweep(root, prefix);
        Sweep(Full(Path.GetTempPath()), prefix);   // what earlier versions left in the system temp folder
        string mine = prefix + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + "-";
        for (int i = 0; ; i++)
        {
            string path = Path.Combine(root, mine + Guid.NewGuid().ToString("N")[..12]);
            if (Directory.Exists(path) || File.Exists(path))
            {
                if (i < 10) continue;
                throw new IOException("could not make a new temp folder in " + root);
            }
            return CreatePrivate(path);
        }
    }

    /// <summary>Deletes every print and browser copy this run made, and those of runs that have ended, in every root
    /// copies were made under and in Ogive's own temp folder, and this run's pictures for the viewer
    /// (<see cref="EntryLink.WriteTemp"/>). Run at exit and before a profile is sealed.</summary>
    public static void Clear()
    {
        foreach (var root in KnownRoots) Clear(root);
        EntryLink.ClearPictures();
    }

    /// <summary>The copies of runs that have ended only, in every root and Ogive's own temp folder.
    /// Sealing a profile that is not the one in use runs this: the prints and browser copies the user has open from
    /// the profile in use (this run's) stay.</summary>
    public static void ClearEnded()
    {
        foreach (var root in KnownRoots) Clear(root, mine: false);
    }

    /// <summary><see cref="Clear()"/> for one root.</summary>
    internal static void Clear(string root) => Clear(root, mine: true);

    /// <summary>One root: the copies of runs that have ended, and this run's own when <paramref name="mine"/>.</summary>
    internal static void Clear(string root, bool mine)
    {
        if (!Directory.Exists(root)) return;
        string[] dirs;
        try { dirs = Directory.GetDirectories(root); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        foreach (var dir in dirs)
            if (Owner(Path.GetFileName(dir)) is { } pid && (pid == Environment.ProcessId ? mine : !Running(pid)))
                TryDelete(dir);
    }

    /// <summary>The process id in a copy folder's name, or null when the name is not one Ogive makes.</summary>
    internal static int? Owner(string name)
    {
        foreach (var prefix in Prefixes)
        {
            if (!name.StartsWith(prefix, StringComparison.Ordinal)) continue;
            string rest = name[prefix.Length..];
            int dash = rest.IndexOf('-');
            return dash > 0 && int.TryParse(rest[..dash], NumberStyles.None, CultureInfo.InvariantCulture, out int pid) ? pid : null;
        }
        return null;
    }

    /// <summary>Folders of <paramref name="prefix"/> under <paramref name="root"/> last written more than a day ago.</summary>
    static void Sweep(string root, string prefix)
    {
        IEnumerable<string> old;
        try { old = Directory.EnumerateDirectories(root, prefix + "*").ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        foreach (var dir in old)
            try { if (Directory.GetLastWriteTimeUtc(dir) < DateTime.UtcNow.AddDays(-1)) Directory.Delete(dir, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>A folder only the user can open (on Linux and macOS).</summary>
    internal static string CreatePrivate(string path) => (OperatingSystem.IsWindows() ? Directory.CreateDirectory(path)
        : Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute)).FullName;

    static bool Running(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }

    static void TryDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
