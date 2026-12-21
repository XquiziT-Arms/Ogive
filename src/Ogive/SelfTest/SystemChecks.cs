using System.Globalization;
using System.Runtime.InteropServices;
using Grt.Core;

namespace Ogive.SelfTest;

/// <summary>The computer: Windows and .NET, the process, the display scaling, the languages. Read only.</summary>
static class SystemChecks
{
    public static void Run(Context c)
    {
        Report.Section("System");
        c.Add(Outcome.Pass, "operating system", $"{OsName()} ({RuntimeInformation.OSDescription.Trim()}), {RuntimeInformation.OSArchitecture}");
        if (OperatingSystem.IsWindows() && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
            c.Add(Outcome.Fail, "windows version", $"Windows 10 version 1809 or later is needed; this is {Environment.OSVersion.Version}");
        c.Add(Outcome.Pass, ".NET runtime", $"{RuntimeInformation.FrameworkDescription}, {RuntimeInformation.RuntimeIdentifier}"
            + (File.Exists(Path.Combine(AppContext.BaseDirectory, "hostfxr.dll")) || File.Exists(Path.Combine(AppContext.BaseDirectory, "libhostfxr.dylib")) ? ", carried in Ogive's folder" : ", installed"));
        string bits = $"{(Environment.Is64BitProcess ? 64 : 32)}-bit process ({RuntimeInformation.ProcessArchitecture})"
            + (RuntimeInformation.ProcessArchitecture != RuntimeInformation.OSArchitecture ? $" on a {RuntimeInformation.OSArchitecture} system (emulated)" : "");
        c.Add(Environment.Is64BitProcess ? Outcome.Pass : Outcome.Fail, "process", bits + $", started as {Path.GetFileName(Environment.ProcessPath)}");
        Executables(c);
        Dpi(c);
        Languages(c);
    }

    static string OsName()
    {
        var v = Environment.OSVersion.Version;
        if (OperatingSystem.IsWindows()) return $"Windows {(v.Build >= 22000 ? "11" : "10")} build {v.Build}";
        if (OperatingSystem.IsMacOS()) return $"macOS {v.Major}.{v.Minor}";
        return RuntimeInformation.OSDescription.Trim();
    }

    /// <summary>The zip's two executables: Ogive.exe a window program, OgiveSelfTest.exe the same program as a console
    /// one (so cmd.exe waits for it and gets its exit code).</summary>
    static void Executables(Context c)
    {
        if (!OperatingSystem.IsWindows()) { UnixExecutables(c, AppContext.BaseDirectory); return; }
        string dir = AppContext.BaseDirectory;
        string gui = Path.Combine(dir, "Ogive.exe"), console = Path.Combine(dir, SelfTest.ConsoleName + ".exe");
        if (!File.Exists(gui)) { c.Add(Outcome.Skip, "executables", $"no Ogive.exe in {dir}"); return; }
        int? a = Subsystem(gui), b = File.Exists(console) ? Subsystem(console) : null;
        if (b == null) { c.Add(Outcome.Skip, "executables", $"Ogive.exe is a {Kind(a)} program; {SelfTest.ConsoleName}.exe is not in this folder (the zip has it)"); return; }
        bool same = new FileInfo(gui).Length == new FileInfo(console).Length;
        c.Add(a == 2 && b == 3 && same ? Outcome.Pass : Outcome.Fail, "executables",
            $"Ogive.exe is a {Kind(a)} program, {SelfTest.ConsoleName}.exe a {Kind(b)} one{(same ? ", otherwise the same" : ", and they differ in size")}");
    }

    /// <summary>The Mac and Linux zips' two programs. Ogive (inside Ogive.app on a Mac) must keep its executable
    /// bit, and OgiveSelfTest beside it (beside Ogive.app on a Mac) is a small shell script that runs
    /// <c>Ogive --selftest</c>: a terminal waits for any program there, so no second program is needed.</summary>
    internal static void UnixExecutables(Context c, string baseDir)
    {
        string gui = Path.Combine(baseDir, "Ogive"), folder = Database.DataDir(baseDir), script = Path.Combine(folder, SelfTest.ConsoleName);
        if (!File.Exists(gui)) { c.Add(Outcome.Skip, "executables", $"no Ogive program in {baseDir}"); return; }
        if (!File.Exists(script)) { c.Add(Outcome.Skip, "executables", $"{SelfTest.ConsoleName} is not in {folder} (the zip has it)"); return; }
        bool runs = Runnable(gui), scriptRuns = Runnable(script), calls = ScriptCallsSelfTest(script);
        c.Add(runs && scriptRuns && calls ? Outcome.Pass : Outcome.Fail, "executables",
            $"Ogive {(runs ? "can" : "cannot")} be run; {SelfTest.ConsoleName} {(scriptRuns ? "can" : "cannot")} be run{(calls ? " and starts Ogive --selftest" : " and does not start Ogive --selftest")}");
    }

    /// <summary>Whether the file's owner may run it (the bit an unzip must keep).</summary>
    internal static bool Runnable(string path)
    {
        if (OperatingSystem.IsWindows()) return File.Exists(path);
        try { return (File.GetUnixFileMode(path) & UnixFileMode.UserExecute) != 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Whether the OgiveSelfTest script is the packaged one: a shell script that runs Ogive with --selftest.</summary>
    internal static bool ScriptCallsSelfTest(string script)
    {
        try
        {
            var info = new FileInfo(script);
            if (info.Length > 4096) return false;
            string text = File.ReadAllText(script);
            return text.StartsWith("#!/bin/sh", StringComparison.Ordinal) && text.Contains("--selftest", StringComparison.Ordinal);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    static string Kind(int? subsystem) => subsystem switch { 2 => "window", 3 => "console", null => "unreadable", _ => $"subsystem {subsystem}" };

    /// <summary>The Subsystem field of a Windows executable's PE header: 2 is a window program, 3 a console one.</summary>
    public static int? Subsystem(string exe)
    {
        try
        {
            using var f = File.OpenRead(exe);
            using var r = new BinaryReader(f);
            if (r.ReadUInt16() != 0x5A4D) return null;   // MZ
            f.Position = 0x3C;
            int pe = r.ReadInt32();
            f.Position = pe;
            if (r.ReadUInt32() != 0x00004550) return null;   // PE\0\0
            f.Position = pe + 24 + 68;
            return r.ReadUInt16();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or EndOfStreamException) { return null; }
    }

    static void Dpi(Context c)
    {
        if (!OperatingSystem.IsWindows()) { c.Add(Outcome.Skip, "display scaling", "Windows only"); return; }
        var dpi = Native.Dpi();
        string applied = "";
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop\WindowMetrics");
            if (key?.GetValue("AppliedDPI") is int set) applied = $"; the user's setting {set} dpi ({set * 100 / 96} %)";
        }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException) { }
        if (dpi is not { } d) { c.Add(Outcome.Skip, "display scaling", "Windows did not say" + applied); return; }
        string monitors = d.Monitors.Count == 0 ? "no display reported (normal over ssh: no desktop in this session)"
            : string.Join(", ", d.Monitors.Select(m => $"{m} dpi ({m * 100 / 96} %)"));
        c.Add(Outcome.Pass, "display scaling", $"system {d.System} dpi ({d.System * 100 / 96} %); {d.Count} display(s): {monitors}{applied}");
    }

    static void Languages(Context c)
    {
        var ui = CultureInfo.CurrentUICulture;
        string saved = "";
        try { saved = Prefs.Load().Language ?? ""; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        bool picked = saved.Length > 0 && Loc.Languages.Any(l => l.Code == saved);
        string lang = picked ? saved : Loc.Match(ui);
        string name = Loc.Languages.First(l => l.Code == lang).Name;
        c.Add(Outcome.Pass, "system language", $"display language {Show(ui)}, formats {Show(CultureInfo.CurrentCulture)}");
        c.Add(Outcome.Pass, "ogive's language", $"{lang} ({name}), {(picked ? "chosen in Ogive" : "the closest to the system's")}; numbers written as {1234.5.ToString("N1", CultureInfo.CurrentCulture)}");
    }

    static string Show(CultureInfo culture) => culture.Name.Length == 0 ? "invariant" : $"{culture.Name} ({culture.EnglishName})";
}

/// <summary>The database of Gordon's Reloading Tool and the folders Ogive reads and writes, found the way the app
/// finds them. The database is only opened (in memory, as the app does) and counted; the file is checked unchanged.
/// One small file is written and deleted in each folder Ogive writes to.</summary>
static class DataChecks
{
    public static void Run(Context c)
    {
        Report.Section("Database");
        var prefs = Prefs.Load();
        string baseDir = AppContext.BaseDirectory;
        var candidates = Database.Candidates(Program.DatabasePath, baseDir, null, prefs.ChosenDatabase).Distinct().ToList();
        var found = candidates.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        c.Add(Outcome.Pass, "database search", $"{candidates.Count} places looked at, {found.Count} with a database"
            + string.Concat(candidates.Select(p => $"\n{(found.Contains(p) ? "found  " : "absent ")} {p}")));
        if (found.Count == 0)
        {
            c.Add(Outcome.Skip, "database", "no GMP Database found: Ogive runs without one (its lists stay empty)");
        }
        else
        {
            var before = found.Select(Stamp).ToList();
            using var db = Database.Open(Program.DatabasePath, baseDir, prefs.ChosenDatabase);
            if (!db.Available) c.Add(Outcome.Fail, "database", db.Reason ?? "it did not open");
            else
            {
                var counts = UserEntries.Tables.Select(t => $"{t} {db.Search(t, "", 1_000_000).Count(i => !i.IsUser)} rows").ToList();
                c.Add(Outcome.Pass, "database", $"opened read only from {db.Source}\n{UserEntries.Tables.Length} tables: {string.Join(", ", counts)}");
            }
            var after = found.Select(Stamp).ToList();
            c.Add(before.SequenceEqual(after) ? Outcome.Pass : Outcome.Fail, "database unchanged",
                before.SequenceEqual(after) ? "size and time of the database files are as before" : "a database file changed while it was open");
        }

        Report.Section("Folders");
        var choice = UserFolders.Locate(Environment.GetEnvironmentVariable("OGIVE_USERDB"), prefs.ChosenDatabase, baseDir);
        string how = choice.Source switch
        {
            UserFolderSource.Explicit => "OGIVE_USERDB",
            UserFolderSource.Chosen => "chosen in Ogive",
            UserFolderSource.BesideOgive => "UserData beside Ogive",
            UserFolderSource.PortableGmp => "a portable GMP near Ogive",
            _ => "GMP's folder on this computer",
        };
        var user = new UserDb(choice.Folder);
        string entries = Directory.Exists(choice.Folder)
            ? string.Join(", ", UserEntries.Tables.Select(t => user.Error(t) is { } why ? $"{t} unreadable ({why})" : $"{t} {user.Entries(t).Count}"))
            : "the folder is not there yet (it is made when the first entry is kept)";
        bool readable = !Directory.Exists(choice.Folder) || UserEntries.Tables.All(t => user.Error(t) == null);
        c.Add(readable ? Outcome.Pass : Outcome.Fail, "user database", $"{choice.Folder} ({how}){(choice.SkippedChoice is { } s ? $"; the chosen {s} holds no database any more" : "")}\nyour entries: {entries}");
        c.Add(Outcome.Pass, "ogive's folders", $"program {Database.DataDir(baseDir)}\nLoads {App.LoadsFolder(baseDir)}{(Directory.Exists(App.LoadsFolder(baseDir)) ? "" : " (not there)")}\nsettings {AppPaths.DataFolder}{(Directory.Exists(AppPaths.DataFolder) ? "" : " (not there yet)")}");
        Write(c, "write: user database", choice.Folder);
        Write(c, "write: settings", AppPaths.DataFolder);
        Write(c, "write: loads", App.LoadsFolder(baseDir));
        // A portable copy writes its temporary files in its data folder
        Write(c, "write: temp", Core.Portable.PortableMode.Active ? Core.Portable.PortableMode.TempFolder : Path.GetTempPath());
    }

    static (string, long, DateTime) Stamp(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                var files = Directory.GetFiles(path, "*.xml");
                return (path, files.Sum(f => new FileInfo(f).Length), files.Length == 0 ? default : files.Max(File.GetLastWriteTimeUtc));
            }
            var info = new FileInfo(path);
            return (path, info.Length, info.LastWriteTimeUtc);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (path, -1, default); }
    }

    /// <summary>A small file written, read back and deleted in <paramref name="folder"/>. A folder that is not there
    /// yet is skipped (Ogive makes it when it needs it): the check never writes into the folder above, which may be
    /// the user's Documents or a shared folder.</summary>
    internal static void Write(Context c, string check, string folder)
    {
        string target = folder;
        if (!Directory.Exists(target)) { c.Add(Outcome.Skip, check, $"{folder} is not there yet (Ogive makes it when it needs it)"); return; }
        string file = Path.Combine(target, $".ogive-selftest-{Guid.NewGuid():N}.tmp");
        try
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes("Ogive self-test");
            File.WriteAllBytes(file, bytes);
            bool same = File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes);
            File.Delete(file);
            bool gone = !File.Exists(file);
            c.Add(same && gone ? Outcome.Pass : Outcome.Fail, check,
                $"{folder}: {(same ? "written and read back" : "read back wrong")}, {(gone ? "deleted" : "NOT deleted")}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(file); } catch (Exception) { }
            c.Add(Outcome.Fail, check, $"{target}: {SelfTest.Short(e)}");
        }
    }
}
