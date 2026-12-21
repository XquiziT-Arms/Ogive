using Ogive.Soak;

namespace Ogive.Tests;

/// <summary>The 8-hour soak stopped on loop 1173 at 03:35 with "3 tabs open, 0 seen". macOS's nightly temp
/// clean (dirhelper, files older than 3 days) had removed the soak's loads and their starting copy: File.Copy keeps the
/// source's times, so copies of GMP's two-month-old example loads were old the moment they were made. The soak's copies
/// are dated now, and the clean, run on them, leaves them.</summary>
public sealed class Round77SoakScratchTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ogive-tests-soakscratch-" + Guid.NewGuid().ToString("N")[..8]);

    public Round77SoakScratchTests() => Directory.CreateDirectory(_dir);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    string OldFile(string name)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllText(path, "<load/>");
        var then = DateTime.UtcNow.AddDays(-60);
        File.SetLastWriteTimeUtc(path, then);
        File.SetLastAccessTimeUtc(path, then);
        return path;
    }

    [Fact]
    public void A_plain_copy_of_an_old_file_is_old_and_the_temp_clean_takes_it()
    {
        string from = OldFile("example.grtload"), to = Path.Combine(_dir, "copy", "example.grtload");
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Copy(from, to, true);
        Assert.True(DateTime.UtcNow - File.GetLastWriteTimeUtc(to) > ScratchFiles.TempCleanAge);   // what the soak did before
        Assert.Equal(1, ScratchFiles.SweepOlderThan(Path.GetDirectoryName(to)!, ScratchFiles.TempCleanAge, DateTime.Now));
        Assert.False(File.Exists(to));
    }

    [Fact]
    public void The_soaks_copies_are_dated_now_and_the_temp_clean_leaves_them()
    {
        string from = OldFile("example.grtload");
        string loads = Path.Combine(_dir, "Loads"), baseline = Path.Combine(_dir, "baseline");
        Directory.CreateDirectory(loads);
        ScratchFiles.CopyFile(from, Path.Combine(loads, "example.grtload"));
        ScratchFiles.CopyTree(loads, baseline);
        File.Delete(Path.Combine(loads, "example.grtload"));
        ScratchFiles.Mirror(baseline, loads);
        foreach (var f in new[] { Path.Combine(loads, "example.grtload"), Path.Combine(baseline, "example.grtload") })
        {
            Assert.True(DateTime.UtcNow - File.GetLastWriteTimeUtc(f) < TimeSpan.FromMinutes(5));
            Assert.True(DateTime.UtcNow - File.GetLastAccessTimeUtc(f) < TimeSpan.FromMinutes(5));
            Assert.Equal("<load/>", File.ReadAllText(f));
        }
        Assert.Equal(0, ScratchFiles.SweepOlderThan(loads, ScratchFiles.TempCleanAge, DateTime.Now));
        Assert.Equal(0, ScratchFiles.SweepOlderThan(baseline, ScratchFiles.TempCleanAge, DateTime.Now));
        // a run longer than the clean's three days: the starting copy is dated now again every loop
        File.SetLastWriteTimeUtc(Path.Combine(baseline, "example.grtload"), DateTime.UtcNow.AddDays(-4));
        File.SetLastAccessTimeUtc(Path.Combine(baseline, "example.grtload"), DateTime.UtcNow.AddDays(-4));
        ScratchFiles.Touch(baseline);
        Assert.Equal(0, ScratchFiles.SweepOlderThan(baseline, ScratchFiles.TempCleanAge, DateTime.Now));
    }

    [Fact]
    public void A_report_says_which_files_are_gone()
    {
        string there = OldFile("there.grtload"), gone = Path.Combine(_dir, "gone.grtload");
        string text = ScratchFiles.Describe([there, gone]);
        Assert.Contains("there.grtload: there, 7 bytes", text);
        Assert.Contains("gone.grtload: NOT THERE", text);
    }
}
