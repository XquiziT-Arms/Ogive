using System.ComponentModel;
using System.Diagnostics;

namespace Ogive.Features.Card;

/// <summary>What <see cref="CardPrinter.Print"/> did with the file.</summary>
public enum PrintResult { Printed, Opened, Failed }

/// <summary>Sends a card's PDF to the printer where the system has a way to: on Windows the shell's own "print" verb
/// (the default PDF program prints it on the default printer); on macOS and Linux there is no such one-step path, so the
/// PDF is opened in the system's viewer and printed from there. The caller says which happened.</summary>
public static class CardPrinter
{
    /// <summary>Starts a process; false when it could not. Tests replace it so nothing is launched.</summary>
    public static Func<ProcessStartInfo, bool> Start { get; set; } = info =>
    {
        // a shell open can hand the file to a program already running and give no process: that is still a success
        try { Process.Start(info)?.Dispose(); return true; }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or FileNotFoundException) { return false; }
    };

    /// <summary>Whether this platform has the one-step print path.</summary>
    public static Func<bool> HasPrintVerb { get; set; } = OperatingSystem.IsWindows;

    public static PrintResult Print(string path)
    {
        if (HasPrintVerb())
        {
            if (Start(new ProcessStartInfo(path) { Verb = "print", UseShellExecute = true, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden }))
                return PrintResult.Printed;
            // no program is set to print PDFs: open it instead
        }
        return Open(path) ? PrintResult.Opened : PrintResult.Failed;
    }

    static bool Open(string path)
    {
        if (OperatingSystem.IsWindows()) return Start(new ProcessStartInfo(path) { UseShellExecute = true });
        var info = new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { UseShellExecute = false };
        info.ArgumentList.Add(path);
        return Start(info);
    }
}
