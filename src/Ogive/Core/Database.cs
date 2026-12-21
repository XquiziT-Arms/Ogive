using Grt.Core;

namespace Ogive.Core;

/// <summary>Finds and opens the database of Gordon's Reloading Tool. Since Ogive's zips carry
/// the same Database folder GMP ships (plain files kept up to date by Charlie, copied from GMP's bundled-database at
/// package time); the places below are looked through, and the one found is opened in memory by GMP's
/// <c>ReloadingDb.Open</c>.</summary>
public static class Database
{
    public const string FileName = "GordonsReloadingTool.db";

    /// <summary>Where the database is looked for, first hit wins.
    /// <list type="number">
    /// <item>An explicit path (--db or OGIVE_DB), and then nothing else.</item>
    /// <item>The GMP folder the user chose with "Choose database…" (<c>Prefs.ChosenDatabase</c>).</item>
    /// <item>The file beside Ogive (outside a macOS bundle): the user's own say, so it goes before anything found.</item>
    /// <item>Where GMP itself opens it from (its <c>AppArgs.DatabasePath</c>): the plain database files in the
    /// Database folder of GMP's user folder (%APPDATA%\GRTMultiPlatform on Windows). Only a copy
    /// made with Edit database in GMP (the <c>.gmp-edited</c> marker), or any plain files when Ogive has no Database
    /// folder of its own; an old import in GMP is skipped (Ogive never renames anything in GMP's folder).</item>
    /// <item>The Database folder that comes with Ogive, beside the executable (inside Ogive.app on a Mac),
    /// at the place GMP gives its own (<c>AppArgs.ShippedDbPath</c>: after the user's Edit database copy).</item>
    /// <item>Otherwise GMP opens the file beside its own executable. GMP is unzipped, not installed, and nothing
    /// records where: so the folders around Ogive's are looked through for a GMP folder, by the rules GMP uses to
    /// find an older copy of itself (<c>PortableStart.SearchRoot</c>: never the home folder or a disk's root). A
    /// portable GMP's own plain files (UserData\Database) go before the file beside it, as in GMP.</item>
    /// <item>Ogive's own data folder; a GMP checkout next to an Ogive checkout (development).</item>
    /// </list></summary>
    public static IEnumerable<string> Candidates(string? explicitPath, string baseDir, string? gmpUserFolder = null, string? chosenFolder = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath)) { yield return explicitPath; yield break; }
        string here = DataDir(baseDir);
        // the GMP the user pointed at ("Choose database…") goes first: its plain files, then the file in its folder
        if (UserFolders.Resolve(chosenFolder) is { } chosenUser)
        {
            var chosenPlain = ReloadingDb.PlainFolder(chosenUser);
            if (ReloadingDb.HasPlainFiles(chosenPlain)) yield return chosenPlain;
            yield return System.IO.Path.Combine(chosenFolder!, FileName);
        }
        yield return System.IO.Path.Combine(here, FileName);
        string? plain = null;
        try { plain = ReloadingDb.PlainFolder(gmpUserFolder ?? UserDb.DefaultFolder()); } catch (Exception) { }
        // The shipped folder wins over an old database imported in GMP (plain files, no Edit
        // database marker); GMP renames such a folder, Ogive leaves GMP's folder alone and skips it. A copy made with
        // Edit database (GordonsSide.EditedMarker) stays first; with no shipped folder the old import is still used.
        var shipped = ShippedFolder(baseDir);
        bool hasShipped = ReloadingDb.HasPlainFiles(shipped);
        if (plain != null && ReloadingDb.HasPlainFiles(plain) && (!hasShipped || GordonsSide.WasEdited(plain))) yield return plain;
        // The Database folder shipped beside the executable, where GMP looks for its own
        if (hasShipped) yield return shipped;
        foreach (var gmp in GmpFoldersNear(here))
        {
            var portable = ReloadingDb.PlainFolder(System.IO.Path.Combine(gmp, UserDb.PortableFolderName));
            if (ReloadingDb.HasPlainFiles(portable)) yield return portable;
            yield return System.IO.Path.Combine(gmp, FileName);
        }
        yield return System.IO.Path.Combine(AppPaths.DataFolder, FileName);
        for (var dir = new DirectoryInfo(baseDir); dir != null; dir = dir.Parent)
        {
            if (File.Exists(System.IO.Path.Combine(dir.FullName, "Ogive.sln")) && dir.Parent != null)
            {
                yield return System.IO.Path.Combine(dir.Parent.FullName, "GRT", FileName);
                break;
            }
        }
    }

    /// <summary>The Database folder that comes with Ogive, beside the executable (on a Mac inside the bundle,
    /// Ogive.app/Contents/MacOS/Database), as GMP's <c>AppArgs.ShippedDbPath</c>.</summary>
    public static string ShippedFolder(string baseDir) => System.IO.Path.Combine(baseDir, ReloadingDb.PlainFolderName);

    /// <summary>A folder GMP runs from, by GMP's own rule (<c>PortableStart.IsGmpFolder</c>): its executable
    /// (Windows, Linux) or bundle (macOS) is in it, or GordonsReloadingTool.db is (older zips shipped it; today's ship
    /// the Database folder instead).</summary>
    public static bool IsGmpFolder(string dir) =>
        File.Exists(System.IO.Path.Combine(dir, FileName)) || File.Exists(System.IO.Path.Combine(dir, "GRTMultiPlatform.exe")) || File.Exists(System.IO.Path.Combine(dir, "GRTMultiPlatform"))
        || Directory.Exists(System.IO.Path.Combine(dir, "GRTMultiPlatform.app"));

    /// <summary>The GMP folders around <paramref name="appDir"/>: beside it, and one folder deeper from its parent's
    /// parent (Windows' Extract All puts each zip in a folder of its own). The one used last comes first. Nothing
    /// is searched when that would mean the home folder, a disk's root or /Volumes.</summary>
    public static IReadOnlyList<string> GmpFoldersNear(string appDir, string? home = null)
    {
        try
        {
            if (PortableStart.SearchRoot(appDir, home) is not { } root) return [];
            var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
            IEnumerable<string> Dirs(string dir)
            {
                try { return Directory.EnumerateDirectories(dir, "*", options).ToList(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
            }
            string self = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(appDir));
            return Dirs(root).SelectMany(d => Dirs(d).Prepend(d))
                .Where(d => !string.Equals(System.IO.Path.GetFullPath(d), self, StringComparison.Ordinal) && IsGmpFolder(d))
                .OrderByDescending(Directory.GetLastWriteTimeUtc).ThenBy(d => d, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return []; }
    }

    public static ReloadingDb Open(string? explicitPath, string baseDir, string? chosenFolder = null)
    {
        ReloadingDb? last = null;
        foreach (var path in Candidates(explicitPath, baseDir, null, chosenFolder))
        {
            if (!File.Exists(path) && !Directory.Exists(path)) continue;
            last?.Dispose();
            last = ReloadingDb.Open(path);
            if (last.Available) return last;
        }
        return last ?? ReloadingDb.Open(System.IO.Path.Combine(DataDir(baseDir), FileName));
    }

    /// <summary>The executable's folder; inside a macOS bundle, the folder that holds the .app.</summary>
    public static string DataDir(string baseDir)
    {
        var macOs = System.IO.Path.TrimEndingDirectorySeparator(baseDir);
        var contents = System.IO.Path.GetDirectoryName(macOs);
        var app = contents == null ? null : System.IO.Path.GetDirectoryName(contents);
        return System.IO.Path.GetFileName(macOs) == "MacOS" && System.IO.Path.GetFileName(contents) == "Contents"
            && app != null && app.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
            ? System.IO.Path.GetDirectoryName(app) ?? baseDir : baseDir;
    }
}

public static class AppPaths
{
    /// <summary>Ogive's own folder for preferences and recents (never GMP's): the profile in use's folder; the default
    /// profile's is <see cref="Root"/>, as it always was.</summary>
    public static string DataFolder => Profile ?? Root;

    /// <summary>The folder of the profile in use when it is not the default one; null for the
    /// default profile. Set once at start (<see cref="Profiles.ProfileSession"/>); a switch restarts Ogive.</summary>
    public static string? Profile { get; private set; }

    internal static void UseProfile(string? folder) => Profile = string.IsNullOrEmpty(folder) ? null : folder;

    /// <summary>Ogive's own data folder: the default profile's, and where profiles.json and the other profiles are. OGIVE_DATA
    /// first (the tests), then the portable folder beside the program when its marker is there, else the
    /// system's folder for the user's settings.</summary>
    public static string Root
    {
        get
        {
            if (Environment.GetEnvironmentVariable("OGIVE_DATA") is { Length: > 0 } custom) return custom;
            // A marker beside the program keeps everything in a folder beside it
            if (Portable.PortableMode.On) return Portable.PortableMode.DataRoot;
            return SystemFolder(OperatingSystem.IsMacOS() ? "mac" : OperatingSystem.IsWindows() ? "windows" : "linux",
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"));
        }
    }

    /// <summary>The system's folder for the user's settings, per system: ~/Library/Application Support/Ogive
    /// on a Mac, %APPDATA%\Ogive on Windows, $XDG_CONFIG_HOME/Ogive on Linux (~/.config/Ogive when that is unset or not
    /// an absolute path, as the XDG rules say).</summary>
    internal static string SystemFolder(string os, string home, string appData, string? xdg) => os switch
    {
        "mac" => System.IO.Path.Combine(home, "Library", "Application Support", "Ogive"),
        "windows" => System.IO.Path.Combine(appData, "Ogive"),
        _ => System.IO.Path.Combine(string.IsNullOrEmpty(xdg) || !xdg.StartsWith('/') ? System.IO.Path.Combine(home, ".config") : xdg, "Ogive"),
    };
}

/// <summary>Shows a file or folder in the system's file manager.</summary>
public static class Reveal
{
    public static void InFolder(string path)
    {
        try
        {
            bool file = File.Exists(path);
            string folder = file ? System.IO.Path.GetDirectoryName(path) ?? path : path;
            var start = OperatingSystem.IsWindows()
                ? new System.Diagnostics.ProcessStartInfo("explorer.exe", file ? $"/select,\"{path}\"" : $"\"{folder}\"")
                : OperatingSystem.IsMacOS()
                    ? new System.Diagnostics.ProcessStartInfo("open", file ? $"-R \"{path}\"" : $"\"{folder}\"")
                    : new System.Diagnostics.ProcessStartInfo("xdg-open", $"\"{folder}\"");
            start.UseShellExecute = false;
            using var _ = System.Diagnostics.Process.Start(start);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { }
    }
}
