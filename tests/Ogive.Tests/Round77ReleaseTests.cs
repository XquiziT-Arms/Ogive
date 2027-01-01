extern alias shellex;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Ogive.Core;
using Ogive.Features.Shell;
using Ogive.Setup;
using Xunit;
using ShellPreview = shellex::Ogive.ShellEx.LoadPreview;

namespace Ogive.Tests
{

/// <summary>The uninstaller keeps every profile, setup.sh fails loudly
/// and checks the settings path on a real install, the GPL-3.0 texts ship and are named in About, the READ MEs and the
/// installer, one must-not list for package.sh and setup.sh, one version, the new READ ME keys, a capped crash report
/// and a self-test report header without the machine or user names.</summary>
[Collection("Language")]   // Loc.Use through all 27 languages; outside the collection it raced the parallel tests
public class Round77ReleaseTests
{
    static readonly SetupLang En = SetupLang.Load(typeof(Installer).Assembly, "en", CultureInfo.InvariantCulture);

    static readonly string[] Keys =
    [
        "Release.LicenceCaps", "Release.Licence", "Win.Setup.Licence", "Win.Setup.RemoveSettings",
        "Readme.StartInstalled", "Readme.Portable", "Readme.Unsigned", "Readme.Platforms",
    ];

    static readonly string[] Licences = ["LICENSE.txt", "THIRD-PARTY-NOTICES.txt", "GMP-NOTICE.txt"];

    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "packaging", "package.sh"))) return d.FullName;
        throw new DirectoryNotFoundException("packaging/package.sh");
    }

    static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Root(), .. parts]));

    // ---- The uninstaller removes this install's settings, never another profile ----

    sealed class FakeUi : ISetupUi
    {
        public Func<string, bool, bool> Answer { get; set; } = (_, yes) => yes;
        public List<string> Asked { get; } = [];
        public List<string> Told { get; } = [];
        public List<string> Failed { get; } = [];
        public bool Ask(string text, bool yes) { Asked.Add(text); return Answer(text, yes); }
        public void Tell(string text) => Told.Add(text);
        public void Fail(string text) => Failed.Add(text);
    }

    sealed class FakeDesktop : IDesktop
    {
        public void Shortcut(string lnk, string target, string description) => File.WriteAllText(lnk, target);
        public void AssociationsChanged() { }
    }

    static (Installer Installer, SetupPaths Paths, FakeUi Ui, string Root) NewRig()
    {
        string root = TestHome.NewFolder("r77-setup");
        string dotnet = Path.Combine(root, "dotnet");
        Directory.CreateDirectory(Path.Combine(dotnet, "shared", "Microsoft.NETCore.App", "10.0.2"));
        var paths = SetupPaths.Under(root, dotnet);
        var ui = new FakeUi();
        return (new Installer(new MemoryRegistry(), ui, new FakeDesktop(), En, paths) { InUse = _ => false }, paths, ui, root);
    }

    static string SetupExe(string dir)
    {
        (string Name, string Text)[] build =
        [
            ("Ogive/", ""), ("Ogive/Ogive.exe", "exe"), ("Ogive/Ogive.dll", "dll"), ("Ogive/LICENSE.txt", "GPL"),
            ("Ogive/Explorer/" + ShellExIds.ComHost, "comhost"), ("Ogive/Explorer/Ogive.ShellEx.dll", "shellex"),
        ];
        var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in build)
            {
                var entry = archive.CreateEntry(name);
                if (!name.EndsWith('/')) using (var w = new StreamWriter(entry.Open())) w.Write(text);
            }
        string exe = Path.Combine(dir, "Ogive-setup-" + Guid.NewGuid().ToString("N")[..6] + ".exe");
        using var output = File.Create(exe);
        Payload.Append(new MemoryStream(Encoding.ASCII.GetBytes("MZ setup program")), new MemoryStream(zip.ToArray()), output);
        return exe;
    }

    [Fact]
    public void Removing_the_settings_keeps_two_profiles_their_loads_keys_and_the_profile_list()
    {
        var (installer, paths, ui, root) = NewRig();
        Assert.Equal(0, installer.Install(SetupExe(root), "13.0.0"));
        string data = paths.DataFolder;
        var kept = new[]
        {
            "profiles.json", "profiles.json.bak", "rifles.json", "lots.json", "Loads/default.grtload",
            "profiles/range1/prefs.json", "profiles/range1/rifles.json", "profiles/range1/Loads/my-load.grtload",
            "profiles/bench/prefs.json", "profiles/bench/Loads/bench-load.grtload", "profiles/bench.locked",
            "profiles/old.deleted-20261201/prefs.json", "crash-20261208-101010.txt",
        };
        var removed = new[] { "prefs.json", "prefs.json.bak", "prefs.json.bad", ".prefs.json.3f2a.tmp" };
        foreach (var f in kept.Concat(removed))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(data, f))!);
            File.WriteAllText(Path.Combine(data, f), f);
        }
        ui.Answer = (_, _) => true;
        Assert.Equal(0, installer.Uninstall());
        Assert.Contains(ui.Asked, a => a == En.F(Installer.RemoveDataQuestion, data));
        Assert.Empty(ui.Failed);
        foreach (var f in removed) Assert.False(File.Exists(Path.Combine(data, f)), f);
        foreach (var f in kept) Assert.Equal(f, File.ReadAllText(Path.Combine(data, f)));
    }

    [Fact]
    public void Removing_the_settings_of_a_folder_with_only_settings_removes_the_folder_and_no_says_keep()
    {
        var (installer, paths, ui, root) = NewRig();
        Assert.Equal(0, installer.Install(SetupExe(root), "13.0.0"));
        Directory.CreateDirectory(paths.DataFolder);
        File.WriteAllText(Path.Combine(paths.DataFolder, "prefs.json"), "{}");
        ui.Answer = (text, yes) => text != En.F(Installer.RemoveDataQuestion, paths.DataFolder) && yes;
        Assert.Equal(0, installer.Uninstall());
        Assert.Contains(En.F(Installer.RemoveDataQuestion, paths.DataFolder), ui.Asked);
        Assert.True(File.Exists(Path.Combine(paths.DataFolder, "prefs.json")));
        var (again, paths2, ui2, root2) = NewRig();
        Assert.Equal(0, again.Install(SetupExe(root2), "13.0.0"));
        Directory.CreateDirectory(paths2.DataFolder);
        File.WriteAllText(Path.Combine(paths2.DataFolder, "prefs.json"), "{}");
        ui2.Answer = (_, _) => true;
        Assert.Equal(0, again.Uninstall());
        Assert.False(Directory.Exists(paths2.DataFolder));
    }

    [Theory]
    [InlineData("prefs.json", true)]
    [InlineData("prefs.json.bak", true)]
    [InlineData("prefs.json.bad", true)]
    [InlineData(".prefs.json.0a1b2c.tmp", true)]
    [InlineData("profiles.json", false)]
    [InlineData("profiles.json.bak", false)]
    [InlineData("rifles.json", false)]
    [InlineData("bench.locked", false)]
    [InlineData("prefs.json.old", false)]
    [InlineData("my-prefs.json", false)]
    public void Only_the_settings_files_count_as_settings(string name, bool settings) =>
        Assert.Equal(settings, Installer.IsSettingsFile(name));

    [Fact]
    public void The_settings_question_says_what_goes_and_the_new_wording_is_in_every_language()
    {
        // the question uses Win.Setup.RemoveSettings : only the settings go, and it
        // says the profiles, loads and records stay
        Assert.Equal("Win.Setup.RemoveSettings", Installer.RemoveDataQuestion);
        foreach (var code in SetupLang.Codes(typeof(Installer).Assembly))
        {
            var lang = SetupLang.Load(typeof(Installer).Assembly, code, CultureInfo.InvariantCulture);
            string text = lang.F("Win.Setup.RemoveSettings", "FOLDER");
            Assert.Contains("FOLDER", text);
            Assert.NotEqual("Win.Setup.RemoveSettings", text);
        }
    }

    // ---- Setup.sh fails loudly and checks the settings path on a real install ----

    [Fact]
    public void Setup_sh_fails_loudly_and_checks_remove_data_on_a_real_install()
    {
        string setup = Read("packaging", "setup.sh");
        Assert.Contains("setopt pipe_fail", setup);
        Assert.Contains("fail() { echo \"setup: $*\" >&2; exit 1; }", setup);
        // the old last step expected a stray uninstaller to remove the settings; it now expects exit 2 and the settings kept
        Assert.Contains("[ $code = 2 ] || fail", setup);
        Assert.DoesNotContain("--remove-data kept the settings\" >&2", setup);
        // then a real install with two profiles' files: only prefs.json goes
        int real = setup.IndexOf("run uninstall --remove-data > \"$work/uninstall-data.txt\"", StringComparison.Ordinal);
        Assert.True(real > 0);
        Assert.Contains("profiles/range1/Loads/my-load.grtload", setup[..real]);
        Assert.Contains("[ ! -e \"$data/prefs.json\" ] || fail", setup[real..]);
        Assert.Contains("profiles/bench.locked profiles.json rifles.json", setup[real..]);
        Assert.Contains("setup: all checks passed", setup);
        // no build step ends in a bare exit with no word on stderr
        Assert.DoesNotContain("--nologo || exit 1", setup);
    }

    // ---- GPL-3.0-only ----

    [Fact]
    public void The_GPL_text_ships_and_both_scripts_refuse_to_finish_without_the_three_files()
    {
        string licence = Read("LICENSE.txt");
        Assert.StartsWith("                    GNU GENERAL PUBLIC LICENSE", licence);
        Assert.Contains("Version 3, 29 June 2007", licence);
        Assert.Contains("END OF TERMS AND CONDITIONS", licence);
        Assert.True(File.Exists(Path.Combine(Root(), "packaging", "GMP-NOTICE.txt")));
        Assert.True(File.Exists(Path.Combine(Root(), "packaging", "notices.py")));
        string package = Read("packaging", "package.sh"), setup = Read("packaging", "setup.sh");
        string MustHave(string script, string marker)
        {
            int at = script.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(at >= 0, marker);
            return script[at..script.IndexOf("; do", at, StringComparison.Ordinal)];
        }
        string packageNeeds = MustHave(package, "for need in "), setupNeeds = MustHave(setup, "for need in ");
        foreach (var f in Licences)
        {
            Assert.Contains("Ogive/" + f, packageNeeds);
            Assert.Contains("Ogive/" + f, setupNeeds);
        }
        Assert.Contains("cp \"$root/LICENSE.txt\" \"$stage/Ogive/LICENSE.txt\"", package);
        Assert.Contains("cp \"$here/GMP-NOTICE.txt\" \"$stage/Ogive/GMP-NOTICE.txt\"", package);
        Assert.Contains("notices.py\" \"$stage/Ogive/THIRD-PARTY-NOTICES.txt\" \"$stage/Ogive/Ogive.deps.json\"", package);
        Assert.Contains("\"$work/Ogive/Explorer/Ogive.ShellEx.deps.json\"", setup);
        // the installed folder holds them too
        Assert.Contains("LICENSE.txt THIRD-PARTY-NOTICES.txt GMP-NOTICE.txt; do", setup);
        // no written source offer yet
        foreach (var text in new[] { package, setup, Read("packaging", "notices.py"), Read("packaging", "GMP-NOTICE.txt") })
            Assert.DoesNotContain("written offer", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_notices_are_made_from_the_builds_own_packages_with_their_licences()
    {
        string config = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ? "Release" : "Debug";
        string deps = Path.Combine(Root(), "src", "Ogive", "bin", config, "net10.0", "Ogive.deps.json");
        string cache = Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } c ? c
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        if (!File.Exists(deps) || !Directory.Exists(cache)) { Assert.Skip("no built deps.json or package cache"); return; }
        string output = Path.Combine(TestHome.NewFolder("r77-notices"), "THIRD-PARTY-NOTICES.txt");
        Process? run = null;
        foreach (var exe in new[] { "python3", "python" })
            try
            {
                run = Process.Start(new ProcessStartInfo(exe)
                {
                    ArgumentList = { Path.Combine(Root(), "packaging", "notices.py"), output, deps },
                    RedirectStandardError = true, RedirectStandardOutput = true,
                });
                if (run != null) break;
            }
            catch (System.ComponentModel.Win32Exception) { }
        if (run == null) { Assert.Skip("no Python on this machine"); return; }
        string errors = run.StandardError.ReadToEnd();
        run.WaitForExit();
        Assert.True(run.ExitCode == 0, errors);
        string text = File.ReadAllText(output);
        Assert.Contains("GPL-3.0-only", text);
        foreach (var package in new[] { "Avalonia", "CommunityToolkit.Mvvm", "QRCoder", "SkiaSharp", "HarfBuzzSharp", "Avalonia.Fonts.Inter" })
            Assert.Contains(package, text);
        Assert.Contains("MIT License", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SIL OPEN FONT LICENSE", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Raffael Herrmann", text);   // QRCoder's copyright (MIT asks for it), not in its nuspec
    }

    [Fact]
    public void GMPs_notice_parts_are_word_for_word_and_name_no_tester()
    {
        string ours = Read("packaging", "GMP-NOTICE.txt").Replace("\r\n", "\n");
        Assert.Contains("version 3 only", ours);
        // GMP's database part names a tester as the database's keeper, word for word; still no
        // Credits part and no tester line
        Assert.Contains("kept up\n    to date by Charlie", ours);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(ours, "Charlie"));
        Assert.DoesNotContain("tests every build", ours);
        Assert.DoesNotContain("Credits", ours);
        Assert.Contains("Not covered by the GPL", ours);
        string notice = Path.Combine(GmpLoads.Root, "NOTICE");
        if (!File.Exists(notice)) { Assert.Skip("no GMP checkout beside Ogive"); return; }
        string theirs = File.ReadAllText(notice).Replace("\r\n", "\n");
        var parts = ours.Split("\n\n\n").Skip(1).Select(p => p.Trim('\n')).Where(p => p.Length > 0).ToList();
        Assert.True(parts.Count >= 3);
        foreach (var part in parts) Assert.Contains(part, theirs);
    }

    [Fact]
    public void About_shows_the_licence_line_in_every_language()
    {
        var view = XDocument.Parse(Read("src", "Ogive", "Features", "About", "AboutView.axaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var line = view.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "LicenceLine");
        // Through LicenceText, which names this system's program (Platform.ProgramName)
        Assert.Equal("{Binding LicenceText}", (string?)line.Attribute("Text"));
        // What the shell gives the line, not its source text
        using var shell = TestHome.Shell();
        Assert.Contains(view.Descendants(), e => (string?)e.Attribute("Text") == "{l:T Release.LicenceCaps}");
        string english;
        try
        {
            Loc.Use("en");
            english = Loc.T("Release.Licence");
            Assert.Equal(27, Loc.Languages.Count);
            foreach (var (code, _) in Loc.Languages)
            {
                Loc.Use(code);
                string text = Loc.T("Release.Licence");
                Assert.NotEqual("Release.Licence", text);
                foreach (var f in Licences) Assert.Contains(f, text);
                Assert.Contains("GPL-3.0-only", text);
                if (code != "en") Assert.NotEqual(english, text);
                Assert.Equal(Ogive.Platform.ProgramName.In(text), shell.LicenceText);   // this system's program named, in this language
            }
        }
        finally { Loc.Use("en"); }
        Assert.Contains("no warranty", english);
    }

    [Fact]
    public void The_installer_asks_with_the_licence_line()
    {
        var (installer, _, ui, root) = NewRig();
        Assert.Contains(En.T("Win.Setup.Licence"), installer.ConfirmText("13.0.0"));
        Assert.Contains("LICENSE.txt", En.T("Win.Setup.Licence"));
        Assert.Contains(En.F("Win.Setup.Source0", "13.0.0"), installer.ConfirmText("13.0.0"));   // where the source is (source zip)
        Assert.Equal(0, installer.Install(SetupExe(root), "13.0.0"));
        Assert.Contains(ui.Asked, a => a.Contains("13.0.0") && a.Contains(En.T("Win.Setup.Licence"), StringComparison.Ordinal));
    }

    // ---- One must-not list ----

    static string MustNot()
    {
        var m = Regex.Match(Read("packaging", "package.sh"), @"^bad=\$\(print -r -- ""\$list"" \| grep -i -E '([^']+)'\)", RegexOptions.Multiline);
        Assert.True(m.Success);
        return m.Groups[1].Value;
    }

    [Theory]
    [InlineData("Ogive/Bill.ogivemove")]
    [InlineData("Ogive/Ogive.exe.ogive-old")]
    [InlineData("Ogive/Ogive.dll.ogive-new")]
    [InlineData("Ogive/install-list.json")]
    [InlineData("Ogive/Ogive-selftest-report.txt")]
    [InlineData("Ogive/report.txt")]
    [InlineData("Ogive/.ogive-selftest")]
    [InlineData("Ogive/.ogive-open-1234abcd.gmpload")]
    [InlineData("Ogive/x.gmpload")]
    [InlineData("Ogive/Range.profile")]
    [InlineData("Ogive/Ogive-print-123-ab/card.pdf")]
    [InlineData("Ogive/Ogive-browser-123-ab/synth.html")]
    [InlineData("Ogive/key.bin")]
    [InlineData("Ogive/ticket")]
    [InlineData("Ogive/recent.json")]
    [InlineData("Ogive/Range.profile-key")]
    [InlineData("Ogive/Range.profile-ticket")]
    // GMP's Database folder, refused anywhere the program zips' allowed lines do not let it through
    [InlineData("Ogive/Database/image.xml")]
    [InlineData("Ogive/Database/pictures/0123456789abcdef0123456789abcdef.jpg")]
    [InlineData("bundled-database/caliber.xml")]
    [InlineData("src/Ogive/Database/")]
    public void The_must_not_list_refuses_the_fifteen_names(string entry) =>
        Assert.Matches(new Regex(MustNot(), RegexOptions.IgnoreCase), entry);

    [Theory]
    [InlineData("Ogive/LICENSE.txt")]
    [InlineData("Ogive/THIRD-PARTY-NOTICES.txt")]
    [InlineData("Ogive/GMP-NOTICE.txt")]
    [InlineData("Ogive/Ogive.exe")]
    [InlineData("Ogive/OgiveSelfTest.exe")]
    [InlineData("Ogive/Ogive.runtimeconfig.json")]
    [InlineData("Ogive/READ ME.txt")]
    [InlineData("Ogive/READ ME languages/READ ME de.txt")]
    [InlineData("Ogive/Lang/en.json")]
    [InlineData("Ogive/Explorer/Ogive.ShellEx.dll")]
    [InlineData("Ogive/Explorer/Ogive.ShellEx.comhost.dll")]
    [InlineData("Ogive/Explorer/Ogive.ShellEx.runtimeconfig.json")]
    [InlineData("Ogive/Loads/")]
    public void The_must_not_list_lets_the_programs_files_through(string entry) =>
        Assert.DoesNotMatch(new Regex(MustNot(), RegexOptions.IgnoreCase), entry);

    [Fact]
    public void Setup_sh_reads_package_shs_list_and_has_none_of_its_own()
    {
        string setup = Read("packaging", "setup.sh");
        string line = setup.Split('\n').Single(l => l.StartsWith("must_not=", StringComparison.Ordinal));
        // The sed line names package.sh's grep to find it; no other line holds a list of its own.
        Assert.DoesNotContain(setup.Split('\n'), l => l != line && l.Contains("grep -i -E '", StringComparison.Ordinal));
        Assert.Contains("\"$here/package.sh\"", line);
        Assert.Contains("grep -i -E \"$must_not\"", setup);
        if (!File.Exists("/bin/zsh")) return;
        var start = new ProcessStartInfo("/bin/zsh") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add($"here='{Path.Combine(Root(), "packaging")}'\n{line}\nprint -r -- \"$must_not\"");
        using var run = Process.Start(start)!;
        string said = run.StandardOutput.ReadToEnd();
        run.WaitForExit();
        Assert.Equal(MustNot(), said.TrimEnd('\n'));
    }

    // ---- One version ----

    [Fact]
    public void Ogive_the_installer_the_Explorer_handlers_the_crash_report_and_the_self_test_agree_on_the_version()
    {
        string version = XDocument.Parse(Read("src", "Ogive", "Ogive.csproj")).Descendants("Version").Single().Value;
        Assert.Matches(@"^\d+\.\d+\.\d+$", version);
        Assert.Equal(version, typeof(Installer).Assembly.GetName().Version!.ToString(3));
        Assert.Equal(version, typeof(ShellPreview).Assembly.GetName().Version!.ToString(3));
        Assert.Equal(version, ShellViewModel.Version);   // About's version line
        Assert.Equal(version, CrashLog.Version());
        Assert.Equal(version, Ogive.SelfTest.SelfTest.Version());
        foreach (var project in new[] { "Ogive.Setup/Ogive.Setup.csproj", "Ogive.ShellEx/Ogive.ShellEx.csproj" })
        {
            string text = Read("src", project);
            Assert.DoesNotContain("<Version>", text);
            Assert.Contains("XmlInputPath=\"$(MSBuildThisFileDirectory)../Ogive/Ogive.csproj\"", text);
        }
        // the zip's name and the READ ME's title read the same <Version> line
        Assert.Contains("version=$(sed -n 's/.*<Version>\\(.*\\)<\\/Version>.*/\\1/p' \"$root/src/Ogive/Ogive.csproj\")", Read("packaging", "package.sh"));
    }

    // ---- The language block and the READ ME ----

    [Fact]
    public void The_release_block_is_in_every_language_in_one_order_and_translated()
    {
        var files = Directory.GetFiles(Path.Combine(Root(), "src", "Ogive", "Lang"), "*.json").OrderBy(f => f, StringComparer.Ordinal).ToList();
        Assert.Equal(27, files.Count);
        var english = Block(Path.Combine(Root(), "src", "Ogive", "Lang", "en.json"));
        Assert.Equal(Keys, english.Select(p => p.Key));
        foreach (var file in files)
        {
            var block = Block(file);
            Assert.Equal(Keys, block.Select(p => p.Key));
            // one key per line: the block's lines, from its first key, are its keys in order
            var lines = File.ReadAllLines(file).SkipWhile(l => !l.TrimStart().StartsWith("\"Release.LicenceCaps\"", StringComparison.Ordinal)).Take(Keys.Length).ToList();
            Assert.Equal(Keys.Select(k => "\"" + k + "\": \""), lines.Select(l => l.TrimStart()[..(l.TrimStart().IndexOf("\": \"", StringComparison.Ordinal) + 4)]));
            string code = Path.GetFileNameWithoutExtension(file);
            for (int i = 0; i < Keys.Length; i++)
            {
                string text = block[i].Value;
                Assert.False(string.IsNullOrWhiteSpace(text), code + " " + Keys[i]);
                if (Keys[i].StartsWith("Readme.", StringComparison.Ordinal)) Assert.DoesNotContain("{", text);
                Assert.Equal(Keys[i] == "Win.Setup.RemoveSettings", text.Contains("{0}"));
                Assert.DoesNotMatch(@"\b(GRT|CUP)\b", text);
                if (code != "en" && Keys[i] != "Release.LicenceCaps") Assert.NotEqual(english[i].Value, text);
            }
            Assert.Contains("Ogive.portable", block[5].Value);
            Assert.Contains("OgiveData", block[5].Value);
            Assert.Contains("OgiveSetup.exe", block[4].Value);
        }
        foreach (var (_, text) in english)
            Assert.DoesNotMatch(@"\b(safe|safely|best|recommended|optimal)\b", text.ToLowerInvariant());
        Assert.DoesNotContain("Nothing to install", english[4].Value);
    }

    /// <summary>The release block: its keys, found by its first key, Release.LicenceCaps (later lanes' blocks follow it).</summary>
    static List<KeyValuePair<string, string>> Block(string file)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var all = doc.RootElement.EnumerateObject().Select(p => new KeyValuePair<string, string>(p.Name, p.Value.GetString()!)).ToList();
        int first = all.FindIndex(p => p.Key == Keys[0]);
        Assert.True(first >= 0, file);
        return all.Skip(first).Take(Keys.Length).ToList();
    }

    [Fact]
    public void The_READ_ME_says_how_to_install_what_it_runs_on_the_warning_the_portable_copy_and_the_licence()
    {
        string readme = Read("packaging", "readme.py");
        foreach (var key in new[] { "Readme.StartInstalled", "Readme.Platforms", "Readme.Unsigned", "Readme.Portable", "Release.Licence" })
            Assert.Contains($"t(\"{key}\")", readme);
        Assert.DoesNotContain("t(\"Readme.Start\")", readme);
        string outDir = TestHome.NewFolder("r77-readme");
        Process? run = null;
        foreach (var exe in new[] { "python3", "python" })
            try
            {
                run = Process.Start(new ProcessStartInfo(exe)
                {
                    ArgumentList = { Path.Combine(Root(), "packaging", "readme.py"), Path.Combine(Root(), "src", "Ogive", "Lang"), "13.0.0", outDir },
                    RedirectStandardError = true, RedirectStandardOutput = true,
                });
                if (run != null) break;
            }
            catch (System.ComponentModel.Win32Exception) { }
        if (run == null) { Assert.Skip("no Python on this machine"); return; }
        run.WaitForExit();
        Assert.Equal(0, run.ExitCode);
        static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));
        foreach (var file in Directory.GetFiles(Path.Combine(Root(), "src", "Ogive", "Lang"), "*.json"))
        {
            string code = Path.GetFileNameWithoutExtension(file);
            var texts = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            string body = Squash(File.ReadAllText(Path.Combine(outDir, "READ ME languages", $"READ ME {code}.txt")));
            foreach (var key in new[] { "Readme.StartInstalled", "Readme.Platforms", "Readme.Unsigned", "Readme.Portable", "Release.Licence" })
                Assert.Contains(Squash(texts[key]), body);
            Assert.DoesNotContain(Squash(texts["Readme.Start"]), body);
        }
    }

    // ---- The crash report is capped ----

    [Fact]
    public void A_report_over_the_limit_is_cut_at_a_whole_line_and_says_so()
    {
        Assert.Equal("short\n", CrashLog.Cap("short\n"));
        string big = string.Concat(Enumerable.Range(0, 5000).Select(i => $"   at Frame{i} ä → 中{Environment.NewLine}"));
        string cut = CrashLog.Cap(big);
        int bytes = Encoding.UTF8.GetByteCount(cut);
        Assert.InRange(bytes, CrashLog.MaxBytes - 200, CrashLog.MaxBytes);
        Assert.EndsWith(CrashLog.CutLine + Environment.NewLine, cut);
        string head = cut[..cut.LastIndexOf(CrashLog.CutLine, StringComparison.Ordinal)].TrimEnd();
        Assert.EndsWith("中", head);   // a whole line, not half a character
        Assert.StartsWith(head, big);
    }

    /// <summary>Set for the crashing child only: the folder its crash report goes to (see <c>StartupHook</c> below).</summary>
    internal const string ChildVariable = "OGIVE_R77_CRASH_CHILD";

    [Fact]
    public async Task A_real_crash_with_a_deep_stack_writes_one_report_under_64_kB_with_no_names_in_it()
    {
        string folder = TestHome.NewFolder("r77-crash"), temp = TestHome.NewFolder("r77-crash-temp");
        string host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } h ? h : "dotnet";
        var start = new ProcessStartInfo(host)
        {
            // xUnit's runner catches an unhandled exception itself, so the crash happens in a startup hook, before
            // its Main: the child is a plain .NET process with only CrashLog's handler, as Ogive is.
            ArgumentList = { typeof(Round77ReleaseTests).Assembly.Location, "-method", "Ogive.Tests.None.None" },
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
        };
        start.Environment["DOTNET_STARTUP_HOOKS"] = typeof(Round77ReleaseTests).Assembly.Location;
        start.Environment[ChildVariable] = folder;
        start.Environment["TMPDIR"] = temp;
        start.Environment["TEMP"] = temp;
        start.Environment["TMP"] = temp;
        using var run = Process.Start(start)!;
        run.StandardInput.Close();
        var output = run.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var errors = run.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(TimeSpan.FromMinutes(2));
        try { await run.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException) { run.Kill(true); Assert.Fail("the crashing process did not end"); }
        string said = await output + await errors;
        Assert.True(run.ExitCode != 0, "the child did not crash: " + said[..Math.Min(said.Length, 2000)]);
        var reports = Directory.GetFiles(folder, CrashLog.Prefix + "*.txt");
        Assert.True(reports.Length == 1, said[..Math.Min(said.Length, 2000)]);
        Assert.InRange(new FileInfo(reports[0]).Length, 1, CrashLog.MaxBytes);
        string report = File.ReadAllText(reports[0]);
        Assert.EndsWith(CrashLog.CutLine + Environment.NewLine, report);
        Assert.Contains(nameof(StartupHook.Deep), report);
        Assert.Contains(CrashLog.LeftOut, report);
        Assert.DoesNotContain("r77-message-marker", report);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length >= 3) Assert.DoesNotContain(home, report, StringComparison.OrdinalIgnoreCase);
        foreach (var name in new[] { Environment.UserName, Environment.MachineName })
            if (name.Length >= 3) Assert.DoesNotContain(name, report, StringComparison.OrdinalIgnoreCase);
    }

    // ---- The self-test report's header ----

    [Fact]
    public void The_self_test_reports_header_names_no_machine_user_or_home_folder()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var lines = Ogive.SelfTest.SelfTest.HeaderLines(new DateTime(2026, 12, 9, 10, 11, 12), 300,
            Path.Combine(home, "Desktop", "Ogive") + Path.DirectorySeparatorChar, Path.Combine(home, "Desktop", "report.txt")).ToList();
        Assert.Equal(3, lines.Count);
        Assert.StartsWith("Started 2026-12-09 10:11:12 on ", lines[0]);
        Assert.EndsWith("; timeout 300 s", lines[0]);
        Assert.StartsWith("Ogive folder: ", lines[1]);
        Assert.StartsWith("Report: ", lines[2]);
        string text = string.Join("\n", lines);
        if (Environment.MachineName.Length >= 3)
        {
            Assert.Contains("<machine>", lines[0]);
            Assert.DoesNotContain(Environment.MachineName, text, StringComparison.OrdinalIgnoreCase);
        }
        if (home.Length >= 3) Assert.DoesNotContain(home, text, StringComparison.OrdinalIgnoreCase);
        if (Environment.UserName.Length >= 3) Assert.DoesNotContain(Environment.UserName, text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("HeaderLines(DateTime.Now, timeout, AppContext.BaseDirectory, reportPath)", Read("src", "Ogive", "SelfTest", "SelfTest.cs"));
    }
}
}

/// <summary>The crashing child of <c>A_real_crash_with_a_deep_stack_…</c>. .NET runs this before Main
/// only when DOTNET_STARTUP_HOOKS names this assembly, and it does nothing unless that test set its variable.</summary>
internal static class StartupHook
{
    public static void Initialize()
    {
        if (Environment.GetEnvironmentVariable(Ogive.Tests.Round77ReleaseTests.ChildVariable) is not { Length: > 0 } folder) return;
        CrashLog.Install(folder);
        string message = "r77-message-marker " + Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var thread = new Thread(() => Deep(3000, message), 16 * 1024 * 1024);
        thread.Start();
        thread.Join();
    }

    internal static int Deep(int n, string message) => n == 0 ? throw new InvalidOperationException(message) : Deep(n - 1, message) + 1;
}
