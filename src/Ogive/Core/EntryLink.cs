using System.ComponentModel;
using System.Globalization;
using System.Diagnostics;
using Grt.Core;

namespace Ogive.Core;

/// <summary>A cartridge's drawing link (GMP's <c>cippdf</c> column, "Datasheet URL") and the system's way of opening
/// something. GMP's rule is <see cref="Datasheet.Resolve"/>: only http and https links count, and a plain file name is
/// a datasheet in GMP's per-user cache. Ogive opens the link in the browser and never downloads it.</summary>
public static class EntryLink
{
    /// <summary>Starts a process; false when it could not. Tests replace it so nothing is launched.</summary>
    public static Func<ProcessStartInfo, bool> Start { get; set; } = info =>
    {
        try { Process.Start(info)?.Dispose(); return true; }   // a shell open may hand over to a running program and give no process
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or FileNotFoundException) { return false; }
    };

    /// <summary>The cache folder GMP keeps downloaded datasheets in; tests point it elsewhere.</summary>
    public static Func<string> CacheRoot { get; set; } = Datasheet.DefaultCacheRoot;

    /// <summary>The datasheet folder beside the app (beside the .app on a Mac), where GMP's <c>DatasheetViewer</c> also
    /// looks (Gordon's Reloading Tool's own datasheets can be copied there); tests point it elsewhere.</summary>
    public static Func<string> AppRoot { get; set; } = () => Path.Combine(Database.DataDir(AppContext.BaseDirectory), "datasheet");

    /// <summary>What the link opens: the web address (only http and https), or the datasheet file GMP has already
    /// kept for a plain file name, in its cache or beside the app (GMP's order); null when it is neither (an empty box,
    /// another scheme, a file not kept).</summary>
    public static string? Target(string? cippdf, string? standard)
    {
        if (Datasheet.Resolve(cippdf) is not { } source) return null;
        if (source.Url != null) return source.Url.AbsoluteUri;
        string path = Datasheet.CachePath(CacheRoot(), standard, source.FileName);
        if (File.Exists(path)) return path;
        string local = Datasheet.CachePath(AppRoot(), standard, source.FileName);
        return File.Exists(local) ? local : null;
    }

    /// <summary>Opens a web address or a file with the system's own program.</summary>
    public static bool Open(string target)
    {
        if (OperatingSystem.IsWindows()) return Start(new ProcessStartInfo(target) { UseShellExecute = true });
        var info = new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { UseShellExecute = false };
        info.ArgumentList.Add(target);
        return Start(info);
    }

    /// <summary>Ogive's own temp folder: where pictures are written for the system's viewer, and every
    /// print's PDF and Synthesis' browser copy (<see cref="Ogive.Core.Privacy.TempFiles"/>). It is the system's per-user temp folder;
    /// on Linux, whose /tmp is shared by every user (a folder planted there could point anywhere), the user's runtime or
    /// cache folder. Tests point it elsewhere, and so may a portable copy.</summary>
    internal static string TempRoot { get; set; } = DefaultTempRoot();
    static int _shown, _hooked;

    static string DefaultTempRoot()
    {
        string root = Path.GetTempPath();
        if (OperatingSystem.IsLinux())
            root = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } run && Directory.Exists(run) ? run
                : Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } cache ? cache
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
        return Path.Combine(root, "Ogive-pictures");
    }

    /// <summary>The name GMP gives a powder's picture in the viewer (its <c>PropellantPhotosViewModel.Name</c>): the
    /// user's own picture's name, else maker, name and S (the picture) or D (the close-up).</summary>
    public static string PictureName(string ownName, string maker, string name, string tag) =>
        !string.IsNullOrWhiteSpace(ownName) ? ownName
            : $"{maker} {name} {(tag == Grt.Core.PropellantPhoto.Detail ? "D" : "S")}".Trim() + ".jpg";

    /// <summary>Writes a picture to a temporary .jpg for the system's viewer and returns its path, as GMP's
    /// <c>GalleryImages.WriteTemp</c> does: a picture that is not a JPEG is encoded as one, the file is written whole or
    /// not at all, each picture gets a folder of its own (so two never overwrite one the viewer has open), the session's
    /// folder goes when Ogive ends, and the folders of sessions that ended without that (a crash) go at the first Show.</summary>
    public static string WriteTemp(string name, byte[] picture)
    {
        if (Interlocked.Exchange(ref _hooked, 1) == 0)   // the viewer may still hold one: best effort
            AppDomain.CurrentDomain.ProcessExit += (_, _) => TryDelete(SessionFolder(TempRoot));
        string root = TempRoot, session = SessionFolder(root);
        if (!Directory.Exists(session)) CleanEnded(root);
        string safe = new string(Path.GetFileNameWithoutExtension(name).Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is '/' or '\\' ? '_' : c).ToArray()).Trim();
        if (safe.Length == 0 || safe is "." or "..") safe = "picture";
        string folder = CreateFolder(Path.Combine(session, Interlocked.Increment(ref _shown).ToString(CultureInfo.InvariantCulture)));
        string path = Path.Combine(folder, safe + ".jpg");
        AtomicFile.WriteAllBytes(path, Privacy.PhotoPrivacy.Strip(EntryPhotos.ToJpeg(picture).Jpeg ?? picture));   // No details out
        return path;
    }

    /// <summary>Removes this run's pictures (<see cref="Ogive.Core.Privacy.TempFiles.Clear"/> runs it before a profile is
    /// sealed); the next Show writes a new folder.</summary>
    internal static void ClearPictures() => TryDelete(SessionFolder(TempRoot));

    static string SessionFolder(string root) => Path.Combine(root, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));

    /// <summary>A folder only the user can open (on Linux and macOS).</summary>
    static string CreateFolder(string path) => Privacy.TempFiles.CreatePrivate(path);

    /// <summary>The folders of sessions whose process is gone.</summary>
    internal static void CleanEnded(string root)
    {
        if (!Directory.Exists(root)) return;
        foreach (var dir in Directory.GetDirectories(root))
            if (int.TryParse(Path.GetFileName(dir), NumberStyles.None, CultureInfo.InvariantCulture, out int pid) && pid != Environment.ProcessId && !Running(pid))
                TryDelete(dir);
    }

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
