using System.Globalization;
using System.Text;

namespace Ogive.Soak;

/// <summary>One loop of the soak: when it ended, how long it took, and the process after a full collection.
/// <see cref="CpuMs"/> is the processor time the loop used (all threads); it is shown beside the loop time, not judged, to
/// tell a slower Ogive (both grow) from a busier machine (the loop time grows, the processor time does not).</summary>
public sealed record SoakSample(int Loop, double ElapsedS, double LoopMs, long HeapBytes, long WorkingSetBytes, int Handles, int Threads, double CpuMs = 0);

/// <summary>The soak's CSV: one header line, then one line per loop (invariant culture). Extra columns are kept out of
/// the way: the reader finds its columns by name.</summary>
public static class SoakCsv
{
    public const string Header = "loop,elapsed_s,loop_ms,heap_bytes,working_set_bytes,handles,threads,cpu_ms";

    public static string Line(SoakSample s) => string.Join(",",
        s.Loop.ToString(CultureInfo.InvariantCulture), s.ElapsedS.ToString("0.###", CultureInfo.InvariantCulture),
        s.LoopMs.ToString("0.#", CultureInfo.InvariantCulture), s.HeapBytes.ToString(CultureInfo.InvariantCulture),
        s.WorkingSetBytes.ToString(CultureInfo.InvariantCulture), s.Handles.ToString(CultureInfo.InvariantCulture),
        s.Threads.ToString(CultureInfo.InvariantCulture), s.CpuMs.ToString("0.#", CultureInfo.InvariantCulture));

    public static string Write(IEnumerable<SoakSample> samples)
    {
        var sb = new StringBuilder(Header).Append('\n');
        foreach (var s in samples) sb.Append(Line(s)).Append('\n');
        return sb.ToString();
    }

    /// <summary>Reads the lines back; a line that does not read (cut off by a crash, say) is left out.</summary>
    public static List<SoakSample> Read(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0) return [];
        var names = lines[0].Split(',');
        int Col(string name) => Array.IndexOf(names, name) is var i and >= 0 ? i : throw new FormatException($"The soak CSV has no {name} column.");
        int loop = Col("loop"), elapsed = Col("elapsed_s"), ms = Col("loop_ms"), heap = Col("heap_bytes"), ws = Col("working_set_bytes"),
            handles = Col("handles"), threads = Col("threads"), cpu = Array.IndexOf(names, "cpu_ms");   // cpu_ms may be absent
        var list = new List<SoakSample>();
        foreach (var line in lines.Skip(1))
        {
            var f = line.Split(',');
            if (f.Length < names.Length) continue;
            static bool D(string t, out double v) => double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
            static bool L(string t, out long v) => long.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
            if (D(f[loop], out var lp) && D(f[elapsed], out var e) && D(f[ms], out var m) && L(f[heap], out var h) && L(f[ws], out var w)
                && L(f[handles], out var hd) && L(f[threads], out var th))
                list.Add(new((int)lp, e, m, h, w, (int)hd, (int)th, cpu >= 0 && D(f[cpu], out var c) ? c : 0));
        }
        return list;
    }
}

/// <summary>The limits (step 0).</summary>
public sealed record SoakLimits
{
    /// <summary>Heap after a full collection, over the second half of the run: under 1 MB (10^6 bytes) an hour.</summary>
    public double HeapBytesPerHour { get; init; } = 1_000_000;
    /// <summary>Handles (Windows) or open files (Mac, Linux) after warm-up: their floor does not rise (0 an hour).</summary>
    public int HandleRise { get; init; } = 0;
    /// <summary>Threads after warm-up: flat. The floor may rise by this many (the thread pool keeps a spare worker
    /// for a while after a busy step; a leak climbs without end).</summary>
    public int ThreadRise { get; init; } = 2;
    /// <summary>Loop time: the last quarter's median at most this much over the first quarter after warm-up.</summary>
    public double LoopGrowth { get; init; } = 0.10;
    /// <summary>The share of the loops taken as warm-up (caches filling, the first runs compiled): at least 3 loops.</summary>
    public double WarmUpShare { get; init; } = 0.2;
    public int MinWarmUpLoops { get; init; } = 3;
    /// <summary>Fewer loops after warm-up than this cannot be judged.</summary>
    public int MinJudgedLoops { get; init; } = 8;
}

