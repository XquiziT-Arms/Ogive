using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>A load's own Kolbe Ba and a load's own model. A load that keeps
/// either gives GMP's <c>Interior.Run</c> numbers to the last bit in Ogive and after an Ogive save; the eight fields stay
/// byte for byte when nothing changed them; "This tab only" runs each tab in its own model and keeps it in the file.</summary>
public sealed class Round79ModelTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static EngineModel Model() => new(Path.Combine(TestHome.NewFolder("store"), "bnp1-powders.json"));

    /// <summary>GMP's settings as its app makes them, on a store of its own.</summary>
    static Settings Gmp(bool kolbe, double heatLoss = 1, bool covolume = true, bool compare = false)
    {
        var store = Bnp1PowderStore.Load(Path.Combine(TestHome.NewFolder("gmp-store"), "bnp1-powders.json"));
        var settings = new Settings
        {
            Model = kolbe ? InteriorModel.Bnp1 : InteriorModel.Grt, Bnp1Powder = store.Resolve,
            Bnp1HeatLoss = heatLoss, Bnp1Covolume = covolume, CompareGrt = compare,
        };
        store.SeedSettings = settings;
        return settings;
    }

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

    /// <summary>A GMP example load, made by GMP's own code to keep its own Ba: the powder's starting entry (or this load's
    /// seed) moved by 7 %, so it is not what any store gives.</summary>
    static LoadDocument WithOwnBa(string name, string source = "user")
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(name));
        var xml = doc.Snapshot();
        var store = Bnp1PowderStore.Load(Path.Combine(TestHome.NewFolder("ba-store"), "bnp1-powders.json"));
        var start = store.Get(PowderModel.From(xml).Key);
        double ba;
        Bnp1Base kind;
        if (start != null) (ba, kind) = (start.Ba, start.Base);
        else
        {
            var s = Gmp(true);
            Interior.Run(xml, s);
            var seed = store.SeededFor(xml) ?? Bnp1PowderStore.Load(Path.Combine(TestHome.NewFolder("ba-seed"), "bnp1-powders.json")).SeededFor(xml);
            (ba, kind) = seed is { } sd ? (sd.Ba, sd.Base) : (1e-5, Bnp1Base.Single);
        }
        Bnp1LoadBa.Set(doc, new Bnp1Entry(kind, ba * 1.07, source, null, DateTime.UtcNow));
        Assert.NotNull(Bnp1LoadBa.Read(doc.Snapshot()));
        return doc;
    }

    static string NewFile(LoadDocument doc, string tag)
    {
        string path = Path.Combine(TestHome.NewFolder(tag), "load.grtload");
        GrtLoadFile.Save(doc, path);   // GMP's own writer
        return path;
    }

    static readonly string[] Fields =
    [
        Bnp1LoadBa.BaseName, Bnp1LoadBa.BaName, Bnp1LoadBa.SourceName, Bnp1LoadBa.PowderKeyName,
        LoadModel.ModelName, LoadModel.CompareName, LoadModel.HeatLossName, LoadModel.CovolumeName,
    ];

    /// <summary>The raw text of each of the eight fields in a saved file, as written on disk.</summary>
    static Dictionary<string, string> Raw(string path)
    {
        string text = File.ReadAllText(path);
        var found = new Dictionary<string, string>();
        foreach (var f in Fields)
        {
            var m = Regex.Match(text, $"<input[^>]*name=\"{f}\"[^>]*/>", RegexOptions.IgnoreCase);
            if (m.Success) found[f] = m.Value;
        }
        return found;
    }

    public static IEnumerable<TheoryDataRow<string, double, bool>> OwnBaCases() =>
        GmpLoads.Examples.Take(3).SelectMany(n => new TheoryDataRow<string, double, bool>[] { new(n, 1, true), new(n, 0.5, false) });

    [Theory]
    [MemberData(nameof(OwnBaCases))]
    public void A_load_with_its_own_Ba_gives_GMPs_numbers_in_Ogive_and_after_an_Ogive_save(string name, double heat, bool cov)
    {
        var doc = WithOwnBa(name);
        var gmp = Interior.Run(doc.Snapshot(), Gmp(true, heat, cov));
        var model = Model();
        Same(gmp, Simulation.Run(doc.Snapshot(), model.Build(true, heat, cov)).Result);

        // the own Ba is what ran: without it the numbers are the store's
        var plain = GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
        var without = Interior.Run(plain, Gmp(true, heat, cov));
        if (!gmp.invalidData && !without.invalidData) Assert.NotEqual(without.MaxPressure, gmp.MaxPressure);

        // Ogive opens GMP's file, runs it (Kolbe: the own Ba is kept, nothing else written) and saves it
        string path = NewFile(doc, "gmp-own-ba");
        using var session = LoadSession.Open(path, model.Build(true, heat, cov));
        session.Bnp1Store = model.Store;
        Same(gmp, session.RunNow().Result);
        string saved = Path.Combine(TestHome.NewFolder("ogive-own-ba"), "load.grtload");
        session.Save(saved);
        var back = GrtLoadFile.Open(saved).Snapshot();
        Assert.Equal(Bnp1LoadBa.Read(doc.Snapshot()), Bnp1LoadBa.Read(back));
        Same(gmp, Interior.Run(back, Gmp(true, heat, cov)));
    }

    [Fact]
    public void The_eight_fields_stay_byte_for_byte_when_Ogive_saves_a_load_it_did_not_change_them_in()
    {
        var doc = WithOwnBa(GmpLoads.Examples[0], "fitted");
        LoadModel.WriteQuiet(doc, new ModelChoice(InteriorModel.Bnp1, true, 0.75, false));
        string path = NewFile(doc, "eight");
        var before = Raw(path);
        Assert.Equal(Fields.Length, before.Count);

        foreach (bool kolbe in new[] { true, false })
        {
            var model = Model();
            using var session = LoadSession.Open(path, model.Build(kolbe, 1, true));
            session.Bnp1Store = model.Store;
            session.RunNow();
            string same = Path.Combine(TestHome.NewFolder("eight-same"), "load.grtload");
            session.Save(same);
            Assert.Equal(before, Raw(same));

            // an edit of another field leaves them as they were too
            var charge = session.Doc.Get("propellant", "mass");
            if (charge != null) session.Doc.Set("propellant", "mass", charge, "", "decimal");
            string edited = Path.Combine(TestHome.NewFolder("eight-edit"), "load.grtload");
            session.Save(edited);
            Assert.Equal(before, Raw(edited));
        }
    }

    [Fact]
    public void Typing_a_Ba_keeps_it_in_the_load_as_one_undo_step_and_reset_takes_it_out()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        shell.Bnp1 = true;
        var session = shell.Session!;
        Assert.Null(Bnp1LoadBa.Read(session.Doc.Snapshot()));

        Assert.Null(BurnRate.Save(shell.Model.Store, session.Doc, Bnp1Base.Single, "0.61", out bool changed));
        Assert.True(changed);
        var own = Bnp1LoadBa.Read(session.Doc.Snapshot());
        Assert.NotNull(own);
        Assert.Equal("user", own.Source);
        var state = BurnRate.Read(shell.Model.Store, session.Doc);
        Assert.True(state.Own);
        Assert.Equal(Loc.T("W79Model.ThisLoadsOwn"), BurnRate.Source(state));
        Assert.EndsWith(Loc.T("W79Model.Short.ThisLoads"), BurnRate.Summary(shell.Model.Store, session.Doc));

        session.Undo();   // one step takes all four fields out
        Assert.Null(Bnp1LoadBa.Read(session.Doc.Snapshot()));
        Assert.All(new[] { Bnp1LoadBa.BaseName, Bnp1LoadBa.BaName, Bnp1LoadBa.SourceName, Bnp1LoadBa.PowderKeyName },
            n => Assert.Null(session.Doc.Get(Bnp1LoadBa.Section, n)));
        session.Redo();
        Assert.NotNull(Bnp1LoadBa.Read(session.Doc.Snapshot()));

        Assert.Null(BurnRate.Forget(session.Doc, out changed));
        Assert.True(changed);
        Assert.Null(Bnp1LoadBa.Read(session.Doc.Snapshot()));
        Assert.False(BurnRate.Read(shell.Model.Store, session.Doc).Own);
        session.Undo();
        Assert.NotNull(Bnp1LoadBa.Read(session.Doc.Snapshot()));
    }

    [Fact]
    public void A_load_keeping_another_Ba_than_your_powders_says_so_and_Use_takes_yours()
    {
        using var shell = TestHome.Shell();
        var doc = WithOwnBa(GmpLoads.Examples[0]);
        Assert.True(shell.OpenPath(NewFile(doc, "differs")));
        shell.Bnp1 = true;
        var session = shell.Session!;
        var key = PowderModel.From(session.Doc.Snapshot()).Key;
        var kept = Bnp1LoadBa.Read(session.Doc.Snapshot())!;
        shell.Model.Store.Set(key, kept with { Ba = kept.Ba * 1.2, Source = "user" });

        var state = BurnRate.Read(shell.Model.Store, session.Doc);
        Assert.True(state.Own);
        Assert.NotNull(state.Offer);
        Assert.Null(BurnRate.UseYours(shell.Model.Store, session.Doc, out bool changed));
        Assert.True(changed);
        Assert.Equal(kept.Ba * 1.2, Bnp1LoadBa.Read(session.Doc.Snapshot())!.Ba);
        Assert.Null(BurnRate.Read(shell.Model.Store, session.Doc).Offer);
        session.Undo();
        Assert.Equal(kept.Ba, Bnp1LoadBa.Read(session.Doc.Snapshot())!.Ba);
    }

    [Fact]
    public void A_Kolbe_run_keeps_your_Ba_in_the_load_as_GMP_does_and_the_other_model_writes_nothing()
    {
        var model = Model();
        // a powder without a Kolbe default: only there a load runs on a User line it did not pick
        var made = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        made.Set("propellant", "pname", "Ogive keep test");
        var path = NewFile(made, "keep");
        var key = PowderModel.From(GrtLoadFile.Open(path).Snapshot()).Key;
        var start = model.Store.Get(key);
        model.Store.Set(key, new Bnp1Entry(start?.Base ?? Bnp1Base.Single, (start?.Ba ?? 1e-5) * 0.95, "fitted", null, DateTime.UtcNow));

        using (var grt = LoadSession.Open(path, model.Build(false, 1, true)))
        {
            grt.Bnp1Store = model.Store;
            grt.RunNow();
            Assert.Null(Bnp1LoadBa.Read(grt.Doc.Snapshot()));
        }
        using var kolbe = LoadSession.Open(path, model.Build(true, 1, true));
        kolbe.Bnp1Store = model.Store;
        kolbe.RunNow();
        var own = Bnp1LoadBa.Read(kolbe.Doc.Snapshot());
        Assert.NotNull(own);
        Assert.Equal("fitted", own.Source);
        // GMP keeps the same on its own document with the same store
        var gmpDoc = GrtLoadFile.Open(path);
        Assert.True(model.Store.KeepBaIn(gmpDoc));
        Assert.Equal(Bnp1LoadBa.Read(gmpDoc.Snapshot()), own);
    }

    // ---- "Model applies to" ----

    [Fact]
    public void A_GMP_load_saved_with_its_own_model_opens_in_that_model_with_This_tab_only()
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        LoadModel.WriteQuiet(doc, new ModelChoice(InteriorModel.Bnp1, false, 0.5, false));
        string path = NewFile(doc, "gmp-model");

        using var shell = TestHome.Shell();
        shell.ModelPerTab = true;
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[1])));
        Assert.True(shell.OpenPath(path));
        var tab = shell.ActiveTab!;
        Assert.Equal(InteriorModel.Bnp1, tab.Session.Settings.Model);
        Assert.Equal(0.5, tab.Session.Settings.Bnp1HeatLoss);
        Assert.False(tab.Session.Settings.Bnp1Covolume);
        Assert.Equal(InteriorModel.Grt, shell.Settings.Model);   // the app's model is not changed
        Assert.True(shell.Bnp1);                                // the panel shows the tab's
        Assert.Equal(0.5, shell.HeatLoss);
        Assert.Equal(Loc.T("W79Model.TagKolbe"), tab.ModelTag);
        Assert.True(tab.HasModelTag);
        Assert.Contains(Loc.T("W79Model.KolbesModel"), tab.SpokenName);
        Assert.False(shell.Tabs[0].HasModelTag);
        Assert.Equal(InteriorModel.Grt, shell.Tabs[0].Session.Settings.Model);
        Assert.Same(tab.Session.Settings, shell.Model.Store.SeedSettings);
        Same(Interior.Run(doc.Snapshot(), Gmp(true, 0.5, false)), tab.Session.RunNow().Result);

        // with All load tabs the same file runs in the app's model, and keeps its fields
        using var all = TestHome.Shell();
        all.ModelPerTab = false;
        Assert.True(all.OpenPath(path));
        Assert.Equal(InteriorModel.Grt, all.Session!.Settings.Model);
        Assert.False(all.ActiveTab!.HasModelTag);
        Assert.Equal(InteriorModel.Bnp1, LoadModel.Read(all.Session.Doc.Snapshot())!.Model);
    }

    [Fact]
    public void A_load_given_its_own_model_in_Ogive_opens_in_that_model_in_GMP()
    {
        using var shell = TestHome.Shell();
        shell.ModelPerTab = true;
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        shell.Bnp1 = true;
        shell.HeatLoss = 0.25;
        shell.Compare = true;
        string path = Path.Combine(TestHome.NewFolder("ogive-model"), "load.grtload");
        shell.Session!.Save(path);

        var back = GrtLoadFile.Open(path).Snapshot();
        Assert.Equal(new ModelChoice(InteriorModel.Bnp1, true, 0.25, true), LoadModel.Read(back));
        // GMP's settings for that load (its Workspace: ModelChoice.Apply) give Ogive's numbers
        var gmp = LoadModel.Read(back)!.Apply(Gmp(false));
        Same(Interior.Run(back, gmp), shell.Session.RunNow().Result);
    }

    [Fact]
    public void With_This_tab_only_each_tab_keeps_its_model_and_All_load_tabs_brings_them_back_together()
    {
        using var shell = TestHome.Shell();
        shell.ModelPerTab = false;   // starts on All load tabs
        shell.OpenPaths([GmpLoads.Path_(GmpLoads.Examples[0]), GmpLoads.Path_(GmpLoads.Examples[1])]);
        Assert.True(shell.ModelAllTabs);
        shell.ModelForThisTabCommand.Execute(null);
        Assert.True(shell.ModelPerTab);
        Assert.True(shell.Prefs.ModelPerTab);
        Assert.All(shell.Tabs, t => Assert.NotNull(t.Model));
        Assert.All(shell.Tabs, t => Assert.False(t.HasModelTag));

        var second = shell.ActiveTab!;
        var first = shell.Tabs.First(t => t != second);
        shell.Bnp1 = true;
        Assert.Equal(InteriorModel.Bnp1, second.Session.Settings.Model);
        Assert.Equal(InteriorModel.Grt, first.Session.Settings.Model);
        Assert.Equal(InteriorModel.Grt, shell.Settings.Model);
        Assert.False(shell.Prefs.Bnp1Model);   // the app's model stays
        Assert.True(second.HasModelTag);
        Assert.Equal("kolbe", second.Session.Doc.Get(LoadModel.Section, LoadModel.ModelName));
        Assert.Equal("grt", first.Session.Doc.Get(LoadModel.Section, LoadModel.ModelName));

        shell.Activate(first);
        Assert.False(shell.Bnp1);   // the panel follows the tab in front
        Assert.Equal(InteriorModel.Grt, first.Session.Settings.Model);
        Assert.Equal(InteriorModel.Bnp1, second.Session.Settings.Model);   // showing a tab changes no other
        Assert.Same(first.Session.Settings, shell.Model.Store.SeedSettings);
        shell.Activate(second);
        Assert.True(shell.Bnp1);

        // a new tab takes the panel's model
        shell.OpenPaths([GmpLoads.Path_(GmpLoads.Examples[2])]);
        Assert.Equal(InteriorModel.Bnp1, shell.ActiveTab!.Session.Settings.Model);

        shell.ModelForAllTabsCommand.Execute(null);
        Assert.False(shell.ModelPerTab);
        Assert.All(shell.Tabs, t => Assert.Null(t.Model));
        Assert.All(shell.Tabs, t => Assert.True(t.HasModelTag));   // all run Kolbe's now
        Assert.All(shell.Tabs, t => Assert.Same(shell.Settings, t.Session.Settings));
    }

    [Fact]
    public void Compare_with_This_tab_only_is_GMPs_RunBoth_in_the_Kolbe_tab_and_off_in_the_other()
    {
        using var shell = TestHome.Shell();
        shell.ModelPerTab = true;
        shell.OpenPaths([GmpLoads.Path_(GmpLoads.Examples[0]), GmpLoads.Path_(GmpLoads.Examples[1])]);
        var kolbe = shell.ActiveTab!;
        var gordon = shell.Tabs.First(t => t != kolbe);
        shell.Bnp1 = true;
        shell.Compare = true;
        Assert.True(kolbe.Session.Settings.CompareGrt);
        Assert.False(gordon.Session.Settings.CompareGrt);

        var doc = kolbe.Session.Doc.Snapshot();
        var (k, g) = Interior.RunBoth(doc, Gmp(true, compare: true));
        var ours = kolbe.Session.RunNow();
        Assert.Equal(k.MaxPressure, ours.Result.MaxPressure);
        bool ok(Result r) => !(r.invalidData || r.invalidPressure || r.invalidPropellant);
        if (ok(k) && ok(g)) Assert.Equal(g.MaxPressure, ours.Gordon!.Result.MaxPressure);
        Assert.Null(gordon.Session.RunNow().Gordon);
    }

    [Fact]
    public void Batch_runs_a_load_that_keeps_its_own_model_in_it_when_asked()
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        LoadModel.WriteQuiet(doc, new ModelChoice(InteriorModel.Bnp1, false, 0.5, true));
        var xml = doc.Snapshot();
        var plain = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[1])).Snapshot();
        var model = Model();
        var settings = model.Build(false, 1, true);
        BatchLoad[] loads = [new("own", xml), new("plain", plain)];

        var app = BatchTable.Run(loads, BatchVariations.None, [], settings, UnitSet.Metric, ct: Ct);
        var own = BatchTable.Run(loads, BatchVariations.None, [], settings, UnitSet.Metric, ct: Ct, ownModel: true);
        double P(BatchTable t, string n) => t.Rows.Single(r => r.Load == n).Row.PressureBar;
        Assert.Equal(Interior.Run(xml, Gmp(false)).MaxPressure, P(app, "own"));
        Assert.Equal(Interior.Run(xml, Gmp(true, 0.5, true)).MaxPressure, P(own, "own"));
        Assert.Equal(P(app, "plain"), P(own, "plain"));
    }

    [Fact]
    public void The_model_is_Kolbes_in_every_language_and_never_BNP1()
    {
        foreach (var code in Loc.Languages.Select(l => l.Code))
        {
            var texts = Loc.Texts(code);
            Assert.DoesNotContain(texts, t => t.Value.Contains("BNP1", StringComparison.Ordinal));
            Assert.Contains("Kolbe", texts["W79Model.KolbesModel"]);
            Assert.Equal("Kolbe", texts["W79Model.TagKolbe"]);
            foreach (var part in new[] { "{0}", "{1}", "{2}" }) Assert.Contains(part, texts["KolbeList.LoadDiffers"]);
            Assert.DoesNotMatch(@"\bGRT\b|Classic", string.Join("\n", texts.Where(t => t.Key.StartsWith("W79Model.")).Select(t => t.Value)));
        }
    }
}
