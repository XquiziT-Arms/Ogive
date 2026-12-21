using System.Diagnostics;
using System.Globalization;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;

namespace Ogive.SelfTest;

/// <summary>How fast GMP's engine runs here, through Ogive's sweeps. One run, a 40-step charge ladder on one
/// thread, the same ladder on the batch's threads, and the ladder again from memory. The parallel and remembered
/// ladders must give the one-thread ladder's numbers to the bit (a failure if not); the times are compared with the
/// targets below and reported, a busy computer only noted. The report gives times and
/// counts, never a load's numbers.</summary>
public static class SpeedCheck
{
    public const int Steps = 40;
    /// <summary>The targets: one run within this many milliseconds …</summary>
    public const double SingleTargetMs = 20;
    /// <summary>… the ladder on the batch's threads at least this many times as fast as on one (with 4 threads or more) …</summary>
    public const double SpeedupTarget = 2;
    /// <summary>… and the ladder from memory within this many milliseconds.</summary>
    public const double CachedTargetMs = 10;

    public static void Run(Context c)
    {
        Report.Section("Speed");
        if (c.Examples.Count == 0) { c.Add(Outcome.Skip, "speed", Examples_.Missing); return; }
        try
        {
            var m = Measure(c.Examples[0], Batch.DefaultWorkers);
            c.Add(m.ParallelSame && m.CachedSame ? Outcome.Pass : Outcome.Fail, "speed: same numbers",
                m.ParallelSame && m.CachedSame
                    ? $"a {Steps}-step ladder on {m.Workers} threads and from memory: the same as on one thread, to the bit"
                    : $"a {Steps}-step ladder differs from the one-thread ladder: {m.Difference}");
            c.Add(m.SingleMs <= SingleTargetMs ? Outcome.Pass : Outcome.Skip, "speed: one run",
                $"{Ms(m.SingleMs)} (target {Ms(SingleTargetMs)}){Busy(m.SingleMs <= SingleTargetMs)}");
            double speedup = m.ParallelMs > 0 ? m.SerialMs / m.ParallelMs : 0;
            bool fast = m.Workers < 4 || speedup >= SpeedupTarget;
            c.Add(fast ? Outcome.Pass : Outcome.Skip, "speed: ladder",
                $"{Steps} steps: one thread {Ms(m.SerialMs)}, {m.Workers} threads {Ms(m.ParallelMs)} ({speedup.ToString("0.0", CultureInfo.InvariantCulture)}×; target {SpeedupTarget.ToString("0", CultureInfo.InvariantCulture)}× with 4 threads or more); processors: {Environment.ProcessorCount}{Busy(fast)}");
            c.Add(m.CachedMs <= CachedTargetMs ? Outcome.Pass : Outcome.Skip, "speed: from memory",
                $"the same ladder again: {Ms(m.CachedMs)} (target {Ms(CachedTargetMs)}){Busy(m.CachedMs <= CachedTargetMs)}");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            c.Add(Outcome.Fail, "speed", SelfTest.Short(e));
        }
    }

    static string Ms(double ms) => ms.ToString(ms < 10 ? "0.0" : "0", CultureInfo.InvariantCulture) + " ms";
    static string Busy(bool ok) => ok ? "" : "; slower than the target (a busy or slow computer)";

    public sealed record Measurement(int Workers, double SingleMs, double SerialMs, double ParallelMs, double CachedMs,
        bool ParallelSame, bool CachedSame, string Difference);

    /// <summary>The four times for one load (the engine warmed by a first run), and whether the numbers agree. The
    /// ladders are Ogive's own (<see cref="LadderSweep.Run(XDocument, Settings, IReadOnlyList{double}, CancellationToken, bool)"/>):
    /// on one thread with no memory (<see cref="RunCache.Reference"/>), on the batch's threads after the memory is
    /// emptied, and again from memory.</summary>
    public static Measurement Measure(string path, int workers)
    {
        var load = XDocument.Load(path);
        var settings = new Settings();
        var (_, p) = GrtLoad.Parse(load);
        var charges = Enumerable.Range(0, Steps).Select(i => p.mc * (0.9 + 0.15 * i / (Steps - 1))).ToArray();

        Simulation.Run(new XDocument(load), settings);   // warm the engine and the JIT
        var clock = Stopwatch.StartNew();
        Simulation.Run(new XDocument(load), settings);
        double single = clock.Elapsed.TotalMilliseconds;

        LadderSweep serialLadder;
        using (RunCache.Reference())
        {
            clock.Restart();
            serialLadder = LadderSweep.Run(load, settings, charges);
        }
        double serialMs = clock.Elapsed.TotalMilliseconds;

        int was = Batch.Workers;
        LadderSweep parallelLadder, cachedLadder;
        double parallelMs, cachedMs;
        try
        {
            Batch.Workers = Math.Max(1, workers);
            RunCache.Shared.Clear();
            clock.Restart();
            parallelLadder = LadderSweep.Run(load, settings, charges);
            parallelMs = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            cachedLadder = LadderSweep.Run(load, settings, charges);
            cachedMs = clock.Elapsed.TotalMilliseconds;
        }
        finally { Batch.Workers = was; }
        var serial = serialLadder.Points.Select(x => x.Sim).ToArray();
        var parallel = parallelLadder.Points.Select(x => x.Sim).ToArray();
        var cached = cachedLadder.Points.Select(x => x.Sim).ToArray();

        string threads = "", memory = "";
        for (int i = 0; i < Steps; i++)
        {
            if (threads.Length == 0 && RunBits.Difference(serial[i], parallel[i]) is { Length: > 0 } d) threads = $"step {i + 1} on {workers} threads: {d}";
            if (memory.Length == 0 && RunBits.Difference(serial[i], cached[i]) is { Length: > 0 } e) memory = $"step {i + 1} from memory: {e}";
        }
        return new(Math.Max(1, workers), single, serialMs, parallelMs, cachedMs, threads.Length == 0, memory.Length == 0,
            string.Join("; ", new[] { threads, memory }.Where(x => x.Length > 0)));
    }
}