public sealed record SoakCheck(string Name, bool Pass, string Detail);

public sealed record SoakJudgement(bool Pass, IReadOnlyList<SoakCheck> Checks)
{
    public override string ToString() => string.Join("\n", Checks.Select(c => $"{(c.Pass ? "PASS" : "FAIL")}  {c.Name,-10} {c.Detail}"))
        + "\n" + (Pass ? "VERDICT: PASS" : "VERDICT: FAIL");
}

/// <summary>Judges a soak's samples. Handles and threads are read through their floor (the lowest value in each of a few blocks of
/// loops), so a step that happened to be busy when a loop ended does not count as growth; a leak lifts the floor.
/// <list type="bullet">
/// <item>heap: the robust slope over the second half (by time), per hour, under the limit at the run's resolution
/// (<see cref="SoakVerdict.RobustSlope"/>);</item>
/// <item>handles and threads: the floor of the last quarter against the floor of the first quarter after warm-up;</item>
/// <item>loop time: the median of the last quarter against the median of the first quarter after warm-up.</item>
/// </list></summary>
public static class SoakVerdict
{
    public static SoakJudgement Judge(IReadOnlyList<SoakSample> all, SoakLimits? limits = null)
    {
        limits ??= new SoakLimits();
        var checks = new List<SoakCheck>();
        int warm = Math.Max(limits.MinWarmUpLoops, (int)Math.Ceiling(all.Count * limits.WarmUpShare));
        var judged = all.Skip(warm).ToList();
        if (judged.Count < limits.MinJudgedLoops)
        {
            checks.Add(new("loops", false, $"{all.Count} loops, {judged.Count} after warm-up: at least {limits.MinJudgedLoops} are needed"));
            return new(false, checks);
        }
        double hours = (all[^1].ElapsedS - all[0].ElapsedS) / 3600;
        checks.Add(new("loops", true, $"{all.Count} loops in {Hours(hours)}, {warm} taken as warm-up"));

        // heap: the second half by time
        double half = all[0].ElapsedS + (all[^1].ElapsedS - all[0].ElapsedS) / 2;
        var second = all.Where(s => s.ElapsedS >= half).ToList();
        if (second.Count < 4) second = all.Skip(all.Count / 2).ToList();
        var points = Thin(second.Select(s => (T: s.ElapsedS / 3600, V: (double)s.HeapBytes)).ToList(), MaxPoints);
        var (slope, error) = RobustSlope(points);
        var floors = Blocks(second, 4).Select(b => (double)b.Min(s => s.HeapBytes)).ToList();
        checks.Add(new("heap", slope - 2 * error < limits.HeapBytesPerHour,
            $"{Mb(slope)}/hour over the second half, +/-{Mb(2 * error).TrimStart('+')}/hour at this length (limit {Mb(limits.HeapBytesPerHour)}/hour); "
            + $"floor {Mb(floors[0])} -> {Mb(floors[^1])}"));

        // handles and threads: the floors of the first and last quarters after warm-up
        int q = Math.Max(1, judged.Count / 4);
        var first = judged.Take(q).ToList();
        var last = judged.Skip(judged.Count - q).ToList();
        int h0 = first.Min(s => s.Handles), h1 = last.Min(s => s.Handles);
        double hHours = Math.Max(1e-9, (last[^1].ElapsedS - first[0].ElapsedS) / 3600);
        checks.Add(new("handles", h1 - h0 <= limits.HandleRise,
            $"floor {h0} -> {h1} ({(h1 - h0) / hHours:+0.#;-0.#;0}/hour; limit a rise of {limits.HandleRise})"));
        int t0 = first.Min(s => s.Threads), t1 = last.Min(s => s.Threads);
        checks.Add(new("threads", t1 - t0 <= limits.ThreadRise, $"floor {t0} -> {t1} (limit a rise of {limits.ThreadRise})"));

        double m0 = Median(first.Select(s => s.LoopMs)), m1 = Median(last.Select(s => s.LoopMs));
        double growth = m0 > 0 ? m1 / m0 - 1 : 0;
        string cpu = "";
        if (first.All(s => s.CpuMs > 0) && last.All(s => s.CpuMs > 0))
        {
            double c0 = Median(first.Select(s => s.CpuMs)), c1 = Median(last.Select(s => s.CpuMs));
            cpu = $"; processor time per loop {c0:0} ms -> {c1:0} ms ({c1 / c0 - 1:+0.0%;-0.0%;0.0%}, not judged)";
        }
        checks.Add(new("loop time", growth <= limits.LoopGrowth,
            $"median {m0:0} ms -> {m1:0} ms ({growth:+0.0%;-0.0%;0.0%}; limit {limits.LoopGrowth:+0%}){cpu}"));
        return new(checks.All(c => c.Pass), checks);
    }

