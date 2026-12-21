using System.Diagnostics;
using System.Text;
using Ogive.Core;
using Ogive.Platform;
using Xunit;

namespace Ogive.Tests;

/// <summary>(the Mac and Linux builds): what was fixed, checked by what it does.
/// <list type="bullet">
/// <item>S1: install.sh refuses only when Ogive cannot start; a missing CJK font is said with its fix and the install
/// goes on; the self-test gets a report path it accepts.</item>
/// <item>S2: App Translocation's hidden copy (or a read-only volume) is found; a settings save that fails says so.</item>
/// <item>S4: a Mac start beside a running Ogive carries Finder's files to it, or opens them itself; never drops them.</item>
/// <item>N4, N5: install.sh's settings folder from a relative XDG_CONFIG_HOME, and a % in the folder's path.</item>
/// </list></summary>
public sealed class Round81FixesTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "packaging", "package.sh"))) return d.FullName;
        throw new DirectoryNotFoundException("packaging/package.sh");
    }

    // ── S1, N4, N5: install.sh, run ─────────────────────────────────────────────────────────────────────────────

    const string Bom = "\\357\\273\\277";

    /// <summary>A stand-in Ogive: like the real self-test it refuses (exit 2, no report) a report path not ending in
    /// .txt, then writes the report <c>OGIVE_FAKE</c> names (UTF-8 with BOM, CRLF), or none and a crash's exit.</summary>
    static readonly string FakeOgive = $$"""
        #!/bin/sh
        [ "$1" = --selftest ] || exit 64
        case "$2" in *.txt) ;; *) echo "the report must be a .txt file" >&2; exit 2 ;; esac
        line() { printf '%s\r\n' "$1" >>"$2"; }
        printf '{{Bom}}Ogive self-test\r\n' >"$2"
        case "$OGIVE_FAKE" in
          none) rm -f "$2"; exit 134 ;;
          pass) line '== Start' "$2"; line 'PASS  executables: Ogive can run' "$2"; line 'PASS  font: Japanese: Noto Sans CJK' "$2"; line 'RESULT: PASS' "$2"; exit 0 ;;
          font) line '== Start' "$2"; line 'PASS  executables: Ogive can run' "$2"; line 'FAIL  font: Japanese: no font has these letters' "$2"
                line 'FAIL  font: Korean: no font has these letters' "$2"; line 'RESULT: FAIL' "$2"; exit 1 ;;
          exe) line '== Start' "$2"; line 'FAIL  executables: OgiveSelfTest cannot run' "$2"; line 'RESULT: FAIL' "$2"; exit 1 ;;
          screens) line '== Screens' "$2"; line 'FAIL  screens: no display' "$2"; line 'RESULT: FAIL' "$2"; exit 1 ;;
        esac
        exit 70
        """;

    static readonly string FakeUname = """
        #!/bin/sh
        case "$1" in -s) echo Linux ;; -m) echo x86_64 ;; *) echo Linux ;; esac
        """;

    static void Put(string path, string text, bool run)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text.Replace("\r\n", "\n"), new UTF8Encoding(false));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, run ? (UnixFileMode)0b111_101_101 : (UnixFileMode)0b110_100_100);
    }

    sealed record Install(int Code, string Out, string Err, string Folder, string Home, string Data);

    static Install RunInstall(string fake, string? xdgConfig = null)
    {
        string top = TestHome.NewFolder("r81-install-" + fake);
        string folder = Path.Combine(top, "Ogive 100%");   // N5: a % in the path
        Put(Path.Combine(folder, "install.sh"), File.ReadAllText(Path.Combine(Root(), "packaging", "linux", "install.sh")), true);
        Put(Path.Combine(folder, "Ogive"), FakeOgive, true);
        File.WriteAllBytes(Path.Combine(folder, "Ogive.png"), [0x89, 0x50, 0x4E, 0x47]);
        string bin = Path.Combine(top, "bin");
        Put(Path.Combine(bin, "uname"), FakeUname, true);
        string home = Path.Combine(top, "home"), data = Path.Combine(top, "data");
        Directory.CreateDirectory(home);
        var start = new ProcessStartInfo("/bin/sh") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = top };
        start.ArgumentList.Add(Path.Combine(folder, "install.sh"));
        start.Environment["PATH"] = bin + ":/usr/bin:/bin";
        start.Environment["HOME"] = home;
        start.Environment["XDG_DATA_HOME"] = data;
        start.Environment["TMPDIR"] = Path.Combine(top, "tmp") + "/";
        Directory.CreateDirectory(Path.Combine(top, "tmp"));
        if (xdgConfig == null) start.Environment.Remove("XDG_CONFIG_HOME");
        else start.Environment["XDG_CONFIG_HOME"] = xdgConfig;
        start.Environment["OGIVE_FAKE"] = fake;
        using var run = Process.Start(start)!;
        var err = run.StandardError.ReadToEndAsync();
        string output = run.StandardOutput.ReadToEnd();
        run.WaitForExit();
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(top, "tmp")));   // its scratch report is gone
        return new(run.ExitCode, output, err.Result, folder, home, data);
    }

    static bool CanRunSh => !OperatingSystem.IsWindows() && File.Exists("/bin/sh");

    [Fact]
    public void Install_sh_installs_when_every_check_passes_and_says_nothing_of_fonts()
    {
        if (!CanRunSh) { Assert.Skip("no /bin/sh"); return; }
        var r = RunInstall("pass");
        Assert.True(r.Code == 0, r.Err + r.Out);
        Assert.DoesNotContain("fonts-noto-cjk", r.Out);
        Assert.DoesNotContain("some checks failed", r.Out);
        string entry = File.ReadAllText(Path.Combine(r.Data, "applications", "ogive.desktop"));
        Assert.Contains($"Exec=\"{r.Folder.Replace("%", "%%")}/Ogive\" %F", entry);   // N5: the % doubled in Exec
        Assert.Contains($"Path={r.Folder}\n", entry);   // and as it is in Path
        Assert.True(File.Exists(Path.Combine(r.Data, "mime", "packages", "ogive-load.xml")));
    }

    [Fact]
    public void Install_sh_goes_on_without_a_CJK_font_and_says_how_to_add_one()
    {
        if (!CanRunSh) { Assert.Skip("no /bin/sh"); return; }
        var r = RunInstall("font");
        Assert.True(r.Code == 0, r.Err + r.Out);
        Assert.Contains("some checks failed", r.Out);
        Assert.Contains("FAIL  font: Japanese", r.Out);
        Assert.Contains("FAIL  font: Korean", r.Out);
        Assert.Contains("install the package fonts-noto-cjk", r.Out);
        Assert.Contains("Installing anyway", r.Out);
        Assert.DoesNotContain("\r", r.Out);
        Assert.True(File.Exists(Path.Combine(r.Data, "applications", "ogive.desktop")));
    }

    [Theory]
    [InlineData("exe", "FAIL  executables")]
    [InlineData("screens", "FAIL  screens")]
    [InlineData("none", "")]
    public void Install_sh_refuses_only_when_Ogive_cannot_start(string fake, string said)
    {
        if (!CanRunSh) { Assert.Skip("no /bin/sh"); return; }
        var r = RunInstall(fake);
        Assert.Equal(1, r.Code);
        Assert.Contains("Ogive cannot start on this PC", r.Err);
        Assert.Contains(said, r.Err);
        Assert.False(File.Exists(Path.Combine(r.Data, "applications", "ogive.desktop")));
    }

    [Fact]
    public void Install_sh_uninstall_names_the_settings_folder_Ogive_uses()
    {
        if (!CanRunSh) { Assert.Skip("no /bin/sh"); return; }
        foreach (var (xdg, want) in new[] { ((string?)null, "/.config/Ogive"), ("relative/cfg", "/.config/Ogive"), ("/abs/cfg", "/abs/cfg/Ogive") })
        {
            string top = TestHome.NewFolder("r81-uninstall");
            Put(Path.Combine(top, "Ogive", "install.sh"), File.ReadAllText(Path.Combine(Root(), "packaging", "linux", "install.sh")), true);
            var start = new ProcessStartInfo("/bin/sh") { RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(Path.Combine(top, "Ogive", "install.sh"));
            start.ArgumentList.Add("--uninstall");
            start.Environment["HOME"] = Path.Combine(top, "home");
            start.Environment["XDG_DATA_HOME"] = Path.Combine(top, "data");
            if (xdg == null) start.Environment.Remove("XDG_CONFIG_HOME"); else start.Environment["XDG_CONFIG_HOME"] = xdg;
            using var run = Process.Start(start)!;
            string output = run.StandardOutput.ReadToEnd();
            run.WaitForExit();
            Assert.Equal(0, run.ExitCode);
            string expected = xdg is { } x && x.StartsWith('/') ? want : Path.Combine(top, "home") + want;
            Assert.Contains($"({expected})", output);
        }
    }

    // ── S2: the hidden copy, the settings not saved ─────────────────────────────────────────────────────────────

    [Fact]
    public void A_translocated_copy_or_a_read_only_place_is_found_and_an_ordinary_folder_is_not()
    {
        const string hidden = "/private/var/folders/ab/xy12/T/AppTranslocation/4F3C-11AA/d/Ogive.app/Contents/MacOS/";
        Assert.True(MacPlace.Hidden(hidden, _ => false));
        Assert.True(MacPlace.Hidden("/Volumes/x/AppTranslocation/1/d/Ogive.app/Contents/MacOS/", _ => false));
        string asked = "";
        Assert.False(MacPlace.Hidden("/Users/u/Applications/Ogive/Ogive.app/Contents/MacOS/", f => { asked = f; return false; }));
        Assert.Equal(Database.DataDir("/Users/u/Applications/Ogive/Ogive.app/Contents/MacOS/"), asked);   // the folder beside Ogive.app
        Assert.True(MacPlace.Hidden("/Volumes/Ogive 13/Ogive.app/Contents/MacOS/", _ => true));   // a disk image, read-only
        // the real check of a folder that can be written
        Assert.False(MacPlace.Hidden(TestHome.NewFolder("r81-place") + "/"));
    }

    [Fact]
    public void A_settings_save_that_fails_says_why_and_one_that_works_says_nothing()
    {
        string folder = TestHome.NewFolder("r81-prefs");
        string blocker = Path.Combine(folder, "a file");
        File.WriteAllText(blocker, "");
        var prefs = Prefs.Load(Path.Combine(folder, "prefs.json"));
        var failed = new List<Exception>();
        int saved = 0;
        prefs.SaveFailed += failed.Add;
        prefs.Saved += () => saved++;
        prefs.Save(Path.Combine(blocker, "under a file", "prefs.json"));
        Assert.Single(failed);
        Assert.IsAssignableFrom<IOException>(failed[0]);
        Assert.Equal(1, saved);
        prefs.Save(Path.Combine(folder, "prefs.json"));
        Assert.Single(failed);
        Assert.True(File.Exists(Path.Combine(folder, "prefs.json")));
    }

    [Fact]
    public void A_loads_folder_that_cannot_be_read_is_told_not_taken_for_an_empty_one()
    {
        if (OperatingSystem.IsWindows()) { Assert.Skip("Unix folder modes"); return; }
        string folder = TestHome.NewFolder("r81-unread");
        File.WriteAllText(Path.Combine(folder, "a.grtload"), "");
        string locked = Path.Combine(folder, "locked");
        Directory.CreateDirectory(locked);
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            Exception? told = null;
            Features.Shell.ShellViewModel.FindPaths(folder, [], Path.Combine(folder, "drafts"), e => told = e);
            Assert.IsType<UnauthorizedAccessException>(told);
            told = null;
            File.SetUnixFileMode(locked, (UnixFileMode)0b111_101_101);
            var found = Features.Shell.ShellViewModel.FindPaths(folder, [], Path.Combine(folder, "drafts"), e => told = e);
            Assert.Null(told);
            Assert.Single(found);
            Features.Shell.ShellViewModel.FindPaths(Path.Combine(folder, "not there"), [], null, e => told = e);
            Assert.Null(told);   // no folder yet is not trouble: there are no loads
        }
        finally { File.SetUnixFileMode(locked, (UnixFileMode)0b111_101_101); }
    }

    // ── S4: a Mac start beside a running Ogive ──────────────────────────────────────────────────────────────────

    sealed class Rig
    {
        public readonly List<IReadOnlyList<string>> Sent = [];
        public readonly List<IReadOnlyList<string>> OpenedHere = [];
        public readonly List<IReadOnlyList<string>> After = [];
        public int Quit;
        public Func<IReadOnlyList<string>, Task<bool>> Answer = _ => Task.FromResult(true);
        public readonly MacCourier Courier;

        public Rig()
        {
            Courier = new MacCourier(p => { Sent.Add(p); return Answer(p); }, p => OpenedHere.Add(p), () => Quit++);
            Courier.After = p => After.Add(p);
        }
    }

    static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 500 && !done(); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(done());
    }

    [Fact]
    public async Task Finders_file_goes_to_the_running_Ogive_and_this_start_ends()
    {
        var rig = new Rig();
        rig.Courier.Files(["/l/a.grtload"]);
        await Until(() => rig.Quit == 1);
        Assert.Equal([["/l/a.grtload"]], rig.Sent);
        Assert.Empty(rig.OpenedHere);
        rig.Courier.TimeUp();   // the wait ending later changes nothing
        Assert.Single(rig.Sent);
        Assert.Equal(1, rig.Quit);
    }

    [Fact]
    public async Task When_the_running_Ogive_does_not_answer_the_file_opens_here_and_later_ones_too()
    {
        var rig = new Rig { Answer = _ => Task.FromResult(false) };
        rig.Courier.Files(["/l/a.grtload"]);
        await Until(() => rig.OpenedHere.Count == 1);
        Assert.Equal(["/l/a.grtload"], rig.OpenedHere[0]);
        Assert.Equal(0, rig.Quit);
        Assert.True(rig.Courier.Decided);
        rig.Courier.Files(["/l/b.grtload"]);
        Assert.Equal([["/l/b.grtload"]], rig.After);
        Assert.Single(rig.Sent);
    }

    [Fact]
    public async Task A_hand_over_that_fails_with_an_error_opens_the_file_here()
    {
        var rig = new Rig { Answer = _ => Task.FromException<bool>(new IOException("pipe broken")) };
        rig.Courier.Files(["/l/a.grtload"]);
        await Until(() => rig.OpenedHere.Count == 1);
        Assert.Equal(0, rig.Quit);
    }

    [Fact]
    public async Task Files_that_come_while_it_hands_over_go_the_same_way()
    {
        var answer = new TaskCompletionSource<bool>();
        var rig = new Rig { Answer = p => p.Contains("/l/a.grtload") ? answer.Task : Task.FromResult(true) };
        rig.Courier.Files(["/l/a.grtload"]);
        rig.Courier.Files(["/l/b.grtload"]);
        Assert.Single(rig.Sent);
        answer.SetResult(false);
        await Until(() => rig.OpenedHere.Count == 1);
        Assert.Equal(["/l/a.grtload", "/l/b.grtload"], rig.OpenedHere[0]);

        var answer2 = new TaskCompletionSource<bool>();
        var taken = new Rig { Answer = p => p.Contains("/l/a.grtload") ? answer2.Task : Task.FromResult(true) };
        taken.Courier.Files(["/l/a.grtload"]);
        taken.Courier.Files(["/l/b.grtload"]);
        answer2.SetResult(true);
        await Until(() => taken.Quit == 1);
        Assert.Equal([["/l/a.grtload"], ["/l/b.grtload"]], taken.Sent);
        Assert.Empty(taken.OpenedHere);
    }

    [Fact]
    public async Task No_file_in_time_asks_the_running_Ogive_forward_or_opens_a_window_of_its_own()
    {
        var rig = new Rig();
        rig.Courier.Files([]);   // an activation with no files is not a file
        Assert.Empty(rig.Sent);
        rig.Courier.TimeUp();
        await Until(() => rig.Quit == 1);
        Assert.Equal([[]], rig.Sent);   // nothing handed over: come to the front

        var alone = new Rig { Answer = _ => Task.FromResult(false) };
        alone.Courier.TimeUp();
        await Until(() => alone.OpenedHere.Count == 1);
        Assert.Empty(alone.OpenedHere[0]);
        Assert.Equal(0, alone.Quit);
    }

    static string Unique() => "test" + Guid.NewGuid().ToString("N")[..12];

    [Fact]
    public async Task A_Mac_start_without_files_beside_a_running_Ogive_waits_then_hands_its_files_over()
    {
        var ct = TestContext.Current.CancellationToken;
        string name = Unique();
        using var running = new SingleInstance(name);
        var got = new TaskCompletionSource<IReadOnlyList<string>>();
        Assert.Equal(StartRole.First, running.Begin([], 1000));
        running.Listen(p => got.TrySetResult(p.Paths));
        await running.Ready.WaitAsync(TimeSpan.FromSeconds(60), ct);
        // a thread of its own: the name is held by this one (see Round12PackageTests)
        var (role, sentLater) = await Task.Factory.StartNew(() =>
        {
            using var later = new SingleInstance(name);
            var r = later.Begin([], 2000, filesComeLater: true);
            return (r, r == StartRole.Courier && later.Send(["/l/finder.grtload"], 5000));
        }, ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Assert.Equal(StartRole.Courier, role);
        Assert.True(sentLater);
        Assert.Equal(["/l/finder.grtload"], await got.Task.WaitAsync(TimeSpan.FromSeconds(10), ct));

        // with files on its command line (Windows, Linux, or a Mac start from Terminal) it hands them over at once
        var again = new TaskCompletionSource<IReadOnlyList<string>>();
        got = again;
        await running.Ready.WaitAsync(TimeSpan.FromSeconds(60), ct);
        var now = await Task.Factory.StartNew(() => { using var s = new SingleInstance(name); return s.Begin(["/l/now.grtload"], 5000, filesComeLater: true); },
            ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Assert.Equal(StartRole.HandedOver, now);
        Assert.Equal(["/l/now.grtload"], await again.Task.WaitAsync(TimeSpan.FromSeconds(10), ct));
    }
}
