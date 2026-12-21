using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Platform;
using Ogive.Core;

namespace Ogive.SelfTest;

/// <summary>What the Windows package carries beside the program: its icon, its version resource, the folder
/// a crash report would go to, and a crash report written and read back in a scratch folder. Read only (one probe file
/// written and deleted in the settings folder).</summary>
static class PackageChecks
{
    public static void Run(Context c)
    {
        Report.Section("Package");
        VersionResource(c);
        CrashFolder(c);
        CrashReport(c);
    }

    /// <summary>The icon checks, after the screens' checks have set Avalonia up (its resources are read through it).</summary>
    public static void RunIcon(Context c)
    {
        Report.Section("Package icon");
        Icon(c);
    }

    // ── the icon ─────────────────────────────────────────────────────────────────────────────────────────────

    static void Icon(Context c)
    {
        try
        {
            using var s = AssetLoader.Open(new Uri("avares://Ogive/Assets/Ogive.ico"));
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            var d = ms.ToArray();
            int n = d.Length >= 6 && d[2] == 1 && d[3] == 0 ? BitConverter.ToUInt16(d, 4) : 0;
            var sizes = new List<int>();
            for (int i = 0; i < n && 6 + 16 * i + 16 <= d.Length; i++) sizes.Add(d[6 + 16 * i] == 0 ? 256 : d[6 + 16 * i]);
            bool small = sizes.Contains(16), big = sizes.Contains(256);
            c.Add(small && big ? Outcome.Pass : Outcome.Fail, "window icon",
                $"Ogive.ico in the program has {n} sizes ({string.Join(", ", sizes)}){(small && big ? "" : "; 16 and 256 are needed")}");
        }
        catch (Exception e) when (e is IOException or FileNotFoundException or ArgumentException)
        {
            c.Add(Outcome.Fail, "window icon", "Ogive.ico is missing from the program: " + e.Message);
        }

        string exe = Path.Combine(AppContext.BaseDirectory, "Ogive.exe");
        if (!OperatingSystem.IsWindows() || !File.Exists(exe)) { c.Add(Outcome.Skip, "exe icon", "Windows only, and needs Ogive.exe in the folder"); return; }
        int icons = ExeIcons(exe);
        c.Add(icons > 0 ? Outcome.Pass : Outcome.Fail, "exe icon", icons > 0 ? "Ogive.exe carries its own icon" : "Ogive.exe has no icon of its own (Explorer and the taskbar would show the plain one)");
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern uint ExtractIconEx(string file, int index, nint[]? large, nint[]? small, uint count);

    static int ExeIcons(string exe)
    {
        try { return (int)ExtractIconEx(exe, -1, null, null, 0); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return 0; }
    }

    // ── the version resource ─────────────────────────────────────────────────────────────────────────────────

    static void VersionResource(Context c)
    {
        string version = SelfTest.Version();
        string exe = Path.Combine(AppContext.BaseDirectory, "Ogive.exe");
        FileVersionInfo info;
        string where;
        if (OperatingSystem.IsWindows() && File.Exists(exe)) { info = FileVersionInfo.GetVersionInfo(exe); where = "Ogive.exe"; }
        else { info = FileVersionInfo.GetVersionInfo(typeof(PackageChecks).Assembly.Location); where = "the program file (not Ogive.exe: Windows only)"; }
        var problems = new List<string>();
        if (info.ProductName != "Ogive") problems.Add($"ProductName is \"{info.ProductName}\", not \"Ogive\"");
        if (info.FileVersion is not { } fv || !fv.StartsWith(version, StringComparison.Ordinal)) problems.Add($"FileVersion is \"{info.FileVersion}\", not {version}");
        if (info.ProductVersion is not { } pv || !pv.StartsWith(version, StringComparison.Ordinal)) problems.Add($"ProductVersion is \"{info.ProductVersion}\", not {version}");
        if (string.IsNullOrWhiteSpace(info.FileDescription)) problems.Add("FileDescription is empty");
        if (!string.IsNullOrWhiteSpace(info.CompanyName)) problems.Add($"CompanyName is \"{info.CompanyName}\" (no company or person names)");
        if (!string.IsNullOrWhiteSpace(info.LegalCopyright)) problems.Add($"LegalCopyright is \"{info.LegalCopyright}\" (no company or person names)");
        c.Add(problems.Count == 0 ? Outcome.Pass : Outcome.Fail, "version resource",
            problems.Count == 0 ? $"{where}: Ogive {info.FileVersion}, \"{info.FileDescription}\"" : $"{where}: {string.Join("; ", problems)}");
    }

    // ── the crash log ────────────────────────────────────────────────────────────────────────────────────────

    static void CrashFolder(Context c)
    {
        string folder = AppPaths.DataFolder;
        try
        {
            string probe = folder;
            while (!Directory.Exists(probe) && Path.GetDirectoryName(probe) is { Length: > 0 } up) probe = up;
            string file = Path.Combine(probe, ".ogive-probe-" + Environment.ProcessId);
            File.WriteAllText(file, "x");
            File.Delete(file);
            int n = CrashLog.Reports(folder).Count;
            c.Add(Outcome.Pass, "crash log folder", $"{folder} can be written{(Directory.Exists(folder) ? "" : " (made at the first save)")}; "
                + (n == 0 ? "no crash reports there" : $"{n} crash report{(n == 1 ? "" : "s")} there, the newest {Path.GetFileName(CrashLog.Reports(folder)[0])}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            c.Add(Outcome.Fail, "crash log folder", $"{folder} cannot be written ({e.GetType().Name}); a crash report would be lost");
        }
    }

    /// <summary>A report written to the scratch folder: it names the version and the screen, holds nothing of the user's
    /// name or folders, and no more than the newest ten are kept.</summary>
    static void CrashReport(Context c)
    {
        string folder = Path.Combine(c.Scratch, "crash");
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        CrashLog.Screen = "Self-test";
        var start = new DateTime(2026, 1, 1, 10, 0, 0);
        string? last = null;
        for (int i = 0; i < CrashLog.Keep + 2; i++)
        {
            Exception e;
            try { throw new InvalidOperationException($"opening {Path.Combine(home, "Loads", "x.grtload")} for {Environment.UserName}"); }
            catch (InvalidOperationException x) { e = x; }
            last = CrashLog.Write(e, folder, start.AddMinutes(i));
        }
        var kept = CrashLog.Reports(folder);
        string text = last != null && File.Exists(last) ? File.ReadAllText(last) : "";
        var problems = new List<string>();
        if (last == null) problems.Add("no report was written");
        if (kept.Count != CrashLog.Keep) problems.Add($"{kept.Count} reports kept, not {CrashLog.Keep}");
        if (!text.Contains("Ogive: " + SelfTest.Version(), StringComparison.Ordinal)) problems.Add("the version is missing");
        if (!text.Contains("Last screen: Self-test", StringComparison.Ordinal)) problems.Add("the last screen is missing");
        if (home.Length > 3 && text.Contains(home, StringComparison.OrdinalIgnoreCase)) problems.Add("the user's folder is in the report");
        if (Environment.UserName.Length > 3 && text.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase)) problems.Add("the user name is in the report");
        c.Add(problems.Count == 0 ? Outcome.Pass : Outcome.Fail, "crash report",
            problems.Count == 0 ? $"written, cleaned of the user's name and folders, newest {CrashLog.Keep} kept" : string.Join("; ", problems));
        CrashLog.Screen = "start";
    }
}
