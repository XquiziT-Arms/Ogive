namespace Ogive.Core.Portable;

/// <summary>Ogive run from a USB stick. A marker file (<see cref="MarkerName"/>) beside the
/// program turns it on; every file Ogive writes then lives in <see cref="DataName"/> beside the program (the data root,
/// see <see cref="AppPaths.Root"/>), its temporary files in a folder there, and nothing goes to the user profile, the
/// system's temporary folder or the registry. OGIVE_DATA still wins (the tests use it).</summary>
public static class PortableMode
{
    /// <summary>The marker file beside the program: its being there is the whole switch (its contents are not read).</summary>
    public const string MarkerName = "Ogive.portable";

    /// <summary>The data folder beside the program in portable mode.</summary>
    public const string DataName = "OgiveData";

    /// <summary>The temporary files' folder inside the data folder (pictures for the system viewer, prints).</summary>
    public const string TempName = "temp";

    /// <summary>Tests: the program's folder in place of the real one (null: the real one).</summary>
    internal static string? ProgramFolderOverride { get; set; }

    /// <summary>The program's folder: the executable's, or the folder holding the .app on a Mac
    /// (<see cref="Database.DataDir"/>).</summary>
    public static string ProgramFolder => ProgramFolderOverride ?? Database.DataDir(AppContext.BaseDirectory);

    /// <summary>The marker is beside the program.</summary>
    public static bool On
    {
        get
        {
            try { return File.Exists(Path.Combine(ProgramFolder, MarkerName)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
        }
    }

    /// <summary>Portable mode is in force: the marker is there and OGIVE_DATA (which wins) is not set.</summary>
    public static bool Active => Environment.GetEnvironmentVariable("OGIVE_DATA") is not { Length: > 0 } && On;

    /// <summary>The data folder beside the program (whether or not portable mode is on).</summary>
    public static string DataRoot => Path.Combine(ProgramFolder, DataName);

    /// <summary>The temporary files' folder in portable mode.</summary>
    public static string TempFolder => Path.Combine(DataRoot, TempName);

    /// <summary>The path is the program's folder or inside it (a remembered folder that would lead off the stick is not).</summary>
    public static bool Inside(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ProgramFolder));
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            var cmp = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return full.Equals(root, cmp) || full.StartsWith(root + Path.DirectorySeparatorChar, cmp);
        }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException or System.Security.SecurityException) { return false; }
    }

    // ---- the drive: removable, writable, free space -------------------------------------------------------------------

    /// <summary>Tests: whether the folder is on a removable drive, in place of asking the system.</summary>
    internal static Func<string, bool>? RemovableOverride { get; set; }

    /// <summary>Tests: the free bytes of the folder's drive, in place of asking the system (a full stick).</summary>
    internal static Func<string, long>? FreeSpaceOverride { get; set; }

    /// <summary>Tests: whether the folder can be written, in place of trying (a stick with its lock switch on).</summary>
    internal static Func<string, bool>? WritableOverride { get; set; }

    /// <summary>The folder is on a drive that can be pulled out: a removable drive on Windows, a volume under /Volumes on a
    /// Mac (other than the system's), a folder under /media, /run/media or /mnt on Linux.</summary>
    public static bool Removable(string folder)
    {
        if (RemovableOverride is { } seam) return seam(folder);
        try
        {
            string full = Path.GetFullPath(folder);
            if (OperatingSystem.IsWindows())
                return Path.GetPathRoot(full) is { Length: > 0 } root && new DriveInfo(root).DriveType == DriveType.Removable;
            if (OperatingSystem.IsMacOS())
                return full.StartsWith("/Volumes/", StringComparison.Ordinal) && !full.StartsWith("/Volumes/Macintosh HD", StringComparison.Ordinal);
            return full.StartsWith("/media/", StringComparison.Ordinal) || full.StartsWith("/run/media/", StringComparison.Ordinal) || full.StartsWith("/mnt/", StringComparison.Ordinal);
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException) { return false; }
    }

    /// <summary>The free bytes on the folder's drive; -1 when the system cannot say (then nothing is refused for it).</summary>
    public static long FreeSpace(string folder)
    {
        if (FreeSpaceOverride is { } seam) return seam(folder);
        try
        {
            string full = Path.GetFullPath(folder);
            // the nearest folder that is there: the drive of a folder not made yet
            while (!Directory.Exists(full) && Path.GetDirectoryName(full) is { } up && up != full) full = up;
            return new DriveInfo(full).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException) { return -1; }
    }

    /// <summary>Room kept free beyond what a write needs: an atomic write holds the old file and the new one at once.</summary>
    public const long Headroom = 1L << 20;

    /// <summary>Whether <paramref name="bytes"/> more fit on the folder's drive (with <see cref="Headroom"/>).</summary>
    public static bool Fits(string folder, long bytes)
    {
        long free = FreeSpace(folder);
        return free < 0 || free >= bytes + Headroom;
    }

    /// <summary>Whether a file can be made in the folder (made when it is not there yet): a probe file is written and
    /// removed. False on a read-only stick or a folder the user may not write.</summary>
    public static bool Writable(string folder)
    {
        if (WritableOverride is { } seam) return seam(folder);
        try
        {
            Directory.CreateDirectory(folder);
            string probe = Path.Combine(folder, ".ogive-write-check-" + Environment.ProcessId);
            using (var fs = new FileStream(probe, FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) fs.WriteByte(0);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>The plain reason a write of <paramref name="bytes"/> into the folder would fail, as a language key: ""
    /// when it can go ahead. Checked before every save and before a move file is written, so nothing is half written
    /// and nothing falls back to the user profile.</summary>
    public static string WhyNot(string folder, long bytes)
    {
        if (!Writable(folder)) return "Portable.ReadOnly";
        if (!Fits(folder, bytes)) return "Portable.Full";
        return "";
    }

    /// <summary>What the start says in portable mode: the read-only note when the data folder cannot be written, the
    /// full note when it has under a megabyte free; "" when all is well.</summary>
    public static string StartProblem() => WhyNot(DataRoot, 0);
}
