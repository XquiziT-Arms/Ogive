using Grt.Core;
using Ogive.Core;
using Ogive.Features.Entries;

namespace Ogive.Tests;

/// <summary>Cartridges by standard, type and origin, one link for all listed, "(SAAMI)" off the names, and two
/// cartridges of one name under two standards.</summary>
public class CaliberFilterTests
{
    static readonly DateTime Noon = new(2026, 12, 13, 12, 0, 0);
    static readonly UserEntry Blank = DbEntry.Blank("caliber");

    static UserEntry Cartridge(string name, string org, string type = "", string origin = "", string link = "") =>
        Blank.With("cipname", name).With("standard", org).With("ciptype", type).With("ciporigin", origin).With("cippdf", link);

    static UserDb Db(params UserEntry[] entries)
    {
        var user = new UserDb(TestHome.NewFolder("userdb"), () => Noon);
        foreach (var e in entries) user.Add("caliber", e);
        return user;
    }

    static EntriesViewModel View(UserDb user, List<string>? said = null)
    {
        var view = new EntriesViewModel { Say = t => said?.Add(t) };
        view.Open(user, UnitSet.Metric, "caliber");
        return view;
    }

    static string[] Names(EntriesViewModel v) => [.. v.Rows.Select(r => r.Entry.Get("cipname"))];
    static ColumnFilterViewModel Org(EntriesViewModel v) => v.Filters[0];
    static FilterChoice Of(ColumnFilterViewModel f, string name) => f.Choices.Single(c => c.Name == name);

    [Fact]
    public void The_filters_list_the_values_with_their_counts_and_hide_what_is_unticked()
    {
        var view = View(Db(Cartridge("A", "CIP", "I", "DE"), Cartridge("B", "SAAMI", "", "US"), Cartridge("C", "cip", "II", "US"), Cartridge("D", "")));
        Assert.True(view.HasFilters);
        Assert.Equal(["CIP", "SAAMI", Loc.T("Entries.Filter.Blank")], Org(view).Choices.Select(c => c.Name));
        Assert.StartsWith("CIP (2)", Org(view).Choices[0].Text);
        Assert.Equal(Loc.T("Entries.Filter.All"), Org(view).Summary);
        Assert.True(Org(view).All);

        Of(Org(view), "SAAMI").IsOn = false;
        Assert.Equal(["A", "C", "D"], Names(view));
        Assert.Null(Org(view).All);
        Assert.Equal("2 / 3", Org(view).Summary);
        Of(view.Filters[2], "DE").IsOn = false;      // the filters work together
        Assert.Equal(["C", "D"], Names(view));
        Assert.Equal(Loc.F("Entries.Filter.Listed", "2"), view.ListedText);

        Org(view).All = false;
        Assert.Empty(view.Rows);
        Assert.Equal(Loc.F("Entries.Filter.Listed", "0"), view.EmptyText);   // not "no entries yet"
        Of(Org(view), "SAAMI").IsOn = true;
        Assert.Equal("SAAMI", Org(view).Summary);
        Assert.Equal(["B"], Names(view));
        Org(view).All = true;
        view.Filters[2].All = true;
        Assert.Equal(4, view.Rows.Count);
    }

    [Fact]
    public void The_filters_start_open_each_time()
    {
        var user = Db(Cartridge("A", "CIP"), Cartridge("B", "SAAMI"));
        var view = View(user);
        Of(Org(view), "CIP").IsOn = false;
        Assert.Single(view.Rows);
        view.Open(user, UnitSet.Metric, "propellant");
        Assert.True(view.HasFilters);          // 13.15: the powders' maker
        Assert.Single(view.Filters);
        Assert.False(view.IsCartridges);
        view.Open(user, UnitSet.Metric, "caliber");
        Assert.Equal(2, view.Rows.Count);
    }

    [Fact]
    public async Task One_link_goes_into_every_cartridge_listed_and_no_other()
    {
        const string link = "https://example.org/all.pdf";
        var user = Db(Cartridge("A", "CIP"), Cartridge("B", "SAAMI"), Cartridge("C", "SAAMI", link: "https://example.org/c.pdf"), Cartridge("D", "SAAMI", link: link));
        var view = View(user);
        string asked = "";
        view.Ask = (_, text, _, _) => { asked = text; return Task.FromResult(true); };
        Of(Org(view), "CIP").IsOn = false;

        await view.LinkListed();
        Assert.True(view.LinkOpen);
        Assert.False(view.MainEnabled);
        foreach (var bad in new[] { "", "ftp://example.org/a.pdf", "example.org/a.pdf" })
        {
            view.LinkText = bad;
            await view.UseLink();
            Assert.True(view.LinkOpen);
            Assert.True(view.HasLinkProblem, bad);
            view.LinkText = "x";
            Assert.False(view.HasLinkProblem);
        }
        view.LinkText = "  " + link + " ";
        await view.UseLink();

        Assert.False(view.LinkOpen);
        Assert.Contains(link, asked);
        Assert.Contains(Loc.F("Entries.Filter.LinkReplaces", "1"), asked);
        var links = user.Entries("caliber").ToDictionary(e => e.Get("cipname"), e => e.Get("cippdf"));
        Assert.Equal("", links["A"]);
        Assert.All(new[] { "B", "C", "D" }, n => Assert.Equal(link, links[n]));
        Assert.Equal(["B", "C", "D"], Names(view));   // still filtered
    }

