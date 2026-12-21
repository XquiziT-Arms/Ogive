using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Ogive.Core;

namespace Ogive.SelfTest;

/// <summary>What one check found.</summary>
public enum Outcome { Pass, Fail, Skip }

/// <summary>The self-test: checks this computer for Ogive without a window, a dialog or anything that waits for a
/// person, and writes what it found to a report file. <c>Ogive.exe --selftest report.txt</c>, or the console copy
/// <c>OgiveSelfTest.exe report.txt</c> (cmd.exe and ssh wait for that one and get its exit code). Exit code 0 when
/// nothing failed, 1 otherwise; a watchdog ends it with 1 if it takes too long. The report holds paths, counts,
/// versions and pass/fail only: never a value from the database, a secret or the contents of a file.</summary>
public static class SelfTest
{
    /// <summary>The console copy of Ogive.exe the zip carries (packaging/console_exe.py).</summary>
    public const string ConsoleName = "OgiveSelfTest";

    /// <summary>Whether the command line (or the name of the executable) asks for the self-test.</summary>
    public static bool Wanted(string[] args) =>
        args.Contains("--selftest", StringComparer.OrdinalIgnoreCase)
        || string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), ConsoleName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Where the report goes when no path is given: the desktop, else the temp folder; never the current
    /// folder (in an elevated cmd.exe that is System32).</summary>
    internal static string DefaultReport()
    {
        // A portable copy keeps its report beside it, in its data folder
        if (Core.Portable.PortableMode.Active) return Path.Combine(Core.Portable.PortableMode.DataRoot, "Ogive-selftest-report.txt");
        string desktop = "";
        try { desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); }
        catch (PlatformNotSupportedException) { }
        string folder = desktop.Length > 0 && Directory.Exists(desktop) ? desktop : Path.GetTempPath();
        return Path.Combine(folder, "Ogive-selftest-report.txt");
    }

    /// <summary>The default timeout: five minutes and 20 s for each language checked (all 27: 14 minutes), so a slow
    /// PC (a hard disk, a virus scanner reading the new zip) is not called failed part-way through the languages.</summary>
    internal static int DefaultTimeout(int languages) => 300 + 20 * Math.Max(1, languages);

    public static int Run(string[] args)
    {
        var clock = Stopwatch.StartNew();
        Native.QuietErrors();   // no "program has stopped working" box, no "insert a disk" box
        var options = Options.Parse(args);
        if (options.Error is { } wrong)
        {
            Console.Error.WriteLine($"Ogive self-test: {wrong}");
            return 2;
        }
        string reportPath;
        try { reportPath = Path.GetFullPath(options.Report ?? DefaultReport()); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            Console.Error.WriteLine($"Ogive self-test: {options.Report} is not a path: {e.Message}");
            return 2;
        }
        if (Report.Problem(reportPath) is { } refused)
        {
            Console.Error.WriteLine($"Ogive self-test: {refused}");
            return 2;
        }
        bool pictures = options.Pictures;
        string? only = options.Languages;

        Report report;
        try { report = Report.Create(reportPath, Console.Out); }
        catch (ReportRefusedException e)
        {
            Console.Error.WriteLine($"Ogive self-test: {e.Message}");
            return 2;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Console.Error.WriteLine($"Ogive self-test: cannot write the report {reportPath}: {e.Message}");
            return 1;
        }

        Context.SweepOld(Core.Portable.PortableMode.Active ? Core.Portable.PortableMode.TempFolder : Path.GetTempPath());   // scratch folders a timeout or a crash left behind
        var context = new Context(report, Path.Combine(Path.GetDirectoryName(reportPath)!, Path.GetFileNameWithoutExtension(reportPath) + "-pictures"), pictures, only);
        int timeout = options.Timeout ?? DefaultTimeout(context.Languages?.Length ?? Loc.Languages.Count);

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Killer(Grace);   // whatever holds the report, the process ends
            report.TryAbort("crash", Short(e.ExceptionObject as Exception), clock.Elapsed, "stopped by an error", TimeSpan.FromSeconds(2));
            context.TryDelete();
            Environment.Exit(1);
        };
        TaskScheduler.UnobservedTaskException += (_, e) => e.SetObserved();   // a stray background task is not a crash
        Watchdog(report, clock, timeout, context.TryDelete, Environment.Exit, () => Process.GetCurrentProcess().Kill(), Grace);

        report.Line($"Ogive {Version()} self-test, GMP engine {GmpVersion()}");
        foreach (var line in HeaderLines(DateTime.Now, timeout, AppContext.BaseDirectory, reportPath)) report.Line(line);
        report.Line("");
        try
        {
            SystemChecks.Run(context);   // the real computer, read only
            PackageChecks.Run(context);  // the icon, the version resource, the crash log
            DataChecks.Run(context);     // the real database and folders, read only (one temp file written and deleted)
            context.Isolate();           // from here on Ogive's preferences and user database are a scratch folder
            EngineCheck.Run(context);
            SpeedCheck.Run(context);    // One run, a ladder on one thread and on all, and from memory
            ScreenChecks.Run(context);   // fonts, languages, pictures, card and CSV writers (headless Avalonia)
            PackageChecks.RunIcon(context);   // Ogive.ico, read through Avalonia's resources
            Report.Section("Needs a person");
            report.Add(Outcome.Skip, "clipboard", "copying needs a person at the desktop");
            report.Add(Outcome.Skip, "file dialogs", "Open, Save and Choose database open system dialogs");
            report.Add(Outcome.Skip, "printing", "printing opens the system's print dialog");
        }
        catch (Exception e)
        {
            report.Add(Outcome.Fail, "self-test", Short(e));
        }
        finally
        {
            context.Dispose();
        }
        report.Finish(clock.Elapsed, null);
        return report.Failed == 0 ? 0 : 1;
    }

    /// <summary>How long the timeout and the crash path wait for an orderly end before the process is killed.</summary>
    static readonly TimeSpan Grace = TimeSpan.FromSeconds(10);

    static void Killer(TimeSpan grace) =>
        new Thread(() => { Thread.Sleep(grace); Process.GetCurrentProcess().Kill(); }) { IsBackground = true, Name = "self-test killer" }.Start();

    /// <summary>Ends the run if it hangs: the report so far, a failed "timeout" line, exit code 1. The killer starts
    /// first, before the report is touched: a thread stuck in a write that holds the report (a console paused by a
    /// selection, an ssh client that stopped reading, a stalled share) cannot keep the process alive. The
    /// actions are passed in so a test can watch them in place of ending its own process.</summary>
    internal static Thread Watchdog(Report report, Stopwatch clock, int seconds, Action cleanup, Action<int> exit, Action kill, TimeSpan grace)
    {
        var dog = new Thread(() =>
        {
            Thread.Sleep(TimeSpan.FromSeconds(seconds));
            new Thread(() => { Thread.Sleep(grace); kill(); }) { IsBackground = true, Name = "self-test killer" }.Start();
            report.TryAbort("timeout", $"the self-test did not end within {seconds} s (last check: {report.Current})", clock.Elapsed, "stopped by the timeout", TimeSpan.FromSeconds(2));
            try { cleanup(); } catch (Exception) { }
            exit(1);
        }) { IsBackground = true, Name = "self-test watchdog" };
        dog.Start();
        return dog;
    }

    internal static string Short(Exception? e) => e == null ? "unknown error" : $"{e.GetType().Name}: {e.Message.Split('\n')[0].Trim()}";

    /// <summary>The start, folder and report lines of the report's head, through the crash log's
    /// redaction (<see cref="CrashLog.Clean"/>): a report the user sends someone names neither the computer nor the
    /// user's folders </summary>
    internal static IEnumerable<string> HeaderLines(DateTime now, int timeout, string folder, string reportPath) =>
    [
        CrashLog.Clean($"Started {now:yyyy-MM-dd HH:mm:ss} on {Environment.MachineName}; timeout {timeout} s"),
        "Ogive folder: " + CrashLog.Clean(folder),
        "Report: " + CrashLog.Clean(reportPath),
    ];

    internal static string Version() => typeof(SelfTest).Assembly.GetName().Version?.ToString(3) ?? "?";

    static string GmpVersion() => typeof(SelfTest).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "GmpVersion")?.Value is { Length: > 0 } v ? v : "?";
}

