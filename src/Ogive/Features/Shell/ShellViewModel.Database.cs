using Grt.Core;
using Ogive.Core;

namespace Ogive.Features.Shell;

/// <summary>The window comes first and the database of Gordon's Reloading Tool opens off the UI thread
/// (it took 0.3–0.5 s at start-up, before anything showed). Until it is there, the Library, the search box and a new
/// load say calmly that it is being opened; a new load waits for it before offering cartridges.</summary>
public sealed partial class ShellViewModel
{
    readonly TaskCompletionSource _databaseReady = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The database is still being opened.</summary>
    public bool DatabaseLoading { get; private set; }

    /// <summary>Opens the database with <paramref name="open"/> on a worker thread and hands it over on the UI thread;
    /// the shell keeps the one it was made with (normally none) until then.</summary>
    public Task OpenDatabaseLater(Func<ReloadingDb> open)
    {
        DatabaseLoading = true;
        ShowLibrary();
        OnPropertyChanged(nameof(DatabaseLoading));
        _ = Task.Run(() =>
        {
            ReloadingDb? db = null;
            try { db = open(); }
            catch (Exception e) when (e is not OutOfMemoryException) { }   // GMP's Open never throws; a finder might
            finally { Post(() => UseDatabase(db)); }   // whatever happened, the wait ends (N1)
        });
        return _databaseReady.Task;
    }

    /// <summary>On the UI thread: the opened database takes the place of the stand-in, and everything that showed its
    /// absence reads again. A shell closed meanwhile closes it at once.</summary>
    void UseDatabase(ReloadingDb? db)
    {
        if (_disposed) { db?.Dispose(); _databaseReady.TrySetResult(); return; }
        if (db != null)
        {
            var old = Db;
            Db = db;
            old.Dispose();
            Ogive.Core.RunCache.DataChanged();   // No run kept from before the database changed is given again
        }
        _counts = null;
        DatabaseLoading = false;
        Library.ShowDatabase(Db.Available);   // the lists stay as they are: a button holding the keys keeps them
        if (Palette.IsOpen) Palette.Refresh();
        foreach (var name in new[] { nameof(DatabaseLoading), nameof(Db), nameof(HasDatabase), nameof(DatabaseName), nameof(DatabasePath), nameof(DatabaseText) })
            OnPropertyChanged(name);
        _databaseReady.TrySetResult();
        if (_whenReady is { } then)
        {
            var (open, asked) = then;
            _whenReady = null;
            if (Session == asked && !AnyOverlay) open();
        }
    }

    (Action Open, LoadSession? Session)? _whenReady;

    /// <summary>Your entries, Auto Fit and powder synthesis copy the database when they open.
    /// Asked for while it is still being opened, the sheet opens as soon as it is there, on the same tab and only if
    /// nothing else opened meanwhile, so it never keeps the stand-in. True when the opening was put off.</summary>
    bool WaitForDatabase(Action open)
    {
        if (!DatabaseLoading) return false;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        _whenReady = (open, Session);
        Say(Loc.T("Shell.OpeningTheDatabase"));
        return true;
    }

    /// <summary>The Library, saying the database is being opened while it is.</summary>
    void ShowLibrary()
    {
        Library.Show(Prefs, Units, _loadsFolder, Db.Available);
        if (DatabaseLoading) Library.DatabaseText = Loc.T("Shell.OpeningTheDatabase");
    }

    /// <summary>A new load made while the database opens waits for it (the search box then offers cartridges).</summary>
    Task WhileDatabaseOpens() => DatabaseLoading ? _databaseReady.Task : Task.CompletedTask;
}
