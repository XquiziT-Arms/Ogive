using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Lessons;
using Xunit;

namespace Ogive.Tests;

/// <summary>The lessons' numbers are GMP's own runs of a made-up sample; the sample is not any real load;
/// the lessons say what the model shows; a late result never lands in a closed sheet or over a newer step; the only
/// thing kept is which lessons are done (ids in the preferences).</summary>
public sealed class W51LessonsTests
{
    /// <summary>Every public field of GMP's result and each data point, to the bit.</summary>
    internal static void Same(object gmp, object ours, string path = "Result")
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

    static Lesson L(string id) => Lessons.Find(id)!;
    static Result R(string id, int step) => Lessons.Run(L(id), step).Result;

    // ── GMP's engine, as it is ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_step_of_every_lesson_is_GMPs_Interior_Run_to_the_bit()
    {
        foreach (var lesson in Lessons.All)
            for (int step = 0; step < lesson.Count; step++)
            {
                var gmp = Interior.Run(Lessons.Changed(lesson, step).Snapshot(), new Settings());
                var ours = Lessons.Run(lesson, step);
                Same(gmp, ours.Result, $"{lesson.Id}[{step}]");
                for (int i = 0; i < gmp.Points.Count; i++)
                {
                    Assert.Equal(gmp.Points[i].pressure, ours.PressureBar[i]);
                    Assert.Equal(gmp.Points[i].time, ours.TimeMs[i]);
                }
            }
    }

    [Fact]
    public void The_start_step_is_the_sample_as_it_is_and_each_other_step_changes_only_its_input()
    {
        string sample = LessonSample.Build().Snapshot().ToString();
        foreach (var lesson in Lessons.All)
        {
            Assert.InRange(lesson.Start, 0, lesson.Count - 1);
            Assert.Equal(sample, Lessons.Changed(lesson, lesson.Start).Snapshot().ToString());
            var f = lesson.Field!;
            double at = LoadEdit.GetBase(LessonSample.Build(), f);
            for (int step = 0; step < lesson.Count; step++)
            {
                if (step == lesson.Start) continue;
                double want = lesson.Kind switch
                {
                    LessonStepKind.Factor => at * lesson.Steps[step],
                    LessonStepKind.Offset => at + lesson.Steps[step],
                    _ => LessonSample.BurnRate(LessonSample.Powders[(int)lesson.Steps[step]]),
                };
                Assert.Equal(want, Lessons.ValueAt(lesson, step), 9);
                Assert.NotEqual(sample, Lessons.Changed(lesson, step).Snapshot().ToString());
            }
        }
    }

    [Fact]
    public void Every_step_has_numbers_and_the_sample_stays_under_its_made_up_limit_burnt_in_the_barrel()
    {
        var sample = Lessons.RunSample();
        Assert.True(sample.HasNumbers);
        Assert.True(sample.Result.MaxPressure < sample.MaxAllowedBar);
        Assert.True(sample.Result.BurnoutInBarrel);
        Assert.True(sample.Result.LoadRatio < 1);
        foreach (var lesson in Lessons.All)
            for (int step = 0; step < lesson.Count; step++)
                Assert.True(Lessons.Run(lesson, step).HasNumbers, $"{lesson.Id}[{step}]");
    }

