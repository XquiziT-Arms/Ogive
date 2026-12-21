using Grt.Core;
using Grt.Engine;
using Ogive.Core;

namespace Ogive.Tests;

/// <summary>The user's own entries are GMP's user database, written and read by GMP's code.</summary>
public class UserEntryTests
{
    static readonly ReloadingDb NoLibrary = ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"));
    static string Load(int i) => GmpLoads.Path_(GmpLoads.Examples[i]);

    [Theory]
    [InlineData("propellant")]
    [InlineData("projectile")]
    [InlineData("caliber")]
    public void A_saved_entry_is_GMPs_entry_of_the_load_and_reads_back_as_saved(string table)
    {
        var user = new UserDb(TestHome.NewFolder("userdb"));
        using var session = LoadSession.Open(Load(0));
        Assert.Equal(EntryState.None, UserEntries.State(user, table, session.Doc));

        var (maker, name, lot) = UserEntries.Names(table, session.Doc);
        var stored = UserEntries.Save(user, NoLibrary, table, session.Doc, maker, name, lot);

        var gmp = DbEntry.EntryFromLoad(table, session.Doc);
        foreach (var (column, value) in DbEntry.FromLoad(table, session.Doc))
            Assert.Equal(gmp.Get(column), stored.Get(column));
        Assert.Single(user.Entries(table));
        Assert.Equal(EntryState.Saved, UserEntries.State(user, table, session.Doc));
        Assert.Single(user.Search(table, name), i => i.User != null);
    }

    [Fact]
    public void A_changed_value_shows_as_differing_and_saving_again_updates_the_one_entry()
    {
        var user = new UserDb(TestHome.NewFolder("userdb"));
        using var session = LoadSession.Open(Load(0));
        var (maker, name, lot) = UserEntries.Names("propellant", session.Doc);
        UserEntries.Save(user, NoLibrary, "propellant", session.Doc, maker, name, lot);

        double ba = session.Doc.GetNumber("propellant", "Ba");
        session.Doc.SetNumber("propellant", "Ba", ba * 1.02);
        Assert.Equal(EntryState.Differs, UserEntries.State(user, "propellant", session.Doc));

        UserEntries.Save(user, NoLibrary, "propellant", session.Doc, maker, name, lot);
        var entry = Assert.Single(user.Entries("propellant"));
        Assert.Equal(ba * 1.02, double.Parse(entry.Get("Ba"), System.Globalization.CultureInfo.InvariantCulture), 9);
        Assert.Equal(EntryState.Saved, UserEntries.State(user, "propellant", session.Doc));
    }

    [Fact]
    public void Saving_under_another_name_adds_an_entry_and_renames_the_load()
    {
        var user = new UserDb(TestHome.NewFolder("userdb"));
        using var session = LoadSession.Open(Load(0));
        var (maker, name, _) = UserEntries.Names("propellant", session.Doc);
        UserEntries.Save(user, NoLibrary, "propellant", session.Doc, maker, name, "");
        UserEntries.Save(user, NoLibrary, "propellant", session.Doc, maker, name + " fitted", "lot 7");
        Assert.Equal(2, user.Entries("propellant").Count);
        Assert.Equal(name + " fitted", session.Text("propellant", "pname"));
        Assert.Equal("lot 7", session.Text("propellant", "lotid"));
        Assert.True(UserEntries.Delete(user, "propellant", maker, name + " fitted", "lot 7"));
        Assert.Single(user.Entries("propellant"));
        Assert.Equal(EntryState.None, UserEntries.State(user, "propellant", session.Doc));
    }

    /// <summary>Picking a user entry fills the load exactly as GMP's DbEntry.Apply does, so the result is GMP's.</summary>
    [Fact]
    public void Picking_a_user_entry_gives_GMPs_result()
    {
        var user = new UserDb(TestHome.NewFolder("userdb"));
        using (var source = LoadSession.Open(Load(0)))
        {
            source.Doc.SetNumber("propellant", "Ba", source.Doc.GetNumber("propellant", "Ba") * 0.97);
            var (maker, name, _) = UserEntries.Names("propellant", source.Doc);
            UserEntries.Save(user, NoLibrary, "propellant", source.Doc, maker, name + " slow", "");
        }
        var item = Assert.Single(user.Search("propellant", "slow"));

        using var session = LoadSession.Open(Load(0));
        session.ApplyFromDatabase(NoLibrary, "propellant", item);
        var ogive = session.RunNow();

        var doc = GrtLoadFile.Open(Load(0));
        DbEntry.Apply("propellant", item.User!.Get, doc);
        var gmp = Interior.Run(doc.Snapshot(), new Settings());
        Assert.Equal(gmp.MuzzleVelocity, ogive.Result.MuzzleVelocity);
        Assert.Equal(gmp.MaxPressure, ogive.Result.MaxPressure);
        Assert.NotEqual(Interior.Run(GrtLoadFile.Open(Load(0)).Snapshot(), new Settings()).MaxPressure, ogive.Result.MaxPressure);
    }

    [Fact]
    public void The_shell_lists_the_users_entries_first_and_marks_the_load()
    {
        using var shell = TestHome.Shell();
        shell.OpenPath(Load(0));
        var powder = shell.Canvas.Groups.Single(g => g.Table == "propellant");
        Assert.Equal("", powder.Badge);

        shell.KeepEntry("propellant");
        Assert.True(shell.Entry.IsOpen);
        Assert.False(shell.Entry.Found);
        shell.Entry.ConfirmCommand.Execute(null);
        Assert.False(shell.Entry.IsOpen);
        Assert.Equal("Yours", powder.Badge);

        shell.Session!.Doc.SetNumber("propellant", "Qex", shell.Session.Doc.GetNumber("propellant", "Qex") * 1.01);
        Assert.Equal("Yours, changed", powder.Badge);

        shell.ShowPalette("propellant");
        Assert.Equal("Your powders", shell.Palette.Items[0].Header);
        shell.Palette.Close();

        shell.KeepEntry("propellant");
        Assert.True(shell.Entry.Found);
        shell.Entry.DeleteCommand.Execute(null);
        Assert.Single(shell.User.Entries("propellant"));   // it asks first
        shell.Answer("primary");
        Assert.Empty(shell.User.Entries("propellant"));
        Assert.Equal("", powder.Badge);
    }
}
