using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Ogive.Core;

/// <summary>A crash leaves a short report beside the settings, and the next start says so once.
///Only the settings folder is written; nothing is ever sent anywhere. The report holds Ogive's version, the Windows
///version, the kind of exception with its stack, and the last screen the user was on. It never holds database
///values or the contents of a file: an exception's own text is written only when it is the runtime's fixed text for
///its kind, and the stack has every path under the user's name (and any other path) replaced
///by a placeholder. The newest <see cref="Keep"/> reports are kept.</summary>
public static class CrashLog
{
    public const int Keep = 10;
    public const string Prefix = "crash-", SeenFile = "crash-seen.txt";

    /// <summary>The screen the user was last on ("Canvas", "Ladder" …): a name from Ogive's own list, never user data.</summary>
    public static volatile string Screen = "start";

    static int _installed, _writing;

    /// <summary>A sheet opened or closed: the last screen is the sheet's class name, or the page again when it closed.</summary>
    public static void NoteSheet(string page, object? sheet)
    {
        bool open = sheet?.GetType().GetProperty("IsOpen")?.GetValue(sheet) is true;
        Screen = open ? page + " / " + sheet!.GetType().Name : page;
    }

    /// <summary>Hooks the process's unhandled-exception event (once). The process still ends as it would have.</summary>
    public static void Install(string? folder = null)
    {
        if (Interlocked.Exchange(ref _installed, 1) == 1) return;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) Write(ex, folder);
        };
    }

    /// <summary>Writes the report and prunes the old ones; the file's path, or null when it could not be written (the
    /// process is dying, so it never throws and never writes two at once).</summary>
    public static string? Write(Exception e, string? folder = null, DateTime? now = null) => Write(e, folder, now, caught: false);

    /// <summary>The end of a caught report's name: <see cref="TakePending"/> passes over it, so the next start does not
    /// say Ogive stopped.</summary>
    public const string CaughtTail = "-caught";

    /// <summary>An error Ogive caught and kept running after (one load did not open). The same
    /// report, the same privacy rules, folder and pruning as a crash; its name ends in <see cref="CaughtTail"/> and it
    /// says Ogive kept running.</summary>
    public static string? WriteCaught(Exception e, string? folder = null, DateTime? now = null) => Write(e, folder, now, caught: true);

    static string? Write(Exception e, string? folder, DateTime? now, bool caught)
    {
        if (Interlocked.Exchange(ref _writing, 1) == 1) return null;
        try
        {
            folder ??= AppPaths.DataFolder;
            Directory.CreateDirectory(folder);
            var t = now ?? DateTime.Now;
            string stem = Prefix + t.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + (caught ? CaughtTail : "");
            string file = Path.Combine(folder, stem + ".txt");
            for (int n = 2; File.Exists(file); n++) file = Path.Combine(folder, $"{stem}-{n}.txt");
            File.WriteAllText(file, Report(e, t, caught), new UTF8Encoding(false));
            Prune(folder);
            return file;
        }
        catch (Exception) { return null; }
        finally { Interlocked.Exchange(ref _writing, 0); }
    }

    /// <summary>The text of a report (public for tests).</summary>
    public static string Report(Exception e, DateTime time, bool caught = false)
    {
        var sb = new StringBuilder();
        sb.AppendLine(caught ? "Ogive error report" : "Ogive crash report");
        if (caught) sb.AppendLine("Ogive caught this error and kept running: a load did not open. Other open loads were not touched.");
        sb.AppendLine("Nothing in this file was sent anywhere. It holds no load data and no database values.");
        sb.AppendLine();
        sb.AppendLine("Ogive: " + Version());
        sb.AppendLine("Windows: " + WindowsVersion());
        sb.AppendLine("Time: " + time.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + " (this computer's clock)");
        sb.AppendLine("Last screen: " + Screen);
        int written = 0;
        Walk(sb, e, "Exception: ", 0, ref written);
        return Cap(sb.ToString());
    }

    /// <summary>The most bytes a report holds (as written). A deep recursion's stack can run to
    /// megabytes; a report over this is cut at a whole line and says so on its last line.</summary>
    public const int MaxBytes = 64 * 1024;
    public const string CutLine = "(cut: the report reached its 64 kB limit)";

    /// <summary>The report as it is, or its head cut at a whole line (never inside a character) with
    /// <see cref="CutLine"/> after it, at most <see cref="MaxBytes"/> bytes in all.</summary>
    internal static string Cap(string text)
    {
        var utf8 = new UTF8Encoding(false);
        if (utf8.GetByteCount(text) <= MaxBytes) return text;
        string tail = Environment.NewLine + CutLine + Environment.NewLine;
        var bytes = utf8.GetBytes(text);
        int n = MaxBytes - utf8.GetByteCount(tail);
        while (n > 0 && (bytes[n] & 0xC0) == 0x80) n--;   // not inside a character
        string head = utf8.GetString(bytes, 0, n);
        int line = head.LastIndexOf('\n');
        if (line > 0) head = head[..line];
        return head.TrimEnd('\r', '\n') + tail;
    }

    /// <summary>The most exceptions one report lists (an exception, the ones it wraps, and theirs).</summary>
    public const int MaxExceptions = 12;
    const int MaxDepth = 6;

    /// <summary>One exception and, below it, every one it wraps: an AggregateException's inner exceptions all (a faulted
    /// task can carry several), any other's InnerException. Each gets the same treatment: its type, its message only
    /// when that is message-safe (<see cref="Message"/>), its cleaned stack.</summary>
    static void Walk(StringBuilder sb, Exception x, string label, int depth, ref int written)
    {
        if (written >= MaxExceptions) return;
        written++;
        sb.AppendLine();
        sb.AppendLine(label + x.GetType().FullName);
        sb.AppendLine("Message: " + Message(x));
        sb.AppendLine("Stack:");
        sb.AppendLine(Clean(x.StackTrace ?? "(none)"));
        if (depth + 1 >= MaxDepth) return;
        if (x is AggregateException all)
            foreach (var inner in all.InnerExceptions) Walk(sb, inner, "Caused by: ", depth + 1, ref written);
        else if (x.InnerException is { } cause) Walk(sb, cause, "Caused by: ", depth + 1, ref written);
    }

    /// <summary>A message is written only when it cannot hold anything of the user's: the type is
    /// one of the runtime's own below and the text is that type's own default text, word for word. Any other message
    /// (one that names a file, an entry, a value, or joins its inner messages) is left out.</summary>
    static string Message(Exception x)
    {
        if (SafeMessages.TryGetValue(x.GetType(), out var make))
        {
            try { if (string.Equals(x.Message, make().Message, StringComparison.Ordinal)) return x.Message; }
            catch (Exception) { }
        }
        return LeftOut;
    }

    public const string LeftOut = "(left out: a message can quote a file, a name or a value)";

    static readonly Dictionary<Type, Func<Exception>> SafeMessages = new()
    {
        [typeof(NullReferenceException)] = () => new NullReferenceException(),
        [typeof(IndexOutOfRangeException)] = () => new IndexOutOfRangeException(),
        [typeof(DivideByZeroException)] = () => new DivideByZeroException(),
        [typeof(OverflowException)] = () => new OverflowException(),
        [typeof(ArithmeticException)] = () => new ArithmeticException(),
        [typeof(OutOfMemoryException)] = () => new OutOfMemoryException(),
        [typeof(InsufficientExecutionStackException)] = () => new InsufficientExecutionStackException(),
        [typeof(StackOverflowException)] = () => new StackOverflowException(),
        [typeof(InvalidOperationException)] = () => new InvalidOperationException(),
        [typeof(NotSupportedException)] = () => new NotSupportedException(),
        [typeof(NotImplementedException)] = () => new NotImplementedException(),
        [typeof(PlatformNotSupportedException)] = () => new PlatformNotSupportedException(),
        [typeof(OperationCanceledException)] = () => new OperationCanceledException(),
        [typeof(TaskCanceledException)] = () => new TaskCanceledException(),
    };

    // a path runs to the end of its line, a quote, or a stack frame's ":line n", so a folder or file name with a space
    // in it goes whole
    const string PathEnd = @"(?=:line\s\d|[""'<>|\r\n]|$)";
    static readonly Regex WinPath = new(@"\b[A-Za-z]:[\\/][^""'<>|\r\n]*?" + PathEnd, RegexOptions.Compiled | RegexOptions.Multiline);
    static readonly Regex UncPath = new(@"\\\\[^""'<>|\r\n]+?" + PathEnd, RegexOptions.Compiled | RegexOptions.Multiline);
    static readonly Regex UnixPath = new(@"(?<![\w.:\-])/[^""'<>|\r\n/]+/[^""'<>|\r\n]*?" + PathEnd, RegexOptions.Compiled | RegexOptions.Multiline);

    /// <summary>Text with the user's folders, user name and machine name, and every other path, replaced by
    /// placeholders.</summary>
    public static string Clean(string text)
    {
        foreach (var (secret, holder) in Names())
            if (secret.Length >= 3) text = text.Replace(secret, holder, StringComparison.OrdinalIgnoreCase);
        text = UncPath.Replace(text, "<path>");
        text = WinPath.Replace(text, "<path>");
        return UnixPath.Replace(text, "<path>");
    }

    static IEnumerable<(string, string)> Names()
    {
        // longest first, so a folder goes before the user name inside it; a portable copy's folder (the stick)
        if (Portable.PortableMode.On && Portable.PortableMode.ProgramFolder is { Length: >= 3 } program) yield return (program.TrimEnd('/', '\\'), "<program>");
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 0) yield return (home, "<home>");
        foreach (var f in new[] { Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.MyDocuments })
            if (Environment.GetFolderPath(f) is { Length: > 0 } p) yield return (p, "<folder>");
        yield return (Path.GetTempPath().TrimEnd('/', '\\'), "<temp>");
        yield return (Environment.UserName, "<user>");
        yield return (Environment.MachineName, "<machine>");
    }

    public static string Version() =>
        typeof(CrashLog).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
        ?? typeof(CrashLog).Assembly.GetName().Version?.ToString(3) ?? "?";

    static string WindowsVersion()
    {
        var v = Environment.OSVersion.Version;
        if (OperatingSystem.IsWindows()) return $"Windows {(v.Build >= 22000 ? "11" : "10")} build {v.Build}, {RuntimeInformation.OSArchitecture}";
        return RuntimeInformation.OSDescription.Trim() + " (not Windows), " + RuntimeInformation.OSArchitecture;
    }

    /// <summary>The crash reports in the folder, newest first.</summary>
    public static IReadOnlyList<string> Reports(string? folder = null)
    {
        folder ??= AppPaths.DataFolder;
        try
        {
            if (!Directory.Exists(folder)) return [];
            return Directory.GetFiles(folder, Prefix + "*.txt")
                .Where(f => Path.GetFileName(f) != SeenFile)
                .OrderByDescending(f => Path.GetFileNameWithoutExtension(f), StringComparer.Ordinal).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    static void Prune(string folder)
    {
        foreach (var old in Reports(folder).Skip(Keep))
            try { File.Delete(old); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The newest report the user has not been told about yet (and now has been), or null. Told once: the name
    /// is kept in a small file beside the reports.</summary>
    public static string? TakePending(string? folder = null)
    {
        folder ??= AppPaths.DataFolder;
        try
        {
            // a caught error (Ogive kept running) is not a crash to tell about at the next start
            if (Reports(folder).FirstOrDefault(f => !Path.GetFileNameWithoutExtension(f).Contains(CaughtTail, StringComparison.Ordinal)) is not { } newest) return null;
            string seen = Path.Combine(folder, SeenFile);
            string was = File.Exists(seen) ? File.ReadAllText(seen).Trim() : "";
            if (string.Equals(was, Path.GetFileName(newest), StringComparison.Ordinal)) return null;
            File.WriteAllText(seen, Path.GetFileName(newest));
            return newest;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