    /// <summary>What each lesson tells the user to look for is what GMP's engine shows on the sample.</summary>
    [Fact]
    public void Each_lesson_shows_what_its_words_say()
    {
        // charge: a tenth more powder adds far more than a tenth to the peak, less than a tenth to the velocity
        var c = Lessons.RunSample().Result;
        var more = R("charge", 4);
        Assert.True(more.MaxPressure / c.MaxPressure > 1.15);
        Assert.True(more.MuzzleVelocity / c.MuzzleVelocity < 1.10);
        for (int i = 1; i < 5; i++) Assert.True(R("charge", i).MaxPressure > R("charge", i - 1).MaxPressure);
        // fill: over 100 % at the last step
        Assert.True(R("fill", 0).LoadRatio < 1 && R("fill", 4).LoadRatio > 1);
        // seating: deeper, higher peak and fuller case
        for (int i = 1; i < 6; i++)
        {
            Assert.True(R("seating", i).MaxPressure > R("seating", i - 1).MaxPressure);
            Assert.True(R("seating", i).LoadRatio > R("seating", i - 1).LoadRatio);
        }
        // barrel: longer, more velocity and less pressure at the muzzle, the peak almost the same
        for (int i = 1; i < 5; i++)
        {
            Assert.True(R("barrel", i).MuzzleVelocity > R("barrel", i - 1).MuzzleVelocity);
            Assert.True(R("barrel", i).MuzzlePressure < R("barrel", i - 1).MuzzlePressure);
            Assert.InRange(R("barrel", i).MaxPressure / c.MaxPressure, 0.98, 1.02);
        }
        // burnout: half the barrel leaves powder unburnt; the full barrel burns it all
        Assert.False(R("burnout", 0).BurnoutInBarrel);
        Assert.True(R("burnout", 0).z < 1);
        Assert.True(R("burnout", 4).BurnoutInBarrel);
        Assert.True(R("burnout", 0).MuzzlePressure > R("burnout", 4).MuzzlePressure);
        // temperature, case, lots, bullet, model: the peak follows the input's way
        for (int i = 1; i < 5; i++)
        {
            Assert.True(R("temperature", i).MaxPressure > R("temperature", i - 1).MaxPressure);
            Assert.True(R("temperature", i).MuzzleVelocity > R("temperature", i - 1).MuzzleVelocity);
            Assert.True(R("case", i).MaxPressure < R("case", i - 1).MaxPressure);
            Assert.True(R("lots", i).MaxPressure > R("lots", i - 1).MaxPressure);
            Assert.True(R("bullet", i).MaxPressure > R("bullet", i - 1).MaxPressure);
            Assert.True(R("bullet", i).MuzzleVelocity < R("bullet", i - 1).MuzzleVelocity);
            Assert.NotEqual(R("model", i).MaxPressure, R("model", i - 1).MaxPressure);
        }
        // powder: the faster one peaks higher and earlier and is burnt sooner
        var slow = Lessons.Run(L("powder"), 0);
        var fast = Lessons.Run(L("powder"), 2);
        Assert.True(slow.Result.MaxPressure < c.MaxPressure && c.MaxPressure < fast.Result.MaxPressure);
        double PeakAt(Simulation s) => s.TimeMs[Array.IndexOf(s.PressureBar, s.PressureBar.Max())];
        Assert.True(PeakAt(fast) < PeakAt(slow));
        Assert.True(slow.Result.z <= fast.Result.z);
    }

    [Fact]
    public void The_sample_is_made_up_not_any_of_GMPs_loads_and_says_so_in_its_names()
    {
        var doc = LessonSample.Build();
        Assert.Equal(Loc.T("Lessons.Sample.Cartridge"), Uri.UnescapeDataString(doc.Get("caliber", "CaliberName") ?? ""));
        Assert.Equal(Loc.T("Lessons.Sample.Powder"), Uri.UnescapeDataString(doc.Get("propellant", "pname") ?? ""));
        var mine = new[] { Fields.CaseVolume, Fields.BulletWeight, Fields.Charge, Fields.Ba }.Select(f => LoadEdit.GetBase(doc, f)).ToArray();
        int seen = 0;
        foreach (var file in Directory.EnumerateFiles(GmpLoads.Folder, "*.grtload"))
        {
            LoadDocument load;
            try { load = GrtLoadFile.Open(file); } catch { continue; }
            var theirs = new[] { Fields.CaseVolume, Fields.BulletWeight, Fields.Charge, Fields.Ba }.Select(f => LoadEdit.GetBase(load, f)).ToArray();
            Assert.False(mine.Zip(theirs).All(p => Math.Abs(p.First - p.Second) < 1e-9), Path.GetFileName(file));
            Assert.False(Math.Abs(mine[1] - theirs[1]) < 1e-9 && Math.Abs(mine[2] - theirs[2]) < 1e-9, Path.GetFileName(file));
            seen++;
        }
        Assert.True(seen > 0);
    }

    // ── words ────────────────────────────────────────────────────────────────────────────────────────────────────

    static IReadOnlyDictionary<string, string> English() => Loc.Texts("en");

