extern alias shellex;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Rifles;
using Ogive.Features.Workup;
using Ogive.Tests.FileFuzz;
using Xunit;
using Shx = shellex::Ogive.ShellEx;
using ShellLang = shellex::Ogive.Setup.SetupLang;
using RifleStore = Ogive.Core.Store.Rifles;
using WorkupStore = Ogive.Core.Store.Workups;

namespace Ogive.Tests;

/// <summary>The fixes to Rifles and the barrel log, the Workup guide and the words of range mode
/// from the audits (whole W2, W4; ux U4, U5, U7, U8; a11y A7, A10, A11), whole-task tests for Rifles with the barrel
/// log and for the Workup guide, and the damaged-file paths of rifles.json and workups.json not fuzzed before.</summary>
[Collection("Language")]
public sealed class Round25ScreensTests
{
    static readonly DateOnly Day = new(2026, 12, 6);
    static int _copies;

    static LoadSession OpenCopy(ConcurrentQueue<Action>? posted = null)
    {
        string path = Path.Combine(TestHome.NewFolder("r25-load"), $"r25 load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        return posted == null ? LoadSession.Open(path) : LoadSession.Open(path, null, posted.Enqueue);
    }

    static void Drain(LoadSession s, ConcurrentQueue<Action> q)
    {
        var until = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < until)
        {
            while (q.TryDequeue(out var a)) a();
            if (s.UpToDate) return;
            Thread.Sleep(5);
        }
        Assert.Fail("the load's result did not land");
    }

    static RiflesViewModel RiflesOn(SideStore store, List<string> said, List<string> problems, LoadSession? load = null)
    {
        var vm = new RiflesViewModel
        {
            Store = () => store, Today = () => Day, CurrentLoad = () => load, Say = said.Add, SayProblem = (t, _) => problems.Add(t),
            PickFolder = _ => Task.FromResult<string?>(null),
        };
        vm.Open(UnitSet.Metric);
        return vm;
    }

    static WorkupViewModel WorkupOn(SideStore store, LoadSession load, double[] charges, List<string> said)
    {
        var vm = new WorkupViewModel
        {
            Store = () => store, CurrentLoad = () => load, Today = () => Day, Say = said.Add, SayProblem = (t, _) => said.Add(t),
            Plans = _ => [new WorkupPlanChoice("p1", "Ladder")], PlanCharges = _ => charges, PlanTitle = _ => "Ladder",
            Go = _ => { }, RunWork = work => Task.FromResult(work()),
        };
        vm.Open(UnitSet.Metric);
        return vm;
    }

    static double[] Ladder(LoadSession s, int n)
    {
        double kg = Simulation.Run(s.Doc.Snapshot(), s.Settings).ChargeKg;
        return Enumerable.Range(0, n).Select(i => kg * (0.94 + 0.02 * i)).ToArray();
    }

    static Barrel Log(params (string Kind, string Date, int? Rounds)[] log)
    {
        var b = new Barrel { Id = RifleStore.NewId(), Name = "B" };
        foreach (var (kind, date, rounds) in log) b.Events.Add(new BarrelEvent { Id = RifleStore.NewId(), Kind = kind, Date = date, Rounds = rounds });
        return b;
    }

    // ── W4: rounds since cleaning in the log's order ─────────────────────────────────────────────────────────────

    [Fact]
    public void W4_rounds_since_cleaning_count_the_firings_entered_after_the_cleaning_on_its_day()
    {
        // the audit's case: cleaned, then five fouling shots, both today
        Assert.Equal(5, RifleStore.RoundsSinceCleaning(Log((BarrelEvent.Fired, "2026-12-01", 100), (BarrelEvent.Cleaned, "2026-12-06", null), (BarrelEvent.Fired, "2026-12-06", 5))));
        // a firing that day entered before the cleaning is not after it
        Assert.Equal(5, RifleStore.RoundsSinceCleaning(Log((BarrelEvent.Fired, "2026-12-06", 3), (BarrelEvent.Cleaned, "2026-12-06", null), (BarrelEvent.Fired, "2026-12-06", 5))));
        // later days count whatever their place in the list; earlier days never do
        Assert.Equal(12, RifleStore.RoundsSinceCleaning(Log((BarrelEvent.Fired, "2026-12-07", 12), (BarrelEvent.Cleaned, "2026-12-06", null), (BarrelEvent.Fired, "2026-12-05", 40))));
        // two cleanings the same day: the one entered last is the last
        var two = Log((BarrelEvent.Cleaned, "2026-12-06", null), (BarrelEvent.Fired, "2026-12-06", 4), (BarrelEvent.Cleaned, "2026-12-06", null), (BarrelEvent.Fired, "2026-12-06", 2));
        Assert.Equal(2, RifleStore.RoundsSinceCleaning(two));
        Assert.Same(two.Events[2], RifleStore.LastCleaning(two));
        // the log on the screen lists the same order (newest first): the fouling shots above the cleaning
        var audit = Log((BarrelEvent.Cleaned, "2026-12-06", null), (BarrelEvent.Fired, "2026-12-06", 5));
        Assert.Equal([BarrelEvent.Fired, BarrelEvent.Cleaned], RifleStore.Log(audit).Select(e => e.Kind).ToList());
    }

