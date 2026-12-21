using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Ladder;

namespace Ogive.Tests;

/// <summary>GMP's BNP1 ladder compares every step with the model of Gordon's Reloading Tool
/// since (<c>LadderDriver.Compute</c> fills <c>LadderStep.Compare</c>); Ogive's ladder rows carry the same
/// comparison, to the bit. GMP's saved ladder is a charge ladder only, so the other axes never read it.</summary>
public sealed class Round12LadderCompareTests
{
    const string Brux = "003 Brux-01 284 Shehane 180 RL16-Lapua 8.5T.grtload";   // laddercnt 5, even steps
    const string Custom = "083 6Step.grtload";                                     // laddercnt 6, own <laddersteps>

    static XDocument Xml(string name) => GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
    static EngineModel Model() => new(Path.Combine(TestHome.NewFolder("store"), "bnp1-powders.json"));

    /// <summary>GMP's own settings for BNP1 with "compare", as CompareGordonTests builds them.</summary>
    static Settings Gmp(bool compare)
    {
        var store = Bnp1PowderStore.Load(Path.Combine(TestHome.NewFolder("gmp-store"), "bnp1-powders.json"));
        var settings = new Settings { Model = InteriorModel.Bnp1, Bnp1Powder = store.Resolve, Bnp1HeatLoss = 1, Bnp1Covolume = true, CompareGrt = compare };
        store.SeedSettings = settings;
        return settings;
    }

    static bool Ok(Result r) => !(r.invalidData || r.invalidPressure || r.invalidPropellant);

    static void Same(Result gmp, Result ours)
    {
        Assert.Equal(gmp.MuzzleVelocity, ours.MuzzleVelocity);
        Assert.Equal(gmp.MaxPressure, ours.MaxPressure);
        Assert.Equal(gmp.MuzzleTime, ours.MuzzleTime);
        Assert.Equal(gmp.BulletLeadTime10Pmax, ours.BulletLeadTime10Pmax);
        Assert.Equal(gmp.LoadRatio, ours.LoadRatio);
        Assert.Equal(gmp.z, ours.z);
        Assert.Equal(gmp.Points.Count, ours.Points.Count);
        Assert.Equal(gmp.ModelLabel, ours.ModelLabel);
    }

    static void SameCompare(Result? gmp, Simulation? ours)
    {
        if (gmp is null) { Assert.Null(ours); return; }
        Assert.NotNull(ours);
        Assert.False(ours.Bnp1);
        Same(gmp, ours.Result);
    }

    [Theory]
    [InlineData(Brux)]
    [InlineData(Custom)]
    public void Every_saved_step_is_compared_as_GMPs_ladder_compares_it(string name)
    {
        var xml = Xml(name);
        var gmp = LadderDriver.Compute(xml, Gmp(true));
        Assert.NotEmpty(gmp.Steps);
        Assert.Contains(gmp.Steps, st => st.Compare != null);   // the loads have numbers in both models

        var charges = LadderSweep.SavedCharges(xml)!;
        var sweep = LadderSweep.Run(xml, Model().Build(true, 1, true, compare: true), charges, TestContext.Current.CancellationToken, compare: true);
        Assert.Equal(gmp.Steps.Count + 1, sweep.Points.Count);
        for (int i = 0; i < gmp.Steps.Count; i++)
        {
            var step = gmp.Steps[gmp.Steps.Count - 1 - i];
            Assert.Equal(step.ChargeKg, sweep.Points[i].Value);
            Same(step.Result, sweep.Points[i].Sim.Result);
            SameCompare(step.Compare, sweep.Points[i].Gordon);
        }
        Same(gmp.Main, sweep.Points[^1].Sim.Result);
        SameCompare(gmp.Compare, sweep.Points[^1].Gordon);
    }

    [Fact]
    public void A_range_of_the_users_own_is_compared_step_for_step_as_GMPs_RunAt_in_both_models()
    {
        var xml = Xml(Brux);
        var gmp = Gmp(true);
        double mc = GrtLoad.Parse(xml).P.mc;
        var charges = LadderSweep.Charges(mc * 0.9, mc * 1.06, 7);
        var sweep = LadderSweep.Run(LadderAxis.Charge, xml, Model().Build(true, 1, true, compare: true), charges, TestContext.Current.CancellationToken, compare: true);
        for (int i = 0; i < charges.Count; i++)
        {
            var bnp1 = LadderDriver.RunAt(xml, gmp with { Model = InteriorModel.Bnp1 }, charges[i]);
            var grt = LadderDriver.RunAt(xml, gmp with { Model = InteriorModel.Grt }, charges[i]);
            Same(bnp1, sweep.Points[i].Sim.Result);
            SameCompare(Ok(bnp1) && Ok(grt) ? grt : null, sweep.Points[i].Gordon);
        }
    }

