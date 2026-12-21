using System.Xml.Linq;
using Grt.App.Services;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>A BNP1 seed a load keeps is checked against the engine settings it was made with
/// (<c>Bnp1LoadSeed</c>, every public setting but the model, Compare and the resolver), so Ogive must build its settings
/// exactly as GMP's app does (<see cref="Bnp1Startup.Settings"/>, compiled here from GMP's own source; since GMP with the half-nodes choice in them): a seed GMP kept
/// in a .grtload is Ogive's, and Ogive's kept seed is GMP's, for every model switch and either half-nodes choice.</summary>
public sealed class SeedParityTests
{
    /// <summary>GMP's settings exactly as its app builds them from its session, on a store of its own.</summary>
    static (Settings Settings, Bnp1PowderStore Store) Gmp(bool bnp1, double heatLoss, bool covolume, bool compare, bool halfNodes)
    {
        var store = Bnp1PowderStore.Load(Path.Combine(TestHome.NewFolder("gmp-store"), "bnp1-powders.json"));
        // The session's OBT half-nodes choice goes into the engine's settings
        var session = new LastOpen([], 0, Bnp1HeatLoss: heatLoss, Bnp1Covolume: covolume,
            ObtHalfNodes: halfNodes);
        // GMP always starts in Gordon's model with Compare off; its model switch then sets these two
        var settings = Bnp1Startup.Settings(session, store) with
            { Model = bnp1 ? InteriorModel.Bnp1 : InteriorModel.Grt, CompareGrt = compare };
        store.SeedSettings = settings;
        return (settings, store);
    }

    /// <summary>Ogive's shell with these switches and half-nodes choice, its settings as the shell builds them.</summary>
    static ShellViewModel Ogive(bool bnp1, double heatLoss, bool covolume, bool compare, bool halfNodes)
    {
        var shell = TestHome.Shell();
        shell.Canvas.HalfNodes = halfNodes;
        shell.Bnp1 = bnp1;
        shell.HeatLoss = heatLoss;
        shell.Covolume = covolume;
        shell.Compare = compare;
        return shell;
    }

    public static IEnumerable<TheoryDataRow<bool, double, bool, bool, bool>> AllSwitches()
    {
        foreach (bool bnp1 in new[] { true, false })
        foreach (double heat in EngineModel.HeatLossSteps)
        foreach (bool cov in new[] { true, false })
        foreach (bool compare in new[] { false, true })
        foreach (bool half in new[] { true, false })
            yield return new(bnp1, heat, cov, compare, half);
    }

    [Theory]
    [MemberData(nameof(AllSwitches))]
    public void Ogives_engine_settings_are_GMPs_to_every_public_setting(bool bnp1, double heat, bool cov, bool compare, bool half)
    {
        var (gmp, gmpStore) = Gmp(bnp1, heat, cov, compare, half);
        using var shell = Ogive(bnp1, heat, cov, compare, half);
        // LoadInputs.Of is GMP's text of every public setting (the text a seed's check is made from). GMP's app keeps
        // its Compare switch in the settings while BNP1 is off, where its engine ignores it (Settings.CompareGrt);
        // Ogive keeps it off there. Neither the numbers nor the seed check (which drops Compare) can tell.
        static string Text(Settings s) => LoadInputs.Of(s.Model == InteriorModel.Bnp1 ? s : s with { CompareGrt = false });
        Assert.Equal(Text(gmp), Text(shell.Settings));
        Assert.Equal(Text(gmpStore.SeedSettings), Text(shell.Model.Store.SeedSettings));
        Assert.Same(shell.Settings, shell.Model.Store.SeedSettings);
    }

    /// <summary>A copy of a GMP load whose powder has no BNP1 entry (no book value, nothing saved), so BNP1 seeds it.</summary>
    static XDocument Unlisted(string name)
    {
        var xml = GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
        xml.Descendants("propellant").First().Elements("input")
            .First(e => (string?)e.Attribute("name") == "pname").SetAttributeValue("value", "Ogive%20seed%20parity");
        return xml;
    }

    static string NewFile(XDocument xml, string tag)
    {
        string path = Path.Combine(TestHome.NewFolder(tag), "load.grtload");
        xml.Save(path);
        return path;
    }

    public static IEnumerable<TheoryDataRow<double, bool, bool, bool>> SeedSwitches() =>
    [
        new(1, true, false, true),
        new(1, true, true, false),
        new(0.75, true, true, true),
        new(0.5, false, false, false),
        new(0.25, true, false, true),
        new(0, false, true, true),
    ];

    [Theory]
    [MemberData(nameof(SeedSwitches))]
    public void A_seed_GMP_kept_is_Ogives_and_Ogives_kept_seed_is_GMPs(double heat, bool cov, bool compare, bool half)
    {
        var xml = Unlisted(GmpLoads.Examples[0]);

        // GMP's side, all GMP's own code: its app's settings, a BNP1 run that seeds, the seed kept in the document
        var (gmp, gmpStore) = Gmp(true, heat, cov, compare, half);
        Assert.Null(gmpStore.Get(PowderModel.From(xml).Key));          // a seeded powder, not a book one
        var gmpDoc = new LoadDocument(new XDocument(xml));
        var gmpRun = Interior.Run(gmpDoc.Snapshot(), gmp);
        Assert.Contains("seeded", gmpRun.ModelLabel);
        Assert.True(gmpStore.KeepSeedIn(gmpDoc));
        var gmpSeed = gmpStore.SeededFor(gmpDoc.Snapshot())!;

        // Ogive opens GMP's load: the kept seed passes its check (no seed of its own made), with GMP's numbers
        using (var shell = Ogive(true, heat, cov, compare, half))
        {
            var kept = shell.Model.Store.SeededFor(gmpDoc.Snapshot());
            Assert.NotNull(kept);
            Assert.Equal(gmpSeed, kept);
            var ours = Simulation.Run(gmpDoc.Snapshot(), shell.Settings).Result;
            var again = Interior.Run(gmpDoc.Snapshot(), Gmp(true, heat, cov, compare, half).Settings);
            Assert.Equal(again.MuzzleVelocity, ours.MuzzleVelocity);
            Assert.Equal(again.MaxPressure, ours.MaxPressure);
            Assert.Equal(again.ModelLabel, ours.ModelLabel);
        }

        // Ogive's side: its own session seeds the load and keeps the seed in the document; GMP's check passes it
        using (var shell = Ogive(true, heat, cov, compare, half))
        {
            using var session = LoadSession.Open(NewFile(xml, "ogive-load"), shell.Settings);
            session.Bnp1Store = shell.Model.Store;
            Assert.True(session.RunNow().Seeded);
            var (_, fresh) = Gmp(true, heat, cov, compare, half);
            var gmpReads = fresh.SeededFor(session.Doc.Snapshot());
            Assert.NotNull(gmpReads);
            Assert.Equal(shell.Model.Store.SeededFor(session.Doc.Snapshot()), gmpReads);
        }
    }
}
