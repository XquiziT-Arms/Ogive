using Avalonia;
using Avalonia.Threading;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Platform;

/// <summary>Ogive's place in the system, started once from <see cref="App"/>. On every system
/// the look follows the system (<see cref="OsLook"/>: following light or dark is a choice; high contrast always wins).
/// On Windows the long runs show on the taskbar button (<see cref="Taskbar"/>) and the jump list holds the recent loads
/// (<see cref="JumpListWriter"/>). Nothing here asks the internet anything.</summary>
public static class WindowsShell
{
    /// <summary>A brand-new user (no settings file yet) on Windows follows the system's light or dark from the start.</summary>
    public static string FirstTheme(bool settingsExist, bool windows, string theme) =>
        !settingsExist && windows ? Design.SystemLook.Follow : theme;

    public static void Start(Application app, MainWindow window, ShellViewModel shell)
    {
        var look = OsLook.Start(app, window, shell);
        window.Closed += (_, _) => look.Dispose();
        if (OperatingSystem.IsWindows()) StartTaskbar(window, shell);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static void StartTaskbar(MainWindow window, ShellViewModel shell)
    {
        var taskbar = new Taskbar(window);
        LongRuns.Sink = taskbar;
        window.Closed += (_, _) => { LongRuns.Sink = null; taskbar.Dispose(); };
        bool pending = false;
        void Update()
        {
            if (pending) return;
            pending = true;
            // after the save that changed the list, off the click that caused it
            Dispatcher.UIThread.Post(() => { pending = false; JumpListWriter.Write(shell.Prefs.Recent); }, DispatcherPriority.Background);
        }
        shell.RecentChanged += Update;
        window.Opened += (_, _) => Update();
    }
}
