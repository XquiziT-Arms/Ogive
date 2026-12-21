namespace Ogive.Platform;

/// <summary>What the program is called where a person sees it: Ogive.exe on Windows, Ogive.app on a Mac, Ogive on
/// Linux. The language files name Ogive.exe (the Windows build came first); a text shown on a Mac or Linux names that
/// system's program instead (About's licence line; packaging/readme.py does the same for each READ ME).</summary>
public static class ProgramName
{
    public static string For(string os) => os switch { "mac" => "Ogive.app", "linux" => "Ogive", _ => "Ogive.exe" };

    public static string Here => For(OperatingSystem.IsMacOS() ? "mac" : OperatingSystem.IsWindows() ? "windows" : "linux");

    /// <summary><paramref name="text"/> with Ogive.exe named as on <paramref name="os"/> (this system when null).</summary>
    public static string In(string text, string? os = null) =>
        text.Replace("Ogive.exe", os == null ? Here : For(os), StringComparison.Ordinal);
}
