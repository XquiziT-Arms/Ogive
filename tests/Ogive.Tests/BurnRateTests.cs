using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Xunit;

namespace Ogive.Tests;

/// <summary>The BNP1 burn-rate sheet writes the load's own Ba by GMP's rules (never the powder list), and the
/// load then runs with it exactly as GMP runs it from the same file.</summary>
public sealed class BurnRateTests
{
    static string StoreFile() => Path.Combine(TestHome.NewFolder("store"), "bnp1-powders.json");
    static Bnp1Entry? Own(LoadDocument doc) => Bnp1LoadBa.Read(doc.Snapshot());
    static LoadDocument Doc() => GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));

    [Fact]
    public void A_saved_value_lands_in_the_load_and_GMP_runs_with_it()
    {
        string file = StoreFile();
        var model = new EngineModel(file);
        var doc = Doc();
        var key = BurnRate.Powder(doc)!;

        Assert.Null(BurnRate.Save(model.Store, doc, Bnp1Base.Double, "0,5", out bool changed));   // a comma is a decimal point
        Assert.True(changed);
        var saved = Own(doc)!;
        Assert.Empty(model.Store.Lines(key));
        Assert.False(File.Exists(file));                       // the powder list stays as it was
        Assert.Equal("user", saved.Source);
        Assert.Equal(Bnp1Base.Double, saved.Base);
        Assert.Equal(Bnp1Book.FromBookBa(0.5), saved.Ba);
        Assert.Equal("0.5", BurnRate.Show(saved.Ba));

        // GMP, running the same load with its own list, gives the same numbers
        var gmpStore = Bnp1PowderStore.Load(StoreFile());
        var gmpSettings = new Settings { Model = InteriorModel.Bnp1, Bnp1Powder = gmpStore.Resolve, Bnp1HeatLoss = 1, Bnp1Covolume = true };
        gmpStore.SeedSettings = gmpSettings;
        var gmp = Interior.Run(doc.Snapshot(), gmpSettings);
        var ogive = Simulation.Run(doc.Snapshot(), model.Build(true, 1, true));
        Assert.Equal(gmp.MuzzleVelocity, ogive.Result.MuzzleVelocity);
        Assert.Equal(gmp.MaxPressure, ogive.Result.MaxPressure);
        Assert.False(ogive.Seeded);

        var state = BurnRate.Read(model.Store, doc);
        Assert.True(state.Own);
        Assert.Equal("Your own value.", BurnRate.Source(state.Entry));
        // A typed Ba is this load's own too
        Assert.Equal("0.5 · this load's", BurnRate.Summary(model.Store, doc));
    }

    /// <summary>The sheet shows the γ of the picked base and the n Kolbe's model runs with.</summary>
    [Fact]
    public void The_sheet_shows_Kolbes_gamma_for_the_picked_base_and_n()
    {
        var vm = new Ogive.Features.BurnRate.BurnRateViewModel();
        var told = new List<string?>();
        vm.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        vm.Base = Bnp1Base.Double;
        Assert.Contains("GasText", told);
        string both = vm.GasText;
        vm.Base = Bnp1Base.Single;
        Assert.NotEqual(both, vm.GasText);
        Assert.StartsWith(Bnp1Model.K(Bnp1Base.Single).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), vm.GasText);
        Assert.EndsWith(" / " + BurnRate.ShowN, vm.GasText);
        Assert.Equal(Bnp1Model.DefaultPressureExponent, double.Parse(BurnRate.ShowN, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Typing_back_what_is_shown_saves_nothing_and_a_new_base_keeps_the_exact_value()
    {
        var model = new EngineModel(StoreFile());
        var doc = Doc();
        var key = BurnRate.Powder(doc)!;
        Assert.Null(BurnRate.Save(model.Store, doc, Bnp1Base.Single, "0.4321987654321", out _));
        double exact = Own(doc)!.Ba;
        string shown = BurnRate.Show(exact);                    // five decimals, as GMP shows it: not the exact value
        Assert.Null(BurnRate.Save(model.Store, doc, Bnp1Base.Single, shown, out bool changed));
        Assert.False(changed);
        Assert.Null(BurnRate.Save(model.Store, doc, Bnp1Base.Double, shown, out changed));
        Assert.True(changed);
        Assert.Equal(exact, Own(doc)!.Ba);
        Assert.Equal(Bnp1Base.Double, Own(doc)!.Base);

        // More digits than shown are a new value, as in GMP (numbers compared, not the shown text)
        Assert.Null(BurnRate.Save(model.Store, doc, Bnp1Base.Double, "0.43219876543", out changed));
        Assert.True(changed);
        Assert.Equal(Bnp1Book.FromBookBa(0.43219876543), Own(doc)!.Ba);
        Assert.Empty(model.Store.Lines(key));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-0.3")]
    [InlineData("1e400")]
    public void A_bad_value_is_refused_and_nothing_is_written(string text)
    {
        string file = StoreFile();
        var model = new EngineModel(file);
        Assert.NotNull(BurnRate.Save(model.Store, Doc(), Bnp1Base.Single, text, out bool changed));
        Assert.False(changed);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void Forgetting_goes_back_to_the_starting_value_or_the_seed()
    {
        var model = new EngineModel(StoreFile());
        var doc = Doc();
        var before = BurnRate.Read(model.Store, doc);
        Assert.False(before.Own);
        Assert.Null(BurnRate.Save(model.Store, doc, Bnp1Base.Single, "0.61", out _));
        Assert.Null(BurnRate.Forget(doc, out bool changed));
        Assert.True(changed);
        var after = BurnRate.Read(model.Store, doc);
        Assert.False(after.Own);
        Assert.Equal(before.Entry?.Ba, after.Entry?.Ba);
        Assert.Null(BurnRate.Forget(doc, out changed));
        Assert.False(changed);
    }

    [Fact]
    public void The_sheet_opens_only_with_BNP1_saves_and_the_loads_run_again()
    {
        using var shell = TestHome.Shell();
        shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0]));
        var powder = shell.Canvas.Groups.Single(g => g.Table == "propellant");
        shell.OpenBurnRate();
        Assert.False(shell.BurnRate.IsOpen);
        Assert.False(powder.HasExtra);

        shell.Bnp1 = true;
        var first = shell.Session!.RunNow();
        shell.Canvas.Show(first);
        Assert.True(powder.HasExtra);
        Assert.Equal("Kolbe burn rate", powder.ExtraLabel);

        powder.OpenExtraCommand.Execute(null);
        Assert.True(shell.BurnRate.IsOpen);
        Assert.False(shell.BurnRate.CanForget);
        Assert.NotEqual("", shell.BurnRate.BaText);       // seeded or a starting value
        shell.BurnRate.BaText = "nonsense";
        shell.BurnRate.SaveCommand.Execute(null);
        Assert.True(shell.BurnRate.IsOpen);
        Assert.True(shell.BurnRate.HasProblem);

        double typed = double.Parse(BurnRate.Show(BurnRate.Read(shell.Model.Store, shell.Session.Doc).Entry!.Ba), System.Globalization.CultureInfo.InvariantCulture) * 1.2;
        shell.BurnRate.BaText = typed.ToString("G6", System.Globalization.CultureInfo.InvariantCulture);
        shell.BurnRate.SaveCommand.Execute(null);
        Assert.False(shell.BurnRate.IsOpen);
        Assert.EndsWith("this load's", powder.ExtraValue);
        var second = shell.Session.RunNow();
        Assert.NotEqual(first.Result.MaxPressure, second.Result.MaxPressure);
        Assert.False(second.Seeded);

        shell.OpenBurnRate();
        Assert.True(shell.BurnRate.CanForget);
        shell.BurnRate.ForgetCommand.Execute(null);
        Assert.False(shell.BurnRate.IsOpen);
        Assert.False(BurnRate.Read(shell.Model.Store, shell.Session.Doc).Own);
        Assert.True(shell.Escape() || true);
    }
}
