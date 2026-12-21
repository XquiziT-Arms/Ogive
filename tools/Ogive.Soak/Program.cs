using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Headless;
using Ogive.Core;
using Ogive.Design;

namespace Ogive.Soak;

/// <summary>The soak runner and its verdict.
/// <code>
/// Ogive.Soak [--hours H | --minutes M | --loops N] [--out soak.csv] [--no-verdict] [--sweep-old-at L]   run the session loop, one CSV line a loop, then judge it
/// Ogive.Soak --verdict soak.csv                                          judge a CSV (exit 0 pass, 1 fail)
/// </code>
/// With neither --hours nor --loops it runs 3 loops. Everything it writes goes to a scratch folder in the temp folder
/// (removed at the end), never the user's own data; the CSV goes where --out says (soak-yyyyMMdd-HHmmss.csv by default).
/// --sweep-old-at L: before loop L, removes the scratch files older than 3 days, as macOS's temp clean does
/// every night at 03:35, so a run can be checked against it at any hour.</summary>
static class Program
{
    public static int Main(string[] args)
    {
        try { return Run(args); }
        catch (ArgumentException e) { Console.Error.WriteLine(e.Message); return 2; }
    }

    static int Run(string[] args)
    {
        if (Option(args, "--verdict") is { } csv)
        {
            var judgement = SoakVerdict.Judge(SoakCsv.Read(File.ReadAllText(csv)));
            Console.WriteLine(judgement);
            return judgement.Pass ? 0 : 1;
        }
        double? hours = Option(args, "--hours") is { } h ? Number(h, "--hours") : null;
        if (Option(args, "--minutes") is { } m) hours = Number(m, "--minutes") / 60;
        int? loops = Option(args, "--loops") is { } l ? (int)Number(l, "--loops") : null;
        if (hours == null && loops == null) loops = 3;
        int sweepAt = Option(args, "--sweep-old-at") is { } w ? (int)Number(w, "--sweep-old-at") : 0;
        string output = Path.GetFullPath(Option(args, "--out") ?? $"soak-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        string steps = Path.ChangeExtension(output, null) + ".steps.csv";
        string loadFile = Path.ChangeExtension(output, null) + ".load.csv";
        var load = new LoadWatch();

        string scratch = Path.Combine(Path.GetTempPath(), "ogive-soak-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(scratch);
        Environment.SetEnvironmentVariable("OGIVE_DATA", Path.Combine(scratch, "data"));   // never the user's own data
        Environment.SetEnvironmentVariable("OGIVE_USERDB", Path.Combine(scratch, "userdb"));   // nor the user's own database
        string gmp = typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "GmpRoot").Value!;

        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont().With(Fonts.Options("")).SetupWithoutStarting();
        Tokens.Motion = Tokens.MotionAllowed = false;

        var samples = new List<SoakSample>();
        var lastLoad = TimeSpan.Zero;
        int failed = 0;
        try
        {
            using var loop = new SessionLoop(scratch, gmp);
            Console.WriteLine($"Ogive soak: {(loops != null ? $"{loops} loops" : $"{hours} h")}, library database {(loop.LibraryFound ? "found" : "not found")}, CSV {output}");
            using var csvOut = new StreamWriter(output, false) { AutoFlush = true };
            using var stepsOut = new StreamWriter(steps, false) { AutoFlush = true };
            csvOut.WriteLine(SoakCsv.Header);
            var clock = Stopwatch.StartNew();
            using var loadOut = new StreamWriter(loadFile, false) { AutoFlush = true };
            loadOut.WriteLine(LoadWatch.Header);
            void LogLoad(bool force)
            {
                if (!force && clock.Elapsed - lastLoad < LoadWatch.Interval) return;
                lastLoad = clock.Elapsed;
                var now = LoadWatch.Read();
                if (now == null) return;
                load.Add(clock.Elapsed, now.Value.One);
                loadOut.WriteLine(LoadWatch.Line(clock.Elapsed, now.Value, load.NotQuiet));
            }
            LogLoad(true);
            var start = SoakMetrics.Sample(0, 0, 0);
            Console.WriteLine($"start: heap {start.HeapBytes / 1e6:0.0} MB, working set {start.WorkingSetBytes / 1e6:0} MB, handles {start.Handles}, threads {start.Threads}");
            for (int i = 1; loops == null || i <= loops; i++)
            {
                if (hours != null && clock.Elapsed.TotalHours >= hours) break;
                if (i == sweepAt) Console.WriteLine($"before loop {i}: the temp clean removed {loop.SweepOld()} scratch files older than {ScratchFiles.TempCleanAge.TotalDays:0} days");
                var cpu = SoakMetrics.Cpu();
                var watch = Stopwatch.StartNew();
                loop.Run();
                double ms = watch.Elapsed.TotalMilliseconds;
                double cpuMs = (SoakMetrics.Cpu() - cpu).TotalMilliseconds;
                var s = SoakMetrics.Sample(i, clock.Elapsed.TotalSeconds, ms, cpuMs);
                samples.Add(s);
                LogLoad(false);
                csvOut.WriteLine(SoakCsv.Line(s));
                if (i == 1) stepsOut.WriteLine("loop," + string.Join(",", loop.LastSteps.Keys.Select(k => k.Replace(' ', '_'))));
                stepsOut.WriteLine(i.ToString(CultureInfo.InvariantCulture) + "," + string.Join(",", loop.LastSteps.Values.Select(v => v.ToString("0", CultureInfo.InvariantCulture))));
                Console.WriteLine($"loop {i}: {ms / 1000:0.0} s (processor {cpuMs / 1000:0.0} s), heap {s.HeapBytes / 1e6:0.00} MB, working set {s.WorkingSetBytes / 1e6:0} MB, handles {s.Handles}, threads {s.Threads}");
            }
        }
        catch (SoakFailure e)
        {
            Console.Error.WriteLine("SOAK STOPPED: " + e.Message);
            if (e.InnerException != null) Console.Error.WriteLine(e.InnerException);
            failed = 1;
        }
        finally
        {
            try { Directory.Delete(scratch, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"scratch folder left: {e.Message}"); }
        }
        if (failed != 0) return 3;
        Console.WriteLine(load.NotQuiet
            ? $"NOT QUIET: the load average stayed above {LoadWatch.Limit:0} for more than {LoadWatch.Interval.TotalMinutes:0} minutes (see {loadFile}); do this run again."
            : $"load average: {(load.Count == 0 ? "not read on this machine" : $"{load.Count} readings, highest {load.Highest:0.00}")} ({loadFile})");
        if (args.Contains("--no-verdict")) return load.NotQuiet ? 4 : 0;
        var verdict = SoakVerdict.Judge(samples);
        Console.WriteLine(verdict);
        return verdict.Pass ? (load.NotQuiet ? 4 : 0) : 1;
    }

    static string? Option(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        if (i >= 0) return i + 1 < args.Length ? args[i + 1] : throw new ArgumentException($"{name} needs a value.");
        return args.FirstOrDefault(a => a.StartsWith(name + "="))?[(name.Length + 1)..];
    }

    static double Number(string text, string name) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : throw new ArgumentException($"{name}: not a positive number: {text}");
}
