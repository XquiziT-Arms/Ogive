using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Shell;
using Ogive.Features.YourData;
using Xunit;

namespace Ogive.Tests;

/// <summary>(code): "Compare with latest" never compares the latest with a leftover (S1), a save's version
/// still queued lands before a restore, not after it (N1), a side file read on the screen's thread waits for a change in
/// hand (N2), and F1 inside Import keeps the files it was reading (N3).</summary>
[Collection("Language")]   // Loc.Use: never beside the tests that read the words (fixes)
public sealed class Review200CodeTests
{
    static void Run(ShellViewModel shell, string key)
    {
        shell.ShowPalette();
        shell.Palette.Query = Loc.T(key);
        shell.Palette.Items.First(i => i.Title == Loc.T(key)).Run();
    }

    static string CopyLoad(string folder, string name)
    {
        string load = Path.Combine(TestHome.NewFolder(folder), name + ".grtload");
        File.Copy(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload"), load);
        return load;
    }

    static async Task SaveWithNote(ShellViewModel shell, string title)
    {
        shell.OpenNotes();
        shell.Notes.AddCommand.Execute(null);
        shell.Notes.TitleText = title;
        shell.Notes.Commit();
        shell.Notes.Close();
        await shell.SaveAsync();
    }

    [Fact]
    public async Task Compare_with_latest_puts_the_latest_beside_the_chosen_version_and_is_off_on_the_latest_row()
    {
        Loc.Use("en");
        var store = new SideStore(TestHome.NewFolder("rv200-cmp"));
        using var shell = TestHome.Shell();
        shell.YourData.Store = () => store;
        string load = CopyLoad("rv200-cmp-load", "Cmp load");
        Assert.True(shell.OpenPath(load, quiet: true));
        await shell.YourData.Keeping;
        foreach (var title in new[] { "One", "Two" })
        {
            await SaveWithNote(shell, title);
            await shell.YourData.Keeping;
        }
        Run(shell, "YourData.Action.History");
        var yd = shell.YourData;
        Assert.Equal(3, yd.Versions.Count);
        var (latest, middle, oldest) = (yd.Versions[0], yd.Versions[1], yd.Versions[2]);
        Assert.True(latest.Latest);

        yd.CompareVersionCommand.Execute(oldest);
        Assert.Equal(YourDataViewModel.CompareTab, yd.Tab);
        string? newestKey = yd.Slots[0].Source?.Key, oldestKey = yd.Slots[1].Source?.Key;
        Assert.NotNull(newestKey);
        Assert.NotNull(oldestKey);
        Assert.NotEqual(newestKey, oldestKey);

        yd.Tab = YourDataViewModel.HistoryTab;
        yd.CompareVersionCommand.Execute(middle);   // the second slot follows the row, the first stays the latest
        Assert.Equal(newestKey, yd.Slots[0].Source?.Key);
        Assert.NotEqual(oldestKey, yd.Slots[1].Source?.Key);
        Assert.NotEqual(newestKey, yd.Slots[1].Source?.Key);
        string? middleKey = yd.Slots[1].Source?.Key;

        // the Latest row: its button is off (the command says so to the button), and run anyway it changes nothing
        yd.Tab = YourDataViewModel.HistoryTab;
        Assert.False(yd.CompareVersionCommand.CanExecute(latest));
        Assert.True(yd.CompareVersionCommand.CanExecute(oldest));
        yd.CompareVersionCommand.Execute(latest);
        Assert.Equal(YourDataViewModel.HistoryTab, yd.Tab);
        Assert.Equal(newestKey, yd.Slots[0].Source?.Key);
        Assert.Equal(middleKey, yd.Slots[1].Source?.Key);
    }

    [Fact]
    public async Task A_saves_version_still_queued_lands_before_a_restore_not_after_it()
    {
        Loc.Use("en");
        var store = new SideStore(TestHome.NewFolder("rv200-keep"));
        using var shell = TestHome.Shell();
        shell.YourData.Store = () => store;
        string load = CopyLoad("rv200-keep-load", "Keep load");
        Assert.True(shell.OpenPath(load, quiet: true));
        await shell.YourData.Keeping;
        byte[] opened = File.ReadAllBytes(load);

        Action? held = null;
        var done = new TaskCompletionSource();
        shell.YourData.KeepWork = w => { held = w; return done.Task; };   // a slow disk: the save's version is still queued
        await SaveWithNote(shell, "Changed");
        byte[] saved = File.ReadAllBytes(load);
        Assert.NotEqual(opened, saved);
        Assert.NotNull(held);

        shell.YourData.KeepWork = w => Task.Run(w);
        Run(shell, "YourData.Action.History");
        shell.YourData.Confirm = (_, _, _, _, _, _) => Task.FromResult("primary");
        var openedRow = shell.YourData.Versions.Last();
        var restoring = shell.YourData.RestoreCommand.ExecuteAsync(openedRow);
        bool released = false;
        void Release() { if (released) return; released = true; held!(); done.SetResult(); }   // the queued save's version is written now
        try
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
            Assert.False(restoring.IsCompleted);           // the restore waits for the keep in hand
            Assert.Equal(saved, File.ReadAllBytes(load));  // and has written nothing yet
        }
        finally { Release(); }   // a failure above must not leave the shell's close waiting on the held keep
        await restoring.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        await shell.YourData.Keeping;
        Assert.Equal(opened, File.ReadAllBytes(load));

        var versions = Assert.Single(LoadHistory.Open(store).Data.Loads).Versions;
        // History's newest entry is the restored file, which is the file on disk
        Assert.Equal(LoadHistory.HowRestored, versions[^1].How);
        Assert.Equal(File.ReadAllBytes(load), LoadHistory.Get(store, versions[^1].Hash));
        Assert.Contains(versions, v => LoadHistory.Get(store, v.Hash) is { } b && b.AsSpan().SequenceEqual(saved));   // the save is kept too
    }

