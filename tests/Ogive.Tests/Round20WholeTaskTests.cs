using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Shell;
using Ogive.Features.YourData;
using Xunit;

namespace Ogive.Tests;

/// <summary>Whole tasks as a user does them, through the shell and the real sheets (the search box,
/// the boxes, Escape, the commands), each ending in what is on disk and what a second Ogive opened on the same files shows.
/// Brass, Stock, Range days, Notes, History, Backups and Bundles.</summary>
public class Round20WholeTaskTests
{
    /// <summary>A shell whose sheets keep their records in <paramref name="store"/>, with a copy of a GMP example load open.</summary>
    static (ShellViewModel Shell, string Load) Home(SideStore store, string? load = null)
    {
        var shell = TestHome.Shell();
        shell.Brass.Store = shell.Stock.Store = shell.Conditions.Store = shell.Plan.Store = shell.Spreads.Store =
            shell.Explorer.Store = shell.Downrange.Store = shell.YourData.Store = () => store;
        if (load == null)
        {
            load = Path.Combine(TestHome.NewFolder("r20-task-load"), "Task load.grtload");
            File.Copy(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload"), load);
        }
        Assert.True(shell.OpenPath(load, quiet: true));
        return (shell, load);
    }

    static void Run(ShellViewModel shell, string key)
    {
        shell.ShowPalette();
        shell.Palette.Query = Loc.T(key);
        shell.Palette.Items.First(i => i.Title == Loc.T(key)).Run();
    }

    static SideStore NewStore() => new(TestHome.NewFolder("r20-task"));

    [Fact]
    public void Brass_a_lot_made_on_the_sheet_is_there_in_the_next_Ogive_even_after_its_file_is_damaged()
    {
        var store = NewStore();
        var (shell, load) = Home(store);
        Run(shell, "Brass.NewLotAction");
        shell.Brass.Name = "Lapua lot 3";
        shell.Brass.CountText = "100";
        shell.Brass.UseForOpenLoad();
        Assert.True(shell.Escape());
        Assert.False(shell.Brass.IsOpen);
        shell.Dispose();

        var (next, _) = Home(store, load);
        Run(next, "Brass.Title");
        var lot = Assert.Single(next.Brass.Data!.Lots);
        Assert.Equal(("Lapua lot 3", 100), (lot.Name, lot.Count));
        Assert.True(next.Escape());
        next.Dispose();

        // the file is damaged between runs: the sheet opens the last good copy and says so
        File.WriteAllText(store.PathOf(BrassLots.Name), "{ \"lots\": [ { \"name\": ");
        var (third, _) = Home(store, load);
        Run(third, "Brass.Title");
        Assert.Single(third.Brass.Data!.Lots);
        Assert.NotEqual("", third.Brass.FileNote);
        Assert.Contains(Directory.GetFiles(store.Folder), f => Path.GetFileName(f).StartsWith(BrassLots.Name, StringComparison.Ordinal)
            && f != store.PathOf(BrassLots.Name) && f != SideStore.BakOf(store.PathOf(BrassLots.Name)));   // the damaged file, kept beside
        third.Dispose();
    }

    [Fact]
    public void Stock_a_powder_added_from_the_search_box_is_written_undone_redone_and_there_in_the_next_Ogive()
    {
        var store = NewStore();
        var (shell, load) = Home(store);
        Run(shell, "Stock.NewPowderAction");
        Assert.True(shell.Stock.IsOpen);
        shell.Stock.Name = "Jug 1";
        Assert.True(shell.Stock.Commit());
        Assert.Contains(store.Read(Stock.Kind).Data.Items, i => i.Name == "Jug 1");
        shell.Stock.Undo();
        Assert.DoesNotContain(store.Read(Stock.Kind).Data.Items, i => i.Name == "Jug 1");
        shell.Stock.Redo();
        Assert.True(shell.Escape());
        shell.Dispose();

        var (next, _) = Home(store, load);
        Run(next, "Stock.Title");
        Assert.Contains(next.Stock.Data!.Items, i => i.Name == "Jug 1");
        next.Dispose();
    }

    [Fact]
    public void Range_days_a_day_started_from_the_search_box_and_typed_is_written_on_Escape_and_there_in_the_next_Ogive()
    {
        var store = NewStore();
        var (shell, load) = Home(store);
        Run(shell, "RangeDay.NewDayAction");
        Assert.True(shell.Conditions.IsOpen);
        shell.Conditions.Place = "North range";
        Assert.True(shell.Conditions.HasDraft);
        Assert.True(shell.Escape());
        Assert.Equal("North range", Assert.Single(store.Read(RangeDays.Kind).Data.Days).Place);
        shell.Dispose();

        var (next, _) = Home(store, load);
        Run(next, "RangeDay.Title");
        Assert.Equal("North range", Assert.Single(next.Conditions.Data!.Days).Place);
        next.Dispose();
    }

    [Fact]
    public async Task Notes_a_note_written_and_saved_is_in_the_load_when_the_next_Ogive_opens_it()
    {
        var store = NewStore();
        var (shell, load) = Home(store);
        shell.OpenNotes();
        Assert.True(shell.Notes.IsOpen);
        shell.Notes.AddCommand.Execute(null);
        shell.Notes.TitleText = "Seating";
        shell.Notes.BodyText = "touching the lands";
        shell.Notes.Commit();
        await shell.SaveAsync();
        shell.Dispose();

        var (next, _) = Home(store, load);
        next.OpenNotes();
        Assert.Contains(next.Notes.Rows, r => r.Title == "Seating");
        next.Dispose();
    }

    [Fact]
    public async Task History_each_save_is_a_version_and_a_restore_from_the_search_box_puts_the_old_file_back()
    {
        var store = NewStore();
        var (shell, load) = Home(store);
        byte[] opened = File.ReadAllBytes(load);
        shell.OpenNotes();
        shell.Notes.AddCommand.Execute(null);
        shell.Notes.TitleText = "Changed";
        shell.Notes.Commit();
        await shell.SaveAsync();
        Assert.NotEqual(opened, File.ReadAllBytes(load));
        await shell.YourData.Keeping;   // The open's and the save's versions are written off the screen's thread

        Run(shell, "YourData.Action.History");
        Assert.True(shell.YourData.IsOpen);
        shell.YourData.Confirm = (_, _, _, _, _, _) => Task.FromResult("primary");
        Assert.Equal(2, shell.YourData.Versions.Count);
        await shell.YourData.RestoreCommand.ExecuteAsync(shell.YourData.Versions[1]);
        Assert.Equal(opened, File.ReadAllBytes(load));
        await shell.YourData.Keeping;
        Assert.Equal(3, shell.YourData.Versions.Count);   // the restore is a new version; nothing is lost
        shell.Dispose();
    }

    [Fact]
    public async Task Backups_a_lot_deleted_on_the_sheet_comes_back_from_a_backup_made_before()
    {
        var store = NewStore();
        var (shell, _) = Home(store);
        Run(shell, "Brass.NewLotAction");
        shell.Brass.Name = "Keep me";
        Assert.True(shell.Escape());

        Run(shell, "YourData.Action.Backups");
        shell.YourData.Confirm = (_, _, _, _, _, _) => Task.FromResult("primary");
        await shell.YourData.BackUpNowCommand.ExecuteAsync(null);
        var row = Assert.Single(shell.YourData.BackupRows);
        shell.YourData.Close();

        Run(shell, "Brass.Title");
        shell.Brass.DeleteLot();
        Assert.Empty(store.Read(BrassLots.Kind).Data.Lots);
        Assert.True(shell.Escape());

        Run(shell, "YourData.Action.Backups");
        await shell.YourData.RestoreBackupCommand.ExecuteAsync(row);
        Assert.Equal("Keep me", Assert.Single(store.Read(BrassLots.Kind).Data.Lots).Name);
        shell.YourData.Close();
        Run(shell, "Brass.Title");
        Assert.Equal("Keep me", Assert.Single(shell.Brass.Data!.Lots).Name);
        shell.Dispose();
    }

    [Fact]
    public async Task Bundles_a_load_and_its_records_go_out_from_one_Ogive_and_in_to_another_with_nothing_lost()
    {
        var store = NewStore();
        var (shell, load) = Home(store);
        Run(shell, "Brass.NewLotAction");
        shell.Brass.Name = "Travelling lot";
        shell.Brass.UseForOpenLoad();
        Assert.True(shell.Escape());
        Run(shell, "RangeDay.NewDayAction");
        shell.Conditions.Place = "Club range";
        shell.Conditions.LinkOpenLoad();
        Assert.True(shell.Escape());

        string bundle = Path.Combine(TestHome.NewFolder("r20-task-bundle"), "Travelling" + Bundles.Extension);
        Run(shell, "YourData.Action.Bundles");
        shell.YourData.PickSave = (_, _, _, _) => Task.FromResult<string?>(bundle);
        Assert.Equal("", shell.YourData.BundleNote);   // every file was whole
        await shell.YourData.ExportBundleCommand.ExecuteAsync(null);
        Assert.True(File.Exists(bundle));
        shell.Dispose();

        var there = NewStore();
        var other = TestHome.Shell();
        other.Brass.Store = other.Conditions.Store = other.YourData.Store = () => there;
        other.OpenYourData(YourDataViewModel.BundlesTab);
        string folder = TestHome.NewFolder("r20-task-in");
        other.YourData.PickOpen = (_, _, _) => Task.FromResult<string?>(bundle);
        other.YourData.PickFolder = _ => Task.FromResult<string?>(folder);
        other.YourData.Confirm = (_, _, _, _, _, _) => Task.FromResult("primary");
        await other.YourData.ImportBundleCommand.ExecuteAsync(null);

        string imported = Path.Combine(folder, Path.GetFileName(load));
        Assert.Equal(File.ReadAllBytes(load), File.ReadAllBytes(imported));   // the load, byte exact
        Assert.Equal("Travelling lot", Assert.Single(there.Read(BrassLots.Kind).Data.Lots).Name);
        Assert.Equal("Club range", Assert.Single(there.Read(RangeDays.Kind).Data.Days).Place);
        Assert.Equal(Path.GetFullPath(imported), Path.GetFullPath(Assert.Single(there.Read(BrassLots.Kind).Data.Uses).Load.Path));
        other.Dispose();
    }
}
