namespace Ogive.Core.Portable;

/// <summary>"Make a portable copy": the program folder and the profile in use's data copied
/// to a chosen folder (a stick), with the marker that turns portable mode on. The room it needs is checked before anything
/// is written; the folder must be empty (nothing there is ever written over). A signed Mac app cannot be copied this way
/// (its bundle is sealed): the copy is refused with a plain reason.</summary>
public static class PortableCopy
{
    /// <summary>The program runs from inside a macOS app bundle.</summary>
    public static bool InsideBundle(string baseDir) =>
        !string.Equals(Path.TrimEndingDirectorySeparator(Database.DataDir(baseDir)), Path.TrimEndingDirectorySeparator(baseDir), StringComparison.Ordinal);

    /// <summary>The files to copy, as (source, destination).</summary>
    public static List<(string From, string To)> Plan(string target, string programFolder, string dataFolder, string loadsFolder, string? userFolder)
    {
        var list = new List<(string, string)>();
        var skip = new[] { PortableMode.DataName, "Loads", GmpUserData, PortableMode.MarkerName };
        // the program: every file of its folder, but not data a portable copy keeps there already
        Add(list, programFolder, target, top => !skip.Contains(top, StringComparer.OrdinalIgnoreCase));
        // the profile's data: side files, settings, backups (not its loads, which go beside the program)
        Add(list, dataFolder, Path.Combine(target, PortableMode.DataName), top => !string.Equals(top, "Loads", StringComparison.OrdinalIgnoreCase) && top != PortableMode.TempName);
        Add(list, loadsFolder, Path.Combine(target, "Loads"), _ => true);
        if (userFolder != null) Add(list, userFolder, Path.Combine(target, GmpUserData), _ => true);
        return list;
    }

    const string GmpUserData = "UserData";

    static void Add(List<(string, string)> list, string from, string to, Func<string, bool> keepTop)
    {
        if (!Directory.Exists(from)) return;
        string full = Path.GetFullPath(from);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in Directory.EnumerateFiles(full, "*", options))
        {
            string rel = Path.GetRelativePath(full, file);
            string top = rel.Split(Path.DirectorySeparatorChar)[0];
            if (!keepTop(top)) continue;
            list.Add((file, Path.Combine(to, rel)));
        }
    }

    /// <summary>Makes the copy. "" when made; else the plain reason (a language key) and nothing written: inside a Mac app,
    /// a folder that is not empty or is inside the program folder, no room, no writing there. A copy that fails part way
    /// is taken away again and the problem thrown.</summary>
    public static string Make(string target, string baseDir, string dataFolder, string loadsFolder, string? userFolder)
    {
        if (InsideBundle(baseDir)) return "Portable.Copy.MacApp";
        string program = Database.DataDir(baseDir);
        string full = Path.GetFullPath(target);
        if (IsUnder(full, program) || IsUnder(full, dataFolder) || IsUnder(full, loadsFolder)) return "Portable.Copy.Inside";
        if (Directory.Exists(full) && Directory.EnumerateFileSystemEntries(full).Any()) return "Portable.Copy.NotEmpty";
        var plan = Plan(full, program, dataFolder, loadsFolder, userFolder);
        long need = 0;
        foreach (var (from, _) in plan)
        {
            try { need += new FileInfo(from).Length; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        if (PortableMode.WhyNot(full, need) is { Length: > 0 } why) return why;
        bool made = !Directory.Exists(full);
        try
        {
            foreach (var (from, to) in plan)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(from, to, overwrite: false);
            }
            Directory.CreateDirectory(Path.Combine(full, PortableMode.DataName));
            using (var marker = new FileStream(Path.Combine(full, PortableMode.MarkerName), FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                marker.Write("Ogive portable\n"u8);
        }
        catch (Exception)
        {
            try
            {
                if (made) Directory.Delete(full, recursive: true);
                else foreach (var e in Directory.EnumerateFileSystemEntries(full))
                    if (Directory.Exists(e)) Directory.Delete(e, true); else File.Delete(e);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("taking back a portable copy", e); }
            throw;
        }
        return "";
    }

    static bool IsUnder(string path, string folder)
    {
        string f = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        var cmp = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return (Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar).StartsWith(f, cmp);
    }
}
