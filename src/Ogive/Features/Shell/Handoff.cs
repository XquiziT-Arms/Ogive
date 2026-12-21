using Avalonia.Controls;
using Avalonia.Threading;
using Grt.Core;
using Ogive.Core;

namespace Ogive.Features.Shell;

/// <summary>Files that another start of Ogive handed over (see <see cref="SingleInstance"/>). They open as
/// tabs, as if dropped on the window, and the window comes to the front. While a question or a sheet is open they wait
/// until it is closed, so nothing changes under it. They wait as long as it takes (never dropped
/// after a time), and a file that does not open is always said: one that is not a load file, and the ones the start
/// named past what one hand-over carries.</summary>
public static class Handoff
{
    /// <summary>Opens the load files among <paramref name="paths"/> and brings <paramref name="window"/> forward. Call on the UI thread.</summary>
    public static void Receive(Window window, ShellViewModel shell, IReadOnlyList<string> paths) => Receive(window, shell, new Handover(paths));

    /// <summary>Opens what a later start handed over and brings <paramref name="window"/> forward (nothing handed over:
    /// only that). Call on the UI thread.</summary>
    public static void Receive(Window window, ShellViewModel shell, Handover handed)
    {
        Front(window);
        if (handed.Paths.Count == 0 && handed.NotSent <= 0) return;
        var loads = handed.Paths.Where(GrtLoadFile.IsLoadPath).ToList();
        var others = handed.Paths.Where(p => !GrtLoadFile.IsLoadPath(p)).ToList();
        // A small sign that the files came and will open, when a sheet or question holds them
        if (Busy(shell) && handed.Paths.Count > 0) shell.Say(Loc.F("Shell.FilesWaitingToOpen0", handed.Paths.Count));
        WhenFree(window, shell, () => Open(shell, loads, others, handed.NotSent));
    }

    static void Open(ShellViewModel shell, List<string> loads, List<string> others, int notSent)
    {
        if (loads.Count > 0) shell.OpenPaths(loads);
        if (others.Count == 1 && loads.Count == 0 && notSent <= 0) shell.Say(Loc.T("Shell.ThatIsntALoadFile"));
        else if (others.Count == 1) shell.SayProblem(Loc.F("Shell.CouldntOpen0ItDoesnt", Path.GetFileName(others[0])));
        else if (others.Count > 1) shell.SayProblem(Loc.F("Shell.FilesCouldntBeOpened", others.Count));
        if (notSent > 0) shell.SayProblem(Loc.F("Shell.TooManyFiles01", notSent, SingleInstance.MaxPaths));
    }

    /// <summary>Runs <paramref name="open"/> now, or as soon as nothing is open that the files must not change under;
    /// it waits as long as that takes (the window closing ends the wait).</summary>
    static void WhenFree(Window window, ShellViewModel shell, Action open)
    {
        if (!Busy(shell)) { open(); return; }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        void Closed(object? sender, EventArgs e) => timer.Stop();
        window.Closed += Closed;
        timer.Tick += (_, _) =>
        {
            if (Busy(shell)) return;
            timer.Stop();
            window.Closed -= Closed;
            open();
        };
        timer.Start();
    }

    static bool Busy(ShellViewModel shell) => shell.ConfirmOpen || shell.HoldsLoadOrEntry || shell.TourOpen;

    /// <summary>Restores a minimised window and puts it in front (the topmost flick gets past Windows' rule about which
    /// window may take the front).</summary>
    public static void Front(Window window)
    {
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Show();
        window.Activate();
        window.Topmost = true;
        window.Topmost = false;
        // An open sheet or question keeps the focus it has; only a bare window takes it
        if (window.DataContext is not ShellViewModel { AnyOverlay: true }) window.Focus();
    }
}
