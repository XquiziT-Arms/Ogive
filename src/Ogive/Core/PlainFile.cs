using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Ogive.Core;

/// <summary>What a path names before it is opened as a load. A folder, a pipe or a device
/// is "not a load file"; opening a pipe would wait for a writer that never comes and freeze the window, and a folder
/// would come back as "not allowed".</summary>
public static class PlainFile
{
    /// <summary>True when <paramref name="path"/> names something that is there but is not a plain file (a folder, a
    /// named pipe, a socket, a device). False for a plain file and for a path that is not there or not allowed: opening
    /// it says why.</summary>
    public static bool IsSomethingElse(string path)
    {
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException) { return false; }
        if (Directory.Exists(full)) return true;
        if (OperatingSystem.IsWindows()) return IsWindowsDevice(full);
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()) return !Seekable(full);
        return false;
    }

    /// <summary>\\.\pipe\…, \\.\CON, and \\?\ paths that are neither a drive nor a share (\\?\GLOBALROOT\…).</summary>
    internal static bool IsWindowsDevice(string full)
    {
        if (full.StartsWith(@"\\.\", StringComparison.Ordinal) || full.StartsWith("//./", StringComparison.Ordinal)) return true;
        if (!full.StartsWith(@"\\?\", StringComparison.Ordinal) && !full.StartsWith("//?/", StringComparison.Ordinal)) return false;
        var rest = full.AsSpan(4);
        bool drive = rest.Length >= 2 && char.IsAsciiLetter(rest[0]) && rest[1] == ':';
        bool share = rest.StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase);
        return !drive && !share;
    }

    /// <summary>Opens the file without waiting (a pipe with no writer would block a plain open) and asks whether it can
    /// be read from anywhere in it, as a file on a disk can and a pipe, socket or terminal cannot.</summary>
    static bool Seekable(string full)
    {
        int nonBlock = OperatingSystem.IsMacOS() ? 0x4 : 0x800;   // O_NONBLOCK; O_RDONLY is 0
        int fd = Native.open(full, nonBlock);
        if (fd < 0) return true;   // not there, not allowed, or a device that will not open: the real open says why
        using var handle = new SafeFileHandle(fd, ownsHandle: true);
        try
        {
            using var stream = new FileStream(handle, FileAccess.Read, 1);
            return stream.CanSeek;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException) { return false; }
    }

    static class Native
    {
        [DllImport("libc", SetLastError = true)]
        public static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    }
}
