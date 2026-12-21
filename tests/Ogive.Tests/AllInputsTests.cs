using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Canvas;

namespace Ogive.Tests;

/// <summary>The inputs under "All inputs" are GMP's own: an edit lands in the load exactly as GMP stores it, and the
/// result equals GMP's for a load GMP's document wrote the same value into.</summary>
public class AllInputsTests
{
    static string Example => GmpLoads.Path_(GmpLoads.Examples[0]);

    /// <summary>Every input GMP's engine reads from a load (GrtLoad's Caliber, Gun, Projectile and PropellantKey), bar
    /// the ladder's own and the names.</summary>
    static readonly string[] EngineInputs =
    [
        "caliber/oal", "caliber/caselen", "caliber/casevol", "caliber/Dz", "caliber/Aeff", "caliber/pMaxZul", "caliber/sebert", "caliber/ps",
        "gun/xe", "gun/twistlen", "gun/mgun", "gun/gjump",
        "projectile/mp", "projectile/gdepth", "projectile/glen", "projectile/gtailh", "projectile/gTailDiaA", "projectile/gTailDiaB",
        "projectile/gTailType", "projectile/Dbul", "projectile/gfriction",
        "propellant/Ba", "propellant/Qex", "propellant/k", "propellant/eta", "propellant/a0", "propellant/a1", "propellant/pn",
        "propellant/z1", "propellant/z2", "propellant/pc", "propellant/pcd", "propellant/pt", "propellant/tcc", "propellant/tch", "propellant/mc",
    ];

