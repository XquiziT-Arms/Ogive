using System.Globalization;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Entries;

namespace Ogive.Tests;

/// <summary>Your entries: the columns beyond the load inputs, New and Duplicate, written by GMP's own
/// user-database code, and where the user database is looked for.</summary>
public class EntriesRound8Tests
{
    static readonly ReloadingDb NoLibrary = ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"));
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly DateTime Noon = new(2026, 12, 4, 12, 0, 0);

    static UserDb Fixed(string folder) => new(folder, () => Noon);

    /// <summary>A user database with a fixed clock holding the first example's cartridge, bullet and powder, the
    /// cartridge with drawing columns GMP's designer writes.</summary>
    static UserDb Seeded(string folder)
    {
        var user = Fixed(folder);
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        foreach (string table in UserEntries.Tables)
        {
            var (maker, name, lot) = UserEntries.Names(table, doc);
            UserEntries.Save(user, NoLibrary, table, doc, maker, name, lot);
        }
        var cal = Assert.Single(user.Entries("caliber"));
        user.Update("caliber", cal, cal.With("L0", "50.8").With("alpha", "17.5").With("c_L1", "60.25").With("c_Q", "34.5").With("ciporigin", "somewhere"));
        return user;
    }

    static void CopyFolder(string from, string to)
    {
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
    }

    [Fact]
    public void Every_extra_column_of_every_table_is_one_GMP_has_and_an_untouched_entry_stays_clean()
    {
        var user = Seeded(TestHome.NewFolder("userdb"));
        foreach (string table in UserEntries.Tables)
        {
            var entry = Assert.Single(user.Entries(table));
            var edit = new UserEntryEdit(table, entry);
            Assert.Equal(EntryExtras.Of(table).Count, EntryExtras.Of(table).Select(e => e.Column).Distinct().Count());
            foreach (var x in EntryExtras.Of(table)) Assert.Equal(entry.Get(x.Column), edit.Extra(x.Column));
            Assert.False(edit.Dirty);
            Assert.True(edit.Result().SameAs(entry));
        }
        // the cartridge shows the drawing dimensions of both tabs and the notes
        var caliber = EntryExtras.Of("caliber");
        Assert.Contains(caliber, e => e.Column == "L0" && e.Section == "cartridge");
        Assert.Contains(caliber, e => e.Column == "c_L1" && e.Section == "chamber");
        Assert.Contains(caliber, e => e.Column == "descr" && e.Multiline);
        Assert.DoesNotContain(caliber, e => e.Column is "cipname" or "Pmax" or "cby" or "mby");
        Assert.Contains(EntryExtras.Of("projectile"), e => e.Column == "gUBCS");
    }

    [Fact]
    public void Saving_through_Ogive_writes_the_same_bytes_as_GMPs_own_edit_of_the_same_entry()
    {
        string a = TestHome.NewFolder("ogive"), b = TestHome.NewFolder("gmp");
        Seeded(a);
        CopyFolder(a, b);
        var ogive = Fixed(a);
        var gmp = Fixed(b);

        foreach (string table in UserEntries.Tables)
        {
            // Ogive: the sheet's edit
            var edit = new UserEntryEdit(table, Assert.Single(ogive.Entries(table)));
            edit.SetExtra("descr", "a note\nof two lines");
            if (table == "caliber") edit.SetExtra("L0", "51.5");
            if (table == "projectile") edit.SetExtra("gUBCS", "3000,0.5;2000,0.45");
            if (table == "propellant") LoadEdit.SetBase(edit.Doc, Fields.Temperature, 25);
            edit.Save(ogive);

            // GMP: its editor's way (Apply into a load, edit, Merge, then the text columns), written by UserDb.Update
            var old = Assert.Single(gmp.Entries(table));
            var doc = LoadDocument.CreateEmpty();
            DbEntry.Apply(table, old.Get, doc);
            var before = DbEntry.FromLoad(table, doc);
            if (table == "propellant") LoadEdit.SetBase(doc, Fields.Temperature, 25);
            var merged = DbEntry.Merge(old, before, DbEntry.FromLoad(table, doc)).With("descr", "a note\nof two lines");
            if (table == "caliber") merged = merged.With("L0", "51.5");
            if (table == "projectile") merged = merged.With("gUBCS", "3000,0.5;2000,0.45");
            gmp.Update(table, old, merged);

            Assert.Equal(File.ReadAllBytes(gmp.PathOf(table)), File.ReadAllBytes(ogive.PathOf(table)));
        }
    }

