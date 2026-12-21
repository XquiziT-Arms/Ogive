using System.Globalization;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Canvas;
using Ogive.Features.Entries;

namespace Ogive.Tests;

/// <summary>In Your entries, changing a bullet's tail type to flatbase blanks its
/// three tail sizes (stored as 0, as GMP stores an empty box); opening a flatbase entry that still has sizes keeps them.
/// Ported from GMP's EntryEditorViewModelTests.</summary>
public class FlatbaseTailTests
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly string[] Columns = ["gtailh", "gtaildiaA", "gtaildiaB"];

    static UserEntry Tailed(string type) => DbEntry.Blank("projectile").With("mname", "Kriek").With("pname", "K140")
        .With("gdia", "7.82").With("gmass", "168").With("gtailtype", type).With("gtailh", "4.5")
        .With("gtaildiaA", "6.4").With("gtaildiaB", "7.8");

    static double Size(UserEntryEdit edit, FieldDef f) => LoadEdit.GetBase(edit.Doc, f);

    [Fact]
    public void The_tail_type_changed_to_flatbase_blanks_the_tail_sizes_and_back_leaves_them_blank()
    {
        var edit = new UserEntryEdit("projectile", Tailed("2"));
        Assert.All(UserEntryEdit.TailSizes, f => Assert.NotEqual(0, Size(edit, f)));

        LoadEdit.SetBase(edit.Doc, Fields.TailType, 0);   // Flatbase

        Assert.All(UserEntryEdit.TailSizes, f => Assert.Equal(0, Size(edit, f)));
        Assert.True(edit.Dirty);
        var r = edit.Result();
        Assert.All(Columns, c => Assert.Equal(0, double.Parse(r.Get(c), Inv)));
        LoadEdit.SetBase(edit.Doc, Fields.TailType, 2);   // Boattail again
        Assert.All(UserEntryEdit.TailSizes, f => Assert.Equal(0, Size(edit, f)));
    }

    [Fact]
    public void A_flatbase_entry_with_sizes_keeps_them_when_opened_and_saved_unchanged()
    {
        var edit = new UserEntryEdit("projectile", Tailed("0"));
        Assert.All(UserEntryEdit.TailSizes, f => Assert.NotEqual(0, Size(edit, f)));
        Assert.False(edit.Dirty);
        var r = edit.Result();
        Assert.Equal("4.5", r.Get("gtailh"));
        Assert.Equal("6.4", r.Get("gtaildiaA"));
        Assert.Equal("7.8", r.Get("gtaildiaB"));
        // another change on a flatbase entry does not touch its sizes either
        LoadEdit.SetBase(edit.Doc, Fields.Friction, 1);
        Assert.Equal("4.5", edit.Result().Get("gtailh"));
    }

    [Fact]
    public void A_hollow_base_turned_flatbase_is_blanked_too_and_a_cartridge_or_powder_is_left_alone()
    {
        var edit = new UserEntryEdit("projectile", Tailed("1"));
        LoadEdit.SetBase(edit.Doc, Fields.TailType, 0);
        Assert.All(UserEntryEdit.TailSizes, f => Assert.Equal(0, Size(edit, f)));
        // only a bullet has a tail: the other tables' editors never watch it
        var powder = new UserEntryEdit("propellant", DbEntry.Blank("propellant").With("pname", "P"));
        LoadEdit.SetBase(powder.Doc, Fields.Ba, 0.5);
        Assert.True(powder.Dirty);
    }

    [Fact]
    public void Your_entries_editor_blanks_the_shown_sizes_and_saves_them_as_0()
    {
        var user = new UserDb(TestHome.NewFolder("userdb284"));
        user.Add("projectile", Tailed("2"));
        var view = new EntriesViewModel();
        view.Open(user, UnitSet.Metric, "projectile");
        view.SelectCommand.Execute(Assert.Single(view.Rows));
        FieldViewModel F(FieldDef d) => view.Fields.Single(f => f.Def == d);
        Assert.Equal(4.5, double.Parse(F(Fields.TailLength).Text, NumberStyles.Float, Loc.Culture), 3);

        Assert.True(F(Fields.TailType).Commit("0"));   // Flatbase

        Assert.All(UserEntryEdit.TailSizes, d => Assert.Equal(0, double.Parse(F(d).Text, NumberStyles.Float, Loc.Culture)));
        Assert.True(view.CanSave);
        view.Save();
        var stored = Assert.Single(user.Entries("projectile"));
        Assert.Equal(0, double.Parse(stored.Get("gtailtype"), Inv));
        Assert.All(Columns, c => Assert.Equal(0, double.Parse(stored.Get(c), Inv)));
    }
}