    /// <summary>The samples in up to <paramref name="count"/> blocks of loops in a row, each with at least one.</summary>
    static IEnumerable<List<SoakSample>> Blocks(List<SoakSample> samples, int count)
    {
        count = Math.Max(2, Math.Min(count, samples.Count));
        for (int b = 0; b < count; b++)
        {
            int from = samples.Count * b / count, to = samples.Count * (b + 1) / count;
            if (to > from) yield return samples.GetRange(from, to - from);
        }
    }

    /// <summary>More points than this are first thinned to this many (each the median of a run of loops in a row), so the
    /// pairwise slopes of a long soak stay quick.</summary>
    public const int MaxPoints = 600;

    static List<(double T, double V)> Thin(List<(double T, double V)> points, int max)
    {
        if (points.Count <= max) return points;
        var thin = new List<(double T, double V)>(max);
        for (int g = 0; g < max; g++)
        {
            int from = points.Count * g / max, to = points.Count * (g + 1) / max;
            var run = points.GetRange(from, to - from);
            thin.Add((run.Average(p => p.T), Median(run.Select(p => p.V))));
        }
        return thin;
    }

    /// <summary>The Theil-Sen slope of v on t (the median of the slopes between every two points), which a few odd loops do
    /// not move, and its standard error from the spread of what is left (1.4826 times the median absolute residual, over
    /// the spread of the times). A slope counts as over a limit only when it is over by more than twice that error: a
    /// short run cannot tell a slow leak from the heap's own swing (about 0.5 MB loop to loop on the Mac), and says so.
    /// An 8-hour run resolves about 0.02 MB an hour, a 10-minute one only a few MB an hour.</summary>
    public static (double Slope, double Error) RobustSlope(IReadOnlyList<(double T, double V)> points)
    {
        if (points.Count < 3) return (0, double.PositiveInfinity);
        var slopes = new List<double>(points.Count * (points.Count - 1) / 2);
        for (int i = 0; i < points.Count; i++)
            for (int j = i + 1; j < points.Count; j++)
                if (points[j].T != points[i].T) slopes.Add((points[j].V - points[i].V) / (points[j].T - points[i].T));
        if (slopes.Count == 0) return (0, double.PositiveInfinity);
        double slope = Median(slopes);
        double mt = points.Average(p => p.T), mr = Median(points.Select(p => p.V - slope * p.T));
        double sigma = 1.4826 * Median(points.Select(p => Math.Abs(p.V - slope * p.T - mr)));
        double spread = Math.Sqrt(points.Sum(p => (p.T - mt) * (p.T - mt)));
        return (slope, spread > 0 ? sigma / spread : double.PositiveInfinity);
    }

    /// <summary>The least-squares slope of v on t (0 for fewer than two distinct times).</summary>
    public static double Slope(IReadOnlyList<(double T, double V)> points)
    {
        if (points.Count < 2) return 0;
        double mt = points.Average(p => p.T), mv = points.Average(p => p.V);
        double num = points.Sum(p => (p.T - mt) * (p.V - mv)), den = points.Sum(p => (p.T - mt) * (p.T - mt));
        return den > 0 ? num / den : 0;
    }

    static double Median(IEnumerable<double> values)
    {
        var v = values.Order().ToList();
        return v.Count == 0 ? 0 : v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
    }

    static string Mb(double bytes) => (bytes / 1e6).ToString("+0.00 MB;-0.00 MB;0.00 MB", CultureInfo.InvariantCulture);
    static string Hours(double h) => h >= 1 ? h.ToString("0.0 h", CultureInfo.InvariantCulture) : (h * 60).ToString("0.0 min", CultureInfo.InvariantCulture);
}
