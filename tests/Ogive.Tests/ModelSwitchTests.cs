using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Xunit;

namespace Ogive.Tests;

/// <summary>The model switch: Ogive's numbers in BNP1 mode, with each heat loss and with the covolume off, equal
/// what GMP's <c>Interior.Run</c> gives with settings built the way GMP's own app builds them.</summary>
public sealed class ModelSwitchTests
{
    /// <summary>GMP's settings as its app makes them (Bnp1Startup.Settings), on a store of its own.</summary>
    static Settings Gmp(bool bnp1, double heatLoss, bool covolume)
    {
        var store = Bnp1PowderStore.Load(Path.Combine(TestHome.NewFolder("gmp-store"), "bnp1-powders.json"));
        var settings = new Settings
        {
            Model = bnp1 ? InteriorModel.Bnp1 : InteriorModel.Grt,
            Bnp1Powder = store.Resolve,
            Bnp1HeatLoss = heatLoss,
            Bnp1Covolume = covolume,
        };
        store.SeedSettings = settings;
        return settings;
    }

    static EngineModel Model() => new(Path.Combine(TestHome.NewFolder("store"), "bnp1-powders.json"));

    static void Same(Result gmp, Result ogive)
    {
        Assert.Equal(gmp.invalidData, ogive.invalidData);
        Assert.Equal(gmp.invalidPressure, ogive.invalidPressure);
        Assert.Equal(gmp.invalidPropellant, ogive.invalidPropellant);
        Assert.Equal(gmp.ModelLabel, ogive.ModelLabel);
        Assert.Equal(gmp.MuzzleVelocity, ogive.MuzzleVelocity);
        Assert.Equal(gmp.MaxPressure, ogive.MaxPressure);
        Assert.Equal(gmp.MuzzlePressure, ogive.MuzzlePressure);
        Assert.Equal(gmp.MuzzleTime, ogive.MuzzleTime);
        Assert.Equal(gmp.Points.Count, ogive.Points.Count);
    }

    public static IEnumerable<TheoryDataRow<string, bool, double, bool>> Cases()
    {
        foreach (var name in GmpLoads.Examples.Take(3))
        {
            yield return new(name, false, 1, true);
            yield return new(name, true, 1, true);
            yield return new(name, true, 0.5, true);
            yield return new(name, true, 0, true);
            yield return new(name, true, 1, false);
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_switch_gives_GMPs_numbers(string name, bool bnp1, double heatLoss, bool covolume)
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
        var gmp = Interior.Run(doc, Gmp(bnp1, heatLoss, covolume));
        var ogive = Simulation.Run(doc, Model().Build(bnp1, heatLoss, covolume));
        Same(gmp, ogive.Result);
        Assert.Equal(bnp1, ogive.Bnp1);
        if (bnp1 && ogive.HasNumbers) Assert.StartsWith("Kolbe's model", ogive.ModelText);
        Assert.DoesNotContain("GRT", ogive.ModelText);
    }

    [Fact]
    public void BNP1_differs_from_the_other_model_and_its_options_change_it()
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])).Snapshot();
        var model = Model();
        var gordon = Simulation.Run(doc, model.Build(false, 1, true));
        var full = Simulation.Run(doc, model.Build(true, 1, true));
        var none = Simulation.Run(doc, model.Build(true, 0, true));
        var noCovolume = Simulation.Run(doc, model.Build(true, 1, false));
        Assert.True(gordon.HasNumbers && full.HasNumbers && none.HasNumbers && noCovolume.HasNumbers);
        Assert.False(gordon.Bnp1);
        Assert.Equal("", gordon.ModelText);
        Assert.NotEqual(gordon.Result.MaxPressure, full.Result.MaxPressure);
        Assert.NotEqual(full.Result.MaxPressure, none.Result.MaxPressure);
        Assert.NotEqual(full.Result.MaxPressure, noCovolume.Result.MaxPressure);
    }

    [Fact]
    public void Switching_the_shell_runs_every_open_load_with_the_new_model_and_remembers_it()
    {
        using var shell = TestHome.Shell();
        shell.ModelPerTab = false;   // every open load runs the new model: All load tabs
        shell.OpenPaths([GmpLoads.Path_(GmpLoads.Examples[0]), GmpLoads.Path_(GmpLoads.Examples[1])]);
        Assert.Equal(2, shell.Tabs.Count);
        Assert.Equal(InteriorModel.Grt, shell.Settings.Model);

        shell.Bnp1 = true;
        shell.HeatLoss = 0.5;
        shell.Covolume = false;

        Assert.Equal(InteriorModel.Bnp1, shell.Settings.Model);
        Assert.Equal(0.5, shell.Settings.Bnp1HeatLoss);
        Assert.False(shell.Settings.Bnp1Covolume);
        Assert.Same(shell.Settings, shell.Model.Store.SeedSettings);
        Assert.True(shell.Prefs.Bnp1Model);
        Assert.Equal(0.5, shell.Prefs.Bnp1HeatLoss);
        Assert.False(shell.Prefs.Bnp1Covolume);
        Assert.Single(shell.HeatChoices, c => c.On);
        Assert.Equal("50 %", shell.HeatChoices.Single(c => c.On).Label);
        foreach (var tab in shell.Tabs)
        {
            Assert.Same(shell.Settings, tab.Session.Settings);
            var doc = tab.Session.Doc.Snapshot();
            var sim = tab.Session.RunNow();
            Same(Interior.Run(doc, Gmp(true, 0.5, false)), sim.Result);
        }
    }

    /// <summary>Every test shell kept its BNP1 powders in one shared file (the test user folder), so a burn
    /// rate saved by one test was read by a shell another test built meanwhile, and its BNP1 numbers (heat loss 0.5)
    /// no longer matched GMP's on a fresh store. A shell given a user database keeps the store next to it.</summary>
    [Fact]
    public void A_burn_rate_saved_in_one_shell_is_not_read_by_another_shells_store()
    {
        using var one = TestHome.Shell();
        Assert.True(one.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        one.Bnp1 = true;
        Assert.Null(BurnRate.Save(one.Model.Store, one.Session!.Doc, Bnp1Base.Single, "0.61", out _));
        Assert.True(BurnRate.Read(one.Model.Store, one.Session.Doc).Own);

        using var two = TestHome.Shell();
        Assert.True(two.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        Assert.False(BurnRate.Read(two.Model.Store, two.Session!.Doc).Own);
        two.Bnp1 = true;
        Same(Interior.Run(two.Session.Doc.Snapshot(), Gmp(true, 1, true)), two.Session.RunNow().Result);
    }

    [Fact]
    public void A_seeded_load_keeps_its_seed_as_in_GMP()
    {
        var model = Model();
        var session = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]), model.Build(true, 1, true));
        session.Bnp1Store = model.Store;
        var sim = session.RunNow();
        Assert.True(sim.HasNumbers);
        if (!sim.Seeded) return;   // the powder has a book entry: nothing to keep
        Assert.NotNull(model.Store.SeededFor(session.Doc.Snapshot()));
        Assert.False(model.Store.KeepSeedIn(session.Doc));   // already in the document
        Assert.False(session.Changed);
    }

    [Fact]
    public void A_saved_heat_loss_out_of_range_is_the_full_one()
    {
        Assert.Equal(1, EngineModel.HeatLoss(-0.1));
        Assert.Equal(1, EngineModel.HeatLoss(1.5));
        Assert.Equal(1, EngineModel.HeatLoss(double.NaN));
        Assert.Equal(0.25, EngineModel.HeatLoss(0.25));
    }
}
