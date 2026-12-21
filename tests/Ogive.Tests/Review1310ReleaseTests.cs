using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ogive.SelfTest;

namespace Ogive.Tests;

/// <summary>A release carries none of GMP's validation loads (the self-test's development examples,
/// one of them the owner's own load). OgiveSelfTestExamples=false (packaging/package.sh, and the source zip's
/// Directory.Build.props) leaves out the three loads and the engine results for them, and the self-test then reports
/// the examples as missing with Skip lines, not failures. Nothing that ships names those loads.</summary>
[Collection("Timed")]   // the self-test's Report is one at a time (Report.Section writes to the latest)
public class Review1310ReleaseTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "packaging", "package.sh"))) return d.FullName;
        throw new DirectoryNotFoundException("packaging/package.sh");
    }

    static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Root(), .. parts]));

    static bool ExamplesInTree => File.Exists(Path.Combine(Root(), "src", "Ogive", "SelfTest", "Examples.targets"));

    /// <summary>Ogive.csproj's embedded resources as MSBuild evaluates them with these properties (no build, nothing
    /// written): their logical names.</summary>
    static List<string> Embedded(params string[] properties)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Root(),
        };
        foreach (var a in new[] { "msbuild", Path.Combine("src", "Ogive", "Ogive.csproj"), "-getItem:EmbeddedResource", "-p:Configuration=Release", "-nologo", "-nodeReuse:false" })
            start.ArgumentList.Add(a);
        foreach (var p in properties) start.ArgumentList.Add("-p:" + p);
        start.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        using var run = Process.Start(start)!;
        var err = run.StandardError.ReadToEndAsync();
        string json = run.StandardOutput.ReadToEnd();
        run.WaitForExit();
        Assert.True(run.ExitCode == 0, json + err.Result);
        using var doc = JsonDocument.Parse(json);
        return [.. doc.RootElement.GetProperty("Items").GetProperty("EmbeddedResource").EnumerateArray()
            .Select(e => e.TryGetProperty("LogicalName", out var n) ? n.GetString() ?? "" : "")];
    }

    static readonly Regex ExampleResource = new(@"^Ogive\.SelfTest\..*\.grtload$");

    [Fact]
    public void M2_a_build_with_OgiveSelfTestExamples_false_embeds_no_example_load_or_its_results()
    {
        var release = Embedded("OgiveSelfTestExamples=false");
        Assert.DoesNotContain(release, n => ExampleResource.IsMatch(n));
        Assert.DoesNotContain("Ogive.SelfTest.engine-expected.json", release);
        Assert.Contains("Ogive.Lang.en.json", release);   // the rest is still there
        // and the switch is what leaves them out: the development default carries all three and the results
        if (!ExamplesInTree) Assert.Skip("no example loads in this checkout (src/Ogive/SelfTest/Examples.targets)");
        var development = Embedded();
        Assert.Equal(GmpLoads.Examples.Length, development.Count(n => ExampleResource.IsMatch(n)));
        Assert.Contains("Ogive.SelfTest.engine-expected.json", development);
    }

    [Fact]
    public void M2_package_sh_builds_the_release_without_the_examples_and_checks_the_program()
    {
        string sh = Read("packaging", "package.sh");
        string publish = sh.Split('\n').Single(l => l.StartsWith("dotnet publish \"$root/src/Ogive\"", StringComparison.Ordinal));
        Assert.Contains("-p:OgiveSelfTestExamples=false", publish);
        Assert.Contains("grep -a -q -E 'Ogive\\.SelfTest\\.(Example [0-9]|engine-expected)' \"$stage/Ogive/Ogive.dll\"", sh);
        // on for development; off in a checkout without the examples (Ogive's public copy, like the source zip)
        Assert.Contains($"<OgiveSelfTestExamples Condition=\"'$(OgiveSelfTestExamples)' == ''\">{(ExamplesInTree ? "true" : "false")}</OgiveSelfTestExamples>", Read("Directory.Build.props"));
        string zip = Read("packaging", "source_zip.py");
        Assert.Contains("\"src/Ogive/SelfTest/Examples.targets\"", zip);
        Assert.Contains("\"src/Ogive/SelfTest/engine-expected.json\"", zip);
        Assert.Contains("-p:OgiveSelfTestExamples=false", zip);   // BUILDING.txt's build line is package.sh's
    }

    [Fact]
    public void M2_nothing_that_ships_names_the_validation_loads()
    {
        // Ogive's own files that go in the source zip (git ls-files of its allowlist, less what source_zip.py skips)
        var start = new ProcessStartInfo("git") { RedirectStandardOutput = true, WorkingDirectory = Root() };
        foreach (var a in new[] { "ls-files", "--", "src", "packaging", "gmp", "docs/formats", "Directory.Build.props", "global.json", "Ogive.sln", "LICENSE.txt" })
            start.ArgumentList.Add(a);
        string[] files;
        try
        {
            using var git = Process.Start(start)!;
            files = git.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            git.WaitForExit();
            if (git.ExitCode != 0 || files.Length == 0) { Assert.Skip("not a git checkout"); return; }
        }
        catch (System.ComponentModel.Win32Exception) { Assert.Skip("no git on this machine"); return; }
        string[] skipped = ["packaging/Ogive.icns", "src/Ogive/SelfTest/Examples.targets", "src/Ogive/SelfTest/engine-expected.json"];
        var named = new List<string>();
        string[] text = [".cs", ".csproj", ".axaml", ".xml", ".json", ".md", ".txt", ".py", ".sh", ".props", ".targets", ".sln", ".manifest", ".rc", ".html", ".css"];
        var scanned = files.Except(skipped).Where(f => text.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).ToList();
        Assert.Contains("src/Ogive/Ogive.csproj", scanned);
        Assert.Contains("src/Ogive/SelfTest/SelfTest.cs", scanned);
        Assert.Contains("src/Ogive/Lang/en.json", scanned);   // the what's new and READ ME words come from these
        foreach (var f in scanned)
        {
            string body = File.ReadAllText(Path.Combine(Root(), f));
            // the loads' own names (Lapua alone is a brand the tips name as an example of cases)
            foreach (var word in new[] { "Shehane", "Brux", "8.5T", "validation/loads" })
                if (body.Contains(word, StringComparison.OrdinalIgnoreCase)) named.Add($"{f}: {word}");
        }
        Assert.Empty(named);
    }

    [Fact]
    public void M2_the_example_names_come_from_the_build_s_own_resources_in_their_order()
    {
        Assert.Empty(Examples_.Read(["Ogive.Lang.en.json", "Ogive.SelfTest.engine-expected.json"]));   // a release
        Assert.Equal(["b", "a c", "z"], Examples_.Read(["Ogive.SelfTest.Example 10 - z.grtload", "Ogive.SelfTest.Example 2 - a c.grtload", "Ogive.Lang.en.json", "Ogive.SelfTest.Example 1 - b.grtload"]));
    }

    [Fact]
    public void M2_the_self_test_without_examples_reports_them_missing_with_skips_and_no_failure()
    {
        string folder = TestHome.NewFolder("r1310-selftest");
        using var console = new StringWriter();
        var report = Report.Create(Path.Combine(folder, "report.txt"), console);
        var c = new Context(report, Path.Combine(folder, "pictures"), false, "en");
        try
        {
            c.WithoutExamples();
            EngineCheck.Run(c);
            SpeedCheck.Run(c);
            Assert.Equal(0, report.Failed);
            Assert.Equal(2, report.Skipped);
        }
        finally { c.Dispose(); }
        report.Finish(TimeSpan.Zero, null);
        string text = File.ReadAllText(Path.Combine(folder, "report.txt"));
        Assert.Contains("SKIP  engine: " + Examples_.Missing, text);
        Assert.Contains("SKIP  speed: " + Examples_.Missing, text);
    }

    // ── S4: the source zip is the source of the program it goes beside ───────────────────────────────────────────

    static (int Code, string Output) Zip(params string[] args) =>
        Round77SourceZipTests.Run("python3", null, ["-I", Path.Combine(Root(), "packaging", "source_zip.py"), .. args]);

    static string Head(string repo) => Round77SourceZipTests.Run("git", repo, "rev-parse", "HEAD").Output.Trim();

    [Fact]
    public void S4_an_untracked_file_the_build_would_compile_stops_the_source_zip_in_Ogive_and_in_GMP()
    {
        if (Round77SourceZipTests.Skip()) { Assert.Skip("no python3 or git on this machine"); return; }
        string repo = Round77SourceZipTests.Repo("s4-untracked"), gmp = Round77SourceZipTests.FakeGmp("s4-untracked-gmp");
        string zip = Path.Combine(repo, "out-source.zip");
        File.WriteAllText(Path.Combine(repo, "src", "Ogive", "NotCommitted.cs"), "class NotCommitted {}");
        var r = Zip("make", repo, "13.1.0", zip, Round77SourceZipTests.MustNot(), gmp);
        Assert.NotEqual(0, r.Code);
        Assert.Contains("NotCommitted.cs", r.Output);
        Assert.False(File.Exists(zip));
        Assert.NotEqual(0, Zip("commits", repo, gmp).Code);
        File.Delete(Path.Combine(repo, "src", "Ogive", "NotCommitted.cs"));

        File.WriteAllText(Path.Combine(gmp, "src", "Grt.Core", "Extra.cs"), "class Extra {}");
        r = Zip("make", repo, "13.1.0", zip, Round77SourceZipTests.MustNot(), gmp);
        Assert.NotEqual(0, r.Code);
        Assert.Contains("GMP's files", r.Output);
        Assert.Contains("Extra.cs", r.Output);
        Assert.False(File.Exists(zip));
        // a new file outside what the build reads (GMP's notes) does not matter
        File.Delete(Path.Combine(gmp, "src", "Grt.Core", "Extra.cs"));
        File.WriteAllText(Path.Combine(gmp, "docs", "more-notes.md"), "notes");
        Assert.Equal(0, Zip("make", repo, "13.1.0", zip, Round77SourceZipTests.MustNot(), gmp).Code);
    }

    [Fact]
    public void S4_the_commits_taken_before_the_build_are_the_ones_zipped_and_a_move_since_stops_it()
    {
        if (Round77SourceZipTests.Skip()) { Assert.Skip("no python3 or git on this machine"); return; }
        string repo = Round77SourceZipTests.Repo("s4-commits"), gmp = Round77SourceZipTests.FakeGmp("s4-commits-gmp");
        string zip = Path.Combine(repo, "out-source.zip");
        var taken = Zip("commits", repo, gmp);
        Assert.Equal(0, taken.Code);
        string[] both = taken.Output.Trim().Split(' ');
        Assert.Equal([Head(repo), Head(gmp)], both);
        var made = Zip("make", repo, "13.1.0", zip, Round77SourceZipTests.MustNot(), gmp, both[0], both[1]);
        Assert.Equal(0, made.Code);
        using (var z = ZipFile.OpenRead(zip))
        {
            using var building = new StreamReader(z.GetEntry("BUILDING.txt")!.Open());
            Assert.Contains("commit " + both[1], building.ReadToEnd());
        }
        File.Delete(zip);

        // a commit in GMP after the build started: refused, nothing written
        File.AppendAllText(Path.Combine(gmp, "src", "Grt.Core", "A.cs"), "// later\n");
        Assert.Equal(0, Round77SourceZipTests.Run("git", gmp, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "core.hooksPath=/dev/null",
            "-c", "commit.gpgsign=false", "commit", "-q", "-am", "later").Code);
        made = Zip("make", repo, "13.1.0", zip, Round77SourceZipTests.MustNot(), gmp, both[0], both[1]);
        Assert.NotEqual(0, made.Code);
        Assert.Contains("GMP's HEAD moved during the build", made.Output);
        Assert.False(File.Exists(zip));
        // and in Ogive
        made = Zip("make", repo, "13.1.0", zip, Round77SourceZipTests.MustNot(), gmp, new string('0', 40), Head(gmp));
        Assert.NotEqual(0, made.Code);
        Assert.Contains("Ogive's HEAD moved during the build", made.Output);
    }

    [Fact]
    public void S4_package_and_setup_take_both_commits_before_they_build_and_zip_those()
    {
        string package = Read("packaging", "package.sh"), setup = Read("packaging", "setup.sh");
        int take = package.IndexOf("source_zip.py\" commits \"$root\" \"$GmpRoot\"", StringComparison.Ordinal);
        Assert.True(take > 0);
        Assert.True(take < package.IndexOf("dotnet publish", StringComparison.Ordinal));
        Assert.Contains("\"$must_not\" \"$GmpRoot\" \"$ogive_commit\" \"$gmp_commit\"", package);
        // setup.sh builds the Explorer handlers and the installer after package.sh: the same commits, checked again after
        int first = setup.IndexOf("source_zip.py\" commits", StringComparison.Ordinal), again = setup.LastIndexOf("source_zip.py\" commits", StringComparison.Ordinal);
        Assert.True(first > 0 && first < setup.IndexOf("package.sh\" win-x64", StringComparison.Ordinal));
        Assert.True(again > setup.IndexOf("OgiveSetup did not build", StringComparison.Ordinal));
        Assert.Contains("[ \"$now\" = \"$commits\" ]", setup);
    }

    // ── S5: a package's own licence file passes only when that very text was read and listed ─────────────────────

    /// <summary>notices.py over a deps.json of one package, in a NuGet cache of its own whose nuspec points at a licence
    /// file holding <paramref name="licence"/>.</summary>
    static (int Code, string Output) Notices(string id, string licence)
    {
        if (Round77SourceZipTests.Skip()) return (-1, "");
        string root = TestHome.NewFolder("s5-notices"), cache = Path.Combine(root, "packages"), folder = Path.Combine(cache, id.ToLowerInvariant(), "1.0.0");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, id.ToLowerInvariant() + ".nuspec"),
            $"<?xml version=\"1.0\"?><package><metadata><id>{id}</id><version>1.0.0</version><authors>Someone</authors><license type=\"file\">LICENSE</license><copyright>Copyright (c) Someone</copyright></metadata></package>");
        File.WriteAllText(Path.Combine(folder, "LICENSE"), licence);
        string deps = Path.Combine(root, "x.deps.json");
        File.WriteAllText(deps, $"{{\"libraries\": {{\"{id}/1.0.0\": {{\"type\": \"package\", \"path\": \"{id.ToLowerInvariant()}/1.0.0\"}}}}}}");
        var start = new ProcessStartInfo("python3") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "-I", Path.Combine(Root(), "packaging", "notices.py"), Path.Combine(root, "NOTICES.txt"), deps }) start.ArgumentList.Add(a);
        start.Environment["NUGET_PACKAGES"] = cache;
        using var run = Process.Start(start)!;
        var err = run.StandardError.ReadToEndAsync();
        string output = run.StandardOutput.ReadToEnd();
        run.WaitForExit();
        return (run.ExitCode, output + err.Result);
    }

    [Fact]
    public void S5_a_licence_file_that_is_not_on_the_list_stops_the_notices()
    {
        if (Round77SourceZipTests.Skip()) { Assert.Skip("no python3 on this machine"); return; }
        // a package no one has read
        var r = Notices("Some.New.Package", "Do what you like, but not with GPL code.");
        Assert.Equal(1, r.Code);
        Assert.Contains("Some.New.Package 1.0.0: its licence file LICENSE is not one this script knows", r.Output);
        // a known package whose licence file text changed
        r = Notices("Avalonia.Angle.Windows.Natives", "// Copyright 2018 The ANGLE Project Authors.\n// Some other terms now.\n");
        Assert.Equal(1, r.Code);
        Assert.Contains("is not one this script knows", r.Output);
        // the very text that was read passes (line ends do not matter)
        string real = Path.Combine(Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } c ? c
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"), "avalonia.angle.windows.natives");
        var shipped = Directory.Exists(real) ? Directory.GetFiles(real, "LICENSE", SearchOption.AllDirectories).FirstOrDefault() : null;
        if (shipped == null) { Assert.Skip("no Avalonia.Angle.Windows.Natives in the package cache"); return; }
        r = Notices("Avalonia.Angle.Windows.Natives", File.ReadAllText(shipped).Replace("\r\n", "\n").Replace("\n", "\r\n"));
        Assert.True(r.Code == 0, r.Output);
    }
}
