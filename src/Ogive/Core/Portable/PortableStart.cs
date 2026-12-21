using Grt.Core;

namespace Ogive.Core.Portable;

/// <summary>What a start in portable mode sets before anything is written. The temporary
/// files (pictures for the system viewer, and the prints and browser copies that follow <see cref="EntryLink.TempRoot"/>)
/// go to the data folder's temp folder; on Windows the process's TMP and TEMP point there too, so a library that asks the
/// system for a temporary file writes on the stick as well. The user database is the <c>UserData</c> folder beside the
/// program (GMP's own portable rule, <see cref="UserDb.UsePortable"/>). Nothing here runs outside portable mode.</summary>
public static class PortableStart
{
    /// <summary>The start's problem with the stick, as a language key ("" when it can be written and has room): said
    /// plainly once the window is up. Nothing falls back to the user profile when it is set; saves then say it again.</summary>
    public static string Problem { get; private set; } = "";

    /// <summary>Called first thing in Main (and by the tests): sets the temporary folder when portable mode is in force.
    /// Returns whether it is.</summary>
    public static bool Begin()
    {
        Problem = "";
        if (!PortableMode.Active) return false;
        Problem = PortableMode.StartProblem();
        string temp = PortableMode.TempFolder;
        try { Directory.CreateDirectory(temp); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("portable temp folder", e); }
        EntryLink.TempRoot = Path.Combine(temp, "Ogive-pictures");
        // Windows: named pipes are not files, so the single-instance check is not moved by this. On macOS and Linux its
        // socket file is named from the temp folder, so TMPDIR stays (a socket holds no data; see Known gaps)
        if (OperatingSystem.IsWindows())
        {
            Environment.SetEnvironmentVariable("TMP", temp);
            Environment.SetEnvironmentVariable("TEMP", temp);
        }
        return true;
    }

    /// <summary>The user database's folder in portable mode: a folder chosen with "Choose database…" while it is on the
    /// stick, else the <c>UserData</c> folder beside the program (made when it is not there), never the installed
    /// folder in the user profile. GMP's own portable rule is turned on for that folder.</summary>
    public static UserFolderChoice UserFolder(string? chosen)
    {
        string program = PortableMode.ProgramFolder;
        string beside = Path.Combine(program, UserDb.PortableFolderName);
        try { Directory.CreateDirectory(beside); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("portable user folder", e); }
        UserDb.UsePortable(program);
        if (PortableMode.Inside(chosen) && UserFolders.Resolve(chosen) is { } picked) return new(picked, UserFolderSource.Chosen);
        return new(beside, UserFolderSource.BesideOgive, string.IsNullOrWhiteSpace(chosen) || PortableMode.Inside(chosen) ? null : chosen);
    }

    /// <summary>A loads folder remembered from another computer is used only while it is on the stick.</summary>
    public static bool KeepsLoadsFolder(string? folder) => !PortableMode.Active || PortableMode.Inside(folder);
}