/// <summary>The self-test's command line: <c>[report.txt] [--timeout 600] [--lang de,fi] [--no-pictures]</c>; an
/// option's value is given after a space or after "=", and is never taken for the report path. --db and its
/// path are Program's.</summary>
internal sealed record Options(string? Report, int? Timeout, string? Languages, bool Pictures, string? Error)
{
    public static Options Parse(string[] args)
    {
        string? report = null, languages = null, error = null;
        int? timeout = null;
        bool pictures = true;
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            bool Option(string name, out string? value)
            {
                value = null;
                if (string.Equals(a, name, StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 < args.Length) value = args[++i];
                    else error ??= $"{name} needs a value";
                    return true;
                }
                if (!a.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase)) return false;
                value = a[(name.Length + 1)..];
                return true;
            }
            if (Option("--timeout", out var t))
            {
                if (t == null) continue;
                if (int.TryParse(t, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int seconds) && seconds > 0) timeout = seconds;
                else error ??= $"--timeout needs a number of seconds, not \"{t}\"";
            }
            else if (Option("--lang", out var l))
            {
                if (l == null) continue;
                if (l.Trim().Length == 0) error ??= "--lang needs language codes, such as de,fi";
                else languages = l;
            }
            else if (Option("--db", out _)) { }
            else if (string.Equals(a, "--no-pictures", StringComparison.OrdinalIgnoreCase)) pictures = false;
            else if (a.StartsWith('-')) { }   // --selftest and anything else meant for Ogive itself
            else if (report == null) report = a;
            else error ??= $"one report path only: \"{report}\" and \"{a}\"";
        }
        return new(report, timeout, languages, pictures, error);
    }
}

