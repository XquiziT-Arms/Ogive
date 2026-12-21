using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Entries;

namespace Ogive.Tests;

/// <summary>Several of your own entries selected at once, and the Kolbe tag on every tab that
/// runs Kolbe's model.</summary>
public class Round88SeveralTests
{
    static readonly UserEntry Blank = DbEntry.Blank("caliber");

    static UserDb Db(params string[] names)
    {
        var user = new UserDb(TestHome.NewFolder("userdb"), () => new(2026, 12, 14, 12, 0, 0));
        foreach (string n in names) user.Add("caliber", Blank.With("cipname", n).With("standard", "CIP"));
        return user;
    }

    static EntriesViewModel View(UserDb user, List<string>? said = null)
    {
        var view = new EntriesViewModel { Say = t => said?.Add(t), Ask = (_, _, _, _) => throw new InvalidOperationException("nothing to ask") };
        view.Open(user, UnitSet.Metric, "caliber");
        return view;
    }

    static string[] Marked(EntriesViewModel v) => [.. v.Rows.Where(r => r.IsSelected).Select(r => r.Entry.Get("cipname"))];
    static string[] Names(UserDb user) => [.. user.Entries("caliber").Select(e => e.Get("cipname")).Order()];

    [Fact]
    public async Task Toggling_adds_and_drops_rows_and_one_left_opens_in_the_editor()
    {
        var view = View(Db("A", "B", "C", "D"));
        Assert.True(view.HasSelection);
        await view.Toggle(view.Rows[0]);                // the only one stays
        Assert.Equal(["A"], Marked(view));
        Assert.True(view.HasSelection);

        await view.Toggle(view.Rows[2]);
        Assert.Equal(["A", "C"], Marked(view));
        Assert.True(view.HasSeveral);
        Assert.False(view.HasSelection);
        Assert.False(view.NoneSelected);
        Assert.Empty(view.Fields);
        Assert.Equal(Loc.F("Entries.Several.Selected", "2"), view.SeveralText);

        await view.Toggle(view.Rows[0]);
        Assert.Equal(["C"], Marked(view));
        Assert.False(view.HasSeveral);
        Assert.True(view.HasSelection);
        Assert.NotEmpty(view.Fields);

        await view.Toggle(view.Rows[3]);
        await view.Select(view.Rows[3]);                // a plain click on one of them: that one alone
        Assert.Equal(["D"], Marked(view));
        Assert.True(view.HasSelection);
    }

    [Fact]
    public async Task A_stretch_grows_and_shrinks_from_where_it_started()
    {
        var view = View(Db("A", "B", "C", "D xyz"));
        await view.Select(view.Rows[1]);
        await view.ExtendTo(view.Rows[3]);
        Assert.Equal(["B", "C", "D xyz"], Marked(view));
        await view.ExtendBy(-1);
        Assert.Equal(["B", "C"], Marked(view));
        await view.ExtendBy(-1);
        Assert.Equal(["B"], Marked(view));
        Assert.True(view.HasSelection);
        await view.ExtendBy(-1);
        Assert.Equal(["A", "B"], Marked(view));
        await view.ExtendBy(-1);                        // the top: nowhere to go
        Assert.Equal(["A", "B"], Marked(view));
        await view.SelectAll();
        Assert.Equal(4, Marked(view).Length);
        view.Query = "xyz";                              // the list filtered anew starts with one
        Assert.False(view.HasSeveral);
        Assert.Equal(["D xyz"], Marked(view));
    }

    [Fact]
    public async Task Deleting_several_asks_once_and_leaves_the_rest()
    {
        var user = Db("A", "B", "C", "D");
        var said = new List<string>();
        var view = View(user, said);
        int changed = 0;
        view.Changed = () => changed++;
        await view.ExtendTo(view.Rows[2]);
        var asked = new List<string>();
        view.Ask = (title, _, _, _) => { asked.Add(title); return Task.FromResult(false); };
        await view.DeleteSeveral();
        Assert.Equal(4, user.Entries("caliber").Count);
        Assert.Equal(3, Marked(view).Length);

        view.Ask = (title, _, _, _) => { asked.Add(title); return Task.FromResult(true); };
        await view.DeleteSeveral();
        Assert.Equal([Loc.F("Entries.Several.Delete", "3"), Loc.F("Entries.Several.Delete", "3")], asked);
        Assert.Equal(["D"], Names(user));
        Assert.Equal([Loc.F("Entries.Several.Deleted", "3")], said);
        Assert.Equal(1, changed);
        Assert.False(view.HasSeveral);
        Assert.Equal(["D"], Marked(view));
    }

    [Fact]
    public async Task Duplicating_several_copies_each_and_selects_the_copies()
    {
        var user = Db("A", "B", "C");
        var said = new List<string>();
        var view = View(user, said);
        await view.Toggle(view.Rows[2]);
        view.DuplicateSeveral();
        Assert.Equal(["A", "A Copy1", "B", "C", "C Copy1"], Names(user));
        Assert.Equal(["A Copy1", "C Copy1"], Marked(view));
        Assert.True(view.HasSeveral);
        Assert.Equal([Loc.F("Entries.Several.Copied", "2")], said);
    }

    [Fact]
    public async Task Typed_changes_are_asked_about_before_the_selection_grows()
    {
        var view = View(Db("A", "B"));
        view.Name = "typed";
        Assert.True(view.HasEditsToLose);
        view.Ask = (_, _, _, _) => Task.FromResult(false);
        await view.Toggle(view.Rows[1]);
        Assert.Equal(["A"], Marked(view));
        Assert.True(view.HasEditsToLose);
        view.Ask = (_, _, _, _) => Task.FromResult(true);
        await view.Toggle(view.Rows[1]);
        Assert.Equal(["A", "B"], Marked(view));
        Assert.False(view.HasEditsToLose);
        await view.New();
        Assert.False(view.HasSeveral);
        Assert.Empty(Marked(view));
    }

    [Fact]
    public void Every_tab_running_Kolbes_model_has_the_tag()
    {
        using var shell = TestHome.Shell();
        shell.ModelPerTab = false;
        shell.OpenPaths([GmpLoads.Path_(GmpLoads.Examples[0]), GmpLoads.Path_(GmpLoads.Examples[1])]);
        Assert.False(shell.ModelPerTab);
        Assert.All(shell.Tabs, t => Assert.False(t.HasModelTag));
        shell.Bnp1 = true;
        Assert.All(shell.Tabs, t => Assert.Equal(Loc.T("W79Model.TagKolbe"), t.ModelTag));
        shell.OpenPaths([GmpLoads.Path_(GmpLoads.Examples[2])]);
        Assert.True(shell.ActiveTab!.HasModelTag);
        shell.Bnp1 = false;
        Assert.All(shell.Tabs, t => Assert.False(t.HasModelTag));
    }
}
