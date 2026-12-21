using System.Globalization;
using System.Text;

namespace Ogive.Soak;

/// <summary>The soak's scratch folder: copying files in and out of it, and saying what is in it when a step that reads
/// it fails.</summary>
public static class ScratchFiles
{
    /// <summary>How old a file in the temp folder must be before macOS removes it: dirhelper runs every night at 03:35
    /// (com.apple.bsd.dirhelper, CLEAN_FILES_OLDER_THAN_DAYS 3) and deletes what is older in each user's temp folder.</summary>
    public static readonly TimeSpan TempCleanAge = TimeSpan.FromDays(3);

    /// <summary>Copies a file and dates the copy now. File.Copy keeps the source's times (on macOS it clones the file), so
    /// a copy of GMP's example loads was two months old the moment it was made, and the nightly temp clean removed it
    /// with its starting copy: the 8-hour soak's loop 1173 found no loads to open at 03:35.</summary>
    public static void CopyFile(string from, string to)
    {
        File.Copy(from, to, true);
        Touch(to);
    }

    /// <summary>Dates a file (or every file under a folder) now, written and read.</summary>
    public static void Touch(string path)
    {
        var now = DateTime.UtcNow;
        foreach (var file in Directory.Exists(path) ? Directory.GetFiles(path, "*", SearchOption.AllDirectories) : [path])
        {
            File.SetLastWriteTimeUtc(file, now);
            File.SetLastAccessTimeUtc(file, now);
        }
    }

    /// <summary>Copies a folder's files into another, each dated now (<see cref="CopyFile"/>).</summary>
    public static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(dir.Replace(from, to));
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories)) CopyFile(file, file.Replace(from, to));
    }

    /// <summary>Makes <paramref name="to"/> hold what <paramref name="from"/> holds: files and folders not in it go, the
    /// rest are copied back.</summary>
    public static void Mirror(string from, string to)
    {
        foreach (var file in Directory.GetFiles(to, "*", SearchOption.AllDirectories))
            if (!File.Exists(file.Replace(to, from))) File.Delete(file);
        foreach (var dir in Directory.GetDirectories(to, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
            if (!Directory.Exists(dir.Replace(to, from))) Directory.Delete(dir, true);
        CopyTree(from, to);
    }

    /// <summary>Removes the files under <paramref name="folder"/> last written and last read before
    /// <paramref name="now"/> less <paramref name="age"/>, as macOS's nightly temp clean does; returns how many went.
    /// The soak's --sweep-old-at runs it, so the clean can be had on any loop rather than at 03:35.</summary>
    public static int SweepOlderThan(string folder, TimeSpan age, DateTime now)
    {
        int removed = 0;
        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
        {
            var info = new FileInfo(file);
            if (now - info.LastWriteTime < age || now - info.LastAccessTime < age) continue;
            info.Delete();
            removed++;
        }
        return removed;
    }

    /// <summary>One line a file: there or not, its size and its times (for a failed step's report).</summary>
    public static string Describe(IEnumerable<string> files)
    {
        var text = new StringBuilder();
        foreach (var f in files)
        {
            var info = new FileInfo(f);
            text.Append("  ").Append(f).Append(": ");
            text.AppendLine(info.Exists
                ? string.Create(CultureInfo.InvariantCulture, $"there, {info.Length} bytes, written {info.LastWriteTime:yyyy-MM-dd HH:mm:ss}, read {info.LastAccessTime:yyyy-MM-dd HH:mm:ss}")
                : "NOT THERE");
        }
        return text.ToString();
    }
}
