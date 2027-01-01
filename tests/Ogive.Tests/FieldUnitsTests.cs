using Grt.Core;
using Ogive.Core;
using Ogive.Core.Portable;
using Ogive.Core.Profiles;
using Ogive.Features.Canvas;
using Ogive.Features.Shell;
using U = Grt.Core.UnitCatalog;

namespace Ogive.Tests;

/// <summary>A click on a field's unit switches
/// that field alone, kept in the settings over the rows and the all-switch. Display only.</summary>
public class FieldUnitsTests
{
    static string Load(int i) => GmpLoads.Path_(GmpLoads.Examples[i]);

    static IEnumerable<FieldViewModel> Inputs(ShellViewModel shell) =>
        shell.Canvas.Groups.SelectMany(g => g.Fields).Concat(shell.Canvas.MoreGroups.SelectMany(g => g.Fields));
    static FieldViewModel Input(ShellViewModel shell, FieldDef d) => Inputs(shell).First(f => f.Def == d);

    // ── the units themselves

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Never_chosen_gives_exactly_GMPs_own_set(bool imperial)
    {
        var set = imperial ? UnitSet.Imperial : UnitSet.Metric;
        Assert.Same(set, UnitRows.Build(imperial, null, null));
        Assert.Same(set, UnitRows.Build(imperial, new Dictionary<string, bool>(), new Dictionary<string, string>()));
        Assert.Same(set, UnitRows.Build(imperial, null));
        using var shell = TestHome.Shell();
        shell.SetAllUnits(imperial);
        Assert.Empty(shell.Prefs.UnitFields);
        Assert.Same(set, shell.Units);
    }

    [Fact]
    public void Cycle_on_one_key_leaves_the_others()
    {
        var fields = UnitRows.Cycle("mc", Quantity.Mass, false, null, null);
        Assert.Equal("grain", Assert.Single(fields).Value);
        var set = UnitRows.Build(false, null, fields);
        Assert.Equal(U.Grain, set["mc", Quantity.Mass]);
        Assert.Equal(U.Grain, Format.ChargeUnit(set));
        Assert.Equal(U.Gram, set["mp", Quantity.Mass]);
        Assert.Equal(U.Gram, set[Quantity.Mass]);
        Assert.Equal(U.KilogramPerCubicMetre, set["pc", Quantity.Density]);
        Assert.Equal(U.KilogramPerCubicMetre, set["pcd", Quantity.Density]);
        Assert.Equal(U.Millimetre, set["xe", Quantity.Length]);
        Assert.Equal(U.Bar, set["pMaxZul", Quantity.Pressure]);

        // GMP's own Cycle on the same set gives the same unit
        Assert.Equal(UnitSet.Metric.Cycle("mc", Quantity.Mass)["mc", Quantity.Mass], set["mc", Quantity.Mass]);
    }

    [Fact]
    public void A_field_cycled_back_to_its_rows_unit_has_none_of_its_own()
    {
        var once = UnitRows.Cycle("mc", Quantity.Mass, false, null, null);
        Assert.Empty(UnitRows.Cycle("mc", Quantity.Mass, false, null, once));

        // the case capacity has five units: five clicks come back to grains of water and nothing is kept
        IReadOnlyDictionary<string, string> fields = new Dictionary<string, string>();
        var seen = new List<UnitDef>();
        for (int i = 0; i < U.For(Quantity.Volume).Count(); i++)
        {
            fields = UnitRows.Cycle("casevol", Quantity.Volume, true, null, fields);
            seen.Add(UnitRows.Build(true, null, fields)["casevol", Quantity.Volume]);
        }
        Assert.Equal(U.For(Quantity.Volume).Count(), seen.Distinct().Count());
        Assert.Equal(U.GrainH2O, seen[^1]);
        Assert.Empty(fields);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Density_is_its_own_row(bool imperial)
    {
        var weight = UnitRows.Build(imperial, new Dictionary<string, bool> { [UnitRows.Weight] = !imperial });
        Assert.NotEqual(UnitRows.Build(imperial, null)[Quantity.Mass], weight[Quantity.Mass]);
        Assert.Equal(UnitRows.Build(imperial, null)[Quantity.Density], weight[Quantity.Density]);
        Assert.Equal(UnitRows.Build(imperial, null)["pc", Quantity.Density], weight["pc", Quantity.Density]);

        var density = UnitRows.Build(imperial, new Dictionary<string, bool> { [UnitRows.Density] = !imperial });
        Assert.Equal(imperial ? U.KilogramPerCubicMetre : U.PoundPerCubicFoot, density["pcd", Quantity.Density]);
        Assert.Equal(UnitRows.Build(imperial, null)[Quantity.Mass], density[Quantity.Mass]);
        Assert.Equal(!imperial, UnitRows.Shows(density, UnitRows.Density));
        Assert.Equal(imperial, UnitRows.Shows(density, UnitRows.Weight));
    }

    [Fact]
    public void A_click_on_the_charge_unit_switches_the_charge_alone()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        shell.SetAllUnits(false);
        var labels = Inputs(shell).ToDictionary(f => f.Def, f => f.UnitLabel);
        double charge = shell.Session!.GetBase(Fields.Charge), pc = shell.Session.GetBase(Fields.SolidDensity);
        var input = Input(shell, Fields.Charge);
        Assert.True(input.UnitSwitches);
        Assert.Equal("gr", input.NextUnitLabel);

        input.SwitchUnit();
        Assert.Equal("gr", Input(shell, Fields.Charge).UnitLabel);
        foreach (var f in Inputs(shell).Where(f => f.Def != Fields.Charge)) Assert.Equal(labels[f.Def], f.UnitLabel);
        Assert.Equal("g", Input(shell, Fields.BulletWeight).UnitLabel);
        Assert.Equal(labels[Fields.SolidDensity], Input(shell, Fields.SolidDensity).UnitLabel);
        Assert.Equal(labels[Fields.BulkDensity], Input(shell, Fields.BulkDensity).UnitLabel);
        Assert.Equal("grain", shell.Prefs.UnitFields["mc"]);
        Assert.Equal(1, shell.FieldUnitCount);
        Assert.True(shell.HasFieldUnits);
        Assert.Equal(Loc.F("Units.FieldsOwn", 1), shell.FieldUnitsText);
        // display only: the stored values are as they were
        Assert.Equal(charge, shell.Session.GetBase(Fields.Charge));
        Assert.Equal(pc, shell.Session.GetBase(Fields.SolidDensity));
    }

