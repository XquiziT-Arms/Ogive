using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Entries;

namespace Ogive.Tests;

/// <summary>13.18: Your entries' filters stay as the user set them for the run, a new start is
/// All, and "Remember my settings" keeps them for the next start too. Ported from GMP's DbFilterKeepTests.</summary>
public class DbFilterKeepTests
{
    static readonly DateTime Noon = new(2026, 12, 16, 12, 0, 0);

    static UserEntry Cartridge(string name, string org) =>
        DbEntry.Blank("caliber").With("cipname", name).With("standard", org);

    static UserEntry Powder(string maker, string name) =>
        DbEntry.Blank("propellant").With("mname", maker).With("pname", name);

    static UserDb Db()
    {
        var user = new UserDb(TestHome.NewFolder("keepdb"), () => Noon);
        user.Add("caliber", Cartridge("A", "CIP"));
        user.Add("caliber", Cartridge("B", "SAAMI"));
        user.Add("propellant", Powder("Hodgdon", "H1"));
        user.Add("propellant", Powder("Vihtavuori", "N1"));
        return user;
    }

    static EntriesViewModel View(DbFilterPrefs? prefs)
    {
        var view = new EntriesViewModel();
        if (prefs != null) view.KeepFilters(prefs);
        return view;
    }

    static FilterChoice Of(ColumnFilterViewModel f, string name) => f.Choices.Single(c => c.Name == name);
    static int Rows(EntriesViewModel v) => v.Rows.Count;

    [Fact]
    public void Closed_and_opened_again_keeps_the_filters_also_from_another_view()
    {
        var user = Db();
        var prefs = new DbFilterPrefs();
        var view = View(prefs);
        view.Open(user, UnitSet.Metric, "caliber");
        Of(view.Filters[0], "SAAMI").IsOn = false;
        Assert.Equal(1, Rows(view));
        Assert.Equal(["SAAMI"], prefs.Get("caliber.standard"));

        view.Open(user, UnitSet.Metric, "propellant");     // each kind keeps its own
        Assert.Equal(2, Rows(view));
        Of(view.Filters[0], "Hodgdon").IsOn = false;
        view.Open(user, UnitSet.Metric, "caliber");
        Assert.Equal(1, Rows(view));
        Assert.False(Of(view.Filters[0], "SAAMI").IsOn);
        Assert.Equal("CIP", view.Filters[0].Summary);

        var other = View(prefs);                             // a sheet made later starts from the same store
        other.Open(user, UnitSet.Metric, "propellant");
        Assert.Equal(1, Rows(other));
        Assert.Equal(["Vihtavuori"], other.Rows.Select(r => r.Entry.Get("mname")));
    }

    [Fact]
    public void Without_a_store_every_opening_starts_at_All()
    {
        var user = Db();
        var view = View(null);
        view.Open(user, UnitSet.Metric, "caliber");
        Of(view.Filters[0], "SAAMI").IsOn = false;
        view.Open(user, UnitSet.Metric, "caliber");
        Assert.Equal(2, Rows(view));
        Assert.False(view.HasRememberFilters);
    }

    [Fact]
    public void A_new_start_is_All_and_Remember_is_off_at_first()
    {
        var prefs = new Prefs();
        Assert.False(prefs.DbFiltersRemember);
        Assert.Null(prefs.DbFilters);
        var store = new DbFilterPrefs();
        store.Load(prefs.DbFiltersRemember, prefs.DbFilters);
        Assert.False(store.Remember);
        Assert.Empty(store.Get("caliber.standard"));

        // filters saved without Remember (a hand-edited file) are not brought back
        store.Load(false, new Dictionary<string, List<string>> { ["caliber.standard"] = ["SAAMI"] });
        Assert.Empty(store.Get("caliber.standard"));
    }

