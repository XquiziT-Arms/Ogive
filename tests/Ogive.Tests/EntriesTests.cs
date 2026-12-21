using System.Globalization;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Entries;

namespace Ogive.Tests;

/// <summary>Your entries: the user's own cartridges, bullets and powders edited away from a load, in GMP's user
/// database and by GMP's rules.</summary>
public class EntriesTests
{
    static readonly ReloadingDb NoLibrary = ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"));
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>A user database holding the first example load's cartridge, bullet and powder.</summary>
    static UserDb Filled(out LoadDocument doc)
    {
        var user = new UserDb(TestHome.NewFolder("userdb"));
        doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        foreach (string table in UserEntries.Tables)
        {
            var (maker, name, lot) = UserEntries.Names(table, doc);
            UserEntries.Save(user, NoLibrary, table, doc, maker, name, lot);
        }
        return user;
    }

    [Theory]
    [InlineData("caliber")]
    [InlineData("projectile")]
    [InlineData("propellant")]
    public void An_entry_opened_and_left_alone_is_not_changed(string table)
    {
        var user = Filled(out _);
        var entry = Assert.Single(user.Entries(table));
        var edit = new UserEntryEdit(table, entry);
        Assert.False(edit.Dirty);
        Assert.True(edit.Result().SameAs(entry));
        Assert.Null(edit.Problem(user));
    }

    [Fact]
    public void Editing_one_value_writes_that_column_only_and_GMP_reads_the_new_value()
    {
        var user = Filled(out _);
        // a raw text GMP would never write itself, and a column Ogive never shows: both must survive to the letter
        var first = Assert.Single(user.Entries("propellant"));
        var odd = user.Update("propellant", first, first.With("Qex", first.Get("Qex") + "0").With("descr", "my note"));
        var edit = new UserEntryEdit("propellant", odd);
        Assert.False(edit.Dirty);

        double ba = edit.Doc.GetNumber("propellant", "Ba");
        LoadEdit.SetBase(edit.Doc, Fields.Ba, ba * 1.03);
        Assert.True(edit.Dirty);
        var stored = edit.Save(user);

        var now = Assert.Single(user.Entries("propellant"));
        Assert.True(now.SameAs(stored));
        Assert.Equal(ba * 1.03, double.Parse(now.Get("Ba"), Inv), 9);
        foreach (var (column, raw) in odd.Fields)
            if (column is not ("Ba" or "mdate" or "mby"))
                Assert.Equal(raw, now.Fields.Single(f => f.Name == column).Raw);

        // GMP's own way of putting the entry into a load gives the edited number
        var load = LoadDocument.CreateEmpty();
        DbEntry.Apply("propellant", now.Get, load);
        Assert.Equal(ba * 1.03, load.GetNumber("propellant", "Ba"), 9);
    }

    [Fact]
    public void A_rename_onto_another_entry_or_to_nothing_is_refused()
    {
        var user = Filled(out var doc);
        var (maker, name, _) = UserEntries.Names("projectile", doc);
        UserEntries.Save(user, NoLibrary, "projectile", new LoadDocument(doc.Snapshot()), maker, name, "second lot");
        Assert.Equal(2, user.Entries("projectile").Count);

        var second = user.Entries("projectile").Single(e => e.Get("lotid") == "second lot");
        var edit = new UserEntryEdit("projectile", second);
        edit.Doc.Set("projectile", "lotid", "");
        Assert.NotNull(edit.Problem(user));
        Assert.Throws<ArgumentException>(() => edit.Save(user));
        edit.Doc.Set("projectile", "lotid", "third lot");
        Assert.Null(edit.Problem(user));
        edit.Doc.Set("projectile", "pname", " ");
        Assert.Equal("Give it a name.", edit.Problem(user));
        Assert.Equal(2, user.Entries("projectile").Count(e => e.Get("pname") == name));
    }

