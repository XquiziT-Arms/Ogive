using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;

namespace Ogive.Tests;

/// <summary>A length read from the file (stored mm × 0.001) and written back (÷ 0.001) is not always
/// the same double: 7.85 mm comes back as 7.849999999999999. So the load's own step in a seating-depth or barrel
/// ladder, a grid's own row and cell, a sensitivity pair's middle cell and an explanation's "this input alone" are the
/// load's own numbers, never ones written back from the base unit.</summary>
public sealed class OwnStepTests
{
    const string Brux = "003 Brux-01 284 Shehane 180 RL16-Lapua 8.5T.grtload";

    /// <summary>The load with one input set to a number in a unit, as a file holding it reads.</summary>
    static XDocument With(string name, string value, string unit)
    {
        var xml = GrtLoadFile.Open(GmpLoads.Path_(Brux)).Snapshot();
        var input = xml.Descendants("input").First(e => (string?)e.Attribute("name") == name);
        input.SetAttributeValue("value", value);
        input.SetAttributeValue("unit", unit);
        return xml;
    }

    static double Stored(XDocument xml, FieldDef f) => new LoadDocument(new XDocument(xml)).GetNumber(f.Section, f.Name);

    static void Same(Simulation want, Simulation got)
    {
        Assert.Equal(want.Result.MuzzleVelocity, got.Result.MuzzleVelocity);
        Assert.Equal(want.Result.MaxPressure, got.Result.MaxPressure);
        Assert.Equal(want.Result.MuzzleTime, got.Result.MuzzleTime);
        Assert.Equal(want.Result.LoadRatio, got.Result.LoadRatio);
        Assert.Equal(want.Result.z, got.Result.z);
        Assert.Equal(want.Result.Points.Count, got.Result.Points.Count);
    }

    /// <summary>Barrel lengths in mm (GMP reads these lengths in mm whatever unit the file names) that come back from
    /// the base unit one bit off and that GMP's engine (stored ÷ 1000) then reads as another barrel. A seating depth
    /// such as 7.85 mm comes back one bit off too, but below 250 mm the engine's ÷ 1000 lands on the same metres, so its
    /// own step never differed in numbers; it is covered by the file's own number (grid and explanation tests).</summary>
    public static TheoryData<string> BadBarrels => new() { "500.5", "508.5", "511.5" };

    [Theory]
    [MemberData(nameof(BadBarrels))]
    public void The_ladders_own_step_is_the_load_as_it_is(string barrel)
    {
        var xml = With("xe", barrel, "mm");
        double own = LadderSweep.OwnValue(xml, LadderAxis.BarrelLength);
        Assert.NotEqual(Stored(xml, Fields.BarrelLength), Stored(LadderSweep.At(xml, LadderAxis.BarrelLength, own), Fields.BarrelLength));
        var settings = new Settings();
        var sweep = LadderSweep.Run(LadderAxis.BarrelLength, xml, settings, [own * 0.98, own, own * 1.02], TestContext.Current.CancellationToken);
        Same(Simulation.Run(xml, LadderSweep.Pinned(xml, settings)), sweep.Points[1].Sim);
        Assert.Equal(own, sweep.LoadValue);
    }

    [Theory]
    [InlineData("7.85")]
    [InlineData("15.79")]
    public void A_grids_own_row_and_cell_are_the_load_as_it_is(string value)
    {
        var ct = TestContext.Current.CancellationToken;
        var settings = new Settings();
        // seating depth across, barrel length down: the own cell of the own row is the load itself
        var xml = With("gdepth", value, "mm");
        xml.Descendants("input").First(e => (string?)e.Attribute("name") == "xe").SetAttributeValue("value", "511.5");
        double depth = LadderSweep.OwnValue(xml, LadderAxis.SeatingDepth), barrel = LadderSweep.OwnValue(xml, LadderAxis.BarrelLength);
        var grid = LadderGrid.Plan(xml, GridAcross.SeatingDepth, GridDown.BarrelLength, [depth * 0.98, depth], [barrel]);
        Same(Simulation.Run(xml, LadderSweep.Pinned(xml, settings)), grid.RunRow(xml, settings, 0, ct)[1].Sim);
        // a barrel length that does not round-trip, down: its own row with the load's own charge
        var barrelXml = With("xe", "508.5", "mm");
        double kg = LadderSweep.OwnValue(barrelXml, LadderAxis.Charge);
        var rows = LadderGrid.Plan(barrelXml, GridAcross.Charge, GridDown.BarrelLength, [kg],
            [LadderSweep.OwnValue(barrelXml, LadderAxis.BarrelLength)]);
        Same(Simulation.RunAt(barrelXml, LadderSweep.Pinned(barrelXml, settings), kg), rows.RunRow(barrelXml, settings, 0, ct)[0].Sim);
    }

    [Fact]
    public void A_sensitivity_pairs_middle_cell_is_the_load_as_it_is()
    {
        var xml = With("gdepth", "7.85", "mm");
        xml.Descendants("input").First(e => (string?)e.Attribute("name") == "xe").SetAttributeValue("value", "508.5");
        var settings = new Settings();
        var now = Simulation.Run(xml, settings);
        var pair = Sensitivity.Pair(xml, now, settings, Fields.SeatingDepth, Fields.BarrelLength, TestContext.Current.CancellationToken);
        Assert.NotNull(pair);
        int mid = Sensitivity.PairSteps.ToList().IndexOf(0);
        Same(Simulation.Run(xml, LadderSweep.Pinned(xml, settings)), pair.Cells[mid, mid]!);
    }

    [Fact]
    public void An_explanations_input_alone_is_the_later_loads_own_number()
    {
        var then = With("gdepth", "8.1", "mm");
        var now = With("gdepth", "7.85", "mm");
        var change = Assert.Single(Explain.Changes(then, now), c => c.Field == Fields.SeatingDepth);
        Assert.Equal(Stored(now, Fields.SeatingDepth), Stored(change.Alone, Fields.SeatingDepth));
    }
}
