using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Ogive.Core;

/// <summary>The system's own "reduce motion" setting, read once at start. Ogive follows it until the user sets
/// their own choice (About, or the palette). Asking can start a small system tool (macOS, Linux) that may take up
/// to 0.8 s, so the shell asks off the UI thread with <see cref="ReadAsync"/>.</summary>
public static class OsMotion
{
    static readonly Lazy<bool> _reduced = new(Read, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>True when the system asks for less motion; false when it does not or cannot be asked. Blocks while
    /// the system is asked.</summary>
    public static bool Reduced => _reduced.Value;

    /// <summary>The answer once the system has been asked, else null (never blocks).</summary>
    public static bool? Known => _reduced.IsValueCreated ? _reduced.Value : null;

    /// <summary>Asks the system on a pool thread (at once when it already answered).</summary>
    public static Task<bool> ReadAsync() => Known is { } known ? Task.FromResult(known) : Task.Run(() => _reduced.Value);

    static bool Read()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                // SPI_GETCLIENTAREAANIMATION: "Animate controls and elements inside windows"
                return SystemParametersInfoW(0x1042, 0, out int on, 0) && on == 0;
            }
            if (OperatingSystem.IsMacOS())
                return Ask("/usr/bin/defaults", "read com.apple.universalaccess reduceMotion") == "1";
            if (OperatingSystem.IsLinux())
                // GNOME and the desktops that share its settings (Cinnamon, Budgie, Pantheon): animations off
                return Ask("gsettings", "get org.gnome.desktop.interface enable-animations") == "false";
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or EntryPointNotFoundException or DllNotFoundException) { }
        return false;
    }

    /// <summary>What a small system tool prints, trimmed; null when it is missing or takes too long.</summary>
    static string? Ask(string tool, string args)
    {
        using var p = Process.Start(new ProcessStartInfo(tool, args)
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true });
        if (p == null) return null;
        if (!p.WaitForExit(800)) { try { p.Kill(); } catch (InvalidOperationException) { } return null; }
        return p.StandardOutput.ReadToEnd().Trim();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SystemParametersInfoW(uint action, uint param, out int value, uint winIni);
}
