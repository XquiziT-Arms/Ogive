using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.App.Services;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.SecondOpinion;
using Xunit;
using Opinion = Ogive.Core.SecondOpinion;

namespace Ogive.Tests;

/// <summary>The Second opinion sheet. Each model's numbers are GMP's own engine, called as GMP's app
/// calls it (its <c>Bnp1Startup.Settings</c> and <c>Interior.Run</c>, on a store of its own), to the last digit for Gordon's
/// model and for BNP1 at every heat-loss step; the measured shots are GMP's Chrono vs Sim; the spread is a fact ("the models
/// agree / disagree here"), never an answer; the app's own store is never touched, and a late run never lands in a closed
/// sheet.</summary>
[Collection("Language")]
public class Round62SecondOpinionTests
{
    static string StoreFile() => Path.Combine(TestHome.NewFolder("second-store"), "bnp1-powders.json");

    /// <summary>A copy of a GMP load whose powder has no BNP1 entry, so BNP1 seeds its burn rate (as SeedParityTests).</summary>
    static XDocument Unlisted(string name)
    {
        var xml = GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
        xml.Descendants("propellant").First().Elements("input")
            .First(e => (string?)e.Attribute("name") == "pname").SetAttributeValue("value", "Ogive%20second%20opinion");
        return xml;
    }

