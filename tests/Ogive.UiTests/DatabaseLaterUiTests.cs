using Avalonia.Threading;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>The window comes first and the database opens off the UI thread. Meanwhile the Library,
/// About and the search box say calmly that it is being opened (not that it is missing), and a new load waits for it
/// before offering cartridges; once it is there everything reads again.</summary>
public sealed class DatabaseLaterUiTests
{
    static void Settle() { for (int i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs(); }

    [Fact]
    public void The_database_opens_off_the_UI_thread_with_a_calm_word_meanwhile()
    {
        HeadlessUi.RunAsync(async () =>
        {
            Loc.Use("en");
            string opening = Loc.T("Shell.OpeningTheDatabase");
            using var shell = new ShellViewModel(new Prefs(), ReloadingDb.Open(""), TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
            using var gate = new ManualResetEventSlim();
            bool? onUiThread = null;
            string folder = TestHome.NewFolder("plain-db");   // an empty folder opens as an empty database of plain files
            var ready = shell.OpenDatabaseLater(() => { onUiThread = Dispatcher.UIThread.CheckAccess(); gate.Wait(); return ReloadingDb.Open(folder); });
            Task made;
            try
            {
                Settle();

                Assert.True(shell.DatabaseLoading);
                Assert.False(shell.HasDatabase);
                Assert.Equal(opening, shell.Library.DatabaseText);
                Assert.Equal(opening, shell.DatabaseText);
                shell.Palette.Open("caliber");
                Assert.Equal(opening, shell.Palette.EmptyText);
                shell.Palette.Close();

                // a new load made now waits for the database before the search box offers cartridges
                made = shell.NewLoadAsync();
                Settle();
                Assert.True(shell.HasLoad);
                Assert.False(made.IsCompleted);
                Assert.False(shell.Palette.IsOpen);
            }
            finally { gate.Set(); }
            await ready.WaitAsync(TimeSpan.FromSeconds(10));
            await made.WaitAsync(TimeSpan.FromSeconds(10));
            Settle();
            Assert.False(onUiThread);
            Assert.False(shell.DatabaseLoading);
            Assert.True(shell.HasDatabase);
            Assert.Equal(Loc.T("Library.CartridgesBulletsAndPowdersCome"), shell.Library.DatabaseText);
            Assert.True(shell.Palette.IsOpen);
            Assert.Equal("caliber", shell.Palette.Scope);
        });
    }

    /// <summary>I2: Your entries copies the database when it opens, so asked for while the database
    /// is still being opened it waits and opens with the real one, never with the closed stand-in (whose empty answers
    /// would let a name that hides a library entry through).</summary>
    [Fact]
    public void Your_entries_asked_for_while_the_database_opens_gets_the_real_one()
    {
        HeadlessUi.RunAsync(async () =>
        {
            Loc.Use("en");
            using var shell = new ShellViewModel(new Prefs(), ReloadingDb.Open(""), TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
            using var gate = new ManualResetEventSlim();
            string folder = TestHome.NewFolder("plain-db-entries");
            var ready = shell.OpenDatabaseLater(() => { gate.Wait(); return ReloadingDb.Open(folder); });
            var standIn = shell.Db;
            try
            {
                Settle();
                await shell.OpenEntries();
                Settle();
                Assert.False(shell.Entries.IsOpen);
            }
            finally { gate.Set(); }
            await ready.WaitAsync(TimeSpan.FromSeconds(10));
            Settle();
            Assert.True(shell.Entries.IsOpen);
            Assert.NotSame(standIn, shell.Entries.Library);
            Assert.Same(shell.Db, shell.Entries.Library);
            Assert.True(shell.Entries.Library!.Available);
        });
    }

    /// <summary>A database that cannot be found still ends the wait, with the word that it was not found.</summary>
    [Fact]
    public void A_missing_database_ends_the_wait_and_says_so()
    {
        HeadlessUi.RunAsync(async () =>
        {
            Loc.Use("en");
            using var shell = new ShellViewModel(new Prefs(), ReloadingDb.Open(""), TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
            await shell.OpenDatabaseLater(() => ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"))).WaitAsync(TimeSpan.FromSeconds(10));
            Settle();
            Assert.False(shell.DatabaseLoading);
            Assert.False(shell.HasDatabase);
            Assert.Equal(Loc.T("Library.NoDatabaseFoundPutYour"), shell.Library.DatabaseText);
            Assert.Equal(Loc.T("Shell.TheDatabaseOfGordonsReloading"), shell.DatabaseText);
        });
    }
}