    [Fact]
    public async Task The_view_lists_edits_saves_and_asks_before_it_drops_or_deletes()
    {
        using var shell = TestHome.Shell();
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        foreach (string table in UserEntries.Tables)
        {
            var (maker, name, lot) = UserEntries.Names(table, doc);
            UserEntries.Save(shell.User, NoLibrary, table, doc, maker, name, lot);
        }
        var (bm, bn, _) = UserEntries.Names("projectile", doc);
        UserEntries.Save(shell.User, NoLibrary, "projectile", doc, bm, bn, "lot B");

        await shell.OpenEntries("projectile");
        var view = shell.Entries;
        Assert.True(view.IsOpen && shell.AnyOverlay);
        Assert.Equal(2, view.Rows.Count);
        Assert.Equal("2", view.Kinds.Single(k => k.Table == "projectile").Count);
        Assert.True(view.HasSelection && view.Rows[0].IsSelected);
        Assert.False(view.Dirty);

        // a weight typed in the shown unit lands in GMP's column, in GMP's unit (grains)
        var weight = view.Fields.Single(f => f.Def == Fields.BulletWeight);
        string before = view.Rows[0].Entry.Get("gmass");
        Assert.True(weight.Commit((double.Parse(weight.Text, Inv) + 1).ToString(Inv)));
        Assert.True(view.Dirty);

        // leaving with an edit in hand asks; "Keep editing" stays
        var leaving = view.Select(view.Rows[1]);
        Assert.True(shell.ConfirmOpen);
        shell.Answer("secondary");
        await leaving;
        Assert.True(view.Rows[0].IsSelected && view.Dirty);

        view.Save();
        Assert.False(view.Dirty);
        var saved = shell.User.Entries("projectile").Single(e => DbEntry.Key("projectile", e) == DbEntry.Key("projectile", view.Rows.Single(r => r.IsSelected).Entry));
        Assert.NotEqual(before, saved.Get("gmass"));
        double grains = double.Parse(saved.Get("gmass"), Inv);
        Assert.Equal(Math.Round(new UserEntryEdit("projectile", saved).Doc.GetNumber("projectile", "mp") / 0.06479891, 6), Math.Round(grains, 6));

        // a duplicate name is refused on screen and nothing is written
        var other = view.Rows.Single(r => !r.IsSelected);
        view.Lot = other.Entry.Get("lotid");
        Assert.True(view.HasProblem);
        view.Save();
        Assert.True(view.HasProblem && view.Dirty);
        Assert.Equal(2, shell.User.Entries("projectile").Select(e => DbEntry.Key("projectile", e)).Distinct().Count());
        view.Revert();
        Assert.False(view.Dirty);

        // delete asks; "Keep it" keeps, "Delete" removes
        var asked = view.Delete();
        Assert.True(shell.ConfirmOpen);
        shell.Answer("secondary");
        await asked;
        Assert.Equal(2, shell.User.Entries("projectile").Count);
        asked = view.Delete();
        shell.Answer("primary");
        await asked;
        Assert.Single(shell.User.Entries("projectile"));
        Assert.Single(view.Rows);

        // Escape closes; with nothing unsaved it does not ask
        Assert.True(shell.Escape());
        Assert.False(view.IsOpen || shell.ConfirmOpen);
    }

    [Fact]
    public async Task Escape_with_an_unsaved_edit_asks_first()
    {
        using var shell = TestHome.Shell();
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        var (maker, name, lot) = UserEntries.Names("propellant", doc);
        UserEntries.Save(shell.User, NoLibrary, "propellant", doc, maker, name, lot);
        await shell.OpenEntries("propellant");
        shell.Entries.Name = name + " fitted";
        Assert.True(shell.Entries.Dirty);
        Assert.True(shell.Escape());
        Assert.True(shell.ConfirmOpen && shell.Entries.IsOpen);
        shell.Answer("primary");
        await Task.Yield();
        Assert.False(shell.Entries.IsOpen);
        Assert.Equal(name, Assert.Single(shell.User.Entries("propellant")).Get("pname"));
    }
}
