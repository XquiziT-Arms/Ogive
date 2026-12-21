using Grt.Core;

namespace Ogive.Core;

/// <summary>Where the user's entries come from.</summary>
public enum UserFolderSource
{
    /// <summary>OGIVE_USERDB: that folder and nothing else.</summary>
    Explicit,
    /// <summary>The folder the user picked with "Choose database…", remembered between runs.</summary>
    Chosen,
    /// <summary>A <c>UserData</c> folder beside Ogive (GMP's own portable mode, applied to Ogive's folder).</summary>
    BesideOgive,
    /// <summary>The <c>UserData</c> folder of a portable GMP unzipped near Ogive.</summary>
    PortableGmp,
    /// <summary>GMP's own user folder on this computer (%APPDATA%\GRTMultiPlatform on Windows).</summary>
    Installed,
}

/// <summary>The folder found, how, and a remembered choice that could not be used (it is gone, or holds no GMP
/// database any more) so the user can be told why Ogive looked elsewhere.</summary>
public sealed record UserFolderChoice(string Folder, UserFolderSource Source, string? SkippedChoice = null);

/// <summary>Finds the folder of the user database, the way GMP does. GMP's own rule (<c>UserDb.UsePortable</c>): a
/// <c>UserData</c> folder next to the app is its user folder, everything else lives in the user folder of the
/// system. GMP is unzipped, not installed, so Ogive looks for such a folder beside itself and in the GMP folders
/// around it (<see cref="Database.GmpFoldersNear"/>, GMP's own search rule), and lets the user point at one that is
/// somewhere else.</summary>
public static class UserFolders
{
    /// <summary>The folder holds table files of GMP's user database.</summary>
    public static bool HasTables(string folder)
    {
        try { return UserDb.Tables.Any(t => File.Exists(System.IO.Path.Combine(folder, t + ".xml"))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    /// <summary>The user folder a folder the user picked stands for, or null when it holds no GMP database. It is
    /// GMP's user folder itself (table files in it), or a GMP folder with a portable <c>UserData</c> folder (table
    /// files in it, or empty in a folder that is GMP's: GMP would fill it).</summary>
    public static string? Resolve(string? picked)
    {
        if (string.IsNullOrWhiteSpace(picked)) return null;
        try
        {
            if (!Directory.Exists(picked)) return null;
            if (HasTables(picked)) return picked;
            if (UserDb.PortableFolderIn(picked) is { } data && (HasTables(data) || Database.IsGmpFolder(picked))) return data;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return null;
    }

    /// <summary>GMP's first run, done as GMP does it (<c>App.axaml.cs</c>: <see cref="UserDb.SeedFrom"/> from Gordon's
    /// Reloading Tool's own user folder, unless the folder was named outright): while the folder holds no table file,
    /// Gordon's Reloading Tool's table files are copied in, byte for byte, and that folder is only read. Ogive does it
    /// before it could write the first table file itself, which would stop GMP's seeding there for good. Returns how
    /// many files were copied.</summary>
    public static int Seed(UserFolderChoice choice, string? grtFolder = null)
    {
        if (choice.Source == UserFolderSource.Explicit) return 0;
        try { return new UserDb(choice.Folder).SeedFrom(grtFolder ?? UserDb.DefaultFolder("GordonsReloadingTool")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>GMP's rename, done as GMP does it at every start (<c>App.axaml.cs</c>: <c>UserDb.MoveOldFolder</c>,
    /// before it seeds): an old GMP's <c>GRTNextGen</c> folder becomes <c>GRTMultiPlatform</c> while that is not there
    /// yet. Ogive does it first when it would use the installed folder (not OGIVE_USERDB, a chosen folder or a portable
    /// <c>UserData</c>, where GMP's own portable mode leaves the installed folder alone too), so it never
    /// makes a <c>GRTMultiPlatform</c> of its own (seeded with Gordon's tables) that would stop GMP's move and leave
    /// the user's own entries behind in the old folder. Returns whether it moved.</summary>
    public static bool MoveOld(UserFolderChoice choice, string? old = null, string? now = null)
    {
        if (choice.Source != UserFolderSource.Installed) return false;
        try { return UserDb.MoveOldFolder(old ?? UserDb.DefaultFolder(UserDb.OldAppName), now ?? UserDb.DefaultFolder()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The user folder, first hit wins:
    /// <list type="number">
    /// <item>an explicit folder, and then nothing else;</item>
    /// <item>the folder the user chose (<paramref name="chosen"/>), while it still holds a GMP database;</item>
    /// <item>a <c>UserData</c> folder beside Ogive, then one in a GMP folder near it, as GMP finds its own: the one
    /// holding table files, else (when GMP's folder on this computer holds none either) the first one there is;</item>
    /// <item>GMP's folder on this computer (<paramref name="installed"/>).</item>
    /// </list></summary>
    public static UserFolderChoice Locate(string? explicitFolder, string? chosen, string baseDir, string? installed = null, string? home = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitFolder)) return new(explicitFolder, UserFolderSource.Explicit);
        string? skipped = null;
        if (!string.IsNullOrWhiteSpace(chosen))
        {
            if (Resolve(chosen) is { } folder) return new(folder, UserFolderSource.Chosen);
            skipped = chosen;
        }
        installed ??= UserDb.DefaultFolder();
        var portable = new List<(string Folder, UserFolderSource Source)>();
        string here = Database.DataDir(baseDir);
        if (UserDb.PortableFolderIn(here) is { } beside) portable.Add((beside, UserFolderSource.BesideOgive));
        foreach (var gmp in Database.GmpFoldersNear(here, home))
            if (UserDb.PortableFolderIn(gmp) is { } data) portable.Add((data, UserFolderSource.PortableGmp));
        foreach (var (folder, source) in portable)
            if (HasTables(folder)) return new(folder, source, skipped);
        if (portable.Count > 0 && !HasTables(installed)) return new(portable[0].Folder, portable[0].Source, skipped);
        return new(installed, UserFolderSource.Installed, skipped);
    }
}
