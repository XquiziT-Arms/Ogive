using System.Runtime.CompilerServices;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>Keeps the tests out of the real user folders: preferences go to a temporary folder, and the shell is
/// built with no database.</summary>
static class TestHome
{
    public static string Folder { get; } = Path.Combine(Path.GetTempPath(), "ogive-tests-" + Guid.NewGuid().ToString("N"));

    [ModuleInitializer]
    public static void Init()
    {
        Directory.CreateDirectory(Folder);
        Prefs.DefaultVerifyNotice = false;   // The "user verified" note is asked for by its own tests
        // No test goes online. Every shell's update check fails unless a test gives it its own, and no
        // window asks the start's question by itself.
        Ogive.Features.Shell.ShellViewModel.DefaultFetchUpdate = _ => Task.FromException<Ogive.Core.UpdateInfo>(
            new Ogive.Core.UpdateCheckException("tests never go online"));
        Ogive.Features.Shell.ShellViewModel.StartTimerOn = false;
        Environment.SetEnvironmentVariable("OGIVE_DATA", Folder);
        Environment.SetEnvironmentVariable("OGIVE_USERDB", Path.Combine(Folder, "userdb"));
        // A card print goes to this run's folder, never the real temp folder (771 folders a day)
        Ogive.Features.Card.CardPdf.TempRoot = () => PrintRoot;
        // These folders were never removed and 3,539 of them filled the system disk. Remove this run's
        // folder when the test process ends (a crashed run's folder is swept by the memory guard after 3 hours).
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(Folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        };
    }

    /// <summary>Where the tests' prints go (<see cref="Ogive.Features.Card.CardPdf.TempRoot"/>).</summary>
    public static string PrintRoot => Path.Combine(Folder, "prints");

    public static string NewFolder(string name)
    {
        var dir = Path.Combine(Folder, name + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>A shell with no library database and an empty user database of its own.</summary>
    public static ShellViewModel Shell()
    {
        Scope();
        return new(new Prefs(), ReloadingDb.Open(Path.Combine(Folder, "no-database.db")), NewFolder("loads"), new UserDb(NewFolder("userdb")));
    }

    /// <summary>The shells this test makes hear only its own language switches, not another test's running beside it
    /// (<see cref="ShellViewModel.LanguageScope"/>). Called before a shell is made.</summary>
    public static void Scope() => ShellViewModel.LanguageScope.Value ??= new object();
}

/// <summary>For grid tests that make their grid with <c>RefreshNow</c>: a background run started by a range edit
/// (or a page switch) is dropped, never landing on a pool thread while the test reads the grid. With
/// <c>Post = a => a</c> such a run could pass its "still the grid on screen" check just before RefreshNow replaced
/// the grid, and draw the new grid half made.</summary>
static class Grids
{
    public static void Dropped(Action _) { }
}