    [Fact]
    public void W4_the_Rifles_summary_counts_the_fouling_shots_after_a_cleaning_the_same_day()
    {
        Loc.Use("en");
        var said = new List<string>();
        var vm = RiflesOn(new SideStore(TestHome.NewFolder("r25-w4")), said, []);
        vm.NewRifle();
        vm.NewDate = "2026-12-06";
        vm.PickKind(BarrelEvent.Cleaned);
        vm.AddEvent();
        vm.PickKind(BarrelEvent.Fired);
        vm.NewAmount = "5";
        vm.AddEvent();
        Assert.Equal(Loc.F("Rifles.Cleaned", 1, EntryDates.Show("2026-12-06", Loc.Culture), "5"), vm.CleanText);
        Assert.StartsWith("Cleanings: 1, the last on ", vm.CleanText);
        Assert.EndsWith("; rounds since: 5", vm.CleanText);
    }

    // ── U4, U5: counts in the colon form, and the expansion unit ──────────────────────────────────────────────────

    /// <summary>Names, values and dates after a placeholder in these keys, not counts (a twist, a load's name, a date).</summary>
    static readonly Dictionary<string, string> NotCounts = new()
    {
        ["RangeMode.EntryUnits"] = "0", ["RangeMode.StopText"] = "0", ["RangeMode.TapsFor"] = "0",
        ["Rifles.AirTaken"] = "0", ["Rifles.AirTakenNoHumidity"] = "0", ["Rifles.AirTakenNoPressure"] = "0",
        ["Rifles.AirTakenSeaLevel"] = "0", ["Rifles.AirTakenTempOnly"] = "0",
        ["Rifles.Bullet"] = "123", ["Rifles.BulletEstimated"] = "123",   // a mass, a diameter, a length, calibres: values
        ["Rifles.DateNotRead"] = "0", ["Rifles.FoundAt"] = "0", ["Rifles.LandsAt"] = "0",
        ["Rifles.LandsLonger"] = "2", ["Rifles.LandsShorter"] = "2",       // a length ("0.50 mm longer")
        ["Rifles.LengthNeeded"] = "0", ["Rifles.NotFound"] = "0", ["Rifles.NowUses"] = "0", ["Rifles.OpenLoadUses"] = "02",
        ["Rifles.OpenLoadUsesNone"] = "0", ["Rifles.TwistFor"] = "01", ["Rifles.TwistOfBarrel"] = "0", ["Rifles.TwistOfLoad"] = "0",
        ["Workup.ConfirmAt"] = "0", ["Workup.Picked"] = "0", ["Workup.PickedPastStop"] = "0", ["Workup.PlanLinked"] = "0",
        ["Workup.ShotsAt"] = "0",
    };

    [Fact]
    public void U4_counts_in_Rifles_the_Workup_guide_and_range_mode_are_in_the_colon_form_in_every_language()
    {
        var bad = new List<string>();
        foreach (var (lang, s) in Review170WordsTests.Languages())
            foreach (var (k, v) in s.Where(e => e.Key.StartsWith("Rifles.", StringComparison.Ordinal) || e.Key.StartsWith("Workup.", StringComparison.Ordinal)
                         || e.Key.StartsWith("RangeMode.", StringComparison.Ordinal)))
                foreach (var hit in Review170WordsTests.CountNouns(k, v))
                    if (!(NotCounts.TryGetValue(k, out var skip) && skip.Contains(hit[1])))
                        bad.Add($"{lang} {k}: {hit}");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
        // the audit's three by name, so they cannot slip out of the namespaces above unseen
        var en = Review170WordsTests.Languages()["en"];
        Assert.Equal("Shots: {0}", en["RangeMode.ShotCount"]);
        Assert.Equal("Rounds: {0}", en["Rifles.RoundsShort"]);
        Assert.StartsWith("Shots not saved to the workup yet: {0}.", en["RangeMode.PendingDisk"]);
    }