    [Fact]
    public void Every_lesson_has_its_words_and_the_banner_says_teaching_example_not_load_data()
    {
        var en = English();
        foreach (var l in Lessons.All)
            foreach (var part in new[] { "Title", "Body", "Try", "Look" })
                Assert.True(en.ContainsKey($"Lessons.{l.Id}.{part}"), $"Lessons.{l.Id}.{part}");
        foreach (var p in LessonSample.Powders) Assert.True(en.ContainsKey("Lessons.Powder." + p));
        foreach (var p in new[] { "Cartridge", "Rifle", "Bullet", "Powder" }) Assert.Contains("made up", en["Lessons.Sample." + p]);
        Assert.Equal("Teaching example, not load data", en["Lessons.Banner"]);
        Assert.Equal("Model estimate", en["Lessons.ModelEstimate"]);
        Assert.Contains("Teaching example, not load data", en["Lessons.ChartName"]);
    }

    [Fact]
    public void The_lessons_English_never_says_safe_best_recommended_or_optimal_nor_CUP_or_GRT()
    {
        var bad = new Regex(@"\b(safe\w*|best|recommend\w*|optimal\w*|optimum)\b", RegexOptions.IgnoreCase);
        var units = new Regex(@"\b(CUP|GRT)\b");
        foreach (var (key, text) in English().Where(p => p.Key.StartsWith("Lessons.", StringComparison.Ordinal)))
        {
            Assert.False(bad.IsMatch(text), key);
            Assert.False(units.IsMatch(text), key);
        }
    }

    // ── progress ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Done_lessons_round_trip_in_the_preferences_and_bad_entries_are_dropped()
    {
        string file = Path.Combine(TestHome.NewFolder("lessons-prefs"), "prefs.json");
        new Prefs { LessonsDone = ["charge", "", new string('x', 41), "charge", "a-later-lesson"] }.Save(file);
        var back = Prefs.Load(file);
        Assert.Equal(["charge", "a-later-lesson"], back.LessonsDone);
        back.Save(file);
        Assert.Equal(["charge", "a-later-lesson"], Prefs.Load(file).LessonsDone);
        Assert.Equal(["curve", "charge"], Lessons.Known(["charge", "nope", "curve", "charge"]));
    }

    static LessonsViewModel Inline(Prefs? prefs = null) => new() { Prefs = prefs, Work = f => Task.FromResult(f()) };

    [Fact]
    public void The_sheet_opens_at_the_first_lesson_not_done_and_marks_keep_only_ids()
    {
        int saves = 0;
        var prefs = new Prefs { LessonsDone = ["curve", "someday"] };
        var vm = Inline(prefs);
        vm.SaveProgress = () => saves++;
        vm.Open(UnitSet.Metric);
        Assert.Equal("charge", vm.LessonId);
        Assert.Equal(Loc.F("Lessons.Progress", 1, 12), vm.Progress);
        vm.ToggleDone();
        Assert.Equal(1, saves);
        Assert.Equal(["curve", "charge", "someday"], prefs.LessonsDone);
        Assert.True(vm.IsDone);
        vm.ToggleDone();
        Assert.Equal(["curve", "someday"], prefs.LessonsDone);
        vm.Open(UnitSet.Metric, "model");
        Assert.Equal("model", vm.LessonId);
        Assert.False(vm.CanNext);
    }

    [Fact]
    public void Every_step_shows_a_chart_and_six_model_estimates_against_the_sample()
    {
        var vm = Inline();
        vm.Open(UnitSet.Metric, "curve");
        foreach (var line in vm.Lines)
        {
            vm.ChooseLesson(line);
            Assert.Equal(Lessons.Find(line.Id)!.Count, vm.Steps.Count);
            Assert.Single(vm.Steps, s => s.IsStart);
            foreach (var step in vm.Steps.ToList())
            {
                vm.ChooseStep(step);
                Assert.True(vm.HasResult, $"{line.Id}[{step.Index}]");
                Assert.Equal(6, vm.Readouts.Count);
                Assert.NotEmpty(vm.Chart.X);
                Assert.Equal(Loc.T("Lessons.MadeUpLimit"), vm.Chart.LimitLabel);
                Assert.Equal(step.IsStart ? 0 : 1, vm.Chart.Overlays.Count);
                Assert.Equal(!step.IsStart, vm.CanReset);
                Assert.All(vm.Readouts, r => Assert.Equal(step.IsStart, r.Change.Length == 0));
                Assert.Equal(step.Spoken, vm.StepNow);
            }
            vm.Reset();
            Assert.Equal(Lessons.Find(line.Id)!.Start, vm.Step);
        }
    }