    [Fact]
    public void A_value_typed_into_a_field_with_its_own_unit_is_read_in_that_unit()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        shell.SetAllUnits(false);
        shell.SwitchFieldUnit(Fields.Charge);
        Assert.True(Input(shell, Fields.Charge).Commit("40"));
        Assert.Equal(U.Grain.ToBase(40), shell.Session!.GetBase(Fields.Charge), 9);
        Assert.True(Input(shell, Fields.BulletWeight).Commit("10"));
        Assert.Equal(U.Gram.ToBase(10), shell.Session.GetBase(Fields.BulletWeight), 9);
    }

    [Fact]
    public void Plain_numbers_choices_and_the_default_note_are_not_switchable()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        foreach (var f in Inputs(shell))
        {
            if (f.Def.Quantity is null || f.Def.Choices != null || f.UnitLabel == Loc.T("Fields.Default"))
                Assert.False(f.UnitSwitches, f.Def.Name);
            else
                Assert.True(f.UnitSwitches, f.Def.Name);
        }
        // a field shown without the shell (no one to keep its unit) has plain text
        Assert.False(new FieldViewModel(Fields.Charge, shell.Session!, shell.Units).UnitSwitches);
    }

    // ── the all-switch and the rows leave field units alone; reset clears them

    [Fact]
    public void The_all_switch_and_the_rows_keep_field_units()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        shell.SetAllUnits(false);
        shell.SwitchFieldUnit(Fields.Charge);          // gr, the rest metric
        shell.SwitchFieldUnit(Fields.SolidDensity);    // g/cm³ (next after kg/m³)
        shell.SwitchFieldUnit(Fields.SolidDensity);    // lb/ft³ for Pc only

        shell.SetAllUnits(true);
        Assert.Equal(2, shell.Prefs.UnitFields.Count);
        Assert.True(shell.AllImperial);                // the field units do not count for the top bar
        Assert.Equal(U.Grain, shell.Units["mc", Quantity.Mass]);

        shell.SetAllUnits(false);
        Assert.Equal(U.Grain, shell.Units["mc", Quantity.Mass]);
        Assert.Equal(U.Gram, shell.Units["mp", Quantity.Mass]);
        Assert.Equal(U.PoundPerCubicFoot, shell.Units["pc", Quantity.Density]);
        Assert.Equal(U.KilogramPerCubicMetre, shell.Units["pcd", Quantity.Density]);
        Assert.Equal("gr", Input(shell, Fields.Charge).UnitLabel);

        shell.SetUnitRow(UnitRows.Weight, true);
        shell.SetUnitRow(UnitRows.Weight, false);
        shell.SetUnitRow(UnitRows.Density, true);
        Assert.Equal(U.PoundPerCubicFoot, shell.Units["pcd", Quantity.Density]);
        shell.SetUnitRow(UnitRows.Density, false);
        Assert.Equal(2, shell.Prefs.UnitFields.Count);
        Assert.True(shell.AllMetric);

        shell.ResetFieldUnitsCommand.Execute(null);
        Assert.Empty(shell.Prefs.UnitFields);
        Assert.False(shell.HasFieldUnits);
        Assert.Same(UnitSet.Metric, shell.Units);
        Assert.Equal("g", Input(shell, Fields.Charge).UnitLabel);
    }

    [Fact]
    public void A_field_unit_change_tells_the_open_screens()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        shell.SetAllUnits(false);
        var heard = new List<string?>();
        shell.PropertyChanged += (_, e) => heard.Add(e.PropertyName);
        shell.SwitchFieldUnit(Fields.Charge);
        Assert.Contains(nameof(ShellViewModel.Units), heard);
        Assert.Contains(nameof(ShellViewModel.FieldUnitCount), heard);
        Assert.Contains(nameof(ShellViewModel.HasFieldUnits), heard);
        // the ladder steps the charge in its own unit
        Assert.Equal("gr", shell.Ladder.From.UnitLabel);
        Assert.True(shell.Ladder.From.UnitSwitches);
    }

    [Fact]
    public void A_click_on_a_ladder_range_unit_switches_the_swept_field()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        shell.SetAllUnits(true);
        Assert.Equal("gr", shell.Ladder.From.UnitLabel);
        Assert.Equal("g", shell.Ladder.From.NextUnitLabel);
        shell.Ladder.Step.SwitchUnit();
        Assert.Equal("g", shell.Prefs.UnitFields["mc"]);
        Assert.Equal("g", shell.Ladder.From.UnitLabel);
        Assert.Equal("g", Input(shell, Fields.Charge).UnitLabel);
        Assert.Equal("gr", Input(shell, Fields.BulletWeight).UnitLabel);
    }

    // ── prefs: saved, cleaned, carried

    [Fact]
    public void Field_units_are_saved_and_read_back_and_bad_ones_are_dropped()
    {
        string file = Path.Combine(TestHome.NewFolder("fields"), "prefs.json");
        var prefs = new Prefs { Imperial = false, UnitFields = new() { ["mc"] = "grain", ["pc"] = "lb/ft3" } };
        prefs.Save(file);
        var back = Prefs.Load(file);
        Assert.Equal(PrefsProblem.None, back.Problem);
        Assert.Equal(2, back.UnitFields.Count);
        Assert.Equal("grain", back.UnitFields["MC"]);   // keys as GMP's UnitSet reads them: any case
        Assert.Same(UnitSet.Metric, UnitRows.Build(back.Imperial, back.UnitChoices));
        var set = UnitRows.Build(back.Imperial, back.UnitChoices, back.UnitFields);
        Assert.Equal(U.Grain, set["mc", Quantity.Mass]);
        Assert.Equal(U.PoundPerCubicFoot, set["pc", Quantity.Density]);

        File.WriteAllText(file, "{ \"Imperial\": false, \"UnitFields\": { \"mc\": \"gr\", \"mp\": \"furlong\", \"\": \"g\", \""
            + new string('k', Prefs.MaxUnitFieldKey + 1) + "\": \"g\" } }");
        var odd = Prefs.Load(file);
        Assert.Equal("grain", Assert.Single(odd.UnitFields).Value);   // "gr" is GMP's grain, kept by its symbol

        File.WriteAllText(file, "{ \"Imperial\": true, \"UnitFields\": null }");
        Assert.Empty(Prefs.Load(file).UnitFields);
        File.WriteAllText(file, "{ \"Imperial\": true }");
        Assert.Empty(Prefs.Load(file).UnitFields);
    }

    [Fact]
    public void Field_units_survive_a_restart()
    {
        string folder = TestHome.NewFolder("restart");
        string file = Path.Combine(folder, "prefs.json");
        var prefs = new Prefs { Imperial = false };
        prefs.Save(file);
        var first = Prefs.Load(file);
        first.UnitFields = UnitRows.Cycle("mc", Quantity.Mass, first.Imperial, first.UnitChoices, first.UnitFields);
        first.Save(file);
        var again = Prefs.Load(file);
        Assert.Equal(U.Grain, UnitRows.Build(again.Imperial, again.UnitChoices, again.UnitFields)["mc", Quantity.Mass]);
    }

    [Fact]
    public void Field_units_travel_with_the_move_file_and_into_a_new_profile()
    {
        Assert.Contains(nameof(Prefs.UnitFields), MoveFile.TravellingSettings);
        var from = new Prefs { Imperial = false, UnitFields = new() { ["mc"] = "grain" } };
        var copy = ProfileService.StartPrefs(from);
        Assert.Equal("grain", copy.UnitFields["mc"]);
        Assert.NotSame(from.UnitFields, copy.UnitFields);
    }

    [Fact]
    public void The_new_words_are_there_in_every_language()
    {
        foreach (var key in new[] { "Units.Row.density", "Units.FieldTip", "Units.FieldSpoken", "Units.FieldsHint", "Units.FieldsOwn", "Units.ResetFields" })
            Assert.NotEqual(key, Loc.T(key));
    }
}