    [Fact]
    public void An_entry_Ogive_writes_is_read_by_GMP_and_the_other_way_round()
    {
        string folder = TestHome.NewFolder("userdb");
        var ogive = Fixed(folder);
        var made = UserEntryEdit.New("propellant");
        made.Doc.Set("propellant", "mname", "Some maker");
        made.Doc.Set("propellant", "pname", "Made in Ogive");
        LoadEdit.SetBase(made.Doc, Fields.Ba, 7.5);
        made.SetExtra("descr", "from Ogive");
        var stored = made.Save(ogive);

        // GMP's own reader parses the file Ogive left, from scratch
        var parsed = UserDbFile.Read(ogive.PathOf("propellant"));
        var entry = Assert.Single(parsed, e => e.Table == "propellant").Entry;
        Assert.True(entry.SameAs(stored));
        Assert.Equal("from Ogive", entry.Get("descr"));
        Assert.Equal(7.5, double.Parse(entry.Get("Ba"), Inv), 9);

        // a second program (GMP) adds an entry of its own; Ogive reads it with the first
        var gmp = Fixed(folder);
        gmp.Add("projectile", DbEntry.Blank("projectile").With("pname", "GMP bullet").With("mname", "GMP maker"));
        var seen = new UserEntryEdit("projectile", Assert.Single(Fixed(folder).Entries("projectile")));
        Assert.Equal("GMP bullet", seen.Names.Name);
        Assert.False(seen.Dirty);
    }

    [Fact]
    public void A_new_entry_needs_a_free_name_and_a_duplicate_takes_the_next_free_copy_name()
    {
        var user = Seeded(TestHome.NewFolder("userdb"));
        var source = Assert.Single(user.Entries("projectile"));

        var fresh = UserEntryEdit.New("projectile");
        Assert.True(fresh.IsNew && fresh.Dirty);
        Assert.Equal("Give it a name.", fresh.Problem(user));
        // the same maker, name and lot as one that exists is refused, as GMP's picker does
        fresh.Doc.Set("projectile", "mname", source.Get("mname"));
        fresh.Doc.Set("projectile", "pname", source.Get("pname"));
        fresh.Doc.Set("projectile", "lotid", source.Get("lotid"));
        Assert.NotNull(fresh.Problem(user));
        Assert.Throws<ArgumentException>(() => fresh.Save(user));
        Assert.Single(user.Entries("projectile"));

        var first = UserEntries.Duplicate(user, "projectile", source);
        var second = UserEntries.Duplicate(user, "projectile", source);
        Assert.EndsWith("Copy1", first.Get("pname"));
        Assert.EndsWith("Copy2", second.Get("pname"));
        Assert.Equal(3, Fixed(user.Folder).Entries("projectile").Select(e => DbEntry.Key("projectile", e)).Distinct().Count());
        // the copy carries every column of the source but its name and stamps
        foreach (var (column, raw) in source.Fields)
            if (column is not ("pname" or "cdate" or "cby" or "mdate" or "mby"))
                Assert.Equal(raw, first.Fields.Single(f => f.Name == column).Raw);
    }

