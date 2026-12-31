using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Ogive.Core;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests
{

/// <summary>Every release package has a source zip beside it (GPL-3.0 section 6). Its
/// listing, the guard that reads its names and contents, the one line that says where it is (About, the READ MEs, the
/// installer's question), and both scripts refusing to finish without it.</summary>
[Collection("Language")]   // Loc.Use through all 27 languages; outside the collection it raced the parallel tests (stale hr/fi/ro text, "0,01")
public class Round77SourceZipTests
{
    internal static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "packaging", "package.sh"))) return d.FullName;
        throw new DirectoryNotFoundException("packaging/package.sh");
    }

    static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Root(), .. parts]));

    internal static string MustNot() =>
        Regex.Match(Read("packaging", "package.sh"), @"^bad=\$\(print -r -- ""\$list"" \| grep -i -E '([^']+)'\)", RegexOptions.Multiline).Groups[1].Value;

    internal static (int Code, string Output) Run(string exe, string? dir, params string[] args)
    {
        var start = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = dir ?? Root() };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var p = Process.Start(start)!;
        var err = p.StandardError.ReadToEndAsync();
        string output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, output + err.Result);
    }

    static bool Have(string exe)
    {
        try { return Run(exe, null, "--version").Code == 0; } catch (System.ComponentModel.Win32Exception) { return false; }
    }

    /// <summary>A small repository holding the allowlisted tracked files of this checkout, committed (the zip is made
    /// from HEAD of a clean tree), with <paramref name="change"/> applied before the commit.</summary>
    internal static string Repo(string name, Action<string>? change = null)
    {
        string dir = TestHome.NewFolder(name);
        var files = Run("git", Root(), "ls-files", "--", "src", "packaging", "gmp", "docs/formats", "Directory.Build.props", "global.json", "Ogive.sln", "LICENSE.txt", ".gitignore");
        if (files.Code != 0) Assert.Skip("not a git checkout");
        foreach (var f in files.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string to = Path.Combine(dir, f);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(Path.Combine(Root(), f), to, true);
        }
        change?.Invoke(dir);
        Assert.Equal(0, Run("git", dir, "init", "-q").Code);
        Assert.Equal(0, Run("git", dir, "add", "-A", "-f").Code);
        Assert.Equal(0, Run("git", dir, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "core.hooksPath=/dev/null", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "t").Code);
        return dir;
    }

    /// <summary>A small stand-in for GMP's checkout, committed: the files Ogive's build reads, and decoys (a database, a
    /// secret, key material, validation loads, docs) that must stay out of the zip.</summary>
    internal static string FakeGmp(string name, Action<string>? change = null)
    {
        string dir = TestHome.NewFolder(name);
        void Put(string path, string text)
        {
            string to = Path.Combine(dir, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.WriteAllText(to, text);
        }
        Put("LICENSE", "GPL");
        Put("src/Grt.Core/A.cs", "class A {}");
        Put("src/Grt.Core/Grt.Core.csproj", "<Project/>");
        Put("src/Grt.Core/Data/p.csv", "a;b");
        Put("src/Grt.Core/Data/notes.txt", "x");
        Put("src/Grt.Core/Sub/B.cs", "class B {}");
        Put("src/Grt.Engine/E.cs", "class E {}");
        Put("src/Grt.DbCodec/GrtSecret.targets", "<Project/>");
        Put("src/Grt.Delta/D.cs", "class D {}");
        Put("src/Shared/SqliteImage.cs", "class S {}");
        Put("src/Shared/Other.cs", "class O {}");
        Put("src/Grt.Apply/VersionState.cs", "class V {}");
        Put("src/Grt.Apply/Other.cs", "class O2 {}");
        Put("src/Grt.App/Grt.App.csproj", "<Project><PropertyGroup><Version>9.8.7</Version></PropertyGroup></Project>");
        Put("src/Grt.App/Assets/PowderSearch/style.css", "p{}");
        Put("src/Grt.App/Other.cs", "class O3 {}");
        Put("src/Grt.App/Services/ClipboardImages.cs", "class I {}");
        Put("src/Grt.App/Services/ClipboardReader.cs", "class R {}");
        Put("src/Grt.App/Services/Other.cs", "class O4 {}");
        Put("GordonsReloadingTool.db", "SQLite format 3\0");
        Put("grt-db.secret", "hunter2");
        Put("GRT_DB_KEY.png", "png");
        Put("validation/loads/x.grtload", "<x/>");
        Put("docs/notes.md", "notes");
        change?.Invoke(dir);
        Assert.Equal(0, Run("git", dir, "init", "-q").Code);
        Assert.Equal(0, Run("git", dir, "add", "-A", "-f").Code);
        Assert.Equal(0, Run("git", dir, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "core.hooksPath=/dev/null", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "t").Code);
        return dir;
    }

    static (int Code, string Output, string Zip) Make(string repo, string version = "13.0.0", string? gmp = null)
    {
        string zip = Path.Combine(repo, "out-source.zip");
        var r = Run("python3", null, "-I", Path.Combine(Root(), "packaging", "source_zip.py"), "make", repo, version, zip, MustNot(), gmp ?? FakeGmp("r77-gmp"));
        return (r.Code, r.Output, zip);
    }

    internal static bool Skip() => !Have("python3") || !Have("git");

    [Fact]
    public void The_source_zip_holds_the_build_and_the_licence_and_no_notes_or_tests()
    {
        if (Skip()) { Assert.Skip("no python3 or git on this machine"); return; }
        var made = Make(Repo("r77-src-ok"));
        Assert.True(made.Code == 0, made.Output);
        using var z = ZipFile.OpenRead(made.Zip);
        var names = z.Entries.Select(e => e.FullName).ToList();
        foreach (var need in new[] { "BUILDING.txt", "LICENSE.txt", "src/Ogive/Ogive.csproj", "src/Ogive/Lang/en.json", "Directory.Build.props", "global.json", "Ogive.sln",
                     "gmp/Grt.Engine/Grt.Engine.csproj", "packaging/package.sh", "packaging/source_zip.py", "packaging/notices.py", ".gitignore" })
            Assert.Contains(need, names);
        Assert.DoesNotContain(names, n => (n.StartsWith("docs/") && !n.StartsWith("docs/formats/")) || n.StartsWith("tests/") || n.StartsWith("tools/"));
        Assert.Contains(names, n => n.StartsWith("docs/formats/"));   // Ogive.csproj embeds them
        // The Mac build's icon is the one .icns, as the Mac zip ships it
        Assert.Contains("packaging/Ogive.icns", names);
        Assert.DoesNotContain(names, n => (n.EndsWith(".icns") && n != "packaging/Ogive.icns") || n.EndsWith(".db") || n.EndsWith(".secret") || n.Contains("/bin/") || n.Contains("/obj/"));
        var top = names.Select(n => n.Split('/')[0]).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.Equal([".gitignore", "BUILDING.txt", "Directory.Build.props", "LICENSE.txt", "Ogive.sln", "docs", "global.json", "gmp", "gmp-src", "packaging", "src"], top);
        string building = new StreamReader(z.GetEntry("BUILDING.txt")!.Open()).ReadToEnd();
        Assert.Contains("13.0.0", building);
        Assert.Contains("10.0.100", building);
        Assert.Contains("GPL-3.0-only", building);
        Assert.Contains("dotnet publish src/Ogive -c Release -r win-x64 --self-contained", building);
        // GMP's source: only what the build reads, laid out as GMP's root, from GMP's HEAD
        Assert.Equal(new[] { "gmp-src/LICENSE", "gmp-src/src/Grt.App/Assets/PowderSearch/style.css", "gmp-src/src/Grt.App/Grt.App.csproj", "gmp-src/src/Grt.Core/A.cs",
                      "gmp-src/src/Grt.App/Services/ClipboardImages.cs", "gmp-src/src/Grt.App/Services/ClipboardReader.cs",
                      "gmp-src/src/Grt.Core/Data/p.csv", "gmp-src/src/Grt.Core/Sub/B.cs", "gmp-src/src/Grt.DbCodec/GrtSecret.targets", "gmp-src/src/Grt.Delta/D.cs",
                      "gmp-src/src/Grt.Engine/E.cs", "gmp-src/src/Grt.Apply/VersionState.cs", "gmp-src/src/Shared/SqliteImage.cs" }.OrderBy(n => n, StringComparer.Ordinal),
            names.Where(n => n.StartsWith("gmp-src/")).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Matches(@"version 9\.8\.7, commit [0-9a-f]{40}", building);
        string props = new StreamReader(z.GetEntry("Directory.Build.props")!.Open()).ReadToEnd();
        Assert.Contains("$(MSBuildThisFileDirectory)gmp-src/</GmpRoot>", props);
        Assert.DoesNotContain("../GRT/", props);
        // Ogive.sln lists only projects the zip holds
        string sln = new StreamReader(z.GetEntry("Ogive.sln")!.Open()).ReadToEnd();
        foreach (Match m in Regex.Matches(sln, @"= ""[^""]*"", ""([^""]+\.csproj)"""))
            Assert.Contains(m.Groups[1].Value.Replace('\\', '/'), names);
        Assert.DoesNotContain("Ogive.Tests", sln);
        Assert.DoesNotContain("Ogive.Shots", sln);
    }

    [Fact]
    public void The_source_zip_is_the_same_every_time_from_the_same_commit()
    {
        if (Skip()) { Assert.Skip("no python3 or git on this machine"); return; }
        string repo = Repo("r77-src-same"), gmp = FakeGmp("r77-gmp-same");
        var a = Make(repo, gmp: gmp); byte[] first = File.ReadAllBytes(a.Zip);
        var b = Make(repo, gmp: gmp); Assert.Equal(first, File.ReadAllBytes(b.Zip));
    }

    [Fact]
    public void It_refuses_a_repo_with_changed_tracked_files()
    {
        if (Skip()) { Assert.Skip("no python3 or git on this machine"); return; }
        string repo = Repo("r77-src-dirty");
        File.AppendAllText(Path.Combine(repo, "src", "Ogive", "Program.cs"), "// not committed\n");
        var made = Make(repo);
        Assert.NotEqual(0, made.Code);
        Assert.Contains("changed", made.Output);
        Assert.False(File.Exists(made.Zip));
    }

    [Theory]
    [InlineData("an e-mail address", "// write to someone@example.com\n")]
    [InlineData("a home folder path", "// see /Users/someone/Projects\n")]
    [InlineData("a home folder path", "// see C:\\Users\\someone\\Documents\n")]
    [InlineData("a 10.0.x.x address", "// host 10.0.99.19\n")]
    [InlineData("the home state", "// near Colo" + "rado\n")]
    [InlineData("a private key", "// -----BEGIN RSA PRIV" + "ATE KEY-----\n")]
    [InlineData("a GitHub token", "// gh" + "p_0123456789abcdef0123456789abcdef0123\n")]
    [InlineData("a key or token assignment", "var api_key = \"abcdef0123456789abcdef\";\n")]
    public void The_guard_trips_on_a_planted_line_in_a_file(string why, string line)
    {
        if (Skip()) { Assert.Skip("no python3 or git on this machine"); return; }
        string repo = Repo("r77-src-plant", d => File.AppendAllText(Path.Combine(d, "src", "Ogive", "Program.cs"), line));
        var made = Make(repo);
        Assert.NotEqual(0, made.Code);
        Assert.Contains("src/Ogive/Program.cs", made.Output);
        Assert.Contains(why, made.Output);
        Assert.False(File.Exists(made.Zip));
    }

    [Theory]
    [InlineData("src/Ogive/grt-db.secret", "x")]
    [InlineData("src/Ogive/data.db", "x")]
    [InlineData("src/Ogive/Assets/propellant.xml", "<x/>")]
    [InlineData("src/Ogive/.env", "A=1")]
    [InlineData("src/Ogive/deploy.pem", "x")]
    [InlineData("src/Ogive/Assets/odd.bin", "SQLite format 3\0more")]
    [InlineData("src/Ogive/Assets/Load.grtload", "x")]
    [InlineData("src/Ogive/Assets/profiles.json", "[]")]
    // GMP's Database folder ships in the program zips only, never in the source zip
    [InlineData("src/Ogive/Database/image.xml", "<x/>")]
    [InlineData("src/Ogive/Database/pictures/0123456789abcdef0123456789abcdef.jpg", "x")]
    [InlineData("packaging/bundled-database/pictures/0123456789abcdef0123456789abcdef.jpg", "x")] // a root one is outside ALLOW
    public void The_guard_trips_on_a_planted_file(string path, string content)
    {
        if (Skip()) { Assert.Skip("no python3 or git on this machine"); return; }
        string repo = Repo("r77-src-file", d =>
        {
            string full = Path.Combine(d, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        });
        var made = Make(repo);
        Assert.NotEqual(0, made.Code);
        Assert.Contains(path, made.Output);
        Assert.False(File.Exists(made.Zip));
    }

    [Fact]
    public void It_refuses_a_gmp_checkout_with_changed_files_the_build_reads()
    {
        if (Skip()) { Assert.Skip("no python3 or git on this machine"); return; }
        string gmp = FakeGmp("r77-gmp-dirty");
        File.AppendAllText(Path.Combine(gmp, "src", "Grt.Core", "A.cs"), "// not committed\n");
        var made = Make(Repo("r77-src-gmpdirty"), gmp: gmp);
        Assert.NotEqual(0, made.Code);
        Assert.Contains("GMP's files", made.Output);
        Assert.False(File.Exists(made.Zip));
        // a change elsewhere in GMP (its database, its notes) does not matter
        File.AppendAllText(Path.Combine(gmp, "src", "Grt.Core", "A.cs"), "");
        Run("git", gmp, "checkout", "--", ".");
        File.AppendAllText(Path.Combine(gmp, "docs", "notes.md"), "more");
        Assert.Equal(0, Make(Repo("r77-src-gmpok"), gmp: gmp).Code);
    }

    [Theory]
    [InlineData("src/Grt.Core/Leak.cs", "// mail someone@example.com\n", "an e-mail address")]
    [InlineData("src/Grt.Engine/Leak.cs", "// /Us" + "ers/someone/x\n", "a home folder path")]
    [InlineData("src/Grt.Delta/Leak.cs", "// 10.0.99.2\n", "a 10.0.x.x address")]
    [InlineData("src/Grt.Core/Data/leak.csv", "a;b@c.example\n", "an e-mail address")]
    [InlineData("src/Grt.Core/Leak.db", "x", "the release must-not list")]
    [InlineData("src/Grt.Core/grt-db.secret", "x", "a secret")]
    [InlineData("src/Grt.Core/GRT_DB_KEY.png", "x", "key material")]
    public void The_guard_also_trips_on_gmp_source(string path, string content, string why)
    {
        if (Skip()) { Assert.Skip("no python3 or git on this machine"); return; }
        if (!path.EndsWith(".cs") && !path.EndsWith(".csv")) { PlantedOutsideTheFilter(path, content, why); return; }
        string gmp = FakeGmp("r77-gmp-plant", d => File.WriteAllText(Path.Combine(d, path.Replace('/', Path.DirectorySeparatorChar)), content));
        var made = Make(Repo("r77-src-gmpplant"), gmp: gmp);
        Assert.NotEqual(0, made.Code);
        Assert.Contains("gmp-src/" + path, made.Output);
        Assert.Contains(why, made.Output);
        Assert.False(File.Exists(made.Zip));
    }

    /// <summary>Data and key files in GMP's source directories are not taken at all (the build reads .cs and Data/*.csv only),
    /// so they never reach the guard; one that is planted in a zip by other means is still refused by it.</summary>
    static void PlantedOutsideTheFilter(string path, string content, string why)
    {
        string gmp = FakeGmp("r77-gmp-plant2", d => File.WriteAllText(Path.Combine(d, path.Replace('/', Path.DirectorySeparatorChar)), content));
        var made = Make(Repo("r77-src-gmpplant2"), gmp: gmp);
        Assert.Equal(0, made.Code);
        using (var z = ZipFile.OpenRead(made.Zip)) Assert.DoesNotContain(z.Entries, e => e.FullName == "gmp-src/" + path);
        string bad = Path.Combine(TestHome.NewFolder("r77-src-bad"), "x.zip");
        using (var z = ZipFile.Open(bad, ZipArchiveMode.Create))
        {
            using var w = new StreamWriter(z.CreateEntry("gmp-src/" + path).Open());
            w.Write(content);
        }
        var r = Run("python3", null, "-I", Path.Combine(Root(), "packaging", "source_zip.py"), "guard", bad, MustNot());
        Assert.Equal(1, r.Code);
        Assert.Contains(why, r.Output);
    }

    [Fact]
    public void The_guard_also_checks_a_zip_it_did_not_make()
    {
        if (Skip()) { Assert.Skip("no python3 or git on this machine"); return; }
        string zip = Path.Combine(TestHome.NewFolder("r77-src-guard"), "x.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using var w = new StreamWriter(z.CreateEntry("docs/notes.txt").Open());
            w.Write("fine");
        }
        var r = Run("python3", null, "-I", Path.Combine(Root(), "packaging", "source_zip.py"), "guard", zip, MustNot());
        Assert.Equal(1, r.Code);
        Assert.Contains("not on the source allowlist", r.Output);
    }

    [Fact]
    public void The_scripts_do_not_finish_without_the_source_zip_and_list_both()
    {
        string package = Read("packaging", "package.sh"), setup = Read("packaging", "setup.sh");
        Assert.Contains("source_zip.py\" make", package);
        Assert.Contains("\"$must_not\" \"$GmpRoot\"", package);
        Assert.Contains("the source zip could not be made", package);
        Assert.Contains("Ogive-$version-source.zip", package);
        var tail = package.TrimEnd().Split('\n');
        Assert.Equal("echo \"$srczip\"", tail[^1]);
        Assert.Equal("echo \"$out/$name.zip\"", tail[^2]);
        Assert.Contains("did not make both the zip and the source zip", setup);
        Assert.Contains("Ogive-$version-source.zip", setup);
        Assert.Contains("BUILDING.txt", setup);
        var end = setup.TrimEnd().Split('\n');
        Assert.Equal("echo \"$src\"", end[^1]);
        Assert.Equal("echo \"$exe\"", end[^2]);
        // the guard has no list of its own for data: the release's must-not list is the one it reads
        Assert.Contains("must_not=$(sed", package);
        // the package listing check is not weakened: the must-not line is still the one setup.sh reads
        Assert.Single(package.Split('\n'), l => l.StartsWith("bad=", StringComparison.Ordinal));
    }

    // ---- the line that says where the source is ----

    static readonly string[] Keys = ["Release.Source0", "Win.Setup.Source0"];

    [Fact]
    public void The_source_line_is_in_every_language_and_translated()
    {
        var files = Directory.GetFiles(Path.Combine(Root(), "src", "Ogive", "Lang"), "*.json");
        Assert.Equal(27, files.Length);
        var english = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Root(), "src", "Ogive", "Lang", "en.json")))!;
        foreach (var file in files)
        {
            string code = Path.GetFileNameWithoutExtension(file);
            var texts = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            foreach (var key in Keys)
            {
                string text = texts[key];
                Assert.False(string.IsNullOrWhiteSpace(text), code + " " + key);
                Assert.Contains("Ogive-{0}-source.zip", text);
                Assert.DoesNotMatch(@"\b(GRT|CUP)\b", text);
                Assert.True(text.Length <= 160, code + " " + key + " is too long for the About box");
                if (code != "en") Assert.NotEqual(english[key], text);
            }
            Assert.NotEqual(texts[Keys[0]], texts[Keys[1]]);
        }
    }

    [Fact]
    public void About_shows_where_the_source_is_in_every_language()
    {
        var view = XDocument.Parse(Read("src", "Ogive", "Features", "About", "AboutView.axaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var line = view.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "SourceLine");
        Assert.Equal("{Binding SourceText}", (string?)line.Attribute("Text"));
        Assert.Equal("Wrap", (string?)line.Attribute("TextWrapping"));
        Assert.Contains("public string SourceText => Loc.F(\"Release.Source0\", Version);", Read("src", "Ogive", "Features", "Shell", "ShellViewModel.cs"));
        try
        {
            foreach (var (code, _) in Loc.Languages)
            {
                Loc.Use(code);
                string text = Loc.F("Release.Source0", ShellViewModel.Version);
                Assert.Contains($"Ogive-{ShellViewModel.Version}-source.zip", text);
                Assert.DoesNotContain("{", text);
            }
        }
        finally { Loc.Use("en"); }
    }

    [Fact]
    public void The_READ_ME_says_where_the_source_is_in_every_language()
    {
        Assert.Contains("t(\"Release.Source0\").format(version)", Read("packaging", "readme.py"));
        if (!Have("python3")) { Assert.Skip("no python3 on this machine"); return; }
        string outDir = TestHome.NewFolder("r77-src-readme");
        var r = Run("python3", null, "-I", Path.Combine(Root(), "packaging", "readme.py"), Path.Combine(Root(), "src", "Ogive", "Lang"), "13.0.0", outDir);
        Assert.Equal(0, r.Code);
        static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));
        foreach (var file in Directory.GetFiles(Path.Combine(Root(), "src", "Ogive", "Lang"), "*.json"))
        {
            string code = Path.GetFileNameWithoutExtension(file);
            var texts = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            string body = Squash(File.ReadAllText(Path.Combine(outDir, "READ ME languages", $"READ ME {code}.txt")));
            Assert.Contains(Squash(texts["Release.Source0"].Replace("{0}", "13.0.0")), body);
        }
    }
}

}