    [Fact]
    public async Task A_late_result_never_lands_in_a_closed_sheet()
    {
        var held = new TaskCompletionSource<(Simulation, Simulation)>();
        var vm = new LessonsViewModel { Work = _ => held.Task };
        vm.Open(UnitSet.Metric, "charge");
        Assert.True(vm.Busy);
        var working = vm.Working;
        vm.Close();
        var s = Lessons.RunSample();
        held.SetResult((s, s));
        await working;
        Assert.False(vm.HasResult);
        Assert.Empty(vm.Readouts);
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public async Task A_late_result_never_writes_over_a_newer_step()
    {
        var held = new Queue<TaskCompletionSource<(Simulation, Simulation)>>();
        var vm = new LessonsViewModel
        {
            Work = f => { var t = new TaskCompletionSource<(Simulation, Simulation)>(); held.Enqueue(t); return t.Task; },
        };
        vm.Open(UnitSet.Metric, "charge");
        var first = held.Dequeue();
        var firstWork = vm.Working;
        vm.ChooseStep(vm.Steps[4]);
        var second = held.Dequeue();
        var secondWork = vm.Working;
        var s = Lessons.RunSample();
        first.SetResult((s, s));
        await firstWork;
        Assert.False(vm.HasResult);
        var hot = Lessons.Run(L("charge"), 4);
        second.SetResult((s, hot));
        await secondWork;
        Assert.True(vm.HasResult);
        Assert.Equal(Format.Pressure(hot.Result.MaxPressure, UnitSet.Metric), vm.Readouts[1].Value);
    }
}

/// <summary>The sandbox never writes to the user's store. Alone (no other test writes meanwhile): every file
/// under the test home (preferences, user database, loads folder, side files) is the same after running every step of
/// every lesson through the shell's sheet; marking a lesson done changes only the preferences, and only by lesson ids.</summary>
[Collection("Language")]
public sealed class W51LessonsNoWritesTests
{
    static Dictionary<string, string> Files() =>
        Directory.EnumerateFiles(TestHome.Folder, "*", SearchOption.AllDirectories).ToDictionary(f => f, f =>
        {
            // an empty entry is never read: another test leaves a FIFO here, and opening one waits for a writer forever
            try { return new FileInfo(f).Length == 0 ? "empty" : Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "busy"; }
        });

    [Fact]
    public void Running_every_lesson_step_writes_nothing_and_done_marks_keep_only_ids()
    {
        using var shell = TestHome.Shell();
        shell.Lessons.Work = f => Task.FromResult(f());
        string? load = shell.Session?.Doc.Snapshot().ToString();
        var before = Files();

        shell.OpenLessons();
        Assert.True(shell.Lessons.IsOpen);
        foreach (var line in shell.Lessons.Lines)
        {
            shell.Lessons.ChooseLesson(line);
            foreach (var step in shell.Lessons.Steps.ToList()) shell.Lessons.ChooseStep(step);
            Assert.True(shell.Lessons.HasResult);
        }
        shell.Lessons.Close();

        var after = Files();
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        foreach (var (file, hash) in before) Assert.True(hash == after[file], file + " changed");
        Assert.Equal(load, shell.Session?.Doc.Snapshot().ToString());

        // a done mark saves the preferences, and they hold lesson ids only, never a sample number
        shell.OpenLessons("burnout");
        shell.Lessons.ToggleDone();
        shell.Lessons.Close();
        Assert.Contains("burnout", shell.Prefs.LessonsDone);
        string prefs = File.ReadAllText(Prefs.DefaultFile);
        var done = JsonDocument.Parse(prefs).RootElement.GetProperty("LessonsDone");
        Assert.All(done.EnumerateArray(), id => Assert.NotNull(Lessons.Find(id.GetString()!)));
        foreach (var name in new[] { "Lessons.Sample.Cartridge", "Lessons.Sample.Powder" }) Assert.DoesNotContain(Loc.T(name), prefs);
        var changed = Files().Where(p => !before.TryGetValue(p.Key, out var h) || h != p.Value).Select(p => p.Key).ToList();
        Assert.Equal([Prefs.DefaultFile], changed);

        shell.Prefs.LessonsDone = [];
        shell.Prefs.Save();
    }
}