    [Fact]
    public void Every_input_the_engine_reads_can_be_edited()
    {
        var have = Fields.All.Select(f => f.Section + "/" + f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Equal([], EngineInputs.Where(i => !have.Contains(i)).ToArray());
    }

    public static IEnumerable<TheoryDataRow<string>> MoreFields() =>
        Fields.More.SelectMany(g => g.Fields).Select(f => new TheoryDataRow<string>(f.Section + "/" + f.Name));

    /// <summary>One step on the row, in both unit systems: the load then runs exactly as a load GMP's own document
    /// wrote that stored value into.</summary>
    [Theory]
    [MemberData(nameof(MoreFields))]
    public void A_step_on_the_row_gives_GMPs_result_for_that_value(string key)
    {
        var def = Fields.All.First(f => f.Section + "/" + f.Name == key);
        foreach (bool imperial in new[] { true, false })
        {
            using var session = LoadSession.Open(Example);
            var row = new FieldViewModel(def, session, Format.Units(imperial));
            row.Refresh();
            double before = session.Doc.GetNumber(def.Section, def.Name);
            row.Nudge(def.Choices != null ? -1 : 3);
            double stored = session.Doc.GetNumber(def.Section, def.Name);
            Assert.NotEqual(before, stored);

            var gmpDoc = GrtLoadFile.Open(Example);
            gmpDoc.SetNumber(def.Section, def.Name, stored);
            var gmp = Interior.Run(gmpDoc.Snapshot(), new Settings());
            var ogive = session.RunNow().Result;
            Assert.Equal(gmp.MuzzleVelocity, ogive.MuzzleVelocity);
            Assert.Equal(gmp.MaxPressure, ogive.MaxPressure);
            Assert.Equal(gmp.MuzzleTime, ogive.MuzzleTime);
            Assert.Equal(gmp.z, ogive.z);
            Assert.Equal(gmp.invalidData, ogive.invalidData);
        }
    }

    [Fact]
    public void Stored_units_are_GMPs_whatever_the_display_unit()
    {
        using var session = LoadSession.Open(Example);
        var imperial = Format.Units(true);
        // bore resistance typed in psi is stored in bar; rifle weight typed in pounds is stored in kg
        var friction = new FieldViewModel(Fields.Friction, session, imperial);
        Assert.True(friction.Commit("1450"));
        Assert.Equal(1450 * UnitCatalog.Psi.Factor, session.Doc.GetNumber("projectile", "gfriction"), 9);
        var weight = new FieldViewModel(Fields.RifleWeight, session, imperial);
        Assert.True(weight.Commit("10"));
        Assert.Equal(4.5359237, session.Doc.GetNumber("gun", "mgun"), 9);
        var (w, _) = GrtLoad.Parse(session.Doc.Snapshot());
        Assert.Equal(4.5359237, w.mgun, 9);
        Assert.Equal(1450 * UnitCatalog.Psi.Factor, w.gfriction, 9);
    }

    [Fact]
    public void A_powder_constant_is_stored_as_typed_and_keeps_its_digits_when_untouched()
    {
        using var session = LoadSession.Open(Example);
        string before = session.Text("propellant", "Ba");
        var ba = new FieldViewModel(Fields.Ba, session, Format.Units(true));
        ba.Refresh();
        Assert.True(ba.Commit(ba.Text));   // opened and left alone
        Assert.Equal(before, session.Text("propellant", "Ba"));
        Assert.False(session.Changed);
        Assert.True(ba.Commit("0.5125"));
        var (_, p) = GrtLoad.Parse(session.Doc.Snapshot());
        Assert.Equal(0.5125, p.Ba);
        Assert.False(ba.Commit("fast"));
    }

    [Fact]
    public void A_zero_coefficient_shows_the_engines_default()
    {
        using var session = LoadSession.Open(Example);
        session.SetBase(Fields.ColdCoefficient, 0);
        var row = new FieldViewModel(Fields.ColdCoefficient, session, Format.Units(true));
        row.Refresh();
        Assert.Equal("default", row.UnitLabel);
        Assert.Equal(Solver.DefaultTcc.ToString(System.Globalization.CultureInfo.InvariantCulture), row.Text);
        Assert.True(row.Commit("-0.03"));
        Assert.Equal(-0.03, session.Doc.GetNumber("propellant", "tcc"));
        row.Refresh();
        Assert.Equal("", row.UnitLabel);
        Assert.True(row.Commit(""));   // cleared: the default again
        Assert.Equal(0, session.Doc.GetNumber("propellant", "tcc"));
    }

    [Fact]
    public void The_tail_is_picked_by_name()
    {
        using var session = LoadSession.Open(Example);
        var tail = new FieldViewModel(Fields.TailType, session, Format.Units(true));
        Assert.True(tail.Commit("flat"));
        tail.Refresh();
        Assert.Equal("Flat base", tail.Text);
        Assert.Equal(0, GrtLoad.Parse(session.Doc.Snapshot()).W.gtailtype);
        tail.Nudge(1);
        tail.Nudge(1);
        tail.Nudge(1);   // stops at the last
        tail.Refresh();
        Assert.Equal("Boat tail", tail.Text);
        Assert.Equal(2, GrtLoad.Parse(session.Doc.Snapshot()).W.gtailtype);
        Assert.False(tail.Commit("pointy"));
    }

    [Fact]
    public void Text_inputs_are_written_like_GMPs_and_undo_in_one_step()
    {
        using var session = LoadSession.Open(Example);
        var primer = new TextFieldViewModel(Fields.Primer, session);
        primer.Refresh();
        primer.Text = "CCI BR-2 ";
        Assert.Equal("CCI BR-2", session.Doc.Get("propellant", "primer"));
        Assert.True(session.Changed);
        session.Undo();
        primer.Refresh();
        Assert.NotEqual("CCI BR-2", primer.Text);
    }

    [Fact]
    public void The_section_is_closed_until_asked_for_and_follows_the_load()
    {
        using var shell = TestHome.Shell();
        shell.OpenPath(Example, Features.Shell.Page.Canvas, quiet: true);
        Assert.False(shell.Canvas.ShowAll);
        Assert.Equal(Fields.More.Count, shell.Canvas.MoreGroups.Count);
        var ba = shell.Canvas.MoreGroups.SelectMany(g => g.Fields).First(f => f.Def == Fields.Ba);
        string was = ba.Text;
        shell.Session!.SetBase(Fields.Ba, shell.Session.GetBase(Fields.Ba) + 0.1);
        Assert.NotEqual(was, ba.Text);
    }

    [Fact]
    public void All_inputs_stays_open_or_closed_between_starts()
    {
        string file = Path.Combine(TestHome.NewFolder("prefs"), "prefs.json");
        Assert.False(new Prefs().AllInputsOpen);                       // closed the first time
        using (var shell = TestHome.Shell())
        {
            Assert.False(shell.Canvas.ShowAll);
            shell.Canvas.ToggleAllCommand.Execute(null);
            Assert.True(shell.Prefs.AllInputsOpen);
            shell.Prefs.Save(file);
        }
        var next = Prefs.Load(file);
        Assert.True(next.AllInputsOpen);
        using var again = new Ogive.Features.Shell.ShellViewModel(next, ReloadingDb.Open(Path.Combine(TestHome.NewFolder("db"), "none.db")),
            TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
        Assert.True(again.Canvas.ShowAll);
        again.Canvas.ToggleAllCommand.Execute(null);
        Assert.False(again.Prefs.AllInputsOpen);
    }
}
