using Ogive.Core;
using Avalonia;

namespace Ogive;

internal static class Program
{
    /// <summary>What the command line asked for: a load file to open and, with --db, where the database is.</summary>
    public static string? FileToOpen { get; private set; }
    /// <summary>Every file named on the command line (several can be dragged onto Ogive.exe together).</summary>
    public static IReadOnlyList<string> FilesToOpen { get; private set; } = [];
    /// <summary>Set for the first Ogive of this user: it answers the starts that hand it a file.</summary>
    public static SingleInstance? Primary { get; private set; }
    /// <summary>Set for a Mac start that another Ogive runs beside; it carries Finder's files
    /// to that one (<see cref="Platform.MacCourier"/>).</summary>
    public static SingleInstance? Courier { get; private set; }
    public static string? DatabasePath { get; private set; }
    /// <summary>The database named with --db (handed on when a profile switch starts Ogive again).</summary>
    public static string? DatabaseArgument { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        // A portable copy's temporary folder, before anything could write to the system's
        Core.Portable.PortableStart.Begin();
        var files = Files(args, out var db);
        DatabasePath = db;
        DatabaseArgument = db;
        FilesToOpen = files;
        FileToOpen = files.FirstOrDefault();
        DatabasePath ??= Environment.GetEnvironmentVariable("OGIVE_DB");
        switch (Route(args))
        {
            // a batch run from the command line: no window at all (Ogive.exe --run <load|folder> --out
            // results.csv). It is decided before the single-instance check, so a --run never hands its arguments to
            // a running Ogive, never brings its window to the front and never opens one; it runs on its own and ends.
            case StartRoute.Batch: return BatchCli.Run(args);
            // the self-test: no window at all (Ogive.exe --selftest <report>, or OgiveSelfTest.exe <report>)
            case StartRoute.SelfTest: return SelfTest.SelfTest.Run(args);
        }
        CrashLog.Install();   // an unhandled exception leaves a short report beside the settings
        // one window per user: every later start hands its files (or none: "come to the
        // front") to the Ogive that is running and ends. The first one listens from here on, before its window is
        // built; what is handed over meanwhile waits for the window.
        var instance = new SingleInstance();
        // A Mac start gets Finder's files as an event once it runs, not on the command line
        switch (instance.Begin(files, filesComeLater: OperatingSystem.IsMacOS()))
        {
            case StartRole.First: Primary = instance; break;
            case StartRole.HandedOver: instance.Dispose(); return 0;
            case StartRole.Courier: Courier = instance; break;   // waits for Finder's files, then hands them over
            default: instance.Dispose(); break;   // the running one did not answer: this one runs on its own
        }
        // The profile in use, before any setting is read (only the one Ogive running seals
        // and writes: one that runs on its own beside another leaves every profile's files alone)
        Core.Profiles.ProfileSession.Begin(owner: Primary != null);
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>What a start is for: a headless batch run, the headless self-test, or the window (which first checks
    /// for a running Ogive to hand its files to). Only the window takes part in the single-instance handover.</summary>
    internal static StartRoute Route(string[] args) =>
        BatchCli.Wanted(args) ? StartRoute.Batch : SelfTest.SelfTest.Wanted(args) ? StartRoute.SelfTest : StartRoute.Window;

    /// <summary>The files named on the command line, and --db's database. A name that starts with
    /// a dash is still a file when such a file is there or it is a load file's name, and everything after "--" is a
    /// file; an empty argument is no file.</summary>
    internal static List<string> Files(string[] args, out string? db)
    {
        db = null;
        var files = new List<string>();
        bool onlyFiles = false;
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (string.IsNullOrWhiteSpace(a)) continue;
            if (!onlyFiles && a == "--") { onlyFiles = true; continue; }
            if (!onlyFiles && a.Equals("--db", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) { db = args[++i]; continue; }
            if (onlyFiles || !a.StartsWith('-') || IsFileName(a)) files.Add(a);
        }
        return files;
    }

    static bool IsFileName(string a)
    {
        try { return Grt.Core.GrtLoadFile.IsLoadPath(a) || File.Exists(a); }
        catch (Exception) { return false; }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().With(Fonts.Options(StartLanguage())).LogToTrace();

    /// <summary>The language the app will come up in (the saved one, else the system's): it decides which of the
    /// Japanese and Chinese fonts is asked first for the characters they share.</summary>
    internal static string StartLanguage()
    {
        try { return Prefs.Load().Language is { Length: > 0 } saved ? saved : System.Globalization.CultureInfo.CurrentUICulture.Name; }
        catch (Exception) { return ""; }
    }
}

/// <summary>What a start of Ogive.exe is for (<see cref="Program.Route"/>).</summary>
internal enum StartRoute { Window, Batch, SelfTest }
