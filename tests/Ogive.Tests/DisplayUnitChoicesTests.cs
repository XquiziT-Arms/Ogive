using Grt.Core;
using Ogive.Core;
using Ogive.Features.Canvas;
using Ogive.Features.Shell;
using U = Grt.Core.UnitCatalog;

namespace Ogive.Tests;

/// <summary>GMP's new display units: Qex in J/g beside kJ/kg, Pc and Pcd in g/cm³ and gr/in³, the bore
/// cross-section in cm². Display only: the load keeps kJ/kg, kg/m³ and mm², and a value typed in a new unit stores the
/// very number typing it in the stored unit gives.</summary>
public class DisplayUnitChoicesTests
{
    static string Load(int i) => GmpLoads.Path_(GmpLoads.Examples[i]);

    static IEnumerable<FieldViewModel> Inputs(ShellViewModel shell) =>
        shell.Canvas.Groups.SelectMany(g => g.Fields).Concat(shell.Canvas.MoreGroups.SelectMany(g => g.Fields));
    static FieldViewModel Input(ShellViewModel shell, FieldDef d) => Inputs(shell).First(f => f.Def == d);

    static ShellViewModel Opened()
    {
        var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        shell.SetAllUnits(false);
        return shell;
    }

    /// <summary>Clicks the field's unit until it shows <paramref name="want"/>.</summary>
    static void ShowIn(ShellViewModel shell, FieldDef f, UnitDef want)
    {
        for (int i = 0; i < 8 && Input(shell, f).UnitLabel != Format.Label(want); i++) shell.SwitchFieldUnit(f);
        Assert.Equal(Format.Label(want), Input(shell, f).UnitLabel);
    }

    [Fact]
    public void Qex_is_switchable_between_kJ_per_kg_and_J_per_g()
    {
        using var shell = Opened();
        var qex = Input(shell, Fields.Qex);
        Assert.Equal("kJ/kg", qex.UnitLabel);
        Assert.True(qex.UnitSwitches);
        string before = qex.Text;
        shell.SwitchFieldUnit(Fields.Qex);
        Assert.Equal("J/g", Input(shell, Fields.Qex).UnitLabel);
        Assert.Equal(before, Input(shell, Fields.Qex).Text);   // the same number
        shell.SwitchFieldUnit(Fields.Qex);
        Assert.Equal("kJ/kg", Input(shell, Fields.Qex).UnitLabel);
        Assert.Empty(shell.Prefs.UnitFields);
        // imperial keeps kJ/kg: J/gr would mix metric and imperial units
        shell.SetAllUnits(true);
        Assert.Equal("kJ/kg", Input(shell, Fields.Qex).UnitLabel);
    }

    [Theory]
    [InlineData("Qex", "J/g", "3912.5", 3912.5)]
    [InlineData("pc", "g/cm3", "1.605", 1605)]
    [InlineData("pcd", "g/cm3", "0.935", 935)]
    [InlineData("Aeff", "cm2", "0.40123", 40.123)]
    public void A_value_typed_in_a_new_unit_stores_the_file_units_number(string name, string unit, string typed, double stored)
    {
        using var shell = Opened();
        var f = Inputs(shell).First(i => i.Def.Name == name).Def;
        ShowIn(shell, f, U.Find(unit)!);
        Assert.True(Input(shell, f).Commit(typed));
        var doc = shell.Session!.Doc;
        Assert.Equal(stored, doc.GetNumber(f.Section, f.Name));   // exact, not 1604.9999999999998
        Assert.Equal(f.FileUnit, doc.UnitOf(f.Section, f.Name));
    }

    [Fact]
    public void Grains_per_cubic_inch_store_kg_per_cubic_metre()
    {
        using var shell = Opened();
        ShowIn(shell, Fields.SolidDensity, U.GrainPerCubicInch);
        Assert.True(Input(shell, Fields.SolidDensity).Commit("400"));
        var doc = shell.Session!.Doc;
        Assert.Equal(400 * 3.9542721014575886, doc.GetNumber("propellant", "pc"), 9);
        Assert.Equal("kg/m3", doc.UnitOf("propellant", "pc"));
        Assert.Equal("gr/in³", Input(shell, Fields.SolidDensity).UnitLabel);
        Assert.Equal(Format.Number(400, 3), Input(shell, Fields.SolidDensity).Text);
    }

    [Fact]
    public void Switching_units_never_changes_the_load()
    {
        using var shell = Opened();
        var doc = shell.Session!.Doc;
        var before = new[] { Fields.Qex, Fields.SolidDensity, Fields.BulkDensity, Fields.BoreArea }
            .Select(f => doc.GetNumber(f.Section, f.Name)).ToArray();
        foreach (var f in new[] { Fields.Qex, Fields.SolidDensity, Fields.BulkDensity, Fields.BoreArea })
            for (int i = 0; i < U.For(f.Quantity!.Value).Count(); i++) shell.SwitchFieldUnit(f);
        var after = new[] { Fields.Qex, Fields.SolidDensity, Fields.BulkDensity, Fields.BoreArea }
            .Select(f => doc.GetNumber(f.Section, f.Name)).ToArray();
        Assert.Equal(before, after);
        Assert.False(shell.Session.Changed);
    }

    [Fact]
    public void A_value_typed_in_the_stored_unit_is_kept_as_typed()
    {
        using var shell = Opened();
        Assert.True(Input(shell, Fields.GrooveDiameter).Commit("7.85"));
        Assert.Equal(7.85, shell.Session!.Doc.GetNumber("caliber", "Dz"));   // not 7.849999999999999
    }

    [Theory]
    [InlineData("cm2", "cm²")]
    [InlineData("g/cm3", "g/cm³")]
    [InlineData("gr/in3", "gr/in³")]
    [InlineData("J/g", "J/g")]
    public void Labels(string symbol, string label) => Assert.Equal(label, Format.Label(U.Find(symbol)!));
}
