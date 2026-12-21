using Ogive.Soak;

namespace Ogive.Tests;

/// <summary>The soak verdict (tools/Ogive.Soak/SoakVerdict.cs) on made-up runs: a flat one passes; a
/// heap that keeps growing, a handle or thread that is never given back and a loop that keeps slowing each fail, and
/// only on their own check.</summary>
public class SoakVerdictTests
{
    /// <summary>An 8-hour run of 30-second loops (960 of them) with noise, after a warm-up that climbs; each leak is added
    /// on top.</summary>
    static List<SoakSample> Run(double heapPerHour = 0, double handlesPerHour = 0, double threadsPerHour = 0, double slowing = 0, int loops = 960, double loopS = 30)
    {
        var random = new Random(25);
        var list = new List<SoakSample>();
        for (int i = 1; i <= loops; i++)
        {
            double t = i * loopS, hours = t / 3600, share = (i - 1.0) / (loops - 1);
            double warm = i <= 3 ? (3 - i) * 4e6 : 0;   // the first loops fill caches
            long heap = (long)(35e6 + warm + heapPerHour * hours + random.NextDouble() * 400e3);
            long ws = (long)(380e6 + random.NextDouble() * 20e6);
            int handles = 151 + (i <= 2 ? -5 : 0) + (int)(handlesPerHour * hours) + (random.Next(10) == 0 ? 2 : 0);
            int threads = 28 + (int)(threadsPerHour * hours) + (random.Next(8) == 0 ? 1 : 0);
            double ms = loopS * 1000 * (1 + slowing * share) * (0.95 + random.NextDouble() * 0.1);
            list.Add(new SoakSample(i, t, ms, heap, ws, handles, threads));
        }
        return list;
    }

    static SoakCheck Check(SoakJudgement j, string name) => j.Checks.Single(c => c.Name == name);

    [Fact]
    public void A_flat_run_passes()
    {
        var j = SoakVerdict.Judge(Run());
        Assert.True(j.Pass, j.ToString());
        Assert.EndsWith("VERDICT: PASS", j.ToString());
    }

    [Fact]
    public void A_short_flat_run_passes_too()
    {
        // the 10-minute run: 40 loops of 15 s
        var j = SoakVerdict.Judge(Run(loops: 40, loopS: 15));
        Assert.True(j.Pass, j.ToString());
    }

    [Fact]
    public void A_heap_that_keeps_growing_fails_on_the_heap_only()
    {
        var j = SoakVerdict.Judge(Run(heapPerHour: 3e6));
        Assert.False(j.Pass);
        Assert.False(Check(j, "heap").Pass, j.ToString());
        Assert.All(j.Checks.Where(c => c.Name != "heap"), c => Assert.True(c.Pass, j.ToString()));
        Assert.EndsWith("VERDICT: FAIL", j.ToString());
    }

    [Fact]
    public void A_heap_growing_under_the_limit_passes()
    {
        var j = SoakVerdict.Judge(Run(heapPerHour: 0.3e6));
        Assert.True(Check(j, "heap").Pass, j.ToString());
    }

    [Fact]
    public void A_handle_never_given_back_fails()
    {
        var j = SoakVerdict.Judge(Run(handlesPerHour: 2));
        Assert.False(Check(j, "handles").Pass, j.ToString());
        Assert.True(Check(j, "heap").Pass, j.ToString());
        Assert.False(j.Pass);
    }

    [Fact]
    public void A_thread_never_given_back_fails()
    {
        var j = SoakVerdict.Judge(Run(threadsPerHour: 1));
        Assert.False(Check(j, "threads").Pass, j.ToString());
        Assert.True(Check(j, "handles").Pass, j.ToString());
        Assert.False(j.Pass);
    }

    [Fact]
    public void A_loop_that_keeps_slowing_fails()
    {
        var j = SoakVerdict.Judge(Run(slowing: 0.3));
        Assert.False(Check(j, "loop time").Pass, j.ToString());
        Assert.True(Check(j, "heap").Pass, j.ToString());
        Assert.False(j.Pass);
        // slowing by a few per cent is within the limit
        Assert.True(Check(SoakVerdict.Judge(Run(slowing: 0.03)), "loop time").Pass);
    }

    [Fact]
    public void Too_few_loops_fail()
    {
        var j = SoakVerdict.Judge(Run(loops: 6));
        Assert.False(j.Pass);
        Assert.Equal("loops", Assert.Single(j.Checks).Name);
        Assert.False(SoakVerdict.Judge([]).Pass);
    }