    /// <summary>GMP's example loads that carry usable measured shots.</summary>
    static readonly Lazy<IReadOnlyList<string>> Measured = new(() => Directory.GetFiles(GmpLoads.Folder, "*.grtload")
        .Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)
        .Where(n => ChronoSim.Usable(Measurements.Sheets(GrtLoadFile.Open(GmpLoads.Path_(n!))).SelectMany(s => s.Charges).ToList()))
        .Select(n => n!).ToList());

    /// <summary>Every public field of GMP's result, each point and each leak, to the bit (as EngineParityTests).</summary>
    static void Same(object gmp, object ours, string path = "Result")
    {
        Assert.Equal(gmp.GetType(), ours.GetType());
        foreach (var f in gmp.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            object? a = f.GetValue(gmp), b = f.GetValue(ours);
            string at = path + "." + f.Name;
            if (a is System.Collections.IList la && b is System.Collections.IList lb)
            {
                Assert.True(la.Count == lb.Count, at + ": counts differ");
                for (int i = 0; i < la.Count; i++) Same(la[i]!, lb[i]!, $"{at}[{i}]");
            }
            else if (a is double da && b is double db) Assert.True(BitConverter.DoubleToInt64Bits(da) == BitConverter.DoubleToInt64Bits(db), at + " differs");
            else if (a is null || a.GetType().IsPrimitive || a is string || a.GetType().IsEnum) Assert.True(Equals(a, b), at + " differs");
            else Same(a, b!, at);
        }
    }

    /// <summary>GMP's settings for one model exactly as its app builds them from its session, on a fresh store read from
    /// <paramref name="storeFile"/>.</summary>
    static (Settings Settings, Bnp1PowderStore Store) Gmp(OpinionModel m, bool covolume, string storeFile)
    {
        var store = Bnp1PowderStore.Load(storeFile);
        var session = new LastOpen([], 0, Bnp1HeatLoss: m.HeatLoss, Bnp1Covolume: covolume);
        // GMP always starts in Gordon's model with Compare off; its model switch then sets these two
        var settings = Bnp1Startup.Settings(session, store) with
            { Model = m.Bnp1 ? InteriorModel.Bnp1 : InteriorModel.Grt, CompareGrt = false };
        store.SeedSettings = settings;
        return (settings, store);
    }

    // ── GMP first: every model and level to the last digit ───────────────────────────────────────────────────────

    public static IEnumerable<TheoryDataRow<string, bool, bool>> Loads()
    {
        foreach (var name in GmpLoads.Examples)
        {
            yield return new(name, false, true);
            yield return new(name, true, false);
        }
        yield return new(GmpLoads.Examples[0], true, true);
    }

    [Theory]
    [MemberData(nameof(Loads))]
    public void Each_model_and_heat_loss_is_GMPs_own_run_to_the_last_digit(string name, bool unlisted, bool covolume)
    {
        var xml = unlisted ? Unlisted(name) : GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
        string store = StoreFile();
        var run = Opinion.Run(new XDocument(xml), store, covolume, [], TestContext.Current.CancellationToken);
        Assert.Equal(OpinionModel.All.Count, run.Rows.Count);
        Assert.Equal(1 + EngineModel.HeatLossSteps.Count, run.Rows.Count);
        Assert.False(run.Rows[0].Model.Bnp1);
        Assert.Equal(EngineModel.HeatLossSteps, run.Rows.Skip(1).Select(r => r.Model.HeatLoss));
        foreach (var row in run.Rows)
        {
            var (settings, _) = Gmp(row.Model, covolume, store);
            var gmp = Interior.Run(new XDocument(xml), settings);
            Assert.NotNull(row.Sim);
            Same(gmp, row.Sim!.Result);
            Assert.True(row.HasNumbers, $"{name} {row.Model}");
            Assert.Equal(gmp.MaxPressure, row.PeakBar);
            Assert.Equal(gmp.MuzzleVelocity, row.VelocityMs);
            Assert.Equal(gmp.Points[gmp.PointIdxPmax].time, row.TimeToPeakMs);
            Assert.Equal(gmp.BurnoutInBarrel, row.BurnoutInBarrel);
            if (gmp.BurnoutInBarrel) Assert.Equal(gmp.Points[gmp.PointIdxBurnout].xp, row.BurnoutM);
            Assert.Equal(gmp.z, row.Burnt);
            Assert.Equal(row.Model.Bnp1 && gmp.ModelLabel.Contains("seeded", StringComparison.Ordinal), row.Seeded);
            if (unlisted) Assert.Equal(row.Model.Bnp1, row.Seeded);
            Assert.Null(row.Chrono);
        }
        // the models do give different numbers (otherwise nothing here is tested)
        Assert.True(run.Rows.Select(r => r.VelocityMs).Distinct().Count() > 1);
        // nothing was written: the store file is not made, the seeds are kept in memory as GMP keeps them
        Assert.False(File.Exists(store));
    }

    [Fact]
    public void The_measured_shots_are_GMPs_Chrono_vs_Sim_for_each_model()
    {
        string name = Measured.Value.First();
        var doc = GrtLoadFile.Open(GmpLoads.Path_(name));
        var charges = Measurements.Sheets(doc).SelectMany(s => s.Charges).ToList();
        var gmpCharges = LoadAppendix.Read(doc).OfType<MeasurementTab>().SelectMany(t => t.Charges).ToList();
        string store = StoreFile();
        var run = Opinion.Run(doc.Snapshot(), store, true, charges, TestContext.Current.CancellationToken);
        foreach (var row in run.Rows)
        {
            var (settings, _) = Gmp(row.Model, true, store);
            Interior.Run(doc.Snapshot(), settings);   // as the sheet runs them: the load first, then Chrono vs Sim, on one store
            var gmp = ChronoVsSim.Compute(doc.Snapshot(), settings, gmpCharges, TestContext.Current.CancellationToken);
            Assert.NotNull(row.Chrono);
            Assert.Equal(gmp.Rows, row.Chrono!.Rows);
            Assert.Equal(gmp.MeanOffsetMs, row.Chrono.MeanOffsetMs);
            Assert.Equal(gmp.Matched, row.Chrono.Matched);
        }
        Assert.True(run.SharedCharges > 0);
        Assert.NotEmpty(run.Closest);
        // the miss is the mean distance over the shared charges, from GMP's own rows
        for (int i = 0; i < run.Rows.Count; i++)
        {
            var diffs = run.Rows[i].Chrono!.Rows.Select(r => r.DiffMs).Where(d => d is not null).Select(d => Math.Abs(d!.Value)).ToList();
            Assert.Equal(run.SharedCharges, diffs.Count);
            Assert.Equal(diffs.Average(), run.MissMs[i], 12);
        }
        Assert.All(run.Closest, c => Assert.Equal(run.MissMs.Where(double.IsFinite).Min(), run.MissMs[c]));
    }

    [Fact]
    public void The_column_in_use_is_the_canvas_and_the_apps_store_is_not_touched()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        shell.ModelPerTab = false;
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        shell.Bnp1 = true;
        shell.HeatLoss = 0.5;
        var seedSettings = shell.Model.Store.SeedSettings;
        var store = shell.Model.Store;
        shell.SecondOpinion.RunWork = work => Task.FromResult(work());
        shell.OpenSecondOpinion();
        Assert.True(shell.SecondOpinion.IsOpen);
        Assert.True(shell.SheetHoldsLoad);
        var run = shell.SecondOpinion.Result!;
        Assert.NotNull(run);
        int inUse = shell.SecondOpinion.Heads.ToList().FindIndex(h => h.InUse);
        Assert.Equal(1, shell.SecondOpinion.Heads.Count(h => h.InUse));
        Assert.Equal(new OpinionModel(true, 0.5), run.Rows[inUse].Model);
        var canvas = Simulation.Run(shell.Session!.Doc.Snapshot(), shell.Settings);
        Same(canvas.Result, run.Rows[inUse].Sim!.Result);
        // the app's store and its seeding settings are the same objects as before
        Assert.Same(store, shell.Model.Store);
        Assert.Same(seedSettings, shell.Model.Store.SeedSettings);
        Assert.Equal("", shell.SecondOpinion.InUseNote);

        // Gordon's model in use: its column is marked
        shell.SecondOpinion.Close();
        shell.Bnp1 = false;
        shell.OpenSecondOpinion();
        Assert.True(shell.SecondOpinion.Heads[0].InUse);
        Assert.Equal(1, shell.SecondOpinion.Heads.Count(h => h.InUse));
        Same(Simulation.Run(shell.Session!.Doc.Snapshot(), shell.Settings).Result, shell.SecondOpinion.Result!.Rows[0].Sim!.Result);

        // Escape closes the sheet
        Assert.True(shell.Escape());
        Assert.False(shell.SecondOpinion.IsOpen);
        Assert.False(shell.AnyOverlay);
    }

    [Fact]
    public void A_heat_loss_that_is_not_a_step_marks_no_column_and_says_so()
    {
        Loc.Use("en");
        var vm = new SecondOpinionViewModel { RunWork = work => Task.FromResult(work()) };
        var s = new LoadSession(GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])), live: false);
        vm.CurrentLoad = () => s;
        vm.Open(UnitSet.Metric, true, 0.6, true, StoreFile());
        Assert.DoesNotContain(vm.Heads, h => h.InUse);
        Assert.Contains("60", vm.InUseNote);
    }

    // ── the rule: agree, disagree, split burnout, closest ───────────────────────────────────────────────────────

    static Simulation At(XDocument xml, double factor)
    {
        var (_, p) = GrtLoad.Parse(xml);
        return Simulation.RunAt(xml, new Settings(), p.mc * factor);
    }

    static OpinionRow Row(int i, Simulation? sim, ChronoVsSimResult? chrono = null) => new(OpinionModel.All[i], sim, chrono);

    [Fact]
    public void The_models_agree_within_two_percent_of_the_middle_and_disagree_beyond_it()
    {
        var xml = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])).Snapshot();
        var a = At(xml, 1.0);
        var b = At(xml, 0.85);
        Assert.True(a.HasNumbers && b.HasNumbers);

        // the same numbers: they agree, with no spread
        var same = Opinion.Of([Row(0, a), Row(1, a)]);
        foreach (var q in Enum.GetValues<OpinionQuantity>().Where(q => q != OpinionQuantity.Burnout))
        {
            Assert.True(same.Of(q).Agree, q.ToString());
            Assert.Equal(0, same.Of(q).Spread);
        }

        // a charge 15 % apart: the peak is well beyond 2 %; the spread is highest minus lowest, its share of their middle
        var run = Opinion.Of([Row(0, a), Row(1, b), Row(2, null)]);
        var peak = run.Of(OpinionQuantity.Peak);
        Assert.Equal(2, peak.Compared);
        Assert.False(peak.Agree);
        Assert.Equal(a.Result.MaxPressure - b.Result.MaxPressure, peak.Spread);
        Assert.Equal((a.Result.MaxPressure - b.Result.MaxPressure) / ((a.Result.MaxPressure + b.Result.MaxPressure) / 2), peak.Share, 12);
        Assert.Equal(0, peak.Highest);
        Assert.Equal(1, peak.Lowest);
        // the rule's boundary
        var v = run.Of(OpinionQuantity.Velocity);
        Assert.Equal(v.Share <= Opinion.AgreeShare, v.Agree);
        Assert.Equal(0.02, Opinion.AgreeShare);

        // fewer than two results: nothing to compare
        var one = Opinion.Of([Row(0, a), Row(1, null)]);
        Assert.All(one.Spreads, s => Assert.False(s.CanCompare));
    }

    [Fact]
    public void A_burnout_in_some_models_and_not_others_is_a_split_and_none_in_the_barrel_is_agreement()
    {
        // look for a load and two charges: one burns all its powder in the barrel, the other is still burning
        Simulation? inside = null, burning = null;
        foreach (var name in GmpLoads.Examples)
        {
            var xml = GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
            foreach (double f in new[] { 0.5, 0.6, 0.7, 0.8, 0.9, 1.0, 1.05, 1.1 })
            {
                var sim = At(xml, f);
                if (!sim.HasNumbers) continue;
                if (sim.Result.BurnoutInBarrel) inside ??= sim; else burning ??= sim;
            }
            if (inside != null && burning != null) break;
            inside = burning = null;
        }
        Assert.True(inside != null && burning != null, "no example load gives both a burnout in the barrel and none");

        var split = Opinion.Of([Row(0, burning), Row(1, inside), Row(2, inside)]).Of(OpinionQuantity.Burnout);
        Assert.True(split.Mixed);
        Assert.False(split.Agree);
        Assert.Equal(1, split.Lowest);    // the earliest burnout
        Assert.Equal(0, split.Highest);   // the first still burning

        var none = Opinion.Of([Row(0, burning), Row(1, burning)]).Of(OpinionQuantity.Burnout);
        Assert.True(none.NoneInBarrel);
        Assert.True(none.Agree);

        Loc.Use("en");
        var vm = Shown(Opinion.Of([Row(0, burning), Row(1, inside)]));
        var line = vm.Lines.Single(l => l.Label.StartsWith("Burnout"));
        Assert.True(line.Split);
        Assert.Contains("The models disagree here", line.Verdict);
        Assert.Contains("Gordon's", line.Verdict);
        Assert.Contains("Kolbe at heat loss Full", line.Verdict);
    }

    static ChronoVsSimResult Chrono(params double?[] diffs) =>
        new(diffs.Select((d, i) => new ChronoVsSimRow($"c{i}", 0.003 + i * 1e-4, 5, 800, 3, 8, d is { } x ? 800 - x : null)).ToList(), null, diffs.Length, null);

    [Fact]
    public void The_closest_is_the_least_mean_distance_over_the_charges_every_model_ran_and_ties_mark_both()
    {
        var a = At(GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])).Snapshot(), 1.0);
        // charge 2 is missing in model 1: only charges 0 and 1 are compared
        var run = Opinion.Of([Row(0, a, Chrono(10, -10, 0)), Row(1, a, Chrono(5, 6, null)), Row(2, a, Chrono(-4, -7, 100)), Row(3, a)]);
        Assert.Equal(2, run.SharedCharges);
        Assert.Equal(10, run.MissMs[0], 12);
        Assert.Equal(5.5, run.MissMs[1], 12);
        Assert.Equal(5.5, run.MissMs[2], 12);
        Assert.True(double.IsNaN(run.MissMs[3]));
        Assert.Equal([1, 2], run.Closest);

        var none = Opinion.Of([Row(0, a), Row(1, a)]);
        Assert.Equal(0, none.SharedCharges);
        Assert.Empty(none.Closest);

        Loc.Use("en");
        var vm = Shown(run);
        Assert.True(vm.HasMeasured);
        Assert.True(vm.Heads[1].Closest && vm.Heads[2].Closest);
        Assert.False(vm.Heads[0].Closest);
        Assert.Contains("not a choice of model", vm.MeasuredLines.Single().Verdict);
        Assert.Contains("2", vm.MeasuredNote);
        Assert.Contains("no measured shots", Shown(none).MeasuredNote);
    }

    /// <summary>A sheet showing a finished run (as the run would land), on a load of its own.</summary>
    static SecondOpinionViewModel Shown(OpinionRun run, UnitSet? units = null)
    {
        var vm = new SecondOpinionViewModel { RunWork = _ => Task.FromResult(run) };
        var s = new LoadSession(GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])), live: false);
        vm.CurrentLoad = () => s;
        vm.Open(units ?? UnitSet.Metric, false, 1, true, StoreFile());
        Assert.Same(run, vm.Result);
        return vm;
    }

    // ── the sheet ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_sheet_shows_every_model_with_curves_verdicts_and_the_seeded_note()
    {
        Loc.Use("en");
        var vm = new SecondOpinionViewModel { RunWork = work => Task.FromResult(work()) };
        var doc = new LoadDocument(Unlisted(GmpLoads.Examples[0]));
        var s = new LoadSession(doc, live: false);
        vm.CurrentLoad = () => s;
        vm.Open(UnitSet.Metric, false, 1, true, StoreFile());
        Assert.Equal(6, vm.Heads.Count);
        Assert.Equal("Gordon's", vm.Heads[0].Name);
        Assert.Equal("accent", vm.Heads[0].Tone);
        Assert.Equal(5, vm.Heads.Skip(1).Select(h => (h.Tone, h.Line)).Distinct().Count());   // no two curves drawn alike
        Assert.All(vm.Heads.Skip(1), h => Assert.True(h.Seeded));
        Assert.Contains("Burn rate seeded", vm.SeededNote);
        Assert.True(vm.HasCurves);
        Assert.Equal(5, vm.PressureChart.Overlays.Count);
        Assert.Equal(5, vm.VelocityChart.Overlays.Count);
        Assert.Equal(5, vm.Lines.Count);
        Assert.All(vm.Lines, l => Assert.Equal(6, l.Cells.Count));
        Assert.All(vm.Lines.Take(4), l => Assert.Matches("^The models (agree|disagree) here|^Fewer than two", l.Verdict));
        Assert.All(vm.Lines.Where(l => l.Split), l => Assert.Equal(2, l.Cells.Count(c => c.Marked)));
        Assert.Contains("2 %", vm.Rule.Replace(" ", " ").Replace("2%", "2 %"));

        // a book powder is not seeded
        var plain = new SecondOpinionViewModel { RunWork = work => Task.FromResult(work()) };
        var p = new LoadSession(GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])), live: false);
        plain.CurrentLoad = () => p;
        plain.Open(UnitSet.Metric, false, 1, true, StoreFile());
        Assert.False(plain.HasSeededNote);
        Assert.DoesNotContain(plain.Heads, h => h.Seeded);
    }

    [Fact]
    public void Units_change_the_text_and_never_say_CUP()
    {
        Loc.Use("en");
        var vm = new SecondOpinionViewModel { RunWork = work => Task.FromResult(work()) };
        var s = new LoadSession(GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])), live: false);
        vm.CurrentLoad = () => s;
        vm.Open(UnitSet.Metric, false, 1, true, StoreFile());
        string metric = string.Join("|", vm.Lines.Select(l => l.Label + string.Join(",", l.Cells.Select(c => c.Text))));
        Assert.Contains("m/s", metric);
        vm.SetUnits(UnitSet.Imperial);
        string imperial = string.Join("|", vm.Lines.Select(l => l.Label + string.Join(",", l.Cells.Select(c => c.Text))));
        Assert.Contains("ft/s", imperial);
        Assert.Contains("psi", imperial);
        Assert.NotEqual(metric, imperial);
        Assert.DoesNotContain("CUP", metric + imperial);
        Assert.Contains("ft/s", vm.VelocityChart.YUnit);
        vm.Close();
    }

    [Fact]
    public async Task A_run_that_lands_after_close_is_dropped()
    {
        Loc.Use("en");
        var gate = new TaskCompletionSource<OpinionRun>();
        var vm = new SecondOpinionViewModel { RunWork = _ => gate.Task };
        var s = new LoadSession(GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])), live: false);
        vm.CurrentLoad = () => s;
        vm.Open(UnitSet.Metric, false, 1, true, StoreFile());
        Assert.True(vm.Running);
        vm.Close();
        var a = At(s.Doc.Snapshot(), 1.0);
        gate.SetResult(Opinion.Of([Row(0, a), Row(1, a)]));
        await vm.Working;
        Assert.False(vm.IsOpen);
        Assert.False(vm.Running);
        Assert.Null(vm.Result);
        Assert.Empty(vm.Heads);
        Assert.Empty(vm.Lines);
    }

    [Fact]
    public void The_search_box_has_the_sheet_with_a_load_open()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        shell.SecondOpinion.RunWork = work => Task.FromResult(work());
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Second.Title");
        var item = shell.Palette.Items.First(i => i.Title == Loc.T("Second.Title"));
        item.Run();
        Assert.True(shell.SecondOpinion.IsOpen);
        Assert.True(shell.Escape());
        Assert.False(shell.SecondOpinion.IsOpen);
    }

    // ── the words ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_second_opinion_words_give_no_advice_in_any_language_and_say_model_estimate()
    {
        var banned = new Regex(@"\b(safe|best|recommend\w*|optimal|ideal|better|good)\b", RegexOptions.IgnoreCase);
        string dir = SourceLang();
        var en = Lang(Path.Combine(dir, "en.json"));
        var keys = en.Keys.Where(k => k.StartsWith("Second.")).ToList();
        Assert.True(keys.Count >= 30);
        foreach (var k in keys)
        {
            Assert.False(banned.IsMatch(en[k]), $"{k}: {en[k]}");
            Assert.DoesNotContain("CUP", en[k]);
            Assert.DoesNotContain("GRT", en[k]);
        }
        Assert.Equal("Model estimate", en["Second.ModelEstimate"]);
        Assert.Contains("model estimate", en["Second.NotAdvice"]);
        Assert.Contains("not load data", en["Second.NotAdvice"]);
        Assert.Contains("The models disagree here", en["Second.Disagree0"]);
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var t = Lang(file);
            // the block is contiguous (its own block; other rounds' blocks may follow it does)
            var all = t.Keys.ToList();
            int first = all.IndexOf(keys[0]);
            Assert.True(first >= 0, $"{Path.GetFileName(file)}: no {keys[0]}");
            Assert.Equal(keys, all.Skip(first).Take(keys.Count).ToList());
            foreach (var k in keys)
            {
                string v = t[k];
                Assert.False(banned.IsMatch(v), $"{Path.GetFileName(file)} {k}");
                Assert.DoesNotContain("CUP", v);
                Assert.DoesNotContain("GRT", v);
                Assert.Equal(Regex.Matches(en[k], @"\{\d\}").Select(m => m.Value).Order(), Regex.Matches(v, @"\{\d\}").Select(m => m.Value).Order());
            }
        }
    }

    static string SourceLang([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive", "Lang"));

    static Dictionary<string, string> Lang(string path) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
}
