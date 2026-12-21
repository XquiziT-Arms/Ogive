using Grt.Core;
using Ogive.Core;
using Ogive.Features.Entries;

namespace Ogive.Tests;

/// <summary>Your bullets filtered by maker, then caliber, then weight, each narrowing the next,
/// in the user's units and by size; your powders by maker. The same groups, counts and lists as GMP's Issue282Tests.</summary>
public class BulletPowderFilterTests
{
    static readonly DateTime Noon = new(2026, 12, 16, 12, 0, 0);

    static UserEntry Bullet(string maker, string name, string caliber, double mm, double grain) =>
        DbEntry.Blank("projectile").With("mname", maker).With("pname", name).With("caliber", caliber)
            .With("gdia", mm.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .With("gmass", grain.ToString(System.Globalization.CultureInfo.InvariantCulture));

    static UserEntry Powder(string maker, string name) => DbEntry.Blank("propellant").With("mname", maker).With("pname", name);

    static UserDb Db()
    {
        var user = new UserDb(TestHome.NewFolder("userdb"), () => Noon);
        user.Add("projectile", Bullet("Sierra", "MatchKing 168", ".308", 7.82, 168));
        user.Add("projectile", Bullet("Sierra", "MatchKing 175", ".308", 7.82, 175));
        user.Add("projectile", Bullet("Sierra", "GameKing", ".264", 6.71, 140));
        user.Add("projectile", Bullet("Hornady", "ELD-M 178", ".308", 7.82, 178));
        user.Add("projectile", Bullet("Hornady", "ELD-M 140", ".264", 6.71, 140));
        user.Add("projectile", Bullet("Berger", "Hybrid", ".284", 7.21, 180));
        user.Add("propellant", Powder("Hodgdon", "H4350"));
        user.Add("propellant", Powder("Hodgdon", "H4831SC"));
        user.Add("propellant", Powder("Vihtavuori", "N150"));
        return user;
    }

    static EntriesViewModel View(UserDb user, string table, UnitSet units)
    {
        var view = new EntriesViewModel();
        view.Open(user, units, table);
        return view;
    }

    static void Only(EntriesViewModel v, int filter, params string[] names)
    {
        v.Filters[filter].All = false;
        foreach (var n in names) v.Filters[filter].Choices.Single(c => c.Name == n).IsOn = true;
    }

    static string[] Names(EntriesViewModel v, int filter) => [.. v.Filters[filter].Choices.Select(c => c.Text)];
    static string[] Listed(EntriesViewModel v) => [.. v.Rows.Select(r => r.Entry.Get("pname")).Order(StringComparer.Ordinal)];

    [Fact]
    public void Bullets_by_maker_then_caliber_then_weight_in_imperial()
    {
        var view = View(Db(), "projectile", UnitSet.Imperial);
        Assert.True(view.HasFilters);
        Assert.False(view.IsCartridges);
        Assert.Equal([Loc.T("Entries.Filter.Maker"), Loc.T("Entries.Filter.Caliber"), Loc.T("Entries.Filter.Weight")],
            view.Filters.Select(f => f.Header));
        Assert.Equal(["Berger (1)", "Hornady (2)", "Sierra (3)"], Names(view, 0));
        Assert.Equal(["0.264 in (2)", "0.284 in (1)", "0.308 in (3)"], Names(view, 1));   // by size
        Assert.Equal(["140 gr (2)", "168 gr (1)", "175 gr (1)", "178 gr (1)", "180 gr (1)"], Names(view, 2));

        Only(view, 0, "Sierra");
        Assert.Equal(["GameKing", "MatchKing 168", "MatchKing 175"], Listed(view));
        Assert.Equal(["0.264 in (1)", "0.308 in (2)"], Names(view, 1));   // only Sierra's calibers
        Assert.Equal(["140 gr (1)", "168 gr (1)", "175 gr (1)"], Names(view, 2));

        Only(view, 1, "0.308 in");
        Assert.Equal(["MatchKing 168", "MatchKing 175"], Listed(view));
        Assert.Equal(["168 gr (1)", "175 gr (1)"], Names(view, 2));   // only Sierra's .308 weights
        Only(view, 2, "175 gr");
        Assert.Equal(["MatchKing 175"], Listed(view));
        Assert.Equal(Loc.F("Entries.Filter.Listed", "1"), view.ListedText);
        Assert.Equal("175 gr", view.Filters[2].Summary);

        // every maker again: Berger's .284 was never unticked, so it comes in ticked, and so do the weights that come in
        // with Hornady and Berger; 168 gr stays out, as in GMP
        view.Filters[0].All = true;
        Assert.Equal(["0.264 in (2)", "0.284 in (1)", "0.308 in (3)"], Names(view, 1));
        Assert.Equal(["168 gr (1)", "175 gr (1)", "178 gr (1)", "180 gr (1)"], Names(view, 2));
        Assert.Equal(["ELD-M 178", "Hybrid", "MatchKing 175"], Listed(view));
        foreach (var f in view.Filters) f.All = true;
        Assert.Equal(6, view.Rows.Count);
    }

    [Fact]
    public void Bullets_caliber_and_weight_in_metric()
    {
        var view = View(Db(), "projectile", UnitSet.Metric);
        Assert.Equal(["6.71 mm (2)", "7.21 mm (1)", "7.82 mm (3)"], Names(view, 1));
        Assert.Equal("9.07 g (2)", Names(view, 2)[0]);   // 140 gr
        Only(view, 2, "11.66 g");                          // 180 gr
        Assert.Equal(["Hybrid"], Listed(view));
    }

    [Fact]
    public void A_bullet_without_a_caliber_is_grouped_by_its_diameter_and_one_without_numbers_is_blank()
    {
        var user = new UserDb(TestHome.NewFolder("userdb"), () => Noon);
        user.Add("projectile", Bullet("Lapua", "Scenar", "", 7.82, 0));
        user.Add("projectile", DbEntry.Blank("projectile").With("mname", "").With("pname", "Mystery"));
        var view = View(user, "projectile", UnitSet.Imperial);
        Assert.Equal(["0.308 in (1)", Loc.T("Entries.Filter.Blank") + " (1)"], Names(view, 1));
        Assert.Equal([Loc.T("Entries.Filter.Blank") + " (2)"], Names(view, 2));
        Assert.Equal(["Lapua (1)", Loc.T("Entries.Filter.Blank") + " (1)"], Names(view, 0));
    }

    [Fact]
    public async Task Powders_by_maker_and_each_kind_keeps_its_own_filters_while_open()
    {
        var user = Db();
        var view = View(user, "propellant", UnitSet.Imperial);
        Assert.Single(view.Filters);
        Assert.Equal(["Hodgdon (2)", "Vihtavuori (1)"], Names(view, 0));
        Only(view, 0, "Vihtavuori");
        Assert.Equal(["N150"], Listed(view));
        Assert.Equal($"{Loc.T("Entries.Filter.Maker")}: Vihtavuori", view.Filters[0].Spoken);

        await view.ShowKindCommand.ExecuteAsync(view.Kinds.Single(k => k.Table == "projectile"));
        Assert.Equal(6, view.Rows.Count);
        await view.ShowKindCommand.ExecuteAsync(view.Kinds.Single(k => k.Table == "propellant"));
        Assert.Equal(["N150"], Listed(view));
        view.Open(user, UnitSet.Imperial, "propellant");   // a new opening lists everything
        Assert.Equal(3, view.Rows.Count);
    }

    [Fact]
    public async Task The_changes_for_all_listed_stay_with_cartridges()
    {
        var view = View(Db(), "projectile", UnitSet.Imperial);
        await view.LinkListed();
        Assert.False(view.LinkOpen);
        await view.RemoveSuffixListed();
        Assert.All(view.Rows, r => Assert.Equal("", r.Entry.Get("cippdf")));
    }

    [Fact]
    public void New_groups_come_in_ticked_unless_the_filter_is_built_to_leave_them_out()
    {
        Assert.True(ColumnFilterViewModel.NewGroupsTickedAtFirst);   // GMP; a tester may ask for the other way
        var a = Bullet("A", "a", ".308", 7.82, 150);
        var b = Bullet("B", "b", ".264", 6.71, 140);
        foreach (bool ticked in new[] { true, false })
        {
            var f = new ColumnFilterViewModel("mname", () => { }) { NewGroupsTicked = ticked };
            f.Load([a]);
            f.Load([a, b]);
            Assert.True(f.Accepts(b));                             // nothing was left out: a new group is listed either way
            f.Load([a]);
            f.Choices.Single().IsOn = false;
            f.Load([a, b]);                                        // while something is left out, B turns up
            Assert.Equal(ticked, f.Accepts(b));
            Assert.False(f.Accepts(a));
        }
    }
}