    [Fact]
    public void The_warm_up_is_not_judged()
    {
        // a big climb in the first loops (caches filling) and handles opened once at start-up are not leaks
        var run = Run();
        for (int i = 0; i < 3; i++) run[i] = run[i] with { HeapBytes = 10_000_000 + i, Handles = 90 };
        Assert.True(SoakVerdict.Judge(run).Pass);
    }

    [Fact]
    public void The_csv_goes_round()
    {
        var run = Run(loops: 30, heapPerHour: 3e6);
        string text = SoakCsv.Write(run);
        Assert.StartsWith(SoakCsv.Header, text);
        var back = SoakCsv.Read(text);
        Assert.Equal(run.Count, back.Count);
        Assert.Equal(run[7].HeapBytes, back[7].HeapBytes);
        Assert.Equal(run[7].Handles, back[7].Handles);
        Assert.Equal(run[7].ElapsedS, back[7].ElapsedS, 3);
        Assert.Equal(run[7].LoopMs, back[7].LoopMs, 1);
        // columns found by name, in any order, and a broken line skipped
        string shuffled = "threads,loop,handles,heap_bytes,working_set_bytes,loop_ms,elapsed_s\n28,1,151,35000000,380000000,15000,15\nnot,a,line\n28,2,151,35000001,380000000,15010,30\n";
        var two = SoakCsv.Read(shuffled);
        Assert.Equal(2, two.Count);
        Assert.Equal(35000001, two[1].HeapBytes);
        Assert.Equal(15010, two[1].LoopMs);
        Assert.Equal(0, two[1].CpuMs);   // a CSV without cpu_ms still reads
    }

    [Fact]
    public void The_processor_time_is_shown_but_not_judged()
    {
        // a busier machine: the loop time grows 30 %, the processor time the loops use does not
        var run = Run(slowing: 0.3).Select(s => s with { CpuMs = 9000 }).ToList();
        var verdict = SoakVerdict.Judge(run);
        Assert.False(verdict.Pass);
        var loop = Assert.Single(verdict.Checks, c => c.Name == "loop time");
        Assert.Contains("processor time per loop 9000 ms -> 9000 ms", loop.Detail);
        var back = SoakCsv.Read(SoakCsv.Write(run));
        Assert.Equal(9000, back[5].CpuMs);
    }

    [Fact]
    public void A_short_run_judges_the_heap_at_its_own_resolution()
    {
        // ten minutes on the Mac: the heap swings 0.5 MB between odd and even loops and dips now and then. Over five minutes
        // that swing alone reads as several MB an hour, so a short run calls only a gross leak a leak
        var rnd = new Random(7);
        List<SoakSample> Short(double leakPerHour) => Enumerable.Range(1, 40).Select(i =>
        {
            double t = i * 15.0;
            double heap = 33.5e6 + (i % 2 == 0 ? 0.5e6 : 0) - (rnd.Next(6) == 0 ? 0.5e6 : 0) + leakPerHour * t / 3600;
            return new SoakSample(i, t, 15000, (long)heap, 380_000_000, 152, 28, 16000);
        }).ToList();
        var flat = SoakVerdict.Judge(Short(0));
        Assert.True(flat.Pass, flat.ToString());
        var gross = SoakVerdict.Judge(Short(60e6));   // 10 MB in ten minutes
        Assert.False(gross.Pass);
        Assert.False(Assert.Single(gross.Checks, c => c.Name == "heap").Pass);
        Assert.Contains("+/-", Assert.Single(flat.Checks, c => c.Name == "heap").Detail);
    }

    [Fact]
    public void A_long_run_resolves_a_slow_leak()
    {
        var (slope, error) = SoakVerdict.RobustSlope(Run(heapPerHour: 1.5e6).Skip(480).Select(s => (s.ElapsedS / 3600, (double)s.HeapBytes)).ToList());
        Assert.InRange(slope, 1.3e6, 1.7e6);
        Assert.True(2 * error < 0.1e6, $"error {error}");
        Assert.False(SoakVerdict.Judge(Run(heapPerHour: 1.5e6)).Pass);
        // a long soak is thinned before the pairwise slopes, and still reads the same
        var (thin, _) = SoakVerdict.RobustSlope(Run(heapPerHour: 1.5e6, loops: 4000, loopS: 8).Skip(2000).Select(s => (s.ElapsedS / 3600, (double)s.HeapBytes)).ToList());
        Assert.InRange(thin, 1.3e6, 1.7e6);
    }

    [Fact]
    public void The_slope_is_least_squares()
    {
        Assert.Equal(2.0, SoakVerdict.Slope([(0, 1), (1, 3), (2, 5)]), 9);
        Assert.Equal(0.0, SoakVerdict.Slope([(1, 4)]));
        Assert.Equal(0.0, SoakVerdict.Slope([(1, 4), (1, 9)]));
    }
}