    [Fact]
    public void U5_the_expansion_note_gives_the_unit_in_brackets_in_every_language()
    {
        foreach (var (lang, s) in Review170WordsTests.Languages())
        {
            string v = s["Workup.ExpansionIn"];
            Assert.True(v.Contains("({0})") || v.Contains("（{0}）"), $"{lang}: {v}");
        }
        Loc.Use("en");
        var vm = new WorkupViewModel();
        vm.SetUnits(UnitSet.Imperial);
        Assert.Equal("Case-head expansion as measured (in).", vm.ExpansionNote);
    }

    // ── U7: the rifle list's second line ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public void U7_the_rifle_list_always_gives_the_shown_barrels_rounds_and_the_barrel_count_after_it()
    {
        Loc.Use("en");
        var vm = RiflesOn(new SideStore(TestHome.NewFolder("r25-u7")), [], []);
        vm.NewRifle();
        Assert.Equal("Rounds: 0", vm.Rifles[0].Detail);
        vm.NewAmount = "360";
        vm.AddEvent();
        Assert.Equal("Rounds: 360", vm.Rifles[0].Detail);
        vm.NewBarrel();   // the new barrel is the one shown: its own rounds, then the count
        Assert.Equal("Rounds: 0 · Barrels: 2", vm.Rifles[0].Detail);
        vm.NewAmount = "1200";
        vm.AddEvent();
        Assert.Equal("Rounds: 1,200 · Barrels: 2", vm.Rifles[0].Detail);
        vm.DeleteBarrel();
        Assert.Equal("Rounds: 360", vm.Rifles[0].Detail);
        Loc.Use("de");
        vm.Relocalize();
        Assert.Equal("Schüsse: 360", vm.Rifles[0].Detail);
        Loc.Use("en");
    }

    // ── A11: the model velocity as words, not a placeholder ─────────────────────────────────────────────────────

    [Fact]
    public void A11_the_stability_checks_model_velocity_is_said_as_Model_and_its_unit()
    {
        Loc.Use("en");
        var posted = new ConcurrentQueue<Action>();
        using var load = OpenCopy(posted);
        var vm = RiflesOn(new SideStore(TestHome.NewFolder("r25-a11")), [], [], load);
        vm.NewRifle();
        load.Recompute();
        Drain(load, posted);
        Assert.Matches(@"^Model: [\d,]+ m/s$", vm.VelocityHint);
        Assert.Equal(Loc.F("Rifles.ModelVelocity", Format.In(load.Latest!.Result.MuzzleVelocity, UnitSet.Metric.Result(Quantity.Velocity), 0), vm.VelocityUnit), vm.VelocityHint);
        // the view shows it as muted text beside the box, and the box has no faint placeholder
        string xaml = File.ReadAllText(Path.Combine(SourceDir(), "src", "Ogive", "Features", "Rifles", "RiflesView.axaml"));
        Assert.DoesNotContain("PlaceholderText=\"{Binding VelocityHint}\"", xaml);
        Assert.Contains("x:Name=\"ModelVelocity\" Classes=\"small muted\"", xaml);
    }

