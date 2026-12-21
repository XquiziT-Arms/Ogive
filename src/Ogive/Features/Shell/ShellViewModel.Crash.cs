using Ogive.Core;

namespace Ogive.Features.Shell;

/// <summary>After a crash, the next start says so once, calmly, and offers the folder with the report.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>Says that Ogive stopped unexpectedly last time and a short report was kept (never sent), with Open folder.
    /// Nothing is said while the first-run tour is open: the report is then told about at the next start.</summary>
    public void SayCrashFromLastTime(string? folder = null)
    {
        if (TourOpen || CrashLog.TakePending(folder) is not { } report) return;
        _ = AskAboutCrash(Path.GetDirectoryName(report)!, report);
    }

    async Task AskAboutCrash(string folder, string report)
    {
        if (await ConfirmAsync(Loc.T("Shell.CrashNotice"), "", Loc.T("Shell.OpenCrashFolder"), "", Loc.T("About.Close")) == "primary")
            Reveal.InFolder(File.Exists(report) ? report : folder);
    }
}