    [Fact]
    public void Nothing_is_compared_with_the_switch_off_in_GRT_mode_or_outside_the_ladder_page()
    {
        var xml = Xml(Brux);
        var charges = LadderSweep.SavedCharges(xml)!;
        var model = Model();
        var ct = TestContext.Current.CancellationToken;
        Assert.All(LadderSweep.Run(xml, model.Build(true, 1, true), charges, ct, compare: true).Points, p => Assert.Null(p.Gordon));
        Assert.All(LadderSweep.Run(xml, model.Build(false, 1, true, compare: true), charges, ct, compare: true).Points, p => Assert.Null(p.Gordon));
        Assert.All(LadderSweep.Run(xml, model.Build(true, 1, true, compare: true), charges, ct).Points, p => Assert.Null(p.Gordon));
        // GMP agrees: no compare data without BNP1 and the switch
        Assert.All(LadderDriver.Compute(xml, Gmp(false)).Steps, st => Assert.Null(st.Compare));
        Assert.All(LadderDriver.Compute(xml, new Settings { CompareGrt = true }).Steps, st => Assert.Null(st.Compare));
    }

    /// <summary>GMP's canvas typing the step's value into the load (<see cref="GmpCanvas"/>), not Ogive's
    /// <see cref="LadderSweep.At"/>.</summary>
    static XDocument GmpTyped(XDocument xml, LadderAxis axis, double value) => axis == LadderAxis.BarrelLength
        ? GmpCanvas.Typed(xml, "gun", "xe", value) : GmpCanvas.Typed(xml, "projectile", "gdepth", value);

    /// <summary>The load with its own length set to a number the base unit does not give back as it was (7.85 mm comes back
    /// 7.849999999999999; 508.5 mm reaches GMP's engine as another barrel), and with
    /// <paramref name="seeded"/> a powder that is not in the book, so BNP1 seeds it (the pinned resolver's path).</summary>
    static XDocument Case(LadderAxis axis, bool seeded)
    {
        var xml = Xml(Brux);
        string name = axis == LadderAxis.SeatingDepth ? "gdepth" : "xe", value = axis == LadderAxis.SeatingDepth ? "7.85" : "508.5";
        xml.Descendants("input").First(e => (string?)e.Attribute("name") == name).SetAttributeValue("value", value);
        if (seeded)
            xml.Descendants("propellant").First().Elements("input")
                .First(e => (string?)e.Attribute("name") == "pname").SetAttributeValue("value", "Ogive%20ladder%20seed");
        return xml;
    }

    [Theory]
    [InlineData(LadderAxis.SeatingDepth, false)]
    [InlineData(LadderAxis.BarrelLength, false)]
    [InlineData(LadderAxis.SeatingDepth, true)]
    [InlineData(LadderAxis.BarrelLength, true)]
    public void A_seating_depth_or_barrel_step_is_compared_as_GMP_compares_the_load_with_that_value(LadderAxis axis, bool seeded)
    {
        var xml = Case(axis, seeded);
        double own = LadderSweep.OwnValue(xml, axis);
        var values = new[] { own * 0.97, own, own * 1.03 };
        var sweep = LadderSweep.Run(axis, xml, Model().Build(true, 1, true, compare: true), values, TestContext.Current.CancellationToken, compare: true);
        // GMP: the load open on its canvas runs first (a powder not in the book is seeded from it); the load's own value
        // is the load as it is, nothing typed. Every other step runs with the powder GMP's resolver gives for the load as
        // it is, as GMP's ladder resolves it (LadderDriver hands the engine the load itself and moves the charge after):
        // GMP keeps a seed per load, so a typed barrel would be seeded anew, fitted to that barrel (ladders).
        var gmp = Gmp(true);
        var canvas = Interior.RunBoth(xml, gmp);
        Assert.Equal(seeded, canvas.Item1.ModelLabel.Contains("seeded", StringComparison.Ordinal));
        var powder = gmp.Bnp1Powder!(xml);
        var step = gmp with { Bnp1Powder = _ => powder };
        for (int i = 0; i < values.Length; i++)
        {
            var (bnp1, grt) = values[i] == own ? canvas : Interior.RunBoth(GmpTyped(xml, axis, values[i]), step);
            Same(bnp1, sweep.Points[i].Sim.Result);
            SameCompare(Ok(bnp1) && Ok(grt) ? grt : null, sweep.Points[i].Gordon);
        }
        Assert.Equal(seeded, sweep.Points[1].Sim.Seeded);
    }