/// <summary>A report path the self-test will not write: a file that is there and is not one of its own reports.</summary>
public sealed class ReportRefusedException(string message) : IOException(message);

/// <summary>The report file: one line per check, written and flushed as each check ends, so a run that is cut off
/// still leaves what it found. UTF-8 with a BOM and CRLF, so Notepad shows it as it is. It never overwrites a file
/// that is not a report of its own: the path must end in .txt and either not be there yet or start with
/// the line a self-test writes first. The console gets each line from a thread of its own, so a console that does
/// not take output (a selection in the window, an ssh client that stopped reading) never holds the report.</summary>
public sealed class Report
{
    readonly StreamWriter _file;
    readonly object _gate = new();
    readonly BlockingCollection<string> _console = new();
    readonly Thread _printer;
    bool _done;
    static Report? _current;

    public int Passed { get; private set; }
    public int Failed { get; private set; }
    public int Skipped { get; private set; }
    public string Current { get; private set; } = "start";
    /// <summary>How long Finish waits for the console to take the last lines.</summary>
    public TimeSpan Drain { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>The first line of every report: <c>Ogive 0.11.1 self-test, ...</c>.</summary>
    static readonly System.Text.RegularExpressions.Regex FirstLine = new(@"^Ogive \S+ self-test\b");

    /// <summary>Why the report may not go to <paramref name="path"/>; null when it may.</summary>
    public static string? Problem(string path)
    {
        if (Directory.Exists(path)) return $"{path} is a folder; give a report file such as report.txt";
        if (!string.Equals(Path.GetExtension(path), ".txt", StringComparison.OrdinalIgnoreCase))
            return $"the report must be a .txt file, not {Path.GetFileName(path)}; nothing was written";
        if (!File.Exists(path)) return null;
        try { return IsReport(File.ReadAllBytes(path).AsSpan(0, (int)Math.Min(new FileInfo(path).Length, 512))) ? null : NotOurs(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"cannot read {path}: {e.Message}"; }
    }

    static string NotOurs(string path) => $"{path} is there and is not an Ogive self-test report; it was left as it is";

    static bool IsReport(ReadOnlySpan<byte> head)
    {
        string text = new UTF8Encoding(false).GetString(head).TrimStart('﻿');
        return FirstLine.IsMatch(text);
    }

    /// <summary>A new report at <paramref name="path"/>, or an earlier report of the self-test there written over;
    /// anything else there is refused (checked again on the open file, so nothing slips in between).</summary>
    public static Report Create(string path, TextWriter console)
    {
        if (Problem(path) is { } refused) throw new ReportRefusedException(refused);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        FileStream stream;
        try { stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read); }
        catch (IOException) when (File.Exists(path))
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            var head = new byte[512];
            int n = stream.Read(head, 0, head.Length);
            if (!IsReport(head.AsSpan(0, n))) { stream.Dispose(); throw new ReportRefusedException(NotOurs(path)); }
            stream.SetLength(0);
        }
        return new Report(stream, console);
    }