    [Fact]
    public void A_number_is_shown_in_the_chosen_unit_and_stored_in_GMPs()
    {
        var length = EntryExtras.Of("caliber").Single(e => e.Column == "L0");
        var imperial = UnitSet.Imperial;
        string shown = EntryExtras.Show(length, "50.8", imperial);
        Assert.Equal("2.0000", shown);
        Assert.Equal("50.8", EntryExtras.Store(length, shown, imperial));
        Assert.Equal(50.8, double.Parse(EntryExtras.Show(length, "50.8", UnitSet.Metric), Inv), 6);
        Assert.Equal("", EntryExtras.Store(length, "  ", imperial));
        Assert.Null(EntryExtras.Store(length, "long", imperial));
        var angle = EntryExtras.Of("caliber").Single(e => e.Column == "alpha");
        Assert.Equal("17.5", EntryExtras.Store(angle, "17.5", imperial));
        var note = EntryExtras.Of("caliber").Single(e => e.Column == "descr");
        Assert.Equal("any text, 1,2 and all", EntryExtras.Store(note, "any text, 1,2 and all", imperial));
    }

    [Fact]
    public async Task The_view_adds_a_new_entry_and_copies_one_and_does_not_lose_an_unsaved_new_one()
    {
        using var shell = TestHome.Shell();
        foreach (string table in UserEntries.Tables)
        {
            var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
            var (maker, name, lot) = UserEntries.Names(table, doc);
            UserEntries.Save(shell.User, NoLibrary, table, doc, maker, name, lot);
        }
        await shell.OpenEntries("propellant");
        var view = shell.Entries;
        Assert.True(view.IsStored);

        await view.New();
        Assert.True(view.IsNew && view.HasSelection && !view.IsStored && view.Dirty);
        Assert.Single(shell.User.Entries("propellant"));   // nothing is written until it is saved
        view.Save();
        Assert.True(view.HasProblem);                      // no name yet
        // an untouched new entry is dropped without asking
        await view.Select(view.Rows[0]);
        Assert.False(shell.ConfirmOpen);
        Assert.False(view.IsNew);

        await view.New();
        view.Maker = "Maker X";
        view.Name = "Fresh";
        var note = view.Extras.Single(x => x.Extra.Column == "descr");
        note.Text = "my note";
        view.Save();
        Assert.False(view.HasProblem);
        Assert.False(view.IsNew);
        Assert.Equal(2, shell.User.Entries("propellant").Count);
        Assert.Equal("my note", shell.User.Entries("propellant").Single(e => e.Get("pname") == "Fresh").Get("descr"));

        // copy: a stored entry gets "… Copy1" and is selected
        await view.Duplicate();
        Assert.Equal(3, shell.User.Entries("propellant").Count);
        Assert.Contains("Copy1", view.Name);

        // a new entry with something typed asks before it is left
        await view.New();
        view.Name = "Half done";
        var leaving = view.Select(view.Rows[0]);
        Assert.True(shell.ConfirmOpen);
        shell.Answer("secondary");
        await leaving;
        Assert.True(view.IsNew);
    }

    [Fact]
    public async Task Quitting_asks_before_an_entry_with_typed_edits_is_lost()
    {
        using var shell = TestHome.Shell();
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        var (maker, name, lot) = UserEntries.Names("propellant", doc);
        UserEntries.Save(shell.User, NoLibrary, "propellant", doc, maker, name, lot);
        await shell.OpenEntries("propellant");
        Assert.False(shell.MustAskToQuit);

        await shell.Entries.New();
        shell.Entries.Name = "Half done";
        Assert.True(shell.MustAskToQuit);
        var quitting = shell.CanQuitAsync();
        Assert.True(shell.ConfirmOpen);
        shell.Answer("secondary");                     // keep editing
        Assert.False(await quitting);
        Assert.True(shell.Entries.IsOpen && shell.Entries.IsNew);

        quitting = shell.CanQuitAsync();
        shell.Answer("primary");                       // discard
        Assert.True(await quitting);
        Assert.Single(shell.User.Entries("propellant"));
    }

