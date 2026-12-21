using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Downrange;
using Xunit;

namespace Ogive.Tests;

/// <summary>The run cache counts what an entry really holds, and the vertical spread
/// runs on the batch's workers (B4).</summary>
public sealed class Round76PerfTests
{
    static XDocument Xml() => GrtLoadFile.Open(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")).Snapshot();

    // ── PERF-P5 ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void SizeOf_grows_with_what_an_entry_holds()
    {
        var doc = Xml();
        var settings = new Settings();
        var small = Simulation.Run(doc, settings);
        var big = Simulation.Run(doc, settings);
        Assert.True(small.Result.Points.Count > 1000);
        // a small entry: the run's points cut to 100 (its list's array too); a big one: 3,000 points more
        small.Result.Points.RemoveRange(100, small.Result.Points.Count - 100);
        small.Result.Points.TrimExcess();
        for (int i = 0; i < 3000; i++) big.Result.Points.Add(new ResultPoint());
        long s = RunCache.SizeOf(small), b = RunCache.SizeOf(big);
        Assert.True(b - s > 3100 * 168, $"big {b} B, small {s} B");
        // each is counted within 3 % of what its objects take on the heap
        foreach (var sim in new[] { small, big })
        {
            long walked = Heap.Walk(sim);
            Assert.InRange((double)RunCache.SizeOf(sim) / walked, 0.97, 1.03);
        }
    }

    [Fact]
    public void The_caches_cap_holds_what_it_says()
    {
        var doc = Xml();
        var settings = new Settings();
        double charge = Simulation.Run(doc, settings).ChargeKg;
        long one = RunCache.SizeOf(Simulation.Run(doc, settings));
        var cache = new RunCache(8 * one + one / 2);
        for (int i = 0; i < 20; i++) cache.RunAt(doc, settings, charge * (0.85 + i * 0.002));
        Assert.Equal(8, cache.Count);
        // everything the cache keeps (runs, keys and its own lists), walked object by object, is within the cap
        long walked = Heap.Walk(cache);
        Assert.True(walked <= cache.BudgetBytes * 1.02, $"walked {walked} B, cap {cache.BudgetBytes} B");
        Assert.InRange((double)cache.Bytes / walked, 0.97, 1.03);
    }

    // ── B4 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_vertical_spread_runs_on_the_batchs_workers()
    {
        var s = DownrangeStore.ToState(DownrangeStore.FromState(DownrangeStore.Defaults(false)), false) with
        {
            TemperatureC = 8, PressurePa = 92000, HumidityPct = 40, SightHeightM = 0.045, ZeroRangeM = 200,
            RangeStartM = 0, RangeStepM = 100, RangeMaxM = 600,
        };
        var shot = new DownrangeShot(s, DragKind.G1, 0.48, 850, 0.0097);
        var result = Downrange.Solve(shot, Downrange.Ranges(s)!)!;
        var v = Enumerable.Range(0, 400).Select(i => 840 + i * 0.05).ToArray();
        // Batch.DefaultWorkers is 1 under RunCache.Reference: every velocity then flies on the caller's thread (it was
        // all cores but one, whatever the user set)
        int caller = Environment.CurrentManagedThreadId;
        var threads = new HashSet<int>();
        using (RunCache.Reference())
        {
            Assert.Equal(1, Batch.DefaultWorkers);
            Downrange.Spread(result, v, TestContext.Current.CancellationToken, _ => { lock (threads) threads.Add(Environment.CurrentManagedThreadId); });
        }
        Assert.Equal(caller, Assert.Single(threads));
    }

    /// <summary>What an object and everything it reaches take on a 64-bit heap (headers, fields, arrays), each object
    /// once: the check <see cref="RunCache.SizeOf(Simulation)"/> is held to. Types and delegates are left out.</summary>
    static class Heap
    {
        public static long Walk(object root)
        {
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var todo = new Stack<object>();
            todo.Push(root);
            long bytes = 0;
            while (todo.Count > 0)
            {
                var o = todo.Pop();
                if (o is Type or Delegate or MemberInfo || !seen.Add(o)) continue;
                var t = o.GetType();
                if (o is string str) bytes += (22 + 2L * str.Length + 7) & ~7L;
                else if (o is Array a)
                {
                    var et = t.GetElementType()!;
                    bytes += (24 + Size(et) * a.Length + 7) & ~7L;
                    if (!et.IsValueType) foreach (var x in a) { if (x != null) todo.Push(x); }
                    else if (!et.IsPrimitive && !et.IsEnum) foreach (var x in a) Fields(x!, todo);
                }
                else
                {
                    long fields = 0;
                    foreach (var f in All(t)) fields += Size(f.FieldType);
                    bytes += Math.Max(24, 16 + ((fields + 7) & ~7L));
                    Fields(o, todo);
                }
            }
            return bytes;
        }

        static IEnumerable<FieldInfo> All(Type t)
        {
            for (var tt = t; tt != null && tt != typeof(object); tt = tt.BaseType)
                foreach (var f in tt.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    yield return f;
        }

        static long Size(Type t)
        {
            if (t.IsEnum) t = Enum.GetUnderlyingType(t);
            if (!t.IsValueType) return 8;
            if (t == typeof(bool) || t == typeof(byte) || t == typeof(sbyte)) return 1;
            if (t == typeof(short) || t == typeof(ushort) || t == typeof(char)) return 2;
            if (t == typeof(int) || t == typeof(uint) || t == typeof(float)) return 4;
            if (t.IsPrimitive) return 8;
            return All(t).Sum(f => Size(f.FieldType));
        }

        static void Fields(object o, Stack<object> todo)
        {
            foreach (var f in All(o.GetType()))
            {
                if (f.FieldType.IsPrimitive || f.FieldType.IsEnum || f.FieldType == typeof(decimal)) continue;
                var v = f.GetValue(o);
                if (v == null) continue;
                if (f.FieldType.IsValueType) Fields(v, todo); else todo.Push(v);
            }
        }
    }
}

/// <summary>The vertical spread on more than one worker. It sets the global
/// <see cref="Batch.Workers"/>, so it runs alone (a shell made by a test beside it would set it back).</summary>
[Collection("Timed")]
public sealed class Round76SpreadWorkersTests
{
    [Fact]
    public void The_vertical_spread_on_many_workers_gives_the_one_worker_numbers_to_the_bit()
    {
        var s = DownrangeStore.ToState(DownrangeStore.FromState(DownrangeStore.Defaults(false)), false) with
        {
            TemperatureC = 8, PressurePa = 92000, HumidityPct = 40, SightHeightM = 0.045, ZeroRangeM = 200,
            RangeStartM = 0, RangeStepM = 100, RangeMaxM = 600,
        };
        var shot = new DownrangeShot(s, DragKind.G1, 0.48, 850, 0.0097);
        var result = Downrange.Solve(shot, Downrange.Ranges(s)!)!;
        var v = Enumerable.Range(0, 400).Select(i => 840 + i * 0.05).ToArray();
        var ct = TestContext.Current.CancellationToken;
        List<VerticalSpreadRow> one;
        using (RunCache.Reference()) one = Downrange.Spread(result, v, ct);
        // the user's Workers setting outside Reference: Spread may use up to that many threads, never more, and the
        // order the threads take the velocities in cannot change a number
        int was = Batch.Workers;
        try
        {
            foreach (int workers in new[] { 2, 4 })
            {
                Batch.Workers = workers;
                int allowed = Batch.DefaultWorkers;
                Assert.Equal(Math.Min(workers, Environment.ProcessorCount), allowed);
                var threads = new HashSet<int>();
                var many = Downrange.Spread(result, v, ct, _ => { lock (threads) threads.Add(Environment.CurrentManagedThreadId); });
                Assert.InRange(threads.Count, 1, allowed);
                Assert.Equal(one.Count, many.Count);
                for (int i = 0; i < one.Count; i++)
                {
                    var (a, b) = (one[i], many[i]);
                    Assert.Equal(a.Count, b.Count);
                    foreach (var (x, y) in new[] { (a.RangeM, b.RangeM), (a.SdM, b.SdM), (a.P5M, b.P5M), (a.P95M, b.P95M), (a.ExtentM, b.ExtentM), (a.MeanM, b.MeanM) })
                        Assert.Equal(BitConverter.DoubleToInt64Bits(x), BitConverter.DoubleToInt64Bits(y));
                }
            }
        }
        finally { Batch.Workers = was; }
    }
}

/// <summary>One loop of the soak's session loop in the normal run. The runner (tools/Ogive.Soak)
/// runs as a process of its own (it needs a dispatcher of its own) with its scratch, data, user database and temporary
/// files in this run's test folder and an empty folder of its own as the library database (never the machine's), so
/// nothing of the user's is read or written.</summary>
[Collection("Timed")]
public sealed class Round76SoakLoopTests
{
    [Fact]
    public void One_loop_of_the_session_loop_runs_clean()
    {
        _ = GmpLoads.Folder;   // the runner opens GMP's example loads: skips where GMP's checkout has none
        string runner = Runner();
        string folder = TestHome.NewFolder("soak-one");
        string csv = Path.Combine(folder, "soak.csv");
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host : "dotnet")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = folder,
        };
        foreach (var a in new[] { runner, "--loops", "1", "--out", csv, "--no-verdict" }) start.ArgumentList.Add(a);
        start.Environment["TMPDIR"] = folder + Path.DirectorySeparatorChar;   // the runner's scratch goes in here
        start.Environment["OGIVE_DATA"] = Path.Combine(folder, "data");
        start.Environment["OGIVE_USERDB"] = Path.Combine(folder, "userdb");
        // an empty folder of this run's own: an explicit path is the only place looked (a missing file would fall
        // back to a library beside the runner), and an empty folder opens as an empty library
        string noLibrary = Directory.CreateDirectory(Path.Combine(folder, "no-library")).FullName;
        start.Environment["OGIVE_DB"] = noLibrary;
        var output = new StringBuilder();
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
        Assert.True(process.Start());
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        // a loop takes about 15 s alone; a full test run's machine is slower
        if (!process.WaitForExit(TimeSpan.FromMinutes(5)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("one loop of the soak did not end in time:\n" + Tail(output));
        }
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"the soak stopped (exit {process.ExitCode}):\n{Tail(output)}");
        Assert.Contains("loop 1:", Tail(output));
        string steps = File.ReadAllText(Path.ChangeExtension(csv, null) + ".steps.csv");
        foreach (var step in new[] { "batch", "bullets", "suppressor", "checklists", "insights", "season", "find", "traces", "profiles", "transfer" })   // transfer
            Assert.Contains(step, steps);
        Assert.Equal(2, File.ReadAllLines(csv).Length);   // the header and the one loop
        Assert.Empty(Directory.EnumerateFileSystemEntries(noLibrary));   // nothing was written as a library either
    }

    static string Runner()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string tfm = dir.Name, config = dir.Parent!.Name;
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Ogive.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        string runner = Path.Combine(dir!.FullName, "tools", "Ogive.Soak", "bin", config, tfm, "Ogive.Soak.dll");
        Assert.True(File.Exists(runner), "the soak runner is not built: " + runner);
        return runner;
    }

    static string Tail(StringBuilder output)
    {
        lock (output)
        {
            var lines = output.ToString().Split('\n');
            return string.Join("\n", lines.Skip(Math.Max(0, lines.Length - 40)));
        }
    }
}