    public Report(Stream file, TextWriter console)
    {
        _file = new StreamWriter(file, new UTF8Encoding(true)) { NewLine = "\r\n", AutoFlush = true };
        _printer = new Thread(() =>
        {
            foreach (var line in _console.GetConsumingEnumerable())
                try { console.WriteLine(line); }
                catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        }) { IsBackground = true, Name = "self-test console" };
        _printer.Start();
        _current = this;
    }

    /// <summary>A heading for the checks that follow.</summary>
    public static void Section(string title)
    {
        if (_current is not { } r) return;
        r.Line("");
        r.Line("== " + title);
        r.Current = title;
        r.Time(title);
    }

    // How long each section took, printed with the summary, so a slow run shows where the time went
    readonly Stopwatch _sectionClock = Stopwatch.StartNew();
    readonly List<(string Section, TimeSpan Took)> _times = [];
    string? _section;

    void Time(string? next)
    {
        lock (_gate)
        {
            if (_section != null) _times.Add((_section, _sectionClock.Elapsed));
            _section = next;
            _sectionClock.Restart();
        }
    }

    /// <summary>The line of section times, e.g. "Time: System 1 s, Database 2 s, …; processor 95 s".</summary>
    internal string Times()
    {
        var parts = _times.Select(t => $"{t.Section} {t.Took.TotalSeconds:0} s");
        double cpu;
        try { cpu = Process.GetCurrentProcess().TotalProcessorTime.TotalSeconds; }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception) { cpu = double.NaN; }
        return $"Time: {string.Join(", ", parts)}; processor {(double.IsNaN(cpu) ? "?" : cpu.ToString("0", System.Globalization.CultureInfo.InvariantCulture))} s";
    }

    public void Line(string text)
    {
        lock (_gate)
        {
            if (_done) return;
            _file.WriteLine(text);
            _console.Add(text);
        }
    }

    public void Add(Outcome outcome, string check, string detail)
    {
        lock (_gate)
        {
            if (_done) return;
            if (outcome == Outcome.Pass) Passed++; else if (outcome == Outcome.Fail) Failed++; else Skipped++;
            string tag = outcome switch { Outcome.Pass => "PASS", Outcome.Fail => "FAIL", _ => "SKIP" };
            var lines = detail.Replace("\r", "").Split('\n');
            Line($"{tag}  {check}: {lines[0]}");
            foreach (var more in lines.Skip(1)) Line("        " + more);
            Current = check;
        }
    }

    public void Finish(TimeSpan took, string? why)
    {
        lock (_gate) FinishLocked(took, why);
        _printer.Join(Drain);   // the last lines to the console, if it takes them
    }

    void FinishLocked(TimeSpan took, string? why)
    {
        if (_done) return;
        Time(null);
        Line("");
        Line(Times());
        Line($"{Passed} passed, {Failed} failed, {Skipped} skipped in {took.TotalSeconds:0} s{(why != null ? " (" + why + ")" : "")}");
        Line(Failed == 0 ? "RESULT: PASS" : "RESULT: FAIL");
        _done = true;
        _console.CompleteAdding();
        try { _file.Flush(); _file.Dispose(); }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
    }

    /// <summary>The timeout's or a crash's end: a failed line and the summary, if the report is free within
    /// <paramref name="wait"/>; if a thread is stuck writing it, nothing (the caller ends the process anyway).</summary>
    public bool TryAbort(string check, string detail, TimeSpan took, string why, TimeSpan wait)
    {
        if (!Monitor.TryEnter(_gate, wait)) return false;
        try
        {
            Add(Outcome.Fail, check, detail);
            FinishLocked(took, why);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        finally { Monitor.Exit(_gate); }
        _printer.Join(TimeSpan.FromSeconds(1));
        return true;
    }
}

