using Ogive.Soak;

namespace Ogive.Tests;

/// <summary>The soak's heap column is the collector's heap size after a full collection, and its
/// load log marks a run "not quiet" when the load stays above 4 for more than 10 minutes.</summary>
public class Round77SoakTests
{
    [Fact]
    public void Heap_is_the_collectors_heap_size_not_total_memory()
    {
        var garbage = new List<byte[]>();
        for (int i = 0; i < 50; i++) garbage.Add(new byte[100_000]);
        long held = SoakMetrics.Heap();
        long reported = GC.GetGCMemoryInfo().HeapSizeBytes;
        Assert.Equal(reported, held);   // GetTotalMemory would differ: it is the allocated bytes, the collector's size includes its free space
        GC.KeepAlive(garbage);
        garbage.Clear();
        Assert.True(SoakMetrics.Heap() > 0);
    }

    [Fact]
    public void Heap_size_comes_from_the_gc_info_in_the_source()
    {
        string dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "Ogive.sln"))) dir = Path.GetDirectoryName(dir)!;
        string source = File.ReadAllText(Path.Combine(dir!, "tools", "Ogive.Soak", "SoakMetrics.cs"));
        Assert.Contains("GetGCMemoryInfo().HeapSizeBytes", source);
        Assert.DoesNotContain("return GC.GetTotalMemory", source);
    }

    [Fact]
    public void Load_above_four_for_ten_minutes_is_not_quiet()
    {
        var w = new LoadWatch();
        w.Add(TimeSpan.Zero, 1.0);
        w.Add(TimeSpan.FromMinutes(10), 5.0);
        Assert.False(w.NotQuiet);   // one reading above is not ten minutes
        w.Add(TimeSpan.FromMinutes(20), 4.5);
        Assert.True(w.NotQuiet);
    }

    [Fact]
    public void A_dip_below_four_starts_the_count_again()
    {
        var w = new LoadWatch();
        w.Add(TimeSpan.FromMinutes(0), 6);
        w.Add(TimeSpan.FromMinutes(10), 3.9);
        w.Add(TimeSpan.FromMinutes(20), 6);
        Assert.False(w.NotQuiet);
        Assert.Equal(6, w.Highest);
    }

    [Fact]
    public void Load_text_parses_on_linux_and_mac_forms()
    {
        Assert.Equal((0.52, 0.41, 0.30), LoadWatch.Parse("0.52 0.41 0.30 1/234 5678\n"));
        Assert.Equal((2.5, 3.0, 4.25), LoadWatch.Parse("{ 2.50 3.00 4.25 }\n"));
        Assert.Null(LoadWatch.Parse("nonsense"));
        Assert.Equal("600,5.00,3.00,2.00,1", LoadWatch.Line(TimeSpan.FromMinutes(10), (5, 3, 2), true));
    }
}
