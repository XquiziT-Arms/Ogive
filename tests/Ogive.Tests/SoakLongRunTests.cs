using System.Diagnostics;
using System.Globalization;
using System.Text;
using Ogive.Soak;

namespace Ogive.Tests;

/// <summary>The long run. Starts the soak runner (tools/Ogive.Soak) as a process of its own (it needs
/// a dispatcher of its own, which this test process does not run) for ten minutes of the session loop, and holds its CSV
/// to the verdict. Not in the normal run: it runs only with OGIVE_SOAK=1 (OGIVE_SOAK_MINUTES changes the length), for
/// example <c>OGIVE_SOAK=1 dotnet test Ogive.sln --filter Category=Soak</c>.</summary>
[Collection("Timed")]
[Trait("Category", "Soak")]
public sealed class SoakLongRunTests
{
    [Fact]
    public void Ten_minutes_of_the_session_loop_pass_the_verdict()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("OGIVE_SOAK") == "1", "the 10-minute soak runs only with OGIVE_SOAK=1");
        double minutes = double.TryParse(Environment.GetEnvironmentVariable("OGIVE_SOAK_MINUTES"), NumberStyles.Float, CultureInfo.InvariantCulture, out var m) && m > 0 ? m : 10;
        string runner = Runner();
        string folder = TestHome.NewFolder("soak");
        string csv = Path.Combine(folder, "soak.csv");
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host : "dotnet")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = folder,
        };
        foreach (var a in new[] { runner, "--hours", (minutes / 60).ToString("0.#####", CultureInfo.InvariantCulture), "--out", csv, "--no-verdict" })
            start.ArgumentList.Add(a);
        var output = new StringBuilder();
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
        Assert.True(process.Start());
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        // the time asked for, one loop past it and the start-up
        if (!process.WaitForExit(TimeSpan.FromMinutes(minutes + 4)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("the soak did not end in time:\n" + Tail(output));
        }
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"the soak stopped (exit {process.ExitCode}):\n{Tail(output)}");
        var samples = SoakCsv.Read(File.ReadAllText(csv));
        var verdict = SoakVerdict.Judge(samples);
        TestContext.Current.TestOutputHelper?.WriteLine(Tail(output) + "\n" + verdict);
        if (Environment.GetEnvironmentVariable("OGIVE_SOAK_KEEP") is { Length: > 0 } keep) 
        {
            File.Copy(csv, keep, true);
            string steps = Path.ChangeExtension(csv, null) + ".steps.csv";
            if (File.Exists(steps)) File.Copy(steps, Path.ChangeExtension(keep, null) + ".steps.csv", true);
        }
        Assert.True(verdict.Pass, verdict.ToString());
    }

    /// <summary>The runner built beside this test project (the same configuration), found from the repository root.</summary>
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
