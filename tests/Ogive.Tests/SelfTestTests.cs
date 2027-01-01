using System.Diagnostics;
using Ogive.Core;
using Ogive.SelfTest;

namespace Ogive.Tests;

/// <summary>The headless self-test (Ogive.exe --selftest, OgiveSelfTest.exe): its stored engine results, the console
/// copy of Ogive.exe, and a whole run on this computer.</summary>
[Collection("Timed")]   // Its time budgets are measured with the rest of this assembly finished, not beside it
public class SelfTestTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "packaging", "console_exe.py"))) return d.FullName;
        throw new DirectoryNotFoundException("packaging/console_exe.py");
    }

    /// <summary>The self-test's example loads and their results are in this checkout (not in Ogive's public copy,
    /// nor in the source zip).</summary>
    static bool ExamplesInTree => File.Exists(Path.Combine(Root(), "src", "Ogive", "SelfTest", "Examples.targets")) && GmpLoads.Present;

    static IEnumerable<(string Name, string Path)> Examples() =>
        Examples_.Names.Zip(GmpLoads.Examples.Select(GmpLoads.Path_));

    /// <summary>OGIVE_SELFTEST_WRITE=1 writes the file anew (after a deliberate engine change, then rebuild).</summary>
    [Fact]
    public void The_stored_engine_results_are_this_engines_results_for_the_example_loads()
    {
        if (!ExamplesInTree) Assert.Skip("no example loads in this checkout (src/Ogive/SelfTest/Examples.targets)");
        string file = Path.Combine(Root(), "src", "Ogive", "SelfTest", "engine-expected.json");
        string now = EngineCheck.ExpectedJson(Examples());
        if (Environment.GetEnvironmentVariable("OGIVE_SELFTEST_WRITE") == "1") File.WriteAllText(file, now);
        Assert.True(File.Exists(file), "src/Ogive/SelfTest/engine-expected.json is missing: run this test with OGIVE_SELFTEST_WRITE=1");
        Assert.Equal(File.ReadAllText(file).Replace("\r\n", "\n"), now);
        // and the build carries it
        using var stream = typeof(EngineCheck).Assembly.GetManifestResourceStream("Ogive.SelfTest.engine-expected.json");
        Assert.NotNull(stream);
        Assert.Equal(GmpLoads.Examples.Length, Examples_.Names.Count);   // a development build carries all three, in order
        for (int i = 0; i < Examples_.Names.Count; i++)
            Assert.NotNull(typeof(EngineCheck).Assembly.GetManifestResourceStream($"Ogive.SelfTest.Example {i + 1} - {Examples_.Names[i]}.grtload"));
    }

    [Fact]
    public void The_examples_carried_inside_Ogive_are_GMPs_example_loads_unchanged()
    {
        string folder = TestHome.NewFolder("examples");
        var staged = Examples_.Stage(folder);
        foreach (var ((_, gmp), mine) in Examples().Zip(staged))
            Assert.Equal(File.ReadAllBytes(gmp), File.ReadAllBytes(mine));
    }

    [Fact]
    public void The_console_copy_of_Ogive_exe_differs_only_in_the_subsystem()
    {
        var apphost = Directory.Exists(NugetHosts) ? Directory.GetFiles(NugetHosts, "apphost.exe", SearchOption.AllDirectories).FirstOrDefault() : null;
        if (apphost == null) { Assert.Skip("no Windows apphost in the NuGet cache"); return; }
        string folder = TestHome.NewFolder("console");
        var bytes = File.ReadAllBytes(apphost);
        Assert.Equal(3, SystemChecks.Subsystem(apphost));
        // make a window program of it, as publishing Ogive does (WinExe)
        int at = BitConverter.ToInt32(bytes, 0x3C) + 24 + 68;
        bytes[at] = 2;
        File.WriteAllBytes(Path.Combine(folder, "Ogive.exe"), bytes);
        if (!Python(Path.Combine(Root(), "packaging", "console_exe.py"), folder, out int exit)) { Assert.Skip("no Python on this machine"); return; }
        Assert.Equal(0, exit);
        string copy = Path.Combine(folder, "OgiveSelfTest.exe");
        Assert.Equal(2, SystemChecks.Subsystem(Path.Combine(folder, "Ogive.exe")));
        Assert.Equal(3, SystemChecks.Subsystem(copy));
        var a = File.ReadAllBytes(Path.Combine(folder, "Ogive.exe"));
        var b = File.ReadAllBytes(copy);
        Assert.Equal(a.Length, b.Length);
        Assert.Equal([at], Enumerable.Range(0, a.Length).Where(i => a[i] != b[i]));
        // run twice: the copy is made from the window program only
        File.Copy(copy, Path.Combine(folder, "Ogive.exe"), true);
        Python(Path.Combine(Root(), "packaging", "console_exe.py"), folder, out exit);
        Assert.NotEqual(0, exit);
    }

    /// <summary>Patching a signed Ogive.exe would break its signature, so the script refuses it.</summary>
    [Fact]
    public void The_console_copy_is_refused_for_a_signed_Ogive_exe()
    {
        var apphost = Directory.Exists(NugetHosts) ? Directory.GetFiles(NugetHosts, "apphost.exe", SearchOption.AllDirectories).FirstOrDefault() : null;
        if (apphost == null) { Assert.Skip("no Windows apphost in the NuGet cache"); return; }
        string folder = TestHome.NewFolder("console-signed");
        var bytes = File.ReadAllBytes(apphost);
        int optional = BitConverter.ToInt32(bytes, 0x3C) + 24;
        bytes[optional + 68] = 2;
        int directories = optional + (BitConverter.ToUInt16(bytes, optional) == 0x10B ? 96 : 112);
        Assert.True(BitConverter.ToUInt32(bytes, directories - 4) > 4);
        Assert.Equal(0UL, BitConverter.ToUInt64(bytes, directories + 32));   // the apphost is not signed
        BitConverter.GetBytes(bytes.Length).CopyTo(bytes, directories + 32); // a certificate table, as signing adds
        BitConverter.GetBytes(16).CopyTo(bytes, directories + 36);
        File.WriteAllBytes(Path.Combine(folder, "Ogive.exe"), bytes);
        if (!Python(Path.Combine(Root(), "packaging", "console_exe.py"), folder, out int exit)) { Assert.Skip("no Python on this machine"); return; }
        Assert.NotEqual(0, exit);
        Assert.False(File.Exists(Path.Combine(folder, "OgiveSelfTest.exe")));
    }

    static string NugetHosts => Path.Combine(Environment.GetEnvironmentVariable("NUGET_PACKAGES")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"), "microsoft.netcore.app.host.win-x64");

    static bool Python(string script, string arg, out int exit)
    {
        exit = -1;
        foreach (var exe in new[] { "python3", "python" })
            try
            {
                using var run = Process.Start(new ProcessStartInfo(exe) { ArgumentList = { script, arg }, RedirectStandardError = true, RedirectStandardOutput = true });
                if (run == null) continue;
                run.WaitForExit();
                exit = run.ExitCode;
                return true;
            }
            catch (System.ComponentModel.Win32Exception) { }
        return false;
    }

    [Fact]
    public void The_package_script_makes_the_console_copy_and_the_READ_ME_names_the_self_test()
    {
        string root = Root();
        string package = File.ReadAllText(Path.Combine(root, "packaging", "package.sh"));
        Assert.Contains("console_exe.py", package);
        string readme = File.ReadAllText(Path.Combine(root, "packaging", "readme.py"));
        Assert.Contains("SelfTest.Readme", readme);
        foreach (var file in Directory.GetFiles(Path.Combine(root, "src", "Ogive", "Lang"), "*.json"))
        {
            var texts = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            Assert.Contains("OgiveSelfTest.exe report.txt", texts["SelfTest.Readme"]);
            Assert.Contains("Ogive.exe --selftest report.txt", texts["SelfTest.Readme"]);
        }
    }

    /// <summary>The zip never holds a side file of the user's. Every side file's name is in package.sh's must-not list,
    /// every bundle part is one of them, and manual-loads never travels in a bundle.</summary>
    [Fact]
    public void The_package_must_not_list_names_every_side_file()
    {
        string root = Root();
        string package = File.ReadAllText(Path.Combine(root, "packaging", "package.sh"));
        var m = System.Text.RegularExpressions.Regex.Match(package, @"\(\^\|/\)\(([a-z|-]+)\)\\\.json(?:\(\\\.bak\)\?)?\$");
        Assert.True(m.Success, "package.sh has a side-file group in its must-not list");
        var banned = m.Groups[1].Value.Split('|').ToHashSet(StringComparer.Ordinal);
        var names = Directory.GetFiles(Path.Combine(root, "src", "Ogive", "Core", "Store"), "*.cs")
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "public const string Name = \"([a-z0-9-]+)\";").Select(x => x.Groups[1].Value))
            .ToList();
        Assert.Contains("range-hands", names);
        Assert.Contains("cast", names);
        foreach (var n in names) Assert.True(banned.Contains(n), n + ".json is not in package.sh's must-not list");
        foreach (var n in new[] { Ogive.Core.Store.RangeHandsStore.Name, Ogive.Core.Store.RangeWaitsStore.Name, Ogive.Core.Store.GroupStatsStore.Name,
                     Ogive.Core.Store.Equipment.Name, Ogive.Core.Store.Handguns.Name, Ogive.Core.Store.CastLog.Name, Ogive.Core.Store.PressureTraces.Name,
                     Ogive.Core.Store.Checklists.Name, Ogive.Core.Store.BrassCases.Name, Ogive.Core.Store.BatchRecipes.Name,
                     Ogive.Core.Store.ManualLoads.Name, Ogive.Core.Store.Suppressors.Name, Ogive.Core.Store.MatchLog.Name,
                     Ogive.Core.Store.StringConditions.Name, Ogive.Core.Store.WeatherLogs.Name, Ogive.Core.Store.OpticsStore.Name })
            Assert.Contains(n, banned);
        // Every part a bundle may carry is a side file of the store (and so on the must-not list), every
        // side file travels except the user's typed copy of published loads, which never does
        foreach (var part in Ogive.Core.Store.Bundles.Parts) Assert.True(names.Contains(part) && banned.Contains(part), part + " is a bundle part but not a listed side file");
        Assert.Equal(Ogive.Core.Store.Bundles.Parts.Count, Ogive.Core.Store.Bundles.Parts.Distinct().Count());
        Assert.DoesNotContain(Ogive.Core.Store.ManualLoads.Name, Ogive.Core.Store.Bundles.Parts);
        foreach (var n in new[] { Ogive.Core.Store.StringConditions.Name, Ogive.Core.Store.WeatherLogs.Name, Ogive.Core.Store.OpticsStore.Name,
                     Ogive.Core.Store.Checklists.Name, Ogive.Core.Store.BrassCases.Name, Ogive.Core.Store.BatchRecipes.Name,
                     Ogive.Core.Store.Suppressors.Name, Ogive.Core.Store.MatchLog.Name })
            Assert.Contains(n, Ogive.Core.Store.Bundles.Parts);
    }

    /// <summary>The self-test's screens budget, per scene laid out (twice the 118 ms a scene measured on
    /// the Mac with the self-test alone; see the test below).</summary>
    const int ScreenMsPerScene = 240;

    /// <summary>The whole self-test as its own process, as on a Windows PC over ssh: no window, done in under two
    /// minutes, exit 0, a report with no failure, pictures beside it, and nothing left in the temp folder.</summary>
    [Fact]
    public async Task The_self_test_runs_headless_here_passes_and_cleans_up_within_its_time_budget()
    {
        // the walk and the engine checks below count on the example loads the development build carries
        if (!ExamplesInTree) Assert.Skip("no example loads in this checkout (src/Ogive/SelfTest/Examples.targets)");
        string folder = TestHome.NewFolder("selftest"), temp = TestHome.NewFolder("selftest-temp");
        string report = Path.Combine(folder, "report.txt");
        string config = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ? "Release" : "Debug";
        string dll = Path.Combine(Root(), "src", "Ogive", "bin", config, "net10.0", "Ogive.dll");
        Assert.True(File.Exists(dll), dll);
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            ArgumentList = { dll, "--selftest", report },
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
        };
        start.Environment["TMPDIR"] = temp;
        start.Environment["TEMP"] = temp;
        start.Environment["TMP"] = temp;
        var clock = Stopwatch.StartNew();
        using var run = Process.Start(start)!;
        run.StandardInput.Close();                     // nothing waits for input
        var output = run.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var errors = run.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        // the run ends itself: its own watchdog stops it at DefaultTimeout, so this waits for its exit; the guard
        // only catches a watchdog that failed (it was a fixed 3 minutes, shorter than the budgets below)
        int watchdog = Ogive.SelfTest.SelfTest.DefaultTimeout(Loc.Languages.Count);
        limit.CancelAfter(TimeSpan.FromSeconds(watchdog + 60));
        try { await run.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException) { run.Kill(true); Assert.Fail($"the self-test's watchdog did not end it in {watchdog} s"); }
        clock.Stop();
        string said = await output, problems = await errors;
        string text = File.ReadAllText(report);
        Assert.True(run.ExitCode == 0, $"exit {run.ExitCode}\n{text}\n{problems}");
        // The budget was "under two minutes" for the whole run, about 100 s alone on the Mac, but
        // 121-145 s when this assembly's other tests and the UI tests run beside it on the same processor (one
        // `dotnet test Ogive.sln`), and 158 s on the Windows PC in 0.10.1. Nearly all of it is the Screens walk, one
        // per language. So the budget is per section, read from the report's time line: at most 8 s a language for
        // the walks (3.8 s here alone, 5.4 s side by side, 5.9 s on the PC) and 30 s for all the other sections, with
        // the whole run inside the self-test's own watchdog. A walk that got twice as slow still fails here.
        string times = text.Split('\n').Single(l => l.StartsWith("Time: ", StringComparison.Ordinal)).TrimEnd('\r');
        var took = System.Text.RegularExpressions.Regex.Matches(times, @"(?:: |, )([^,;]+?) (\d+) s")
            .ToDictionary(m => m.Groups[1].Value, m => int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
        int languages = Loc.Languages.Count;
        // The screens budget is per scene, not per language. A fixed 8 s a language (216 s) stopped fitting when the
        // walk grew to 61 scenes (about 40 % more). Measured on a Mac (other worktrees' agents running, load average
        // about 6), the self-test alone (`Ogive.dll --selftest`, Debug, 27 languages, en/ja/de drawn in both themes):
        // 1830 scenes in 216 s, 118 ms a scene; full test runs side by side took about 173 ms a scene. The budget is
        // twice the quiet figure, 240 ms a scene, read against the scene count the report itself gives, so a new scene
        // adds its own time and a walk twice as slow as quiet still fails.
        string scenesLine = text.Split('\n').Single(l => l.StartsWith("PASS  screens: ", StringComparison.Ordinal));
        int scenes = int.Parse(System.Text.RegularExpressions.Regex.Match(scenesLine, @"screens: (\d+) screens").Groups[1].Value,
            System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(scenes >= 30 * languages, scenesLine);   // every language walked, not a walk cut short
        Assert.True(took["Screens"] * 1000 <= ScreenMsPerScene * scenes,
            $"the screens took {took["Screens"]} s for {scenes} scenes (budget {ScreenMsPerScene} ms a scene)\n{times}");
        Assert.True(took.Where(t => t.Key != "Screens").Sum(t => t.Value) <= 30, times);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(Ogive.SelfTest.SelfTest.DefaultTimeout(languages)), $"took {clock.Elapsed.TotalSeconds:0} s\n{times}");
        Assert.DoesNotContain("\nFAIL", text);
        Assert.Contains("RESULT: PASS", text);
        Assert.Contains("RESULT: PASS", said);
        foreach (var section in new[] { "System", "Database", "Folders", "Engine", "Speed", "Fonts", "Languages", "Screens", "Writers" })
            Assert.Contains($"== {section}", text);
        // every engine check compared with the stored results (none skipped)
        Assert.Equal(3, text.Split('\n').Count(l => l.StartsWith("PASS  engine:", StringComparison.Ordinal)));
        Assert.Equal(27, text.Split('\n').Count(l => l.StartsWith("PASS  fit:", StringComparison.Ordinal)));
        Assert.Contains("PASS  speed: same numbers", text);   // Parallel and remembered ladders, to the bit
        var pictures = Directory.GetFiles(Path.Combine(folder, "report-pictures"), "*.png");
        foreach (var tag in new[] { "en-dark", "en-light", "ja-dark", "ja-light", "de-dark", "de-light" })
            Assert.Contains(pictures, p => p.EndsWith($"canvas-{tag}.png", StringComparison.Ordinal));
        Assert.Empty(Directory.GetFileSystemEntries(temp));
    }

    // ---- The report path ----

    [Fact]
    public void A_timeout_or_language_list_after_a_space_is_read_as_the_option_not_as_the_report()
    {
        var o = Options.Parse(["--selftest", "--timeout", "600", "--lang", "de,fi", "out.txt"]);
        Assert.Equal(("out.txt", 600, "de,fi", true, (string?)null), (o.Report, o.Timeout, o.Languages, o.Pictures, o.Error));
        o = Options.Parse(["--selftest", "--timeout=600", "--lang=de", "--no-pictures"]);
        Assert.Equal((null, 600, "de", false, (string?)null), (o.Report, o.Timeout, o.Languages, o.Pictures, o.Error));
        o = Options.Parse(["--db", "x/GordonsReloadingTool.db", "--selftest", "r.txt"]);
        Assert.Equal(("r.txt", (int?)null), (o.Report, o.Timeout));
        Assert.NotNull(Options.Parse(["--selftest", "--timeout", "soon"]).Error);
        Assert.NotNull(Options.Parse(["--selftest", "--timeout"]).Error);
        Assert.NotNull(Options.Parse(["--selftest", "a.txt", "b.txt"]).Error);
    }

    [Theory]
    [InlineData("My load.grtload")]
    [InlineData("Ogive.dll")]
    [InlineData("Ogive.exe")]
    [InlineData("GordonsReloadingTool.db")]
    [InlineData("report")]
    public void A_report_path_that_is_not_a_txt_file_is_refused_and_a_file_there_is_left_as_it_is(string name)
    {
        string folder = TestHome.NewFolder("report-ext"), path = Path.Combine(folder, name);
        var bytes = "<load>mine</load>"u8.ToArray();
        File.WriteAllBytes(path, bytes);
        Assert.NotNull(Report.Problem(path));
        Assert.Throws<ReportRefusedException>(() => Report.Create(path, TextWriter.Null));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        File.Delete(path);
        Assert.NotNull(Report.Problem(path));   // refused even when not there
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void A_txt_file_that_is_not_a_report_is_left_as_it_is_and_an_old_report_is_written_over()
    {
        string folder = TestHome.NewFolder("report-txt");
        string notes = Path.Combine(folder, "notes.txt");
        File.WriteAllText(notes, "my shooting notes\r\nOgive 0.10.0 self-test, but on line two\r\n");
        var before = File.ReadAllBytes(notes);
        Assert.Contains("not an Ogive self-test report", Report.Problem(notes));
        Assert.Throws<ReportRefusedException>(() => Report.Create(notes, TextWriter.Null));
        Assert.Equal(before, File.ReadAllBytes(notes));
        Assert.NotNull(Report.Problem(folder));   // a folder

        string old = Path.Combine(folder, "report.txt");
        var first = Report.Create(old, TextWriter.Null);
        first.Line("Ogive 0.10.0 self-test, GMP engine 0.1.361");
        first.Line(new string('x', 2000));
        first.Finish(TimeSpan.Zero, null);
        Assert.Null(Report.Problem(old));
        var again = Report.Create(old, TextWriter.Null);
        again.Line("Ogive 0.10.1 self-test, GMP engine 0.1.361");
        again.Finish(TimeSpan.Zero, null);
        string text = File.ReadAllText(old);
        Assert.StartsWith("Ogive 0.10.1 self-test", text.TrimStart('﻿'));
        Assert.DoesNotContain("xxxx", text);   // written over, not added to
    }

    [Fact]
    public void Without_a_report_path_the_report_goes_to_the_desktop_or_temp_never_the_current_folder()
    {
        string path = SelfTest.SelfTest.DefaultReport();
        string folder = Path.GetDirectoryName(path)!;
        Assert.Equal("Ogive-selftest-report.txt", Path.GetFileName(path));
        Assert.True(Path.IsPathRooted(path));
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        Assert.True(folder == desktop || Path.GetFullPath(folder + Path.DirectorySeparatorChar) == Path.GetFullPath(Path.GetTempPath()), folder);
    }

    [Fact]
    public void The_default_timeout_grows_with_the_languages_checked()
    {
        Assert.Equal(320, SelfTest.SelfTest.DefaultTimeout(1));
        Assert.Equal(840, SelfTest.SelfTest.DefaultTimeout(27));
        Assert.True(SelfTest.SelfTest.DefaultTimeout(27) > SelfTest.SelfTest.DefaultTimeout(3));
    }

    /// <summary>As run from a console: a .grtload given as the report ends with exit 2 and the load unchanged.</summary>
    [Fact]
    public async Task Run_with_a_load_as_the_report_path_exits_2_and_leaves_the_load_as_it_was()
    {
        string folder = TestHome.NewFolder("selftest-refuse");
        string load = Path.Combine(folder, "My load.grtload");
        var bytes = "<load>mine</load>"u8.ToArray();
        File.WriteAllBytes(load, bytes);
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            ArgumentList = { Dll(), "--selftest", "--timeout", "600", load },
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
        };
        using var run = Process.Start(start)!;
        run.StandardInput.Close();
        var output = run.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        string errors = await run.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await run.WaitForExitAsync(TestContext.Current.CancellationToken);
        await output;
        Assert.Equal(2, run.ExitCode);
        Assert.Contains(".txt", errors);
        Assert.Equal(bytes, File.ReadAllBytes(load));
        Assert.Equal([load], Directory.GetFileSystemEntries(folder));
    }

    // ---- The watchdog ----

    /// <summary>A console that takes nothing: the first write blocks until the test ends (a selection in a console
    /// window, an ssh client that stopped reading).</summary>
    sealed class StuckConsole : TextWriter
    {
        public readonly ManualResetEventSlim Entered = new(), Release = new();
        public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;
        public override void Write(char value) { Entered.Set(); Release.Wait(); }
        public override void Write(string? value) { Entered.Set(); Release.Wait(); }
        public override void WriteLine(string? value) { Entered.Set(); Release.Wait(); }
    }

    /// <summary>A report file whose write blocks once asked to (a stalled network share).</summary>
    sealed class StuckFile : MemoryStream
    {
        public volatile bool Stick;
        public readonly ManualResetEventSlim Entered = new(), Release = new();
        public override void Write(byte[] buffer, int offset, int count) { Hold(); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { Hold(); base.Write(buffer); }
        void Hold() { if (!Stick) return; Entered.Set(); Release.Wait(); }
    }

    [Fact]
    public async Task A_console_that_takes_nothing_does_not_hold_the_report_and_the_watchdog_still_ends_the_run()
    {
        var console = new StuckConsole();
        var file = new MemoryStream();
        var report = new Report(file, console) { Drain = TimeSpan.FromMilliseconds(100) };
        try
        {
            report.Line("Ogive 0.10.1 self-test, GMP engine 0.1.361");
            Assert.True(console.Entered.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));   // the console writer is stuck now
            // (threads of their own, as the self-test's are: a pool thread can wait for seconds beside 1,000 other tests)
            var lines = Task.Factory.StartNew(() => { for (int i = 0; i < 50; i++) report.Add(Outcome.Pass, $"check {i}", "fine"); },
                TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            await lines.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);   // throws if a check waited for the console
            using var exited = new ManualResetEventSlim();
            int code = -1, cleaned = 0, killed = 0;
            SelfTest.SelfTest.Watchdog(report, Stopwatch.StartNew(), 0, () => cleaned++, c => { code = c; exited.Set(); }, () => killed++, TimeSpan.FromSeconds(30));
            Assert.True(exited.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken), "the watchdog did not end the run");
            Assert.Equal((1, 1, 0), (code, cleaned, killed));
            string text = System.Text.Encoding.UTF8.GetString(file.ToArray());
            Assert.Contains("FAIL  timeout:", text);
            Assert.Contains("PASS  check 49: fine", text);
            Assert.Contains("RESULT: FAIL", text);
        }
        finally { console.Release.Set(); }
    }

    [Fact]
    public void A_report_file_stuck_in_a_write_does_not_keep_the_watchdog_from_ending_the_run()
    {
        var file = new StuckFile();
        var report = new Report(file, TextWriter.Null);
        try
        {
            report.Line("Ogive 0.10.1 self-test, GMP engine 0.1.361");
            file.Stick = true;
            new Thread(() => report.Add(Outcome.Pass, "stuck", "holds the report")) { IsBackground = true }.Start();   // not the pool
            Assert.True(file.Entered.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            using var exited = new ManualResetEventSlim();
            int code = -1;
            var clock = Stopwatch.StartNew();
            SelfTest.SelfTest.Watchdog(report, clock, 0, () => { }, c => { code = c; exited.Set(); }, () => { }, TimeSpan.FromSeconds(30));
            Assert.True(exited.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken), "the watchdog waited on the stuck report");
            Assert.Equal(1, code);
        }
        finally { file.Release.Set(); }
    }

    [Fact]
    public void The_killer_ends_the_run_when_exit_itself_hangs()
    {
        var report = new Report(new MemoryStream(), TextWriter.Null);
        using var killed = new ManualResetEventSlim();
        using var hold = new ManualResetEventSlim();
        try
        {
            SelfTest.SelfTest.Watchdog(report, Stopwatch.StartNew(), 0, () => { }, _ => hold.Wait(), killed.Set, TimeSpan.FromMilliseconds(200));
            Assert.True(killed.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken), "the killer did not fire");
        }
        finally { hold.Set(); }
    }

    // ---- Scratch folders left by a timeout or a crash ----

    [Fact]
    public void Scratch_folders_of_ended_runs_are_swept_and_nothing_else()
    {
        string temp = TestHome.NewFolder("sweep");
        string Make(string name, string? marker)
        {
            string d = Path.Combine(temp, name);
            Directory.CreateDirectory(Path.Combine(d, "data"));
            File.WriteAllText(Path.Combine(d, "data", "x"), "x");
            if (marker != null) File.WriteAllText(Path.Combine(d, Context.Marker), marker);
            return d;
        }
        string ended = Make("Ogive-selftest-aaa", "111"), running = Make("Ogive-selftest-bbb", "222");
        string stale = Make("Ogive-selftest-ccc", "222"), garbled = Make("Ogive-selftest-ddd", "not a pid");
        string unmarked = Make("Ogive-selftest-eee", null), pictures = Make("Ogive-selftest-report-pictures", null), other = Make("Other-aaa", "111");
        File.SetLastWriteTimeUtc(Path.Combine(stale, Context.Marker), DateTime.UtcNow.AddDays(-2));
        Assert.Equal(3, Context.SweepOld(temp, pid => pid == 222));
        Assert.False(Directory.Exists(ended));
        Assert.False(Directory.Exists(stale));
        Assert.False(Directory.Exists(garbled));
        Assert.True(Directory.Exists(running));
        Assert.True(Directory.Exists(unmarked));
        Assert.True(Directory.Exists(pictures));
        Assert.True(Directory.Exists(other));
    }

    [Fact]
    public void The_write_check_skips_a_folder_that_is_not_there_and_never_writes_in_the_folder_above()
    {
        string parent = TestHome.NewFolder("write-check");
        var file = new MemoryStream();
        var report = new Report(file, TextWriter.Null);
        using (var c = new Context(report, Path.Combine(parent, "pictures"), false, "en"))
        {
            DataChecks.Write(c, "write: loads", Path.Combine(parent, "Loads", "not yet"));
            Assert.Empty(Directory.GetFileSystemEntries(parent));
            DataChecks.Write(c, "write: here", parent);
            Assert.Empty(Directory.GetFileSystemEntries(parent));   // written, read back and deleted
            report.Finish(TimeSpan.Zero, null);
        }
        string text = System.Text.Encoding.UTF8.GetString(file.ToArray());
        Assert.Contains("SKIP  write: loads:", text);
        Assert.Contains("not there yet", text);
        Assert.Contains("PASS  write: here:", text);
    }

    static string Dll()
    {
        string config = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ? "Release" : "Debug";
        string dll = Path.Combine(Root(), "src", "Ogive", "bin", config, "net10.0", "Ogive.dll");
        Assert.True(File.Exists(dll), dll);
        return dll;
    }
}
