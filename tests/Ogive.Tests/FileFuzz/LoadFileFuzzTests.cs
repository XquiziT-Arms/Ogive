using System.Text;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Tests.FileFuzz;

/// <summary>Every damaged .grtload ends in a calm notice or a load that runs; never a crash, a hang or
/// a number that is not a number.</summary>
public class LoadFileFuzzTests
{
    static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    static IEnumerable<(string Name, byte[] Bytes)> All(string example)
    {
        var good = File.ReadAllBytes(GmpLoads.Path_(example));
        return Corpus.Bytes(good).Concat(Corpus.Xml(good));
    }

    public static IEnumerable<TheoryDataRow<string>> Examples() => GmpLoads.ExampleRows();

    [Theory]
    [MemberData(nameof(Examples))]
    public async Task A_damaged_load_ends_in_a_calm_notice_or_a_load_that_runs(string example)
    {
        string dir = TestHome.NewFolder("fuzz-load");
        var problems = new List<string>();
        int opened = 0, refused = 0, i = 0;
        foreach (var (name, bytes) in All(example))
        {
            string path = Path.Combine(dir, $"v{i++}.grtload");
            File.WriteAllBytes(path, bytes);
            try
            {
                var task = Task.Factory.StartNew(() => Try(path), TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);   // its own thread: the limit times the open, not a wait for a pool thread
                if (await Task.WhenAny(task, Task.Delay(Limit, TestContext.Current.CancellationToken)) != task) { problems.Add($"{name}: no end within {Limit.TotalSeconds:0} s"); continue; }
                var problem = await task;
                if (problem != null) problems.Add($"{name}: {problem}");
                else if (Opens(path)) opened++; else refused++;
            }
            finally { File.Delete(path); }
        }
        Assert.True(problems.Count == 0, $"{opened} opened, {refused} refused, {problems.Count} problems:\n" + string.Join("\n", problems));
        Assert.True(refused > 10);
    }

    static bool Opens(string path)
    {
        try { using var s = LoadSession.Open(path); return true; } catch { return false; }
    }

    /// <summary>null: fine (opened and ran, or refused with a calm exception). Else what was wrong.</summary>
    static string? Try(string path)
    {
        LoadSession? s = null;
        try
        {
            try { s = LoadSession.Open(path); }
            // Only what a bad file really throws; a parser bug (an argument, a state) is a problem
            catch (Exception e) when (e is System.Xml.XmlException or FormatException or InvalidDataException or FileTooLargeException or IOException)
            {
                return Trouble.IsFileProblem(e) ? null : $"open threw {e.GetType().Name}, which the app would not call a bad file";
            }
            catch (Exception e) { return $"open threw {e.GetType().Name}: {Brief(e)}"; }
            Simulation sim;
            try { sim = s.RunNow(); }
            catch (Exception e) { return $"run threw {e.GetType().Name}: {Brief(e)}"; }
            if (!sim.HasNumbers) return null;
            var r = sim.Result;
            foreach (var (what, v) in new[] { ("muzzle velocity", r.MuzzleVelocity), ("max pressure", r.MaxPressure) })
                if (!double.IsFinite(v)) return $"{what} is {v}";
            if (sim.PressureBar.Any(v => !double.IsFinite(v)) || sim.TimeMs.Any(v => !double.IsFinite(v))) return "a curve holds a non-finite point";
            return null;
        }
        finally { s?.Dispose(); }
    }

    static string Brief(Exception e) => e.Message.Length > 100 ? e.Message[..100] : e.Message;
}
