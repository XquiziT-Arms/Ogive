using System.Runtime.InteropServices;
using Ogive.Core;

namespace Ogive.Platform;

/// <summary>Where macOS runs this copy of Ogive from. A downloaded Ogive.app that was not moved
/// with Finder is run by App Translocation from a hidden, read-only copy
/// (<c>/private/var/folders/…/AppTranslocation/&lt;id&gt;/d/Ogive.app</c>): the Loads folder, the READ ME and a portable
/// marker beside the real Ogive.app are not there, and nothing can be saved beside it. A copy opened straight from a
/// read-only volume (a disk image, a locked share) has the same trouble. Either way the person is told to move
/// Ogive.app and open it again (<see cref="Features.Shell.ShellViewModel.TellHiddenCopy"/>).</summary>
public static class MacPlace
{
    /// <summary>True when Ogive runs from a translocated copy, or (on a Mac) the folder that holds Ogive.app is on a
    /// read-only volume. <paramref name="readOnly"/> stands in for the volume check in tests.</summary>
    public static bool Hidden(string baseDir, Func<string, bool>? readOnly = null)
    {
        if (Translocated(baseDir)) return true;
        if (readOnly == null && !OperatingSystem.IsMacOS()) return false;
        return (readOnly ?? ReadOnlyVolume)(Database.DataDir(baseDir));
    }

    /// <summary>Whether a path is inside App Translocation's hidden copy.</summary>
    internal static bool Translocated(string path) =>
        path.Replace('\\', '/').Contains("/AppTranslocation/", StringComparison.OrdinalIgnoreCase);

    const int WriteOk = 2, ReadOnlyFileSystem = 30;   // W_OK and EROFS, the same on macOS and Linux

    [DllImport("libc", EntryPoint = "access", SetLastError = true)]
    static extern int Access([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int mode);

    /// <summary>Whether <paramref name="folder"/> is on a volume mounted read-only (not merely a folder the user may not
    /// write: that is said where a save fails).</summary>
    static bool ReadOnlyVolume(string folder)
    {
        try { return Access(folder, WriteOk) != 0 && Marshal.GetLastPInvokeError() == ReadOnlyFileSystem; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }
}
