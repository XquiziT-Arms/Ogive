using Grt.Core;
using Grt.Engine;
using Ogive.Controls;
using Ogive.Core;
using Xunit;

namespace Ogive.Tests;

/// <summary>GMP's "compare": with BNP1 on, the same load also runs in the model of Gordon's Reloading Tool. Both
/// results must be exactly what GMP's <c>Interior.RunBoth</c> gives, and the overlay is drawn from them.</summary>
public sealed class CompareGordonTests
{
    static EngineModel Model() => new(Path.Combine(TestHome.NewFolder("store"), "bnp1-powders.json"));

    static Settings Gmp(bool compare)
    {
        var store = Bnp1PowderStore.Load(Path.Combine(TestHome.NewFolder("gmp-store"), "bnp1-powders.json"));
        var settings = new Settings { Model = InteriorModel.Bnp1, Bnp1Powder = store.Resolve, Bnp1HeatLoss = 1, Bnp1Covolume = true, CompareGrt = compare };
        store.SeedSettings = settings;
        return settings;
    }

    public static IEnumerable<TheoryDataRow<string>> Loads() => GmpLoads.Examples.Take(4).Select(n => new TheoryDataRow<string>(n));

    [Theory]
    [MemberData(nameof(Loads))]
    public void Both_sides_are_GMPs_RunBoth(string name)
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
        var (bnp1, grt) = Interior.RunBoth(doc, Gmp(true));
        var ogive = Simulation.Run(doc, Model().Build(true, 1, true, compare: true));

        Assert.Equal(bnp1.MuzzleVelocity, ogive.Result.MuzzleVelocity);
        Assert.Equal(bnp1.MaxPressure, ogive.Result.MaxPressure);
        Assert.Equal(bnp1.ModelLabel, ogive.Result.ModelLabel);
        bool ok(Result r) => !(r.invalidData || r.invalidPressure || r.invalidPropellant);
        if (!(ok(bnp1) && ok(grt))) { Assert.Null(ogive.Gordon); return; }   // GMP: no compare data when either side has no numbers
        Assert.NotNull(ogive.Gordon);
        Assert.False(ogive.Gordon.Bnp1);
        Assert.Equal(grt.MuzzleVelocity, ogive.Gordon.Result.MuzzleVelocity);
        Assert.Equal(grt.MaxPressure, ogive.Gordon.Result.MaxPressure);
        Assert.Equal(grt.z, ogive.Gordon.Result.z);
        Assert.Equal(grt.Points.Count, ogive.Gordon.Result.Points.Count);
        // and it is the plain run of the other model
        var plain = Interior.Run(doc, new Settings());
        Assert.Equal(plain.MuzzleVelocity, ogive.Gordon.Result.MuzzleVelocity);
        Assert.Equal(plain.MaxPressure, ogive.Gordon.Result.MaxPressure);
    }

    [Fact]
    public void Nothing_is_compared_without_BNP1_or_with_the_switch_off()
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])).Snapshot();
        var model = Model();
        Assert.False(model.Build(false, 1, true, compare: true).CompareGrt);
        Assert.Null(Simulation.Run(doc, model.Build(false, 1, true, compare: true)).Gordon);
        Assert.Null(Simulation.Run(doc, model.Build(true, 1, true)).Gordon);
        // a step run for the canvas or the grid is not compared; the ladder page asks for it (Round12LadderCompareTests)
        var settings = model.Build(true, 1, true, compare: true);
        Assert.Null(Simulation.RunAt(doc, settings, Simulation.Run(doc, settings).ChargeKg * 0.98).Gordon);
    }

    [Fact]
    public void The_shell_draws_the_other_model_dotted_keeps_pins_and_remembers_the_switch()
    {
        using var shell = TestHome.Shell();
        shell.ModelPerTab = false;   // the app's model is shared: All load tabs
        shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0]));
        shell.ToggleCompare();                       // needs BNP1
        Assert.False(shell.Compare);
        Assert.False(shell.Canvas.HasGordon);

        shell.Bnp1 = true;
        shell.ToggleCompare();
        Assert.True(shell.Compare);
        Assert.True(shell.Settings.CompareGrt);
        Assert.True(shell.Prefs.CompareGordon);
        Assert.False(shell.Model.Store.SeedSettings is null);

        var sim = shell.Session!.RunNow();
        shell.Canvas.Show(sim);
        Assert.NotNull(sim.Gordon);
        Assert.True(shell.Canvas.HasGordon);
        Assert.Contains("burnt", shell.Canvas.GordonBurnt);
        var first = Assert.Single(shell.Canvas.PressureChart!.Overlays);
        Assert.Equal(ChartOverlay.Other, first.ColorIndex);
        Assert.Equal(sim.Gordon.TimeMs.Length, first.X.Length);
        Assert.Single(shell.Canvas.VelocityChart!.Overlays);

        shell.PinVariant();                          // pin-and-switch still works beside it
        Assert.Equal(2, shell.Canvas.PressureChart!.Overlays.Count);
        Assert.Equal(0, shell.Canvas.PressureChart.Overlays[1].ColorIndex);

        shell.Bnp1 = false;                          // the switch is kept, but only BNP1 uses it
        Assert.True(shell.Compare);
        Assert.False(shell.Settings.CompareGrt);
        shell.Canvas.Show(shell.Session.RunNow());
        Assert.False(shell.Canvas.HasGordon);
        Assert.Single(shell.Canvas.PressureChart!.Overlays);
    }
}