    [Fact]
    public void Remember_ticked_brings_the_filters_back_at_the_next_start()
    {
        string file = Path.Combine(TestHome.NewFolder("keep-prefs"), "prefs.json");
        var user = Db();
        using (var shell = TestHome.Shell())
        {
            shell.Entries.Open(user, UnitSet.Metric, "caliber");
            Assert.True(shell.Entries.HasRememberFilters);
            shell.DbFilters.Remember = true;
            Assert.True(shell.Prefs.DbFiltersRemember);
            Of(shell.Entries.Filters[0], "SAAMI").IsOn = false;
            Assert.Equal(["SAAMI"], shell.Prefs.DbFilters!["caliber.standard"]);
            shell.Prefs.Save(file);
        }
        var next = Prefs.Load(file);
        Assert.Equal(PrefsProblem.None, next.Problem);
        Assert.True(next.DbFiltersRemember);
        using var again = new Ogive.Features.Shell.ShellViewModel(next, ReloadingDb.Open(Path.Combine(TestHome.NewFolder("db"), "none.db")),
            TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
        Assert.True(again.DbFilters.Remember);
        again.Entries.Open(user, UnitSet.Metric, "caliber");
        Assert.Single(again.Entries.Rows);
        Assert.False(Of(again.Entries.Filters[0], "SAAMI").IsOn);
    }

    [Fact]
    public void Remember_unticked_next_start_is_All_but_this_run_keeps_its_filters()
    {
        var user = Db();
        var prefs = new Prefs { DbFiltersRemember = true, DbFilters = new() { ["caliber.standard"] = ["SAAMI"] } };
        using var shell = new Ogive.Features.Shell.ShellViewModel(prefs, ReloadingDb.Open(Path.Combine(TestHome.NewFolder("db"), "none.db")),
            TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
        shell.Entries.Open(user, UnitSet.Metric, "caliber");
        Assert.Single(shell.Entries.Rows);

        shell.DbFilters.Remember = false;
        Assert.False(shell.Prefs.DbFiltersRemember);
        Assert.Null(shell.Prefs.DbFilters);                 // nothing for the next start
        shell.Entries.Open(user, UnitSet.Metric, "caliber");
        Assert.Single(shell.Entries.Rows);          // the run keeps them
    }

    [Fact]
    public void Prefs_are_told_at_once_only_when_Remember_or_a_kept_filter_changes()
    {
        var store = new DbFilterPrefs();
        int told = 0;
        store.Changed += () => told++;
        store.Set("caliber.standard", ["SAAMI"]);
        Assert.Equal(0, told);                               // not remembered: nothing to save
        store.Remember = true;
        Assert.Equal(1, told);
        store.Set("caliber.standard", ["SAAMI"]);            // the same: no save
        Assert.Equal(1, told);
        store.Set("caliber.standard", ["SAAMI", "CIP"]);
        store.Set("caliber.standard", []);
        Assert.Equal(3, told);
        store.Set("projectile.mname", []);                   // already at All
        Assert.Equal(3, told);
        store.Remember = false;
        Assert.Equal(4, told);
    }

    [Fact]
    public void New_entries_come_in_ticked()
    {
        var user = Db();
        var prefs = new DbFilterPrefs();
        var view = View(prefs);
        view.Open(user, UnitSet.Metric, "propellant");
        Of(view.Filters[0], "Hodgdon").IsOn = false;
        user.Add("propellant", Powder("Alliant", "R1"));
        view.Open(user, UnitSet.Metric, "propellant");
        Assert.True(Of(view.Filters[0], "Alliant").IsOn);
        Assert.False(Of(view.Filters[0], "Hodgdon").IsOn);
        Assert.Equal(2, Rows(view));
    }

    [Fact]
    public void All_clears_the_kept_filter()
    {
        var user = Db();
        var prefs = new DbFilterPrefs();
        var view = View(prefs);
        view.Open(user, UnitSet.Metric, "caliber");
        Of(view.Filters[0], "SAAMI").IsOn = false;
        Assert.NotEmpty(prefs.Get("caliber.standard"));
        view.Filters[0].All = true;
        Assert.Empty(prefs.Get("caliber.standard"));
        prefs.Remember = true;
        Assert.Null(prefs.Saved(true));
        view.Filters[0].All = false;                          // nothing ticked is kept too
        Assert.Equal(["CIP", "SAAMI"], prefs.Saved(true)!["caliber.standard"]);
        Assert.Null(prefs.Saved(false));
    }

    [Fact]
    public void A_bad_filter_list_in_prefs_json_drops_only_the_filters()
    {
        string file = Path.Combine(TestHome.NewFolder("keep-bad"), "prefs.json");
        File.WriteAllText(file, """{ "AllInputsOpen": true, "DbFiltersRemember": true, "DbFilters": [1, 2] }""");
        var prefs = Prefs.Load(file);
        Assert.True(prefs.AllInputsOpen);
        Assert.True(prefs.DbFiltersRemember);
        Assert.Null(prefs.DbFilters);

        string bad = new string('x', Prefs.MaxFilterText + 1);
        var groups = new Dictionary<string, List<string>>
        {
            ["caliber.standard"] = ["SAAMI", "SAAMI", "", bad],
            [""] = ["CIP"],
            [bad] = ["CIP"],
            ["projectile.mname"] = [],
        };
        File.WriteAllText(file, JsonSerializer.Serialize(new { DbFiltersRemember = true, DbFilters = groups }));
        prefs = Prefs.Load(file);
        Assert.Equal(PrefsProblem.Damaged, prefs.Problem);   // fixed, and the file kept beside itself as before
        Assert.Equal(["caliber.standard"], prefs.DbFilters!.Keys);
        Assert.Equal(["SAAMI", ""], prefs.DbFilters["caliber.standard"]);

        Assert.Null(Prefs.CleanFilters(null));
        Assert.Null(Prefs.CleanFilters(new Dictionary<string, List<string>> { ["a"] = [] }));
    }
}