    [Fact]
    public void A_typed_text_that_is_not_a_number_is_not_stored_and_blocks_the_save()
    {
        using var shell = TestHome.Shell();
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        var (_, name, _) = UserEntries.Names("caliber", doc);
        UserEntries.Save(shell.User, NoLibrary, "caliber", doc, "", name, "");
        shell.OpenEntries("caliber");
        var view = shell.Entries;
        var l0 = view.Extras.Single(x => x.Extra.Column == "L0");
        l0.Text = "twelve";
        Assert.True(l0.Invalid && view.HasProblem);
        l0.Text = "12.5";
        Assert.False(l0.Invalid);
        Assert.True(view.Dirty);
        view.Save();
        Assert.False(view.HasProblem);
        Assert.Equal(shell.Imperial ? 12.5 * 25.4 : 12.5, double.Parse(shell.User.Entries("caliber").Single().Get("L0"), Inv), 9);
    }

    // ── where the user database is looked for ────────────────────────────────────────────────────────────────

    static string Tables(string folder)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "propellant.xml"), "<x/>");
        return folder;
    }

    static string GmpFolder(string root, string name, bool withData)
    {
        string dir = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        File.WriteAllText(Path.Combine(dir, "GRTMultiPlatform.exe"), "");
        if (withData) Tables(Path.Combine(dir, UserDb.PortableFolderName));
        else Directory.CreateDirectory(Path.Combine(dir, UserDb.PortableFolderName));
        return dir;
    }

    [Fact]
    public void The_user_folder_is_looked_for_explicit_then_chosen_then_beside_Ogive_then_in_a_portable_GMP_then_installed()
    {
        string root = TestHome.NewFolder("pc");
        string ogive = Directory.CreateDirectory(Path.Combine(root, "Downloads", "Ogive-0.11.1", "Ogive")).FullName;
        string installed = Tables(Path.Combine(root, "AppData", "GRTMultiPlatform"));
        string home = Path.Combine(root, "home");

        // nothing near Ogive: GMP's folder on this computer
        var c = UserFolders.Locate(null, null, ogive, installed, home);
        Assert.Equal((installed, UserFolderSource.Installed, null), (c.Folder, c.Source, c.SkippedChoice));

        // a portable GMP unzipped beside Ogive's folder, with its entries: found before the installed folder
        string portable = GmpFolder(Path.Combine(root, "Downloads"), "GMP-portable", withData: true);
        c = UserFolders.Locate(null, null, ogive, installed, home);
        Assert.Equal((Path.Combine(portable, UserDb.PortableFolderName), UserFolderSource.PortableGmp), (c.Folder, c.Source));

        // a UserData folder beside Ogive itself comes first
        string beside = Tables(Path.Combine(ogive, UserDb.PortableFolderName));
        c = UserFolders.Locate(null, null, ogive, installed, home);
        Assert.Equal((beside, UserFolderSource.BesideOgive), (c.Folder, c.Source));

        // a folder the user chose beats all of them; either a GMP folder or its user folder works
        string chosen = GmpFolder(Path.Combine(root, "elsewhere"), "GMP", withData: true);
        c = UserFolders.Locate(null, chosen, ogive, installed, home);
        Assert.Equal((Path.Combine(chosen, UserDb.PortableFolderName), UserFolderSource.Chosen), (c.Folder, c.Source));
        c = UserFolders.Locate(null, Path.Combine(chosen, UserDb.PortableFolderName), ogive, installed, home);
        Assert.Equal(UserFolderSource.Chosen, c.Source);

        // an explicit folder is the only place
        c = UserFolders.Locate("/named/folder", chosen, ogive, installed, home);
        Assert.Equal(("/named/folder", UserFolderSource.Explicit), (c.Folder, c.Source));
    }

    [Fact]
    public void A_chosen_folder_that_lost_its_database_is_skipped_and_said_so()
    {
        string root = TestHome.NewFolder("pc");
        string ogive = Directory.CreateDirectory(Path.Combine(root, "Downloads", "Ogive")).FullName;
        string installed = Tables(Path.Combine(root, "AppData", "GRTMultiPlatform"));
        string gone = Path.Combine(root, "unplugged", "GMP");
        var c = UserFolders.Locate(null, gone, ogive, installed, Path.Combine(root, "home"));
        Assert.Equal((installed, UserFolderSource.Installed, gone), (c.Folder, c.Source, c.SkippedChoice));

        string notGmp = Directory.CreateDirectory(Path.Combine(root, "Photos")).FullName;
        Assert.Null(UserFolders.Resolve(notGmp));
        Assert.Null(UserFolders.Resolve(""));
        Assert.Null(UserFolders.Resolve(null));
        Assert.Null(UserFolders.Resolve(gone));
    }

    [Fact]
    public void A_portable_GMP_with_an_empty_UserData_is_used_only_when_nothing_else_holds_entries()
    {
        string root = TestHome.NewFolder("pc");
        string ogive = Directory.CreateDirectory(Path.Combine(root, "Downloads", "Ogive")).FullName;
        string portable = GmpFolder(Path.Combine(root, "Downloads"), "GMP-new", withData: false);
        string emptyInstalled = Path.Combine(root, "AppData", "none");
        var c = UserFolders.Locate(null, null, ogive, emptyInstalled, Path.Combine(root, "home"));
        Assert.Equal((Path.Combine(portable, UserDb.PortableFolderName), UserFolderSource.PortableGmp), (c.Folder, c.Source));
        string installed = Tables(Path.Combine(root, "AppData", "GRTMultiPlatform"));
        c = UserFolders.Locate(null, null, ogive, installed, Path.Combine(root, "home"));
        Assert.Equal(UserFolderSource.Installed, c.Source);
    }

    [Fact]
    public void The_library_is_looked_for_in_the_chosen_GMP_first()
    {
        string root = TestHome.NewFolder("pc");
        string ogive = Directory.CreateDirectory(Path.Combine(root, "Downloads", "Ogive")).FullName;
        string chosen = GmpFolder(TestHome.NewFolder("far-away"), "GMP", withData: true);
        string plain = ReloadingDb.PlainFolder(Path.Combine(chosen, UserDb.PortableFolderName));
        Directory.CreateDirectory(plain);
        File.WriteAllText(Path.Combine(plain, "propellant.xml"), "<x/>");
        var found = Database.Candidates(null, ogive, null, chosen).ToList();
        Assert.Equal(plain, found[0]);
        Assert.Equal(Path.Combine(chosen, Database.FileName), found[1]);
        Assert.DoesNotContain(plain, Database.Candidates(null, ogive, null, null));
    }

    [Fact]
    public void The_choice_is_remembered_between_runs()
    {
        string file = Path.Combine(TestHome.NewFolder("prefs"), "prefs.json");
        var prefs = new Prefs { ChosenDatabase = "/some/GMP" };
        prefs.Save(file);
        Assert.Equal("/some/GMP", Prefs.Load(file).ChosenDatabase);
        Assert.Equal("", new Prefs().ChosenDatabase);
    }

    [Fact]
    public void Choose_database_refuses_a_folder_without_one_and_swaps_to_one_with_entries()
    {
        using var shell = TestHome.Shell();
        string before = shell.User.Folder;
        string empty = TestHome.NewFolder("nothing");
        Assert.False(shell.UseDatabase(empty));
        Assert.Contains(empty, shell.Toast);
        Assert.Equal(before, shell.User.Folder);
        Assert.Equal("", shell.Prefs.ChosenDatabase);

        string chosen = GmpFolder(TestHome.NewFolder("elsewhere"), "GMP", withData: false);
        var other = new UserDb(Path.Combine(chosen, UserDb.PortableFolderName));
        other.Add("caliber", DbEntry.Blank("caliber").With("cipname", "Elsewhere cartridge"));
        Assert.True(shell.UseDatabase(chosen));
        Assert.Equal(other.Folder, shell.User.Folder);
        Assert.Equal(chosen, shell.Prefs.ChosenDatabase);
        Assert.Contains("1", shell.Library.OwnText);

        shell.OpenEntries("caliber");
        Assert.Equal("Elsewhere cartridge", Assert.Single(shell.Entries.Rows).Title);
        Assert.Contains(other.Folder, shell.Entries.SourceText);
    }
}