/// <summary>What the checks share: the report, where the pictures go, the scratch folder and the example loads.</summary>
public sealed class Context : IDisposable
{
    /// <summary>The file that marks a scratch folder as the self-test's, with the process id that made it.</summary>
    public const string Marker = ".ogive-selftest";
    public const string Prefix = "Ogive-selftest-";

    public Context(Report report, string pictures, bool drawPictures, string? onlyLanguages)
    {
        Report = report;
        Pictures = pictures;
        DrawPictures = drawPictures;
        Languages = onlyLanguages?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // A portable copy's scratch folder is in its own temp folder, on the stick
        Scratch = Core.Portable.PortableMode.Active
            ? Directory.CreateDirectory(Path.Combine(Core.Portable.PortableMode.TempFolder, Prefix + Guid.NewGuid().ToString("N")[..8])).FullName
            : Directory.CreateTempSubdirectory(Prefix).FullName;
        File.WriteAllText(Path.Combine(Scratch, Marker), Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public Report Report { get; }
    public string Pictures { get; }
    public bool DrawPictures { get; }
    /// <summary>--lang=de,fi: only these languages (for a quick run); null is all of them.</summary>
    public string[]? Languages { get; }

    /// <summary>A folder of the self-test's own, removed at the end.</summary>
    public string Scratch { get; }

    /// <summary>The example loads, written into the scratch folder from Ogive's own resources.</summary>
    public IReadOnlyList<string> Examples => _examples ??= Examples_.Stage(Path.Combine(Scratch, "Loads"));
    IReadOnlyList<string>? _examples;

    /// <summary>Runs as a release does, with no example load (for tests).</summary>
    internal void WithoutExamples() => _examples = [];

    public void Add(Outcome o, string check, string detail) => Report.Add(o, check, detail);

    /// <summary>From here on Ogive's preferences and the user database are folders in the scratch folder: nothing
    /// the rest of the self-test does (open a load, keep an entry, change the language) reaches the user's own.</summary>
    public void Isolate()
    {
        string data = Path.Combine(Scratch, "data"), user = Path.Combine(Scratch, "userdb");
        Directory.CreateDirectory(data);
        Environment.SetEnvironmentVariable("OGIVE_DATA", data);
        Environment.SetEnvironmentVariable("OGIVE_USERDB", user);
        UserEntries.Use(new UserFolderChoice(user, UserFolderSource.Explicit));
    }

    /// <summary>One try at removing the scratch folder, for the timeout and the crash path (what is left is swept at
    /// the next start).</summary>
    public void TryDelete()
    {
        try { Directory.Delete(Scratch, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Removes the scratch folders earlier runs left in <paramref name="temp"/> after a timeout or a crash:
    /// only folders marked as the self-test's, whose process has ended or that are older than a day. A folder of that
    /// name without the mark (a user's, or a report's pictures) is never touched.</summary>
    public static int SweepOld(string temp, Func<int, bool>? alive = null)
    {
        alive ??= Alive;
        int removed = 0;
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(temp, Prefix + "*"))
                try
                {
                    string marker = Path.Combine(dir, Marker);
                    if (!File.Exists(marker)) continue;
                    bool old = DateTime.UtcNow - File.GetLastWriteTimeUtc(marker) > TimeSpan.FromDays(1);
                    bool ended = !int.TryParse(File.ReadAllText(marker).Trim(), out int pid) || !alive(pid);
                    if (!old && !ended) continue;
                    Directory.Delete(dir, true);
                    removed++;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return removed;
    }

    static bool Alive(int pid)
    {
        if (pid == Environment.ProcessId) return true;
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }

    public void Dispose()
    {
        for (int i = 0; i < 5; i++)
        {
            try { if (Directory.Exists(Scratch)) Directory.Delete(Scratch, true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(200); }
        }
    }
}

/// <summary>The example loads a development build carries for the self-test (GMP's validation files: three cartridges,
/// bullets and powders, one with chronograph series). Only these are run and drawn: never a load or entry of the user's.
/// A release carries none (OgiveSelfTestExamples=false, SelfTest/Examples.targets), so their names
/// are read from the build's own resources, never written here, and the checks that need them report a Skip.</summary>
public static class Examples_
{
    const string Prefix = "Ogive.SelfTest.Example ", Ending = ".grtload";
    static readonly System.Text.RegularExpressions.Regex Logical = new(@"^Ogive\.SelfTest\.Example (\d+) - (.+)\.grtload$");

    /// <summary>The examples' names in the order they are run (the number in each resource's name); empty in a build
    /// that carries none.</summary>
    public static IReadOnlyList<string> Names { get; } = Read(typeof(Examples_).Assembly.GetManifestResourceNames());

    internal static IReadOnlyList<string> Read(IEnumerable<string> resources) =>
        [.. resources.Select(r => Logical.Match(r)).Where(m => m.Success)
            .OrderBy(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).Select(m => m.Groups[2].Value)];

    /// <summary>The skip line's words when the build carries no example load.</summary>
    public const string Missing = "no example load in this build (a release carries none)";

    /// <summary>Writes the examples into <paramref name="folder"/> and gives their paths (each named after its
    /// example); none when the build carries none.</summary>
    public static IReadOnlyList<string> Stage(string folder)
    {
        var paths = new List<string>();
        if (Names.Count == 0) return paths;
        Directory.CreateDirectory(folder);
        var resources = typeof(Examples_).Assembly.GetManifestResourceNames();
        foreach (var name in Names)
        {
            string logical = resources.First(r => r.StartsWith(Prefix, StringComparison.Ordinal) && r.EndsWith(" - " + name + Ending, StringComparison.Ordinal));
            using var stream = typeof(Examples_).Assembly.GetManifestResourceStream(logical)!;
            string path = Path.Combine(folder, name + Ending);
            using (var file = File.Create(path)) stream.CopyTo(file);
            paths.Add(path);
        }
        return paths;
    }
}

/// <summary>The few Windows calls the self-test needs; each does nothing elsewhere.</summary>
static class Native
{
    const uint SemFailCriticalErrors = 0x0001, SemNoGpFaultErrorBox = 0x0002, SemNoOpenFileErrorBox = 0x8000;

    [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(nint context);
    [DllImport("user32.dll")] static extern uint GetDpiForSystem();
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorProc proc, nint data);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);

    delegate bool MonitorProc(nint monitor, nint hdc, nint rect, nint data);

    /// <summary>Windows shows no error box of its own for this process.</summary>
    public static void QuietErrors()
    {
        if (!OperatingSystem.IsWindows()) return;
        try { SetErrorMode(SemFailCriticalErrors | SemNoGpFaultErrorBox | SemNoOpenFileErrorBox); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    }

    /// <summary>The DPI Windows reports: for the system and for each display (per-monitor aware, as a window would
    /// be), and the number of displays. Null where Windows gives none.</summary>
    public static (uint System, List<uint> Monitors, int Count)? Dpi()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            SetProcessDpiAwarenessContext(-4);   // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
            uint system = GetDpiForSystem();
            var monitors = new List<uint>();
            MonitorProc proc = (m, _, _, _) =>
            {
                if (GetDpiForMonitor(m, 0, out uint x, out _) == 0) monitors.Add(x);   // MDT_EFFECTIVE_DPI
                return true;
            };
            EnumDisplayMonitors(0, 0, proc, 0);
            GC.KeepAlive(proc);
            return (system, monitors, GetSystemMetrics(80));   // SM_CMONITORS
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }
}
