using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using Grt.Core;
using Ogive.Core;
using Ogive.Design;
using Ogive.Features.Shell;

namespace Ogive;

public sealed class App : Application
{
    public override void Initialize()
    {
        Palette.Install(this);
        Controls.KeyboardTips.Install();   // tooltips open on keyboard focus too
        Controls.RowTabs.Install();   // late merge: Tab walks a virtual list of rows row by row
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (Program.Courier is { } courier) StartCourier(desktop, courier);
            else StartWindow(desktop, finder: true, carried: []);
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>The window, the shell and all they start with. <paramref name="finder"/>: listen for Finder's files here
    /// (a courier listens already); <paramref name="carried"/>: files a courier brought that the running Ogive did not
    /// take.</summary>
    (MainWindow Window, ShellViewModel Shell) StartWindow(IClassicDesktopStyleApplicationLifetime desktop, bool finder, IReadOnlyList<string> carried)
    {
        bool settingsExist = File.Exists(Prefs.DefaultFile);
        var prefs = Prefs.Load();
        prefs.Theme = Platform.WindowsShell.FirstTheme(settingsExist, OperatingSystem.IsWindows(), prefs.Theme);
        Loc.Use(prefs.Language);
        RequestedThemeVariant = prefs.Theme == "light" ? ThemeVariant.Light : ThemeVariant.Dark;
        string baseDir = AppContext.BaseDirectory;
        var choice = UserFolder(prefs, baseDir);
        UserFolders.Seed(choice);   // GMP's first run, before Ogive could write a table file there first
        UserEntries.Use(choice);
        // the window first: the database opens off the UI thread, a stand-in until then
        var shell = new ShellViewModel(prefs, ReloadingDb.Open(""), LoadsFolder(baseDir, prefs));
        Grt.Core.Bnp1BaseTable.Current = shell.Model.Store.BaseTable;   // GMP's start, so the starting values' base follows an imported check too
        shell.OwnLoadsFolder = LoadsFolder(baseDir);
        shell.MoveInPlaces = () => MoveIn.Places(baseDir);   // Only the app looks on this computer, never a test
        shell.AppLoadsFolder = AppLoadsFolder(baseDir);   // The default profile's loads, for a copy between profiles
        shell.OpenDatabaseLater(() => Database.Open(Program.DatabasePath, baseDir, prefs.ChosenDatabase));
        var window = new MainWindow { DataContext = shell };
        Wire(desktop, window, shell);
        // The system's look, the taskbar, the jump list; a portable copy writes no jump list
        if (Core.Portable.PortableMode.Active) StartPortableShell(window, shell);
        else Platform.WindowsShell.Start(this, window, shell);
        // files named on the command line (or dragged onto Ogive.exe): a missing or damaged one gets a calm notice
        if (Program.FilesToOpen.Count > 0) shell.OpenPaths(Program.FilesToOpen);
        if (carried.Count > 0) shell.OpenPaths(carried);   // Finder's files the running Ogive did not take
        // later starts hand their files over here (SingleInstance; it has listened since Main and kept what came
        // in before the window); they come in on another thread
        Program.Primary?.Listen(paths => Dispatcher.UIThread.Post(() => Handoff.Receive(window, shell, paths)));
        // Finder's open-file event on a Mac (a double-click, a drop on the Dock icon) goes the same way, and
        // the Mac's app menu gets About, Make it yours and Quit
        if (finder) Platform.MacApp.Listen(this, paths => Handoff.Receive(window, shell, paths));
        Platform.MacApp.Menu(this, shell);
        shell.StartPortable(Core.Portable.PortableMode.Active, Core.Portable.PortableStart.Problem);   // The stick note
        shell.TellHiddenCopy(OperatingSystem.IsMacOS() && Platform.MacPlace.Hidden(baseDir));
        shell.FirstRun();
        shell.AskProfileUnlock();   // A locked profile this start did not open asks for its password
        shell.TellProfilesNotSealed();   // A locked profile too big to seal is said at once
        shell.SayCrashFromLastTime();
        shell.StartDrafts();   // Autosaved drafts; what a crash left is offered after the crash notice
        _ = shell.DailyBackup();   // The day's backup of the side files, once, off the screen's thread
        shell.StartUpdateCheck();   // Once the window is quiet, the once-only question, then at most a check a day
        return (window, shell);
    }

    /// <summary>A Mac start beside a running Ogive. No window yet: Finder's files (or none, after
    /// <see cref="Platform.MacCourier.Wait"/>) go to the running Ogive and this start ends; if it does not answer, this
    /// start opens its own window with them, so a double-clicked load is never dropped.</summary>
    void StartCourier(IClassicDesktopStyleApplicationLifetime desktop, SingleInstance instance)
    {
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherTimer? wait = null;
        Platform.MacCourier? carrier = null;
        carrier = new Platform.MacCourier(
            send: paths => Task.Run(() => instance.Send(paths)),
            openHere: paths =>
            {
                wait?.Stop();
                desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
                var (window, shell) = StartWindow(desktop, finder: false, carried: paths);
                carrier!.After = later => Handoff.Receive(window, shell, later);
                window.Show();
            },
            quit: () => { wait?.Stop(); desktop.Shutdown(); });
        Platform.MacApp.Listen(this, carrier.Files);
        wait = new DispatcherTimer { Interval = Platform.MacCourier.Wait };
        wait.Tick += (_, _) => { wait.Stop(); carrier.TimeUp(); };
        wait.Start();
        desktop.Exit += (_, _) => instance.Dispose();
    }

    /// <summary>The user database's folder: GMP's search (and its rename of an old folder first), or in portable mode the
    /// <c>UserData</c> folder beside the program, never the installed folder in the user profile.</summary>
    internal static UserFolderChoice UserFolder(Prefs prefs, string baseDir)
    {
        string? named = Environment.GetEnvironmentVariable("OGIVE_USERDB");
        if (string.IsNullOrWhiteSpace(named) && Core.Portable.PortableMode.Active) return Core.Portable.PortableStart.UserFolder(prefs.ChosenDatabase);
        var choice = UserFolders.Locate(named, prefs.ChosenDatabase, baseDir);
        if (UserFolders.MoveOld(choice))   // GMP's rename first, as GMP starts: GRTNextGen becomes GRTMultiPlatform
            choice = UserFolders.Locate(named, prefs.ChosenDatabase, baseDir);
        return choice;
    }

    /// <summary><see cref="Platform.WindowsShell.Start"/> without the jump list (which Windows keeps in the user
    /// profile): the system's look and, on Windows, the taskbar's progress.</summary>
    void StartPortableShell(MainWindow window, ShellViewModel shell)
    {
        var look = Platform.OsLook.Start(this, window, shell);
        window.Closed += (_, _) => look.Dispose();
        if (OperatingSystem.IsWindows()) StartPortableTaskbar(window);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static void StartPortableTaskbar(MainWindow window)
    {
        var taskbar = new Platform.Taskbar(window);
        Core.LongRuns.Sink = taskbar;
        window.Closed += (_, _) => { Core.LongRuns.Sink = null; taskbar.Dispose(); };
    }

    /// <summary>The window on the app's lifetime. The OS's quit asks first (GMP's App.axaml.cs does
    /// the same); the shell is let go only once the app really exits, so a cancelled quit leaves a working window. Its
    /// own method so the quit tests go through this wiring, not only the handler.</summary>
    internal static void Wire(IClassicDesktopStyleApplicationLifetime desktop, MainWindow window, ShellViewModel shell)
    {
        desktop.MainWindow = window;
        desktop.ShutdownRequested += QuitAsked(window);
        desktop.Exit += (_, _) =>
        {
            Program.Primary?.Dispose();
            shell.Dispose();
            // A locked profile in use is sealed again; a switch then starts Ogive in the other one
            Core.Profiles.ProfileSession.End();
            if (Core.Profiles.ProfileSession.RestartWanted) Core.Profiles.ProfileSession.Relaunch(Program.DatabaseArgument);
        };
    }

    /// <summary>The OS asks Ogive to quit (Windows log off or shut down, the Mac's Quit, Cmd+Q, the
    /// Dock). Unsaved work holds the request and the window's close asks; nothing is let go here (that is
    /// <c>Exit</c>'s job), so Cancel leaves a working window.</summary>
    internal static EventHandler<ShutdownRequestedEventArgs> QuitAsked(MainWindow window) =>
        (_, e) => { if (window.HoldShutdown()) e.Cancel = true; };

    /// <summary>The Loads folder beside the app (beside the .app on a Mac); another profile's is in its folder.</summary>
    public static string LoadsFolder(string baseDir) => AppPaths.Profile is { } profile ? Path.Combine(profile, "Loads") : AppLoadsFolder(baseDir);

    /// <summary>The default profile's Loads folder, beside the app.</summary>
    public static string AppLoadsFolder(string baseDir) => Path.Combine(Database.DataDir(baseDir), "Loads");

    /// <summary>A loads folder moved in "in place" while it is there, else Ogive's own.</summary>
    public static string LoadsFolder(string baseDir, Prefs prefs)
    {
        // In portable mode a loads folder remembered from another computer is used only while it is on the stick
        try { if (prefs.LoadsFolder is { Length: > 0 } kept && Core.Portable.PortableStart.KeepsLoadsFolder(kept) && Directory.Exists(kept)) return kept; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return LoadsFolder(baseDir);
    }
}