    [Fact]
    public async Task Saying_no_changes_nothing_and_Esc_closes_the_link_first()
    {
        var user = Db(Cartridge("A (SAAMI)", "SAAMI"));
        var view = View(user);
        view.Ask = (_, _, _, _) => Task.FromResult(false);
        await view.RemoveSuffixListed();
        await view.LinkListed();
        view.LinkText = "https://example.org/a.pdf";
        await view.UseLink();
        Assert.Equal("", user.Entries("caliber")[0].Get("cippdf"));
        Assert.Equal("A (SAAMI)", user.Entries("caliber")[0].Get("cipname"));
        await view.LinkListed();
        await view.Close();
        Assert.False(view.LinkOpen);
        Assert.True(view.IsOpen);
    }

    [Fact]
    public async Task The_suffix_comes_off_SAAMI_names_unless_the_bare_one_is_taken()
    {
        var user = Db(Cartridge("A (SAAMI)", "SAAMI"), Cartridge("A", "CIP"), Cartridge("B (SAAMI)", "SAAMI"), Cartridge("B", "SAAMI"), Cartridge("C (SAAMI)", "WildCat"));
        var said = new List<string>();
        var view = View(user, said);
        string asked = "";
        view.Ask = (_, text, _, _) => { asked = text; return Task.FromResult(true); };
        await view.RemoveSuffixListed();
        Assert.Contains(Loc.F("Entries.Filter.SuffixConfirm", "1"), asked);
        Assert.Contains(Loc.F("Entries.Filter.SuffixTaken", "1"), asked);
        // a CIP cartridge of the bare name does not stand in the way; a SAAMI one does
        Assert.Equal(["A|CIP", "A|SAAMI", "B (SAAMI)|SAAMI", "B|SAAMI", "C (SAAMI)|WildCat"],
            user.Entries("caliber").Select(e => e.Get("cipname") + "|" + e.Get("standard")).Order(StringComparer.Ordinal));
        Assert.Contains(Loc.F("Entries.Filter.Done", "1"), said);

        said.Clear();
        asked = "";
        await view.RemoveSuffixListed();   // only the taken one is left
        Assert.Equal("", asked);
        Assert.Equal([Loc.F("Entries.Filter.SuffixTaken", "1")], said);
    }

    [Fact]
    public async Task With_nothing_to_change_it_says_so()
    {
        var said = new List<string>();
        var view = View(Db(Cartridge("A", "CIP")), said);
        view.Ask = (_, _, _, _) => throw new InvalidOperationException("nothing to ask");
        await view.RemoveSuffixListed();
        Assert.Equal([Loc.T("Entries.Filter.Nothing")], said);
    }

    [Fact]
    public async Task A_copy_keeps_its_place_in_the_list_and_its_standard()
    {
        var user = Db(Cartridge("A", "CIP"), Cartridge("A", "SAAMI"));
        var view = View(user);
        Assert.Equal(2, view.Rows.Count);
        var saami = view.Rows.Single(r => r.Entry.Get("standard") == "SAAMI");
        await view.Select(saami);
        Assert.Same(saami, view.Rows.Single(r => r.IsSelected));
        Assert.StartsWith("SAAMI", saami.Detail);
        await view.Duplicate();
        var selected = view.Rows.Single(r => r.IsSelected).Entry;
        Assert.Equal("SAAMI", selected.Get("standard"));
        Assert.NotEqual("A", selected.Get("cipname"));
        Assert.Equal(3, user.Entries("caliber").Count);
    }

    [Fact]
    public async Task A_saved_cartridge_stays_in_sight_though_its_new_standard_was_left_out()
    {
        var user = Db(Cartridge("A", "CIP"), Cartridge("B", "SAAMI"));
        var view = View(user);
        Of(Org(view), "SAAMI").IsOn = false;
        await view.Select(view.Rows.Single());
        view.Extras.Single(x => x.Extra.Column == "standard").Text = "SAAMI";
        view.Save();
        Assert.Equal("SAAMI", user.Entries("caliber").Single(e => e.Get("cipname") == "A").Get("standard"));
        Assert.Equal(["A", "B"], Names(view));
        Assert.Equal("A", view.Rows.Single(r => r.IsSelected).Entry.Get("cipname"));
    }

    [Fact]
    public void A_load_finds_the_entry_of_its_own_standard()
    {
        var user = Db(Cartridge("A", "CIP"), Cartridge("A", "SAAMI"));
        Assert.Equal("SAAMI", UserEntries.Find(user, "caliber", "", "A", "", "SAAMI")!.Get("standard"));
        Assert.Equal("CIP", UserEntries.Find(user, "caliber", "", "A", "", "cip")!.Get("standard"));
        Assert.NotNull(UserEntries.Find(user, "caliber", "", "A", "", "WildCat"));   // a name is enough when no standard fits
        Assert.Null(UserEntries.Find(user, "caliber", "", "B", "", "CIP"));
    }

    [Fact]
    public void An_entry_may_share_a_name_with_another_standard_but_not_its_own()
    {
        var user = Db(Cartridge("A", "CIP"), Cartridge("A", "SAAMI"), Cartridge("B", "SAAMI"));
        var edit = new UserEntryEdit("caliber", Cartridge("A", "SAAMI"), isNew: true);
        Assert.Equal(Loc.T("Entry.Taken.caliber"), edit.Problem(user));
        edit.SetExtra("standard", "WildCat");   // the sheet's Org. box
        Assert.Null(edit.Problem(user));
        edit.Save(user);
        Assert.Equal(4, user.Entries("caliber").Count);
        Assert.Equal(3, user.Entries("caliber").Count(e => e.Get("cipname") == "A"));
        // moving a stored one onto another's standard is refused too
        var moved = new UserEntryEdit("caliber", user.Entries("caliber").Single(e => e.Get("cipname") == "A" && e.Get("standard") == "WildCat"));
        moved.SetExtra("standard", "CIP");
        Assert.Equal(Loc.T("Entry.Taken.caliber"), moved.Problem(user));
    }
}
