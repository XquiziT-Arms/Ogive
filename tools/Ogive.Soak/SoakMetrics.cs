using System.Diagnostics;

namespace Ogive.Soak;

/// <summary>What the soak measures after each loop: the managed heap after a full, compacting collection (so only what
/// is still held counts), the working set, the open handles (Windows) or open file descriptors (Mac: /dev/fd; Linux:
/// /proc/self/fd), and the threads.</summary>
public static class SoakMetrics
{
    public static long Heap()
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        // The size of the heap the collector just measured, not GC.GetTotalMemory (the bytes allocated, which
        // moves with what is merely waiting for the next collection).
        return GC.GetGCMemoryInfo().HeapSizeBytes;
    }

    public static (long WorkingSet, int Handles, int Threads) Process()
    {
        using var p = System.Diagnostics.Process.GetCurrentProcess();
        p.Refresh();
        return (p.WorkingSet64, Handles(p), p.Threads.Count);
    }

    static int Handles(System.Diagnostics.Process p)
    {
        if (OperatingSystem.IsWindows()) return p.HandleCount;
        foreach (var dir in new[] { "/proc/self/fd", "/dev/fd" })
            if (Directory.Exists(dir))
                try { return Directory.GetFileSystemEntries(dir).Length; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.TraceWarning($"Soak: {dir}: {e.Message}"); }
        return 0;
    }

    /// <summary>The processor time the process has used so far, all threads.</summary>
    public static TimeSpan Cpu()
    {
        using var p = System.Diagnostics.Process.GetCurrentProcess();
        return p.TotalProcessorTime;
    }

    public static SoakSample Sample(int loop, double elapsedS, double loopMs, double cpuMs = 0)
    {
        long heap = Heap();
        var (ws, handles, threads) = Process();
        return new(loop, elapsedS, loopMs, heap, ws, handles, threads, cpuMs);
    }
}
