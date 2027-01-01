using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Ogive.Core;
using Ogive.Platform;
using Ogive.SelfTest;
using Xunit;

namespace Ogive.Tests;

/// <summary>The Mac and Linux builds. Each system's settings folder, the files a Mac's Finder hands a running
/// Ogive, the self-test's check of the Unix programs and the OgiveSelfTest scripts, and what package.sh, readme.py,
/// Info.plist and install.sh put in each zip.</summary>
public sealed class Round81PlatformTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "packaging", "package.sh"))) return d.FullName;
        throw new DirectoryNotFoundException("packaging/package.sh");
    }

    static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Root(), .. parts]));

    // ── the settings folder per system ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Each_system_keeps_the_settings_in_its_own_folder()
    {
        Assert.Equal(Path.Combine("/home/u", "Library", "Application Support", "Ogive"), AppPaths.SystemFolder("mac", "/home/u", "/ignored", "/x"));
        Assert.Equal(Path.Combine("C:\\Roaming", "Ogive"), AppPaths.SystemFolder("windows", "C:\\Home", "C:\\Roaming", "/x"));
        Assert.Equal(Path.Combine("/cfg", "Ogive"), AppPaths.SystemFolder("linux", "/home/u", "", "/cfg"));
        // XDG: unset, empty or not absolute means ~/.config
        foreach (var xdg in new string?[] { null, "", "relative/cfg" })
            Assert.Equal(Path.Combine("/home/u", ".config", "Ogive"), AppPaths.SystemFolder("linux", "/home/u", "", xdg));
    }

    [Fact]
    public void The_program_is_named_as_each_system_shows_it()
    {
        Assert.Equal("Ogive.exe", ProgramName.For("windows"));
        Assert.Equal("Ogive.app", ProgramName.For("mac"));
        Assert.Equal("Ogive", ProgramName.For("linux"));
        Assert.Equal("The terms are in LICENSE.txt beside Ogive.app.", ProgramName.In("The terms are in LICENSE.txt beside Ogive.exe.", "mac"));
        Assert.Equal(OperatingSystem.IsMacOS() ? "Ogive.app" : OperatingSystem.IsWindows() ? "Ogive.exe" : "Ogive", ProgramName.Here);
    }

    // ── what Finder hands over ──────────────────────────────────────────────────────────────────────────────────

    static T Make<T>(params object[] args)
    {
        var ctor = typeof(T).GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(c => c.GetParameters().Length == args.Length
                && c.GetParameters().Zip(args).All(p => p.First.ParameterType.IsInstanceOfType(p.Second)));
        return (T)ctor.Invoke(args);
    }

    /// <summary>A file Finder hands over, as Avalonia gives it (only its Path is read).</summary>
    public class Item : DispatchProxy
    {
        public Uri? Where;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "get_Path" => Where,
            "get_Name" => Where?.Segments[^1] ?? "",
            "get_CanBookmark" => false,
            "Dispose" => null,
            _ => throw new NotSupportedException(method?.Name),
        };

        public static IStorageItem At(string uri)
        {
            var item = Create<IStorageItem, Item>();
            ((Item)(object)item).Where = new Uri(uri);
            return item;
        }
    }

    static string Local(string unix) => new Uri("file://" + unix).LocalPath;

    [Fact]
    public void Finders_files_are_the_paths_to_open_and_anything_else_is_nothing()
    {
        var files = Make<FileActivatedEventArgs>((IReadOnlyList<IStorageItem>)[Item.At("file:///a/One.grtload"), Item.At("file:///b/Two%20b.gmpload"), Item.At("file:///a/One.grtload")]);
        Assert.Equal([Local("/a/One.grtload"), Local("/b/Two b.gmpload")], MacApp.Paths(files));
        // a file: URL (a document opened by its address) is a file too; a web address, a reopen from the Dock are not
        Assert.Equal([Local("/c/Three.grtload")], MacApp.Paths(Make<ProtocolActivatedEventArgs>(new Uri("file:///c/Three.grtload"))));
        Assert.Empty(MacApp.Paths(Make<ProtocolActivatedEventArgs>(new Uri("https://example.invalid/x.grtload"))));
        Assert.Empty(MacApp.Paths(Make<ActivatedEventArgs>(ActivationKind.Reopen)));
        Assert.Empty(MacApp.Paths(Make<ActivatedEventArgs>(ActivationKind.Background)));
    }

    [Fact]
    public void Only_whole_paths_are_handed_on_each_once_and_no_more_than_a_later_start_hands_over()
    {
        Assert.Equal(["/a/x.grtload", "/b/y.gmpload"], MacApp.Paths(["/a/x.grtload", null, "", "relative/z.grtload", "/a/x.grtload", "/b/y.gmpload"]));
        var many = Enumerable.Range(0, SingleInstance.MaxPaths + 9).Select(i => $"/l/{i}.grtload").ToList();
        Assert.Equal(many.Take(SingleInstance.MaxPaths), MacApp.Paths(many));
    }

    // ── the self-test's look at the two Unix programs ───────────────────────────────────────────────────────────

    static (int Passed, int Failed, int Skipped, string Text) Check(string baseDir)
    {
        string folder = TestHome.NewFolder("r81-check");
        using var console = new StringWriter();
        var report = Report.Create(Path.Combine(folder, "report.txt"), console);
        var c = new Context(report, Path.Combine(folder, "pictures"), false, "en");
        try { SystemChecks.UnixExecutables(c, baseDir); }
        finally { c.Dispose(); }
        report.Finish(TimeSpan.Zero, null);
        return (report.Passed, report.Failed, report.Skipped, File.ReadAllText(Path.Combine(folder, "report.txt")));
    }

    static (int, int, int) Counts(string baseDir) { var r = Check(baseDir); return (r.Passed, r.Failed, r.Skipped); }

    static void Put(string path, string text, bool run)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, run ? (UnixFileMode)0b111_101_101 : (UnixFileMode)0b110_100_100);
    }

    [Fact]
    public void The_self_test_checks_the_Linux_and_Mac_programs_can_run_and_the_script_is_the_packaged_one()
    {
        if (OperatingSystem.IsWindows()) { Assert.Skip("Unix file modes"); return; }
        // Linux: both in the folder
        string linux = TestHome.NewFolder("r81-linux");
        Put(Path.Combine(linux, "Ogive"), "program", true);
        Assert.Equal((0, 0, 1), Counts(linux));   // no script yet: a build that is not the zip
        Put(Path.Combine(linux, "OgiveSelfTest"), Read("packaging", "linux", "OgiveSelfTest"), true);
        Assert.Equal((1, 0, 0), Counts(linux));
        File.SetUnixFileMode(Path.Combine(linux, "Ogive"), (UnixFileMode)0b110_100_100);   // an unzip that lost the bit
        var lost = Check(linux);
        Assert.Equal(1, lost.Failed);
        Assert.Contains("Ogive cannot be run", lost.Text);
        // the Mac: Ogive inside Ogive.app, the script beside the app
        string mac = TestHome.NewFolder("r81-mac"), inside = Path.Combine(mac, "Ogive.app", "Contents", "MacOS");
        Put(Path.Combine(inside, "Ogive"), "program", true);
        Put(Path.Combine(mac, "OgiveSelfTest"), Read("packaging", "mac", "OgiveSelfTest"), true);
        Assert.Equal((1, 0, 0), Counts(inside));
        Put(Path.Combine(mac, "OgiveSelfTest"), "#!/bin/sh\necho hello\n", true);   // not the packaged script
        Assert.Equal(1, Check(inside).Failed);
    }

    [Fact]
    public void Each_OgiveSelfTest_script_runs_its_Ogive_with_selftest_and_the_report_from_any_folder()
    {
        if (OperatingSystem.IsWindows() || !File.Exists("/bin/sh")) { Assert.Skip("a Unix shell"); return; }
        foreach (var (system, program) in new[] { ("linux", "Ogive"), ("mac", "Ogive.app/Contents/MacOS/Ogive") })
        {
            string folder = TestHome.NewFolder("r81-script-" + system);
            Put(Path.Combine(folder, "OgiveSelfTest"), Read("packaging", system, "OgiveSelfTest"), true);
            Put(Path.Combine(folder, program), "#!/bin/sh\nprintf '%s|' \"$0\" \"$@\"\n", true);
            Assert.True(SystemChecks.ScriptCallsSelfTest(Path.Combine(folder, "OgiveSelfTest")));
            var start = new ProcessStartInfo(Path.Combine(folder, "OgiveSelfTest")) { RedirectStandardOutput = true, WorkingDirectory = Path.GetTempPath() };
            start.ArgumentList.Add("my report.txt");
            using var run = Process.Start(start)!;
            string said = run.StandardOutput.ReadToEnd();
            run.WaitForExit();
            Assert.Equal(0, run.ExitCode);
            Assert.EndsWith(program + "|--selftest|my report.txt|", said);
        }
    }

    static (int Code, string Said) Sh(string script, string folder)
    {
        var start = new ProcessStartInfo("/bin/sh") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = folder };
        start.ArgumentList.Add(script);
        using var run = Process.Start(start)!;
        string said = run.StandardOutput.ReadToEnd() + run.StandardError.ReadToEnd();
        run.WaitForExit();
        return (run.ExitCode, said);
    }

    static string Xattr(params string[] args)
    {
        var start = new ProcessStartInfo("/usr/bin/xattr") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var run = Process.Start(start)!;
        string said = run.StandardOutput.ReadToEnd();
        run.StandardError.ReadToEnd();
        run.WaitForExit();
        return said;
    }

    [Fact]
    public void The_Mac_unblock_script_clears_the_download_block_from_its_own_Ogive_folder_only()
    {
        string script = Read("packaging", "mac", "Unblock Ogive.command");
        Assert.StartsWith("#!/bin/sh\n", script);
        Assert.DoesNotContain("sudo", script);
        Assert.DoesNotContain("com.apple.provenance", script);
        Assert.Contains("xattr -dr com.apple.quarantine \"$dir\"", script);
        Assert.Contains("Done: Ogive is unblocked.", script);
        if (!OperatingSystem.IsWindows())
            Assert.Equal((UnixFileMode)0b111_101_101, File.GetUnixFileMode(Path.Combine(Root(), "packaging", "mac", "Unblock Ogive.command")) & (UnixFileMode)0b111_111_111);
        if (!OperatingSystem.IsMacOS() || !File.Exists("/usr/bin/xattr")) { Assert.Skip("macOS's xattr"); return; }
        // an unzipped Ogive folder, in a folder with a space in its name, marked as a download the way Safari marks it
        string folder = Path.Combine(TestHome.NewFolder("r81-unblock"), "my downloads", "Ogive");
        Put(Path.Combine(folder, "Ogive.app", "Contents", "MacOS", "Ogive"), "program", true);
        Put(Path.Combine(folder, "Unblock Ogive.command"), script, true);
        Xattr("-rw", "com.apple.quarantine", "0083;6770a000;Safari;", folder);
        Assert.Contains("com.apple.quarantine", Xattr("-lr", folder));
        var (code, said) = Sh(Path.Combine(folder, "Unblock Ogive.command"), Path.GetTempPath());
        Assert.Equal(0, code);
        Assert.Contains("Done: Ogive is unblocked.", said);
        Assert.DoesNotContain("com.apple.quarantine", Xattr("-lr", folder));
        // away from Ogive.app it refuses and leaves everything as it was
        string alone = TestHome.NewFolder("r81-unblock-alone");
        Put(Path.Combine(alone, "Unblock Ogive.command"), script, true);
        Xattr("-rw", "com.apple.quarantine", "0083;6770a000;Safari;", alone);
        (code, said) = Sh(Path.Combine(alone, "Unblock Ogive.command"), alone);
        Assert.Equal(1, code);
        Assert.Contains("next to Ogive.app", said);
        Assert.Contains("com.apple.quarantine", Xattr("-lr", alone));
    }

    // ── package.sh per system ───────────────────────────────────────────────────────────────────────────────────

    static string MustNot()
    {
        var m = Regex.Match(Read("packaging", "package.sh"), @"^bad=\$\(print -r -- ""\$list"" \| grep -i -E '([^']+)'\)", RegexOptions.Multiline);
        Assert.True(m.Success);
        return m.Groups[1].Value;
    }

    static Regex Allowed(string system)
    {
        var m = Regex.Match(Read("packaging", "package.sh"), @"^\s*" + Regex.Escape(system) + @"\) allowed='([^']+)' ;;", RegexOptions.Multiline);
        Assert.True(m.Success, system);
        return new Regex(m.Groups[1].Value);
    }

    [Theory]
    [InlineData("osx-*", "Ogive/Ogive.app/Contents/MacOS/libSkiaSharp.dylib", true)]
    [InlineData("osx-*", "Ogive/Ogive.app/Contents/MacOS/libAvaloniaNative.dylib", true)]
    [InlineData("osx-*", "Ogive/Ogive.app/Contents/Resources/Ogive.icns", true)]
    [InlineData("osx-*", "Ogive/libSkiaSharp.dylib", false)]
    [InlineData("osx-*", "Ogive/Ogive.app/Contents/MacOS/sub/x.dylib", false)]
    [InlineData("osx-*", "Ogive/Ogive.app/Contents/Resources/other.icns", false)]
    [InlineData("osx-*", "Ogive/Loads/x.dylib", false)]
    [InlineData("osx-*", "__MACOSX/", true)]
    [InlineData("osx-*", "__MACOSX/Ogive/Ogive.app/Contents/MacOS/", true)]
    [InlineData("osx-*", "__MACOSX/Ogive/Ogive.app/Contents/MacOS/._Ogive.dll", true)]
    [InlineData("osx-*", "__MACOSX/Ogive/Ogive.app/Contents/MacOS/._Ogive.deps.json", true)]
    [InlineData("osx-*", "__MACOSX/Ogive/Ogive.app/Contents/MacOS/._Ogive.pdb", false)]
    [InlineData("osx-*", "__MACOSX/Ogive/Loads/._x.dll", false)]
    [InlineData("osx-*", "__MACOSX/Ogive/._READ ME.txt", false)]
    [InlineData("linux-*", "__MACOSX/", false)]
    [InlineData("linux-*", "Ogive/libSkiaSharp.so", true)]
    [InlineData("linux-*", "Ogive/Loads/x.so", false)]
    [InlineData("linux-*", "Ogive/Ogive.app/Contents/MacOS/libSkiaSharp.dylib", false)]
    [InlineData("*", "Ogive/libSkiaSharp.so", false)]
    // GMP's Database folder (four tables, pictures/*.jpg), beside the program and only there
    [InlineData("*", "Ogive/Database/", true)]
    [InlineData("*", "Ogive/Database/caliber.xml", true)]
    [InlineData("*", "Ogive/Database/image.xml", true)]
    [InlineData("*", "Ogive/Database/pictures/", true)]
    [InlineData("*", "Ogive/Database/pictures/0123456789abcdef0123456789abcdef.jpg", true)]
    [InlineData("*", "Ogive/Database/gun.xml", false)]
    [InlineData("*", "Ogive/Database/GordonsReloadingTool.db", false)]
    [InlineData("*", "Ogive/Database/pictures/x.png", false)]
    [InlineData("*", "Ogive/Database/pictures/sub/x.jpg", false)]
    [InlineData("*", "Ogive/Loads/Database/caliber.xml", false)]
    [InlineData("*", "Ogive/UserData/Database/caliber.xml", false)]
    [InlineData("linux-*", "Ogive/Database/propellant.xml", true)]
    [InlineData("linux-*", "Ogive/Database/pictures/0123456789abcdef0123456789abcdef.jpg", true)]
    [InlineData("linux-*", "Ogive/Database/x.so", false)]
    [InlineData("osx-*", "Ogive/Ogive.app/Contents/MacOS/Database/", true)]
    [InlineData("osx-*", "Ogive/Ogive.app/Contents/MacOS/Database/projectile.xml", true)]
    [InlineData("osx-*", "Ogive/Ogive.app/Contents/MacOS/Database/pictures/0123456789abcdef0123456789abcdef.jpg", true)]
    [InlineData("osx-*", "__MACOSX/Ogive/Ogive.app/Contents/MacOS/Database/", true)]
    [InlineData("osx-*", "__MACOSX/Ogive/Ogive.app/Contents/MacOS/Database/._propellant.xml", true)]
    [InlineData("osx-*", "__MACOSX/Ogive/Ogive.app/Contents/MacOS/Database/pictures/._0123456789abcdef0123456789abcdef.jpg", true)]
    [InlineData("osx-*", "Ogive/Database/caliber.xml", false)]
    [InlineData("osx-*", "Ogive/Ogive.app/Contents/MacOS/Database/gun.xml", false)]
    [InlineData("osx-*", "__MACOSX/Ogive/Ogive.app/Contents/MacOS/Database/._gun.xml", false)]
    public void Each_system_lets_through_only_the_native_files_it_runs_on_where_it_keeps_them(string system, string entry, bool through)
    {
        bool allowed = Allowed(system).IsMatch(entry);
        Assert.Equal(through, allowed);
        // what is not let through, the unchanged must-not list still refuses
        if (!allowed) Assert.Matches(new Regex(MustNot(), RegexOptions.IgnoreCase), entry);
    }

    [Fact]
    public void Package_sh_builds_the_four_systems_and_checks_each_ones_files()
    {
        string package = Read("packaging", "package.sh");
        Assert.Contains("case \"$rid\" in win-x64|osx-arm64|osx-x64|linux-x64) ;; *)", package);
        Assert.Contains("rid=\"${1:-win-x64}\"", package);   // no argument: the Windows build, as before
        foreach (var need in new[] { "Ogive/Ogive.app/Contents/Info.plist", "Ogive/Ogive.app/Contents/MacOS/Ogive", "Ogive/Ogive.app/Contents/Resources/Ogive.icns",
                     "Ogive/Ogive.app/Contents/_CodeSignature/CodeResources", "Ogive/OgiveSelfTest", "Ogive/install.sh", "Ogive/Ogive.png", "Ogive/OgiveSelfTest.exe",
                     "Ogive/Unblock Ogive.command" })
            Assert.Contains(need, package);
        // the unblock script goes beside Ogive.app, runnable, and the zip check refuses a zip where it lost the bit
        Assert.Contains("cp \"$here/mac/Unblock Ogive.command\" \"$stage/Ogive/Unblock Ogive.command\" && chmod 755 \"$stage/Ogive/Unblock Ogive.command\"", package);
        Assert.Contains("grep -q '^-rwx'", package);
        Assert.Contains("codesign --force --deep --sign - \"$stage/Ogive/Ogive.app\"", package);
        Assert.Contains("codesign --verify --deep --strict \"$stage/Ogive/Ogive.app\"", package);
        // the signatures of the .dll and .json files in Contents/MacOS are extended attributes: the zip keeps them as Finder does
        Assert.Contains("codesign --verify --deep --strict \"$check/Ogive/Ogive.app\"", package);   // as Finder unzips it
        Assert.Contains("ditto -c -k --sequesterRsrc --noqtn --keepParent \"$stage/Ogive\"", package);
        // the runtime's crash-dump and debugger pieces go on every system
        foreach (var name in new[] { "createdump", "libmscordbi.dylib", "libmscordaccore.dylib", "libmscordbi.so", "libmscordaccore.so" })
            Assert.Contains($"-name '{name}'", package);
        // package-all.sh: the three others without the source zip, then Windows with it, once
        string all = Read("packaging", "package-all.sh");
        Assert.Contains("for rid in osx-arm64 osx-x64 linux-x64; do", all);
        Assert.Contains("OGIVE_SOURCE=0 \"$here/package.sh\" \"$rid\" \"$out\"", all);
        Assert.Single(Regex.Matches(all, @"""\$here/package.sh"" win-x64"));
        Assert.Contains("if [ \"${OGIVE_SOURCE:-1}\" = 0 ]; then", package);
        Assert.True(package.IndexOf("if [ \"${OGIVE_SOURCE:-1}\" = 0 ]", StringComparison.Ordinal) > package.IndexOf("[ -z \"$bad\" ]", StringComparison.Ordinal),
            "the must-not check runs before a build without the source zip ends");
    }

    [Fact]
    public void The_Mac_bundle_says_its_version_id_icon_system_and_the_two_load_types()
    {
        var plist = XDocument.Parse(Read("packaging", "mac", "Info.plist"));
        var dict = plist.Root!.Element("dict")!.Elements().ToList();
        string? Value(string key) => dict.SkipWhile(e => e.Value != key || e.Name != "key").Skip(1).FirstOrDefault()?.Value;
        Assert.Equal("com.xquizitarms.ogive", Value("CFBundleIdentifier"));
        Assert.Equal("Ogive", Value("CFBundleExecutable"));
        Assert.Equal("Ogive.icns", Value("CFBundleIconFile"));
        Assert.Equal("@VERSION@", Value("CFBundleShortVersionString"));
        Assert.Equal("@VERSION@", Value("CFBundleVersion"));
        Assert.Equal("12.0", Value("LSMinimumSystemVersion"));   // .NET 10's oldest macOS
        Assert.True(File.Exists(Path.Combine(Root(), "packaging", "Ogive.icns")));
        // the load types Windows registers (Open with, never taking the default: LSHandlerRank Alternate)
        string text = Read("packaging", "mac", "Info.plist");
        var exts = Regex.Matches(text, @"<key>CFBundleTypeExtensions</key><array>(.*?)</array>").Single().Groups[1].Value;
        Assert.Equal(Ogive.Setup.Registration.Extensions.Select(e => e.TrimStart('.')), Regex.Matches(exts, "<string>([^<]+)</string>").Select(m => m.Groups[1].Value));
        Assert.Contains("<key>LSHandlerRank</key><string>Alternate</string>", text);
        Assert.Contains("<key>CFBundleTypeName</key><string>Gordon's Reloading Tool load</string>", text);
    }

    [Fact]
    public void Install_sh_adds_the_menu_entry_icon_and_load_type_for_this_user_only()
    {
        string install = Read("packaging", "linux", "install.sh");
        Assert.StartsWith("#!/bin/sh", install);
        Assert.DoesNotContain("sudo", install);
        Assert.Contains("MimeType=application/x-grtload;", install);
        Assert.Contains("<glob pattern=\"*.grtload\"/>", install);
        Assert.Contains("<glob pattern=\"*.gmpload\"/>", install);
        Assert.Contains("--uninstall", install);
        Assert.Contains("\"$here/Ogive\" --selftest", install);
        if (!File.Exists("/bin/sh")) return;
        var start = new ProcessStartInfo("/bin/sh") { RedirectStandardError = true };
        start.ArgumentList.Add("-n");
        start.ArgumentList.Add(Path.Combine(Root(), "packaging", "linux", "install.sh"));
        using var run = Process.Start(start)!;
        string said = run.StandardError.ReadToEnd();
        run.WaitForExit();
        Assert.True(run.ExitCode == 0, said);
    }

    // ── the READ ME per system ──────────────────────────────────────────────────────────────────────────────────

    static string? Python()
    {
        foreach (var exe in new[] { "python3", "python" })
            try
            {
                using var p = Process.Start(new ProcessStartInfo(exe, "--version") { RedirectStandardOutput = true, RedirectStandardError = true });
                if (p == null) continue;
                p.WaitForExit();
                if (p.ExitCode == 0) return exe;
            }
            catch (System.ComponentModel.Win32Exception) { }
        return null;
    }

    static string Readme(string python, string platform)
    {
        string outDir = TestHome.NewFolder("r81-readme-" + platform);
        var start = new ProcessStartInfo(python) { RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in new[] { Path.Combine(Root(), "packaging", "readme.py"), Path.Combine(Root(), "src", "Ogive", "Lang"), "13.0.0", outDir })
            start.ArgumentList.Add(a);
        if (platform != "") start.ArgumentList.Add(platform);
        using var run = Process.Start(start)!;
        string err = run.StandardError.ReadToEnd();
        run.WaitForExit();
        Assert.True(run.ExitCode == 0, err);
        return outDir;
    }

    [Fact]
    public void Each_systems_READ_ME_says_how_to_start_there_and_names_that_systems_program_and_paths()
    {
        if (Python() is not { } python) { Assert.Skip("no Python on this machine"); return; }
        static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));
        string win = Readme(python, "win"), plain = Readme(python, "");
        foreach (var file in Directory.GetFiles(Path.Combine(plain, "READ ME languages")))
            Assert.Equal(File.ReadAllText(file), File.ReadAllText(Path.Combine(win, "READ ME languages", Path.GetFileName(file))));   // win is the default
        foreach (var (platform, own, program) in new[] { ("mac", "Readme.Mac.", "Ogive.app"), ("linux", "Readme.Linux.", "./Ogive") })
        {
            string dir = Readme(python, platform);
            foreach (var langFile in Directory.GetFiles(Path.Combine(Root(), "src", "Ogive", "Lang"), "*.json"))
            {
                string code = Path.GetFileNameWithoutExtension(langFile);
                var texts = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(langFile))!;
                string body = File.ReadAllText(Path.Combine(dir, "READ ME languages", $"READ ME {code}.txt"));
                string squashed = Squash(body);
                // Readme.Mac.Quarantine is the notarized build's alone (Round82SigningTests)
                foreach (var key in texts.Keys.Where(k => k.StartsWith(own, StringComparison.Ordinal) && k != "Readme.Mac.Quarantine"))
                    Assert.Contains(Squash(texts[key]), squashed);
                Assert.Contains(program, body);
                foreach (var windows in new[] { "Ogive.exe", "OgiveSetup.exe", "OgiveSelfTest.exe", "%APPDATA%", "GRTMultiPlatform.exe", "UserData\\Database", "Windows 10" })
                    Assert.DoesNotContain(windows, body);
                Assert.Contains("./OgiveSelfTest report.txt", body);
                Assert.Contains(Squash(texts["About.ASimulationIsNotLoad"]), squashed);
                Assert.Equal(platform == "mac", squashed.Contains(Squash(texts["Readme.Mac.Unsigned"]), StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    public void The_Mac_and_Linux_READ_ME_words_are_in_every_language_translated_with_the_names_kept()
    {
        var english = JsonSerializer.Deserialize<Dictionary<string, string>>(Read("src", "Ogive", "Lang", "en.json"))!;
        string[] keys = ["Readme.Mac.Start", "Readme.Mac.Unzip", "Readme.Mac.Platforms", "Readme.Mac.Unsigned", "Readme.Mac.Open", "Readme.Linux.Start", "Readme.Linux.Platforms", "Readme.Linux.Open"];
        Assert.All(keys, k => Assert.True(english.ContainsKey(k), k));
        Assert.DoesNotContain("no Mac or Linux build", english["Readme.Platforms"]);
        Assert.Contains("fonts-noto-cjk", english["Readme.Linux.Platforms"]);   // a minimal Linux has no CJK font: the self-test fails ja, zh and ko without one
        string[] kept = ["Ogive.app", "OgiveSelfTest", "xattr -dr com.apple.quarantine", "~/Library/Application Support/Ogive", "./install.sh", "./install.sh --uninstall",
            "~/.config/Ogive", "$XDG_CONFIG_HOME/Ogive", "osx-arm64", "osx-x64", "x86_64", "libfontconfig1", "libicu74", "libx11-6", "libice6", "libsm6", "fonts-noto-cjk", "Noto Sans CJK", "ditto -x -k",
            "Unblock Ogive.command", "Done: Ogive is unblocked."];
        foreach (var langFile in Directory.GetFiles(Path.Combine(Root(), "src", "Ogive", "Lang"), "*.json"))
        {
            string code = Path.GetFileNameWithoutExtension(langFile);
            var texts = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(langFile))!;
            foreach (var k in keys.Append("Readme.Platforms"))
            {
                Assert.True(texts.TryGetValue(k, out var text) && !string.IsNullOrWhiteSpace(text), $"{code} {k}");
                if (code != "en") Assert.NotEqual(english[k], text);
                Assert.DoesNotContain("{", text);
                foreach (var name in kept.Where(n => english[k].Contains(n, StringComparison.Ordinal)))
                    Assert.True(text.Contains(name, StringComparison.Ordinal), $"{code} {k}: {name} stays as written");
            }
        }
    }
}
