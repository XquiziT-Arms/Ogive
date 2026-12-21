using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Privacy;
using Ogive.Core.Profiles;
using Ogive.Features.Shell;
using Xunit;
using UpdateInfo = Ogive.Core.UpdateInfo;
using UpdateCheckException = Ogive.Core.UpdateCheckException;

namespace Ogive.Tests;

/// <summary>The update check. The file's parser, the version order
/// and the once-a-day rule; the fetch over a fake handler (no test goes online); the start's once-only question and
/// background check; "Check for updates"; the pop-up's Download; the links; the settings; the words in every language;
/// and update.info as package-all.sh writes it.</summary>
[Collection("Language")]   // English words, compared
public sealed class UpdateCheckTests
{
    static readonly ReloadingDb NoLibrary = ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"));

    // ── the file ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_file_reads_as_gmps_in_ogives_name()
    {
        var info = UpdateInfo.Parse("Ogive 13.22.0\r\n======\r\n- One.\r\n- Two.\r\n")!;
        Assert.Equal("13.22.0", info.Version);
        Assert.Null(info.Build);
        Assert.Equal("- One.\n- Two.", info.Text);
        Assert.Null(info.Moved);

        info = UpdateInfo.Parse("Ogive 13.22.1 build 7\n======\nNotes")!;
        Assert.Equal(("13.22.1", "7", "Notes"), (info.Version, info.Build, info.Text));

        info = UpdateInfo.Parse("ogive 13.22.0")!;   // no notes: still a file
        Assert.Equal("", info.Text);

        info = UpdateInfo.Parse("Ogive 13.22.0 moved https://example.org/u.info\n======\nx")!;
        Assert.Equal(new Uri("https://example.org/u.info"), info.Moved);
        Assert.Null(UpdateInfo.Parse("Ogive 13.22.0 moved http://example.org/u.info")!.Moved);   // https only

        foreach (var bad in new[] { "", "Ogive", "GMP 0.1.451\n======\nx", "<!DOCTYPE html><html>Sign in", "Ogive 13.x.0",
                     "Ogive 1.2.3.4.5.6.7.8.9", "Ogive -1.0", "Ogive 13.22.0-beta" })
            Assert.Null(UpdateInfo.Parse(bad));
    }

    [Theory]
    [InlineData("13.22.0", "13.21.0", true)]
    [InlineData("13.21.1", "13.21.0", true)]
    [InlineData("14.0", "13.99.99", true)]
    [InlineData("13.21.0.1", "13.21.0", true)]
    [InlineData("13.21.0", "13.21.0", false)]
    [InlineData("13.21", "13.21.0", false)]
    [InlineData("13.20.9", "13.21.0", false)]
    [InlineData("13.100.0", "13.21.0", true)]   // numbers, not text
    [InlineData("x", "13.21.0", false)]
    [InlineData("13.22.0", "", false)]
    public void Versions_compare_part_by_part(string latest, string current, bool newer) =>
        Assert.Equal(newer, UpdateInfo.IsNewer(latest, current));

    [Fact]
    public void The_start_checks_at_most_once_a_day()
    {
        Assert.True(UpdateInfo.IsDue(null, 1_000_000));
        Assert.False(UpdateInfo.IsDue(1_000_000, 1_000_000 + 86_399));
        Assert.True(UpdateInfo.IsDue(1_000_000, 1_000_000 + 86_400));
        Assert.True(UpdateInfo.IsDue(2_000_000, 1_000_000));   // the clock went back: due
    }

    // ── the fetch, over a fake handler ───────────────────────────────────────────────────────────────────────────

    sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<Uri> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!);
            var response = answer(request);
            response.RequestMessage ??= request;
            return Task.FromResult(response);
        }
    }

    static HttpResponseMessage Text(string text, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(text, Encoding.UTF8) };

    static Task<UpdateInfo> Fetch(Fake fake, string url = UpdateLinks.File) =>
        UpdateInfo.FetchAsync(new HttpClient(fake) { Timeout = TimeSpan.FromSeconds(5) }, new Uri(url), CancellationToken.None);

    [Fact]
    public async Task The_fetch_reads_one_small_https_file()
    {
        var fake = new Fake(_ => Text("Ogive 13.22.0\n======\n- New."));
        var info = await Fetch(fake);
        Assert.Equal("13.22.0", info.Version);
        Assert.Equal([new Uri(UpdateLinks.File)], fake.Asked);
    }

    [Fact]
    public async Task A_page_that_is_not_the_file_is_an_error()
    {
        await Assert.ThrowsAsync<UpdateCheckException>(() => Fetch(new Fake(_ => Text("Not found", HttpStatusCode.NotFound))));
        await Assert.ThrowsAsync<UpdateCheckException>(() => Fetch(new Fake(_ => Text("<html><body>Sign in to GitHub</body></html>"))));
        await Assert.ThrowsAsync<UpdateCheckException>(() => Fetch(new Fake(_ => Text("Ogive 13.22.0\n======\n" + new string('x', UpdateInfo.MaxBytes)))));
        await Assert.ThrowsAsync<UpdateCheckException>(() => Fetch(new Fake(_ => throw new HttpRequestException("no connection"))));
        // a redirect that lands off https
        await Assert.ThrowsAsync<UpdateCheckException>(() => Fetch(new Fake(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("Ogive 13.22.0"),
            RequestMessage = new HttpRequestMessage(HttpMethod.Get, "http://example.org/update.info"),
        })));
        // never asks for a plain http file at all
        var fake = new Fake(_ => Text("Ogive 13.22.0"));
        await Assert.ThrowsAsync<UpdateCheckException>(() => Fetch(fake, "http://example.org/update.info"));
        Assert.Empty(fake.Asked);
    }

    [Fact]
    public async Task A_moved_file_is_followed_one_level_only()
    {
        var fake = new Fake(r => r.RequestUri!.Host switch
        {
            "github.com" => Text("Ogive 13.22.0 moved https://example.org/one.info\n======\nold place"),
            _ when r.RequestUri.AbsolutePath == "/one.info" => Text("Ogive 13.23.0 moved https://example.org/two.info\n======\nnew place"),
            _ => Text("Ogive 99.0.0"),
        });
        var info = await Fetch(fake);
        Assert.Equal(("13.23.0", "new place"), (info.Version, info.Text));
        Assert.Null(info.Moved);
        Assert.Equal(2, fake.Asked.Count);

        // the new place is not up: the first file still holds the release
        var down = new Fake(r => r.RequestUri!.Host == "github.com"
            ? Text("Ogive 13.22.0 moved https://example.org/one.info\n======\nold place")
            : Text("gone", HttpStatusCode.NotFound));
        Assert.Equal("old place", (await Fetch(down)).Text);
    }

    // ── the links ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_links_are_ogives_own_github_release()
    {
        Assert.Equal("https://github.com/XquiziT-Arms/Ogive/releases/latest/download/update.info", UpdateLinks.File);
        Assert.Equal("https://github.com/XquiziT-Arms/Ogive/releases/latest", UpdateLinks.Releases);
        // nowhere else in Ogive's source
        string src = Path.Combine(Round77SourceZipTests.Root(), "src", "Ogive");
        foreach (var file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                                 && !f.EndsWith(Path.Combine("Core", "UpdateInfo.cs"), StringComparison.Ordinal)))
            Assert.DoesNotContain("XquiziT-Arms/Ogive/releases", File.ReadAllText(file), StringComparison.Ordinal);
    }

    // ── the shell ────────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Shell : IDisposable
    {
        public ShellViewModel S { get; }
        public int Fetches;
        public Func<UpdateInfo> Answer = () => throw new UpdateCheckException("offline");
        public List<string> Opened { get; } = [];
        public long Now = 1_800_000_000;

        public Shell(bool tourDone = true)
        {
            var prefs = Prefs.Load(Path.Combine(TestHome.NewFolder("upd-prefs"), "prefs.json"));
            prefs.TourDone = tourDone;
            S = new ShellViewModel(prefs, NoLibrary, TestHome.NewFolder("upd-loads"), new UserDb(TestHome.NewFolder("upd-userdb")))
            {
                UpdateCurrent = "13.21.0",
            };
            S.FetchUpdate = _ =>
            {
                Fetches++;
                try { return Task.FromResult(Answer()); }
                catch (Exception e) { return Task.FromException<UpdateInfo>(e); }
            };
            S.OpenWeb = url => { Opened.Add(url); return true; };
            S.UpdateNow = () => Now;
        }

        public void Dispose() => S.Dispose();
    }

    static UpdateInfo Newer(string v = "13.22.0") => new(v, null, "- Something new.");

    [Fact]
    public void Every_test_shell_fails_its_check_so_no_test_goes_online()
    {
        var prefs = Prefs.Load(Path.Combine(TestHome.NewFolder("upd-prefs"), "prefs.json"));
        using var shell = new ShellViewModel(prefs, NoLibrary, TestHome.NewFolder("upd-loads"));
        var task = shell.FetchUpdate(CancellationToken.None);
        Assert.True(task.IsFaulted);
        Assert.IsType<UpdateCheckException>(task.Exception!.InnerException);
        Assert.False(ShellViewModel.StartTimerOn);
    }

    [Fact]
    public async Task The_start_asks_once_and_yes_checks_in_the_background()
    {
        using var t = new Shell();
        t.Answer = () => Newer();
        var step = t.S.UpdateStartStepAsync();
        Assert.True(t.S.ConfirmOpen);
        Assert.Equal("Check for new versions of Ogive when it starts?", t.S.ConfirmTitle);
        Assert.StartsWith("Ogive only reads a small file on its GitHub page; nothing about you or your loads is sent.", t.S.ConfirmText);
        Assert.Equal(("Yes", ""), (t.S.ConfirmPrimary, t.S.ConfirmSecondary));
        Assert.Equal(0, t.Fetches);   // nothing goes out before the answer
        t.S.Answer("primary");
        Assert.True(await step);
        Assert.True(t.S.Prefs.UpdateAsked);
        Assert.True(t.S.Prefs.UpdateAuto);
        Assert.Equal(1, t.Fetches);
        Assert.Equal(t.Now, t.S.Prefs.UpdateLastCheck);
        Assert.True(t.S.UpdateOpen);
        Assert.Equal("Ogive 13.22.0 is out", t.S.UpdateTitle);
        Assert.Equal("You have 13.21.0.", t.S.UpdateYouHave);
        Assert.Equal("- Something new.", t.S.UpdateNotes);
        Assert.Equal("13.22.0", t.S.Prefs.UpdateShownVersion);
        Assert.True(await t.S.UpdateStartStepAsync());   // done for this start
        Assert.Equal(1, t.Fetches);
    }

    [Fact]
    public async Task No_at_the_start_means_no_check_and_no_second_question()
    {
        using var t = new Shell();
        var step = t.S.UpdateStartStepAsync();
        t.S.Answer("cancel");   // No, or Esc
        Assert.True(await step);
        Assert.True(t.S.Prefs.UpdateAsked);
        Assert.False(t.S.Prefs.UpdateAuto);
        Assert.Equal(0, t.Fetches);

        using var next = new Shell();   // the next start, same settings
        next.S.Prefs.UpdateAsked = true;
        Assert.True(await next.S.UpdateStartStepAsync());
        Assert.False(next.S.ConfirmOpen);
        Assert.Equal(0, next.Fetches);
    }

    [Fact]
    public async Task The_start_waits_for_a_quiet_window_and_the_first_run_tour()
    {
        using var t = new Shell(tourDone: false);
        Assert.False(await t.S.UpdateStartStepAsync());
        Assert.False(t.S.ConfirmOpen);
        t.S.Prefs.TourDone = true;
        t.S.AboutOpen = true;   // a sheet is open
        Assert.False(await t.S.UpdateStartStepAsync());
        Assert.False(t.S.ConfirmOpen);
        t.S.AboutOpen = false;
        var other = t.S.ConfirmAsync("Another question", "", "OK", "", "Cancel");   // a question is open
        Assert.False(await t.S.UpdateStartStepAsync());
        Assert.Equal("Another question", t.S.ConfirmTitle);   // never replaced
        t.S.Answer("cancel");
        await other;
        Assert.True(t.S.UpdateQuiet);
        var step = t.S.UpdateStartStepAsync();
        Assert.Equal("Check for new versions of Ogive when it starts?", t.S.ConfirmTitle);
        t.S.Answer("cancel");
        Assert.True(await step);
    }

    [Fact]
    public async Task A_failed_check_at_the_start_says_nothing()
    {
        using var t = new Shell();
        t.S.Prefs.UpdateAsked = t.S.Prefs.UpdateAuto = true;
        Assert.True(await t.S.UpdateStartStepAsync());
        Assert.Equal(1, t.Fetches);
        Assert.False(t.S.ConfirmOpen);
        Assert.False(t.S.UpdateOpen);
        Assert.Equal("", t.S.Toast);
        Assert.Equal(t.Now, t.S.Prefs.UpdateLastCheck);   // tried today: tomorrow again
    }

    [Fact]
    public async Task The_start_checks_once_a_day_and_shows_a_version_once()
    {
        using var t = new Shell();
        t.S.Prefs.UpdateAsked = t.S.Prefs.UpdateAuto = true;
        t.S.Prefs.UpdateLastCheck = t.Now - 3600;
        t.Answer = () => Newer();
        Assert.True(await t.S.UpdateStartStepAsync());
        Assert.Equal(0, t.Fetches);   // checked an hour ago

        using var next = new Shell();
        next.S.Prefs.UpdateAsked = next.S.Prefs.UpdateAuto = true;
        next.S.Prefs.UpdateShownVersion = "13.22.0";
        next.Answer = () => Newer();
        Assert.True(await next.S.UpdateStartStepAsync());
        Assert.Equal(1, next.Fetches);
        Assert.False(next.S.UpdateOpen);   // shown before

        using var same = new Shell();
        same.S.Prefs.UpdateAsked = same.S.Prefs.UpdateAuto = true;
        same.Answer = () => Newer("13.21.0");
        Assert.True(await same.S.UpdateStartStepAsync());
        Assert.False(same.S.UpdateOpen);
        Assert.Equal("", same.S.Prefs.UpdateShownVersion);
    }

    [Fact]
    public async Task A_newer_version_found_while_busy_waits_for_a_quiet_window()
    {
        using var t = new Shell();
        t.S.Prefs.UpdateAsked = t.S.Prefs.UpdateAuto = true;
        t.Answer = () => { t.S.AboutOpen = true; return Newer(); };   // About opened while the check ran
        Assert.False(await t.S.UpdateStartStepAsync());
        Assert.False(t.S.UpdateOpen);
        Assert.Equal(1, t.Fetches);
        t.S.AboutOpen = false;
        Assert.True(await t.S.UpdateStartStepAsync());
        Assert.True(t.S.UpdateOpen);
        Assert.Equal(1, t.Fetches);
    }

    [Fact]
    public async Task Check_for_updates_always_answers()
    {
        using var t = new Shell();
        t.Answer = () => Newer("13.21.0");
        await t.S.CheckForUpdatesAsync();
        Assert.Equal("You have the newest version (13.21.0).", t.S.Toast);
        Assert.False(t.S.UpdateOpen);
        Assert.Equal(t.Now, t.S.Prefs.UpdateLastCheck);

        // a version already shown at the start is shown again when asked for
        t.S.Prefs.UpdateShownVersion = "13.22.0";
        t.Answer = () => Newer();
        t.S.AboutOpen = true;
        await t.S.CheckForUpdatesAsync();
        Assert.True(t.S.UpdateOpen);
        Assert.False(t.S.AboutOpen);   // the pop-up takes About's place
        Assert.True(t.S.AnyOverlay);
        Assert.True(t.S.Escape());
        Assert.False(t.S.UpdateOpen);

        t.Answer = () => throw new UpdateCheckException("offline");
        var failed = t.S.CheckForUpdatesAsync();
        Assert.True(t.S.ConfirmOpen);
        Assert.Equal("Couldn't check for updates", t.S.ConfirmTitle);
        Assert.Equal("Check your connection, or see the releases page.", t.S.ConfirmText);
        Assert.Equal("Open the releases page", t.S.ConfirmPrimary);
        Assert.True(t.S.CheckForUpdatesCommand.CanExecute(null));
        t.S.Answer("primary");
        await failed;
        Assert.Equal([UpdateLinks.Releases], t.Opened);
        Assert.Equal(3, t.Fetches);
    }

    [Fact]
    public async Task Download_only_opens_the_releases_page()
    {
        using var t = new Shell();
        t.Answer = () => Newer();
        await t.S.CheckForUpdatesAsync();
        Assert.True(t.S.UpdateOpen);
        t.S.DownloadUpdateCommand.Execute(null);
        Assert.False(t.S.UpdateOpen);
        Assert.Equal([UpdateLinks.Releases], t.Opened);

        // no browser: the address is said, so it can be typed
        t.S.OpenWeb = _ => false;
        await t.S.CheckForUpdatesAsync();
        t.S.DownloadUpdateCommand.Execute(null);
        Assert.True(t.S.ConfirmOpen);
        Assert.Contains(UpdateLinks.Releases, t.S.ConfirmTitle + t.S.ConfirmText);
        t.S.Answer("cancel");
    }

    [Fact]
    public void The_toggle_answers_the_question_and_is_saved()
    {
        using var t = new Shell();
        Assert.False(t.S.UpdateAuto);
        t.S.ToggleUpdateAutoCommand.Execute(null);
        Assert.True(t.S.Prefs.UpdateAuto);
        Assert.True(t.S.Prefs.UpdateAsked);
        t.S.ToggleUpdateAutoCommand.Execute(null);
        Assert.False(t.S.Prefs.UpdateAuto);
        Assert.True(t.S.Prefs.UpdateAsked);   // off by choice: never asked again
    }

    [Fact]
    public void The_search_box_has_both_commands()
    {
        using var t = new Shell();
        Assert.True(t.S.Commands.Has("checkUpdates"));
        Assert.True(t.S.Commands.Has("updateAuto"));
        Assert.Equal("Check for updates", t.S.Commands["checkUpdates"]!.Name);
        Assert.Equal("Check when Ogive starts", t.S.Commands["updateAuto"]!.Name);
        t.S.RunCommand("updateAuto");
        Assert.True(t.S.Prefs.UpdateAuto);
    }

    // ── the settings ─────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_settings_keep_the_check_and_a_new_profile_takes_the_choice()
    {
        string file = Path.Combine(TestHome.NewFolder("upd-prefs"), "prefs.json");
        var prefs = new Prefs { UpdateAuto = true, UpdateAsked = true, UpdateLastCheck = 1_800_000_000, UpdateShownVersion = "13.22.0" };
        prefs.Save(file);
        var back = Prefs.Load(file);
        Assert.Equal((true, true, 1_800_000_000L, "13.22.0"), (back.UpdateAuto, back.UpdateAsked, back.UpdateLastCheck, back.UpdateShownVersion));

        var fresh = Prefs.Load(Path.Combine(TestHome.NewFolder("upd-prefs"), "none.json"));
        Assert.Equal((false, false, (long?)null, ""), (fresh.UpdateAuto, fresh.UpdateAsked, fresh.UpdateLastCheck, fresh.UpdateShownVersion));

        // a version from a damaged file is dropped
        string text = File.ReadAllText(file).Replace("\"13.22.0\"", JsonSerializer.Serialize("13.22.0\u0007" + new string('9', 50)));
        File.WriteAllText(file, text);
        Assert.Equal("", Prefs.Load(file).UpdateShownVersion);

        var start = ProfileService.StartPrefs(new Prefs { UpdateAuto = true, UpdateAsked = true, UpdateLastCheck = 5, UpdateShownVersion = "13.22.0" });
        Assert.True(start.UpdateAuto);
        Assert.True(start.UpdateAsked);
    }

    // ── the words ────────────────────────────────────────────────────────────────────────────────────────────────

    static readonly string[] Keys = ["Update.Check", "Update.CheckDetail", "Update.AskTitle", "Update.AskText", "Update.Yes",
        "Update.No", "Update.Title0", "Update.YouHave0", "Update.Notes", "Update.Download", "Update.DownloadTip", "Update.Auto",
        "Update.AutoTip", "Update.Checking", "Update.Newest0", "Update.FailedTitle", "Update.FailedText", "Update.OpenReleases",
        "Update.NoBrowser0", "Update.PrivacyName", "Update.PrivacyWhat"];

    [Fact]
    public void Every_language_has_the_update_words()
    {
        var all = Review170WordsTests.Languages();
        Assert.Equal(27, all.Count);
        foreach (var (lang, words) in all)
            foreach (var key in Keys)
            {
                Assert.True(words.TryGetValue(key, out var text) && text.Trim().Length > 0, $"{lang} has no {key}");
                Assert.Equal(key.EndsWith('0'), text.Contains("{0}"));
                Assert.DoesNotContain("GRT", text, StringComparison.Ordinal);
                if (lang != "en" && key is not ("Update.Yes" or "Update.No" or "Update.Download"))
                    Assert.True(text != all["en"][key], $"{lang} {key} is still English");
            }
        var en = all["en"];
        Assert.Equal("Ogive {0} is out", en["Update.Title0"]);
        Assert.Equal("You have the newest version ({0}).", en["Update.Newest0"]);
        Assert.StartsWith("Ogive only reads a small file on its GitHub page; nothing about you or your loads is sent.", en["Update.AskText"]);
    }

    [Fact]
    public void The_privacy_page_no_longer_says_ogive_never_goes_online()
    {
        var all = Review170WordsTests.Languages();
        Assert.Equal("What Ogive keeps on this computer and where; online only to check for updates", all["en"]["Privacy.TileText"]);
        Assert.StartsWith("Ogive goes online only to check for new versions, if you turn that on", all["en"]["Privacy.NoNetwork"]);
        Assert.DoesNotContain("uses no network", all["en"]["Privacy.NoNetwork"]);
        foreach (var (lang, words) in all)
            Assert.Contains("GitHub", words["Privacy.NoNetwork"]);
        var item = Assert.Single(PrivacyInventory.Items, i => i.Id == "update");
        Assert.Equal(PrivacySection.GoesOut, item.Section);
        Assert.Contains("Update.PrivacyWhat", PrivacyInventory.Keys);
    }

    // ── update.info, as package-all.sh writes it ─────────────────────────────────────────────────────────────────

    [Fact]
    public void Package_all_writes_update_info_first()
    {
        string all = File.ReadAllText(Path.Combine(Round77SourceZipTests.Root(), "packaging", "package-all.sh"));
        int info = all.IndexOf("python3 -I \"$here/update_info.py\" \"$root/docs/whats-new-$version.md\" \"$version\" \"$out/update.info\"", StringComparison.Ordinal);
        Assert.True(info > 0);
        Assert.True(info < all.IndexOf("for rid in", StringComparison.Ordinal), "update.info comes before the builds");
        Assert.Contains("|| { echo \"package-all: update.info failed\" >&2; exit 1; }", all);
    }

    [Fact]
    public void Update_info_is_the_whats_new_as_plain_text()
    {
        if (!Have("python3")) Assert.Skip("no python3");
        string dir = TestHome.NewFolder("upd-info");
        string md = Path.Combine(dir, "whats-new-13.22.0.md"), output = Path.Combine(dir, "out", "update.info");
        File.WriteAllText(md, "# What's new in Ogive 13.22.0\n\n- **Bold.** A `code` word, wrapped\n  onto a second line.\n- **Two.** More.\n\nTests: 1 core and 2 screen tests green.\n");
        string script = Path.Combine(Round77SourceZipTests.Root(), "packaging", "update_info.py");
        var (code, said) = Round77SourceZipTests.Run("python3", dir, "-I", script, md, "13.22.0", output);
        Assert.True(code == 0, said);
        string text = File.ReadAllText(output);
        // a bullet's wrapped lines join it, so the pop-up wraps them to its own width
        Assert.Equal("Ogive 13.22.0\n======\n- Bold. A code word, wrapped onto a second line.\n- Two. More.\n", text);
        var info = UpdateInfo.Parse(text)!;
        Assert.Equal("13.22.0", info.Version);
        Assert.DoesNotContain("Tests:", info.Text);

        // last release's notes never go out under a new number
        var (wrong, _) = Round77SourceZipTests.Run("python3", dir, "-I", script, md, "13.23.0", Path.Combine(dir, "wrong.info"));
        Assert.NotEqual(0, wrong);
        Assert.False(File.Exists(Path.Combine(dir, "wrong.info")));

        // the real What's new files all make a file the check reads
        string docs = Path.Combine(Round77SourceZipTests.Root(), "docs");
        foreach (var real in Directory.EnumerateFiles(docs, "whats-new-13.2*.md"))
        {
            string v = Regex.Match(Path.GetFileName(real), @"whats-new-(.+)\.md").Groups[1].Value;
            string o = Path.Combine(dir, v + ".info");
            Assert.Equal(0, Round77SourceZipTests.Run("python3", dir, "-I", script, real, v, o).Code);
            Assert.Equal(v, UpdateInfo.Parse(File.ReadAllText(o))!.Version);
        }
    }

    static bool Have(string exe)
    {
        try { return Round77SourceZipTests.Run(exe, null, "--version").Code == 0; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }
}