    [Fact]
    public async Task A_read_after_the_file_was_replaced_waits_for_the_change_in_hand()
    {
        // N2: a keep changes the History book on a worker; an import or a backup restore replaced the file meanwhile, and
        // the screen reads the book: the read waits, so it never reads the file again while the change writes it
        var ct = TestContext.Current.CancellationToken;
        var limit = TimeSpan.FromSeconds(30);
        var store = new SideStore(TestHome.NewFolder("rv200-book"));
        var book = LoadHistory.Open(store);
        _ = book.Data;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var worker = Task.Run(() => book.Change(_ => { entered.Set(); release.Wait(limit); }), ct);
        Assert.True(entered.Wait(limit, ct));
        SideStore.Replaced(book.File);
        var reader = Task.Run(() => book.Data, ct);
        var undo = Task.Run(() => book.CanUndo, ct);
        await Task.Delay(300, ct);
        Assert.False(reader.IsCompleted, "the read ran while the change was in hand");
        Assert.False(undo.IsCompleted);
        release.Set();
        Assert.True(await worker.WaitAsync(limit, ct));
        Assert.NotNull(await reader.WaitAsync(limit, ct));
        await undo.WaitAsync(limit, ct);
        // with nothing replaced, a read takes no lock and does not wait
        entered.Reset();
        release.Reset();
        var again = Task.Run(() => book.Change(_ => { entered.Set(); release.Wait(limit); }), ct);
        Assert.True(entered.Wait(limit, ct));
        Assert.NotNull(await Task.Run(() => book.Data, ct).WaitAsync(TimeSpan.FromSeconds(10), ct));
        release.Set();
        Assert.True(await again.WaitAsync(limit, ct));
    }

    [Fact]
    public async Task F1_inside_Import_keeps_its_files_for_when_it_opens_again()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(CopyLoad("rv200-import-load", "Import load"), quiet: true));
        var f = MeasureImportFixtures.Caldwell();
        shell.Imports.Work = fn => Task.FromResult(fn());
        shell.Imports.Post = a => a();
        shell.OpenImport(f.Device, f.Files);
        await shell.Imports.Reading;
        Assert.True(shell.Imports.HasRows);
        long target = shell.Imports.Target!.Id;

        Assert.True(shell.OpenHelpFromSheet());
        Assert.False(shell.Imports.IsOpen);
        Assert.True(shell.Learn.IsOpen);
        shell.Learn.Close();

        shell.OpenImport();   // the Measured page's Import, after reading the help
        await shell.Imports.Reading;
        Assert.Equal(f.Files, shell.Imports.Files);
        Assert.Equal(f.Device, shell.Imports.Device?.Kind.Device);
        Assert.Equal(target, shell.Imports.Target?.Id);
        Assert.True(shell.Imports.HasRows);

        // any other close forgets them, as before
        shell.Imports.Close();
        shell.OpenImport();
        Assert.Empty(shell.Imports.Files);
        shell.Imports.Close();

        // and files dropped on it after F1 are the ones read
        shell.OpenImport(f.Device, f.Files);
        await shell.Imports.Reading;
        Assert.True(shell.OpenHelpFromSheet());
        shell.Learn.Close();
        var other = MeasureImportFixtures.Caldwell();
        shell.OpenImport(other.Device, other.Files);
        Assert.Equal(other.Files, shell.Imports.Files);
        shell.Imports.Close();
    }
}