    /// <summary>Gap 2: GMP saves a charge ladder only (&lt;laddersteps&gt;, laddercnt, laddermc; GrtLoad and
    /// LadderDriver have no seating-depth, barrel-length or temperature ladder), so a seating-depth or barrel sweep never
    /// reads the saved ladder: its steps are the user's range, and changing the saved ladder changes none of its numbers.</summary>
    [Theory]
    [InlineData(LadderAxis.SeatingDepth)]
    [InlineData(LadderAxis.BarrelLength)]
    public void Only_the_charge_ladder_reads_the_saved_ladder_as_GMP_saves_no_other(LadderAxis axis)
    {
        var xml = Xml(Custom);
        Assert.NotNull(LadderSweep.SavedCharges(xml));
        var plain = Xml(Custom);
        var p = plain.Descendants("propellant").First();
        p.Elements("input").First(e => (string?)e.Attribute("name") == "laddercnt").SetAttributeValue("value", "1");
        plain.Descendants("laddersteps").Remove();
        Assert.Null(LadderSweep.SavedCharges(plain));

        double own = LadderSweep.OwnValue(xml, axis);
        var values = new[] { own * 0.98, own, own * 1.02 };
        var ct = TestContext.Current.CancellationToken;
        var saved = LadderSweep.Run(axis, xml, new Settings(), values, ct);
        var without = LadderSweep.Run(axis, plain, new Settings(), values, ct);
        Assert.Equal(values, saved.Points.Select(pt => pt.Value));
        for (int i = 0; i < values.Length; i++) Same(without.Points[i].Sim.Result, saved.Points[i].Sim.Result);
    }

    [Fact]
    public void The_export_has_Gordons_columns_only_when_the_ladder_was_compared()
    {
        var xml = Xml(Brux);
        var charges = LadderSweep.SavedCharges(xml)!;
        var ct = TestContext.Current.CancellationToken;
        var model = Model();
        var compared = LadderSweep.Run(xml, model.Build(true, 1, true, compare: true), charges, ct, compare: true);
        var plain = LadderSweep.Run(xml, model.Build(true, 1, true), charges, ct, compare: true);
        string title = LadderExport.Title(LadderAxis.Charge);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var withLines = LadderExport.Csv(compared, UnitSet.Metric, title, inv).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var withoutLines = LadderExport.Csv(plain, UnitSet.Metric, title, inv).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        string gordonHead = Loc.T("Ladder.GordonBurnt");
        Assert.Contains(withLines, l => l.Contains(gordonHead));
        Assert.DoesNotContain(withoutLines, l => l.Contains(gordonHead));
        // the load's own row ends with GMP's compare numbers, as shown: bar 0 decimals, m/s 1, burnt % 1
        var g = compared.Points[^1].Gordon!.Result;
        string tail = string.Join(",", Math.Round(g.MaxPressure, 0).ToString("0", inv), Math.Round(g.MuzzleVelocity, 1).ToString("0.#", inv), Math.Round(g.z * 100, 1).ToString("0.#", inv));
        Assert.Contains(withLines, l => l.TrimEnd('\r').EndsWith(tail));
    }

    [Fact]
    public void The_ladder_rows_show_Gordons_step_under_each_step_and_in_the_selection()
    {
        var settings = Model().Build(true, 1, true, compare: true);
        using var session = LoadSession.Open(GmpLoads.Path_(Brux), settings);
        var ladder = new LadderViewModel { Post = a => a() };
        ladder.Attach(session, UnitSet.Metric);
        ladder.RefreshNow();
        Assert.NotEmpty(ladder.Rows);
        Assert.Contains(Loc.T("Ladder.GordonFoot"), ladder.FootText);
        var gmp = LadderDriver.Compute(session.Doc.Snapshot(), Gmp(true));
        var load = Assert.Single(ladder.Rows, r => r.IsLoad);
        Assert.True(load.HasGordon);
        Assert.Equal(Format.MuzzleVelocity(gmp.Compare!.MuzzleVelocity, UnitSet.Metric), load.GordonVelocity);
        Assert.Equal(Format.Pressure(gmp.Compare.MaxPressure, UnitSet.Metric), load.GordonPressure);
        Assert.Contains(Loc.F("Ladder.GordonRowSpoken", load.GordonVelocity, Format.Label(UnitSet.Metric.Result(Quantity.Velocity)),
            load.GordonPressure, Format.Label(UnitSet.Metric.Result(Quantity.Pressure))), load.Spoken);
        Assert.Equal(load.Index, ladder.Selected);
        Assert.StartsWith("Gordon's: ", ladder.SelectedGordon);
        Assert.Contains(load.GordonPressure, ladder.SelectedGordon);

        // switched off: no second line, no foot note
        var off = Model().Build(true, 1, true);
        using var plainSession = LoadSession.Open(GmpLoads.Path_(Brux), off);
        var plain = new LadderViewModel { Post = a => a() };
        plain.Attach(plainSession, UnitSet.Metric);
        plain.RefreshNow();
        Assert.All(plain.Rows, r => Assert.False(r.HasGordon));
        Assert.DoesNotContain(Loc.T("Ladder.GordonFoot"), plain.FootText);
        Assert.Equal("", plain.SelectedGordon);
    }
}