    internal static string SourceDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Ogive.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("no Ogive.sln above the test folder");
    }

    // ── A10: the rounds charts' markers ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A10_each_rounds_chart_line_has_its_own_marker_shape_and_the_legend_draws_it()
    {
        var shapes = Enumerable.Range(0, 4).Select(RoundsChart.MarkerOf).ToList();
        Assert.Equal(4, shapes.Distinct().Count());
        Assert.Equal(TradeMarker.Circle, shapes[0]);
        Assert.Equal(RoundsChart.MarkerOf(0), RoundsChart.MarkerOf(4));
        Assert.Equal(RoundsChart.MarkerOf(3), RoundsChart.MarkerOf(-1));
        // the point and the legend draw through the one marker, never a plain circle (ChartInk's marker,
        // which is the trade-off chart's shapes, one per line with its own line style)
        string src = File.ReadAllText(Path.Combine(SourceDir(), "src", "Ogive", "Controls", "RoundsChart.cs"));
        Assert.DoesNotContain("DrawEllipse", src);
        Assert.Equal(2, src.Split("ChartInk.DrawMarker(ctx").Length - 1);
    }

    // ── U8: Explorer's no-curve message wraps ───────────────────────────────────────────────────────────────────

    [Fact]
    public void U8_the_no_curve_message_wraps_to_its_own_lines_in_the_handler_and_the_scene_alike()
    {
        var en = ShellLang.Load(typeof(Shx.LoadPreview).Assembly, "en", CultureInfo.InvariantCulture);
        var none = Shx.PreviewText.Of(null, "broken", en, true);
        Assert.True(none.Message);
        using (var file = File.OpenRead(GmpLoads.Path_(GmpLoads.Examples[0])))
            Assert.False(Shx.PreviewText.Of(Shx.LoadPreview.Read(file, TestHome.NewFolder("r25-u8"))!, "x", en, true).Message);
        var one = Shx.PreviewLayout.For(380, 160, 1, 1);
        var message = Shx.PreviewLayout.For(380, 160, 1, 1, message: true);
        Assert.True(message.Numbers[0].Height >= Shx.PreviewLayout.MessageLines * message.TextSize * 1.4, $"{message.Numbers[0]}");
        Assert.True(message.Numbers[0].Height >= 3 * one.Numbers[0].Height - 2);
        Assert.True(message.Numbers[0].Y + message.Numbers[0].Height <= 160);
        string root = SourceDir();
        string handler = File.ReadAllText(Path.Combine(root, "src", "Ogive.ShellEx", "Handlers.cs"));
        Assert.Contains("words.Numbers.Count, words.Message)", handler);
        Assert.Contains("wrap: words.Message)", handler);
        string scene = File.ReadAllText(Path.Combine(root, "tools", "Ogive.Shots", "WindowsScenes.cs"));
        Assert.Contains("none.Numbers.Count, none.Message)", scene);
        Assert.DoesNotContain("Height * 2", scene);   // the scene no longer draws a box the handler does not have
    }

    // ── W2, A7: the Workup rows ─────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void W2_A7_rows_at_or_above_a_flag_say_model_estimate_only_and_every_control_is_named_with_its_charge_or_shot()
    {
        Loc.Use("en");
        using var load = OpenCopy();
        var charges = Ladder(load, 4);
        var said = new List<string>();
        var vm = WorkupOn(new SideStore(TestHome.NewFolder("r25-w2")), load, charges, said);
        vm.NewWorkup();
        Assert.Equal(4, vm.Rows.Count);
        // A7: five rows no longer all say "Log" and "Pick"
        Assert.Equal(4, vm.Rows.Select(r => r.LogName).Distinct().Count());
        Assert.All(vm.Rows, r => Assert.Equal("Log " + r.Charge, r.LogName));
        Assert.All(vm.Rows, r => Assert.Equal("Pick " + r.Charge, r.PickName));
        for (int i = 0; i < 3; i++)
        {
            vm.LogShots(vm.Rows[i]);
            vm.AddShot();
            vm.AddShot();
            vm.Shots[0].VelocityText = (800 + 10 * i).ToString(Loc.Culture);
            vm.Shots[1].VelocityText = (803 + 10 * i).ToString(Loc.Culture);
            Assert.True(vm.Commit());
            if (i == 2) vm.Shots[1].Ejector = true;
        }
        Assert.Equal(["Shot 1, Velocity", "Shot 2, Velocity"], vm.Shots.Select(s => s.VelocityName).ToList());
        Assert.Equal("Shot 2, Ejector mark", vm.Shots[1].EjectorName);
        Assert.Equal("Shot 2, " + Loc.T("Workup.DeleteShot"), vm.Shots[1].DeleteName);
        Assert.Equal(6, new[] { vm.Shots[1].VelocityName, vm.Shots[1].PrimerName, vm.Shots[1].EjectorName, vm.Shots[1].BoltName, vm.Shots[1].ExpansionName, vm.Shots[1].DeleteName }.Distinct().Count());
        // W2: the rows the stop closed keep their numbers, but never "Within the limit"
        Assert.Equal([false, false, true, true], vm.Read.Select(r => r.PastStop));
        Assert.Equal([false, false, false, true], vm.Rows.Select(r => r.PastNote));   // the flagged row says its own reasons
        for (int i = 0; i < 4; i++)
        {
            var m = vm.Read[i].Model!;
            Assert.NotEqual("", vm.Rows[i].ModelSpeed);
            Assert.NotEqual("", vm.Rows[i].ModelPressure);
            string expected = vm.Read[i].PastStop && m.Level == PressureLevel.Ok ? "Model estimate only" : Status.Of(m).Text;
            Assert.Equal(expected, vm.Rows[i].ModelStatus);
            Assert.Contains(vm.Rows[i].ModelStatus, vm.Rows[i].Spoken);
            if (vm.Read[i].PastStop) Assert.DoesNotContain(Loc.T("Canvas.WithinTheLimit"), vm.Rows[i].Spoken);
        }
        Assert.Contains(vm.Rows, r => r.ModelStatus == "Model estimate only");
        // in another language the words follow
        Loc.Use("de");
        vm.Relocalize();
        Assert.Contains(vm.Rows, r => r.ModelStatus == "Nur Modellschätzung");
        Assert.Equal("Schuss 2, " + Loc.T("Workup.ShotEjector"), vm.Shots[1].EjectorName);
        Loc.Use("en");
        vm.Close();
    }

    [Fact]
    public void The_new_words_are_in_every_language_as_one_block()
    {
        // one block in the same place in every file (3.4's keys follow it, so it is no longer the last)
        string[] block = ["Rifles.ModelVelocity", "Workup.ModelEstimateOnly", "Workup.LogNamed", "Workup.PickNamed", "Workup.ShotField"];
        var en = Review170WordsTests.Languages()["en"];
        int at = en.Keys.ToList().IndexOf(block[0]);
        foreach (var (lang, s) in Review170WordsTests.Languages())
        {
            var keys = s.Keys.ToList();
            Assert.Equal(at, keys.IndexOf(block[0]));
            Assert.Equal(block, keys.Skip(at).Take(block.Length).ToArray());
            foreach (var k in block) Assert.False(string.IsNullOrWhiteSpace(s[k]), $"{lang} {k}");
            Assert.Contains("{0}", s["Rifles.ModelVelocity"]);
            Assert.Contains("{1}", s["Rifles.ModelVelocity"]);
            if (lang != "en") Assert.NotEqual(en["Workup.ModelEstimateOnly"], s["Workup.ModelEstimateOnly"]);
        }
    }

    [Fact]
    public void The_spoken_Log_and_Pick_names_hold_the_visible_label_in_every_language()
    {
        // Pl, ru and uk said a word the button does not show (WCAG 2.5.3, label in name)
        foreach (var (lang, s) in Review170WordsTests.Languages())
        {
            Assert.True(s["Workup.LogNamed"].Contains(s["Workup.Log"], StringComparison.CurrentCultureIgnoreCase), $"{lang}: \"{s["Workup.LogNamed"]}\" without \"{s["Workup.Log"]}\"");
            Assert.True(s["Workup.PickNamed"].Contains(s["Workup.Pick"], StringComparison.CurrentCultureIgnoreCase), $"{lang}: \"{s["Workup.PickNamed"]}\" without \"{s["Workup.Pick"]}\"");
        }
    }

    // ── whole tasks ─────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Whole_task_a_rifle_its_barrel_log_a_rebarrel_and_the_open_load_kept_across_a_restart()
    {
        Loc.Use("en");
        var posted = new ConcurrentQueue<Action>();
        using var load = OpenCopy(posted);
        var folder = TestHome.NewFolder("r25-rifles-task");
        var said = new List<string>();
        var problems = new List<string>();
        var vm = RiflesOn(new SideStore(folder), said, problems, load);
        // a rifle from the open load, named, its barrel fitted in the summer
        vm.NewRifle();
        vm.Name = "Shehane";
        vm.BarrelName = "Krieger";
        vm.FittedText = EntryDates.Show("2026-06-01", Loc.Culture);
        vm.BeforeText = "100";
        Assert.True(vm.Commit());
        // a season of the barrel log: firings, a cleaning, fouling shots after it the same day, two lands checks
        vm.NewDate = "2026-06-10"; vm.NewAmount = "60"; vm.AddEvent();
        vm.PickKind(BarrelEvent.Lands); vm.NewDate = "2026-06-01"; vm.NewAmount = "71.10"; vm.AddEvent();
        vm.PickKind(BarrelEvent.Fired); vm.NewDate = "2026-07-01"; vm.NewAmount = "200"; vm.AddEvent();
        vm.PickKind(BarrelEvent.Cleaned); vm.NewDate = "2026-07-01"; vm.AddEvent();
        vm.PickKind(BarrelEvent.Fired); vm.NewDate = "2026-07-01"; vm.NewAmount = "5"; vm.AddEvent();
        vm.PickKind(BarrelEvent.Lands); vm.NewDate = "2026-07-01"; vm.NewAmount = "71.60"; vm.AddEvent();
        Assert.Empty(problems);
        Assert.Equal("Rounds fired: 365 (before the log: 100)", vm.RoundsText);
        Assert.Equal(Loc.F("Rifles.Cleaned", 1, EntryDates.Show("2026-07-01", Loc.Culture), "5"), vm.CleanText);
        Assert.Equal(Loc.F("Rifles.LandsLonger", "71.60 mm", EntryDates.Show("2026-07-01", Loc.Culture), "0.50 mm", "265"), vm.LandsText);
        Assert.EndsWith("rounds between: 265.", vm.LandsText);
        Assert.Equal("Rounds: 365", vm.Rifles[0].Detail);
        // the open load is shot in this barrel; the stability check reads the load's result
        vm.UseForOpenLoad();
        Assert.True(vm.OpenLoadUsesThis);
        load.Recompute();
        Drain(load, posted);
        Assert.StartsWith("Model: ", vm.VelocityHint);
        // a new barrel: the rifle's line follows the barrel the open load is shot in, then the count
        vm.NewBarrel();
        Assert.Equal("Rounds: 365 · Barrels: 2", vm.Rifles[0].Detail);
        vm.NewAmount = "20"; vm.PickKind(BarrelEvent.Fired); vm.NewDate = "2026-12-06"; vm.AddEvent();
        Assert.Equal("Rounds fired: 20", vm.RoundsText);
        // undo and redo walk the steps back and forth
        vm.Undo();
        Assert.Equal("Rounds fired: 0", vm.RoundsText);
        vm.Redo();
        Assert.Equal("Rounds fired: 20", vm.RoundsText);
        vm.Close();
        // a restart: everything reads back from rifles.json as it was left
        var again = RiflesOn(new SideStore(folder), [], problems, load);
        Assert.Empty(problems);
        var rifle = Assert.Single(again.Data!.Rifles);
        Assert.Equal("Shehane", rifle.Name);
        Assert.Equal(2, rifle.Barrels.Count);
        var first = rifle.Barrels.Single(b => b.Name == "Krieger");
        Assert.Equal(365, RifleStore.Rounds(first));
        Assert.Equal(5, RifleStore.RoundsSinceCleaning(first));
        Assert.Equal(first.Id, Assert.Single(again.Data.Uses).Barrel);
        Assert.Equal("Rounds: 365 · Barrels: 2", again.Rifles[0].Detail);
        Assert.Empty(Directory.GetFiles(folder, "*.damaged-*"));
        again.Close();
    }

    [Fact]
    public void Whole_task_a_workup_from_plan_to_confirmation_never_picks_for_the_user_and_is_kept_across_a_restart()
    {
        Loc.Use("en");
        using var load = OpenCopy();
        var charges = Ladder(load, 5);
        var folder = TestHome.NewFolder("r25-workup-task");
        var said = new List<string>();
        var vm = WorkupOn(new SideStore(folder), load, charges, said);
        vm.NewWorkup();
        Assert.Equal(5, vm.Rows.Count);
        Assert.Equal(StepState.Done, vm.Steps[(int)WorkupStep.Plan].State);
        Assert.All(vm.Rows, r => Assert.NotEqual("", r.ModelSpeed));
        // shoot up the ladder; the fourth step's second shot has a cratered primer
        for (int i = 0; i < 4; i++)
        {
            vm.LogShots(vm.Rows[i]);
            for (int k = 0; k < 3; k++) vm.AddShot();
            for (int k = 0; k < 3; k++) vm.Shots[k].VelocityText = (790 + 12 * i + k).ToString(Loc.Culture);
            Assert.True(vm.Commit());
            if (i == 3) vm.Shots[1].PrimerIndex = Signs.PrimerLevel(Signs.Cratered);
        }
        Assert.True(vm.Stopped);
        Assert.StartsWith("Stop and check", vm.Rows[3].Flag);
        Assert.Equal([false, false, false, true, true], vm.Read.Select(r => r.PastStop));
        Assert.Equal([true, true, true, false, false], vm.Rows.Select(r => r.CanPick));
        Assert.DoesNotContain(vm.Rows, r => r.Picked);   // shooting and flagging never pick
        // the user picks the third step, confirms it with a clean string and their own check
        vm.Pick(vm.Rows[2]);
        Assert.True(vm.Rows[2].Picked);
        vm.LogConfirm();
        vm.AddShot();
        vm.Shots[0].VelocityText = "815";
        Assert.True(vm.Commit());
        vm.CheckedBox = true;
        Assert.Equal(StepState.Done, vm.Steps[(int)WorkupStep.Confirm].State);
        Assert.DoesNotContain(said, t => t.Contains("recommend", StringComparison.OrdinalIgnoreCase) || t.Contains("safe", StringComparison.OrdinalIgnoreCase));
        string id = vm.SelectedId;
        vm.Close();
        // a restart: the workup, its strings, the flag, the pick and the check read back
        var again = WorkupOn(new SideStore(folder), load, charges, []);
        again.SelectCommand.Execute(again.Workups.Single(w => w.Id == id));
        Assert.True(again.HasWorkup);
        var stored = WorkupStore.Find(SideStore.ReadOne(WorkupStore.Kind, new SideStore(folder).PathOf(WorkupStore.Name))!, id)!;
        Assert.Equal(charges[2], stored.PickedKg!.Value, 12);
        Assert.True(stored.Checked);
        Assert.Equal(13, stored.Strings.Sum(s => s.Shots.Count));
        Assert.True(again.Stopped);
        Assert.True(again.Rows[2].Picked);
        for (int i = 0; i < again.Rows.Count; i++)
            if (again.Read[i].PastStop && !again.Read[i].Flagged && again.Read[i].Model is { Level: PressureLevel.Ok }) Assert.Equal("Model estimate only", again.Rows[i].ModelStatus);
        Assert.Empty(Directory.GetFiles(folder, "*.damaged-*"));
        again.Close();
    }

    // ── damaged files not fuzzed before ─────────────────────────────────────────────────────────────────────────

    static byte[] GoodRifles()
    {
        var f = new RifleFile { Schema = RifleStore.Schema };
        for (int i = 0; i < 2; i++)
        {
            var r = new Rifle { Id = "r" + i, Name = "Rifle " + i };
            for (int j = 0; j < 2; j++)
            {
                var b = new Barrel { Id = $"b{i}{j}", Name = "Barrel " + j, LengthM = 0.66, TwistM = 0.2286, Fitted = "2026-06-01", RoundsBefore = 10 };
                b.Events.Add(new BarrelEvent { Id = $"f{i}{j}", Kind = BarrelEvent.Fired, Date = "2026-06-10", Rounds = 60 });
                b.Events.Add(new BarrelEvent { Id = $"c{i}{j}", Kind = BarrelEvent.Cleaned, Date = "2026-06-10" });
                b.Events.Add(new BarrelEvent { Id = $"g{i}{j}", Kind = BarrelEvent.Fired, Date = "2026-06-10", Rounds = 5 });
                b.Events.Add(new BarrelEvent { Id = $"l{i}{j}", Kind = BarrelEvent.Lands, Date = "2026-06-11", LengthM = 0.0711 });
                r.Barrels.Add(b);
            }
            f.Rifles.Add(r);
        }
        return JsonSerializer.SerializeToUtf8Bytes(f, SideStore.Json);
    }

    [Fact]
    public void The_Rifles_sheet_opens_on_every_damaged_rifles_file_shows_every_rifle_and_barrel_and_says_so_once()
    {
        Loc.Use("en");
        var good = GoodRifles();
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("r25-rifles-sheet-fuzz"));
            File.WriteAllBytes(store.PathOf(RifleStore.Name), bytes);
            var problems = new List<string>();
            RiflesViewModel vm;
            try
            {
                vm = RiflesOn(store, [], problems);
                foreach (var row in vm.Rifles.ToList())
                {
                    vm.SelectCommand.Execute(row);
                    foreach (var b in vm.Barrels.ToList()) vm.ChooseBarrelCommand.Execute(b);
                    _ = (row.Detail, vm.RoundsText, vm.CleanText, vm.LandsText);
                }
                vm.SetUnits(UnitSet.Imperial);
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.True(vm.IsOpen, name);
            Assert.True(problems.Count <= 1, $"{name}: {string.Join(" | ", problems)}");
            Assert.All(vm.Rifles, r => Assert.False(string.IsNullOrEmpty(r.Detail), name));
            vm.NewRifle();
            Assert.True(vm.HasSelected, name);
            vm.Close();
        }
    }

    [Fact]
    public void The_Workup_guide_opens_through_the_shell_on_every_damaged_rifles_file()
    {
        Loc.Use("en");
        string path = Path.Combine(TestHome.NewFolder("r25-workup-rifles-fuzz"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        var good = GoodRifles();
        foreach (var (name, bytes) in Corpus.Json(good).Take(16).Concat(Corpus.Bytes(good, 8)))
        {
            var store = new SideStore(TestHome.NewFolder("r25-workup-rifles-fuzz-store"));
            File.WriteAllBytes(store.PathOf(RifleStore.Name), bytes);
            // the shell reads rifles.json once, through the Rifles sheet's book: a fresh shell for each damaged file
            using var shell = new Ogive.Features.Shell.ShellViewModel(new Prefs(), ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db")),
                TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
            shell.Workup.Store = () => store;
            shell.Workup.RunWork = work => Task.FromResult(work());
            shell.Rifles.Store = () => store;
            Assert.True(shell.OpenPath(path), name);
            try
            {
                shell.OpenWorkup();
                shell.Workup.NewWorkup();
            }
            catch (Exception e) { Assert.Fail($"{name}: the guide threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.True(shell.Workup.IsOpen, name);
            Assert.True(shell.Workup.HasWorkup, name);
            Assert.All(shell.Workup.BarrelChoices, c => Assert.NotNull(c.Title));
            shell.Workup.Close();
        }
    }

    /// <summary>The .bak's bytes are still on the disk, as the .bak (it read, or was restored and
    /// written back) or set aside beside it (<c>.bak.damaged-…</c>, never written over).</summary>
    static void BakKept(string file, byte[] bak)
    {
        string name = Path.GetFileName(SideStore.BakOf(file));
        var copies = Directory.GetFiles(Path.GetDirectoryName(file)!).Where(f => Path.GetFileName(f).StartsWith(name, StringComparison.Ordinal)).ToList();
        Assert.True(copies.Any(f => File.ReadAllBytes(f).SequenceEqual(bak)), $"the .bak was not kept: {string.Join(", ", copies.Select(Path.GetFileName))}");
    }

    [Theory]
    [InlineData("rifles")]
    [InlineData("workups")]
    public void A_damaged_main_file_and_a_damaged_bak_open_as_what_still_reads_and_both_are_kept(string which)
    {
        Loc.Use("en");
        using var load = OpenCopy();
        byte[] good;
        if (which == "rifles") good = GoodRifles();
        else
        {
            var seed = new SideStore(TestHome.NewFolder("r25-bak-seed"));
            Assert.True(WorkupStore.Open(seed).Change(f => WorkupStore.Add(f, LoadLinks.For(load)!, "", "2026-12-06", "", [0.0025, 0.0026])));
            good = File.ReadAllBytes(seed.PathOf(WorkupStore.Name));
        }
        var damaged = Corpus.Bytes(good).Take(12).Select(d => d.Bytes).ToList();
        for (int i = 0; i < damaged.Count; i++)
        {
            var store = new SideStore(TestHome.NewFolder("r25-bak-both"));
            string file = store.PathOf(which == "rifles" ? RifleStore.Name : WorkupStore.Name);
            File.WriteAllBytes(file, damaged[i]);
            File.WriteAllBytes(SideStore.BakOf(file), damaged[(i + 5) % damaged.Count]);
            // Whether the main file reads as it is (ReadOne renames and writes nothing)
            bool mainReads = which == "rifles" ? SideStore.ReadOne(RifleStore.Kind, file) != null : SideStore.ReadOne(WorkupStore.Kind, file) != null;
            if (which == "rifles")
            {
                var book = RifleStore.Open(store);
                Assert.False(book.ReadOnly);
                Assert.NotNull(book.Data.Rifles);
                if (!mainReads) Assert.NotEqual("", book.DamagedCopy);
                if (book.DamagedCopy.Length > 0) Assert.Equal(damaged[i], File.ReadAllBytes(book.DamagedCopy));
                Assert.True(book.Change(f => f.Rifles.Add(new Rifle { Id = RifleStore.NewId(), Name = "after" }), out var problem), problem?.Message);
                if (!mainReads) BakKept(file, damaged[(i + 5) % damaged.Count]);
                Assert.Equal(SideProblem.None, store.Read(RifleStore.Kind).Problem);
                var vm = RiflesOn(store, [], []);
                Assert.Contains(vm.Rifles, r => r.Title == "after");
                vm.Close();
            }
            else
            {
                var book = WorkupStore.Open(store);
                Assert.False(book.ReadOnly);
                Assert.NotNull(book.Data.Workups);
                if (!mainReads) Assert.NotEqual("", book.DamagedCopy);
                if (book.DamagedCopy.Length > 0) Assert.Equal(damaged[i], File.ReadAllBytes(book.DamagedCopy));
                Assert.True(book.Change(f => WorkupStore.Add(f, LoadLinks.For(load)!, "after", "2026-12-06", "", [0.0025]), out var problem), problem?.Message);
                if (!mainReads) BakKept(file, damaged[(i + 5) % damaged.Count]);
                Assert.Equal(SideProblem.None, store.Read(WorkupStore.Kind).Problem);
                var vm = WorkupOn(store, load, [0.0025], []);
                Assert.NotEmpty(vm.Workups);
                vm.Close();
            }
        }
    }
}
