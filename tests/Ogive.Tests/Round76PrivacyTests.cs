using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ogive.Core;
using Ogive.Core.Privacy;
using Ogive.Features.Card;
using Ogive.Features.Synth;
using Xunit;

namespace Ogive.Tests;

/// <summary>Prints and browser copies live in Ogive's own temp folder and go at exit and before
/// a seal, the privacy page's open data and link rows say what really happens, the tests'
/// prints stay out of the real temp folder, and the package refuses the store's set-aside copies (A8).</summary>
public class Round76PrivacyTests
{
    internal static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "packaging", "console_exe.py"))) return d.FullName;
        throw new DirectoryNotFoundException("packaging/console_exe.py");
    }

    static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    static readonly string[] NewKeys = ["PrivacyPage.Prints", "PrivacyPage.PrintsWhat", "PrivacyPage.OpenInWhat", "PrivacyPage.OpenOutWhat",
        "PrivacyPage.Link", "PrivacyPage.LinkWhat"];

    // ── PRIV-P1 ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_print_and_a_browser_copy_land_under_Ogives_temp_folder_and_the_clear_call_removes_both()
    {
        string root = TestHome.NewFolder("r76-temp");
        string print = CardPdf.PrintPath("card.pdf", root), browser = SynthViewModel.BrowserPath("List.html", root);
        File.WriteAllText(print, "%PDF");
        File.WriteAllText(browser, "<p>list</p>");
        string pid = Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
        foreach (var (path, prefix) in new[] { (print, TempFiles.PrintPrefix), (browser, TempFiles.BrowserPrefix) })
        {
            string folder = Path.GetDirectoryName(path)!;
            Assert.Equal(Full(root), Path.GetDirectoryName(folder));
            Assert.StartsWith(prefix + pid + "-", Path.GetFileName(folder));
            Assert.NotEqual(Full(Path.GetTempPath()), Path.GetDirectoryName(folder));
            if (!OperatingSystem.IsWindows())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
        }
        Assert.Contains(Full(root), TempFiles.KnownRoots);

        // what the clear call must leave: another name, a file with the prefix, a copy of a process still running
        var other = Directory.CreateDirectory(Path.Combine(root, "Ogive-other-1-x"));
        string file = Path.Combine(root, TempFiles.PrintPrefix + "1-file.txt");
        File.WriteAllText(file, "");
        var ended = Directory.CreateDirectory(Path.Combine(root, TempFiles.PrintPrefix + int.MaxValue.ToString(CultureInfo.InvariantCulture) + "-gone"));
        var legacy = Directory.CreateDirectory(Path.Combine(root, TempFiles.BrowserPrefix + "abcdef"));   // not a name this version makes
        int running = OperatingSystem.IsWindows() ? 4 : 1;   // System / init: always there
        var live = Directory.CreateDirectory(Path.Combine(root, TempFiles.BrowserPrefix + running.ToString(CultureInfo.InvariantCulture) + "-live"));

        TempFiles.Clear(root);
        Assert.False(Directory.Exists(Path.GetDirectoryName(print)));
        Assert.False(Directory.Exists(Path.GetDirectoryName(browser)));
        Assert.False(Directory.Exists(ended.FullName));
        Assert.True(Directory.Exists(other.FullName));
        Assert.True(File.Exists(file));
        Assert.True(Directory.Exists(legacy.FullName));
        Assert.True(Directory.Exists(live.FullName));
        Assert.Null(TempFiles.Owner("Ogive-pictures"));
        Assert.Null(TempFiles.Owner(TempFiles.PrintPrefix + "x-1"));
        Assert.Equal(12, TempFiles.Owner(TempFiles.PrintPrefix + "12-abc"));
        Assert.Throws<ArgumentException>(() => TempFiles.NewFolder(root, "Other-"));
    }

    [Fact]
    public void Prints_and_browser_copies_default_to_Ogives_temp_folder_not_the_system_temp_folder()
    {
        Assert.Equal(EntryLink.TempRoot, CardPdf.DefaultTempRoot());
        Assert.NotEqual(Full(Path.GetTempPath()), Full(EntryLink.TempRoot));
        string browser = SynthViewModel.BrowserPath("List.html");
        try { Assert.Equal(Full(EntryLink.TempRoot), Path.GetDirectoryName(Path.GetDirectoryName(browser))); }
        finally { Directory.Delete(Path.GetDirectoryName(browser)!, true); }
    }

    [Fact]
    public void Folders_older_than_a_day_still_go_at_the_next_copy()
    {
        string root = TestHome.NewFolder("r76-sweep");
        var old = Directory.CreateDirectory(Path.Combine(root, TempFiles.PrintPrefix + "1-old"));
        Directory.SetLastWriteTimeUtc(old.FullName, DateTime.UtcNow.AddDays(-2));
        var young = Directory.CreateDirectory(Path.Combine(root, TempFiles.PrintPrefix + "1-young"));
        CardPdf.PrintPath("card.pdf", root);
        Assert.False(Directory.Exists(old.FullName));
        Assert.True(Directory.Exists(young.FullName));
    }

    [Fact]
    public void The_exit_handler_is_added_once_however_many_copies_are_made()
    {
        string root = TestHome.NewFolder("r76-hook");
        for (int i = 0; i < 3; i++)
        {
            CardPdf.PrintPath("card.pdf", root);
            SynthViewModel.BrowserPath("List.html", root);
        }
        Assert.Equal(1, Volatile.Read(ref TempFiles.Hooks));
        TempFiles.Clear(root);
        Assert.Empty(Directory.GetDirectories(root));
    }

    [Fact]
    public void The_privacy_page_lists_prints_and_browser_copies_and_every_rows_keys_are_in_English()
    {
        var row = Assert.Single(PrivacyInventory.Items, i => i.Id == "prints");
        Assert.Equal(PrivacySection.Stored, row.Section);
        Assert.Equal(EntryLink.TempRoot, row.Where!(new Ogive.Core.Store.SideStore(TestHome.NewFolder("r76-page"))));
        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Root(), "src", "Ogive", "Lang", "en.json")))!;
        foreach (var item in PrivacyInventory.Items)
        {
            Assert.True(en.ContainsKey(item.NameKey), $"{item.Id}: {item.NameKey}");
            Assert.True(en.ContainsKey(item.WhatKey), $"{item.Id}: {item.WhatKey}");
        }
        Loc.Use("en");
        Assert.Contains("print", Loc.T("PrivacyPage.PrintsWhat"));
        Assert.Contains("browser", Loc.T("PrivacyPage.PrintsWhat"));
    }

    // ── PRIV-P3 / PRIV-P4 ────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_open_data_and_link_rows_have_texts_of_their_own()
    {
        var items = PrivacyInventory.Items;
        var openIn = items.Single(i => i.Id == "open-in");
        var openOut = items.Single(i => i.Id == "open-out");
        var link = items.Single(i => i.Id == "link");
        Assert.Equal("PrivacyPage.OpenInWhat", openIn.WhatKey);
        Assert.Equal("PrivacyPage.OpenOutWhat", openOut.WhatKey);
        Assert.Equal(PrivacySection.GoesOut, link.Section);
        Assert.Equal(("PrivacyPage.Link", "PrivacyPage.LinkWhat"), (link.NameKey, link.WhatKey));
        foreach (var it in new[] { openIn, openOut, link })
            Assert.Single(items, i => i.WhatKey == it.WhatKey);
        Assert.Contains("ShellViewModel.YourData.cs:YourData.PickFolder", openIn.Sources);
        Assert.Contains("ShellViewModel.YourData.cs:YourData.PickFolder", openOut.Sources);
        Loc.Use("en");
        string outText = Loc.T("PrivacyPage.OpenOutWhat");
        foreach (var word in new[] { "settings", "GMP's user tables", "GPS", "every profile" }) Assert.Contains(word, outText);
        Assert.Contains("browser", Loc.T("PrivacyPage.LinkWhat"));
    }

    [Fact]
    public void The_new_keys_are_in_every_language_as_one_block_with_no_advice_words()
    {
        var banned = new Regex(@"\b(safe|best|recommend\w*|optimal|ideal)\b|CUP|GRT", RegexOptions.IgnoreCase);
        var files = Directory.GetFiles(Path.Combine(Root(), "src", "Ogive", "Lang"), "*.json");
        Assert.Equal(27, files.Length);
        foreach (var f in files)
        {
            var keys = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(f))!;
            var order = keys.Keys.ToList();
            int at = order.IndexOf(NewKeys[0]);
            Assert.True(at >= 0, $"{Path.GetFileName(f)} has no {NewKeys[0]}");
            Assert.Equal(NewKeys, order.Skip(at).Take(NewKeys.Length));
            foreach (var k in NewKeys)
            {
                Assert.False(string.IsNullOrWhiteSpace(keys[k]), $"{Path.GetFileName(f)}: {k}");
                if (Path.GetFileName(f) == "en.json") Assert.False(banned.IsMatch(keys[k]), k);
                else Assert.DoesNotMatch(@"\bGRT\b|\bCUP\b", keys[k]);
            }
        }
    }

    // ── A8 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Ogive/cast.json.damaged-20261208-060000", true)]
    [InlineData("Ogive/data/equipment.json.too-big-20261208-060000", true)]
    [InlineData("Ogive/rifles.json.damaged-20261208-060000-2", true)]
    [InlineData("Ogive/rifles.json.outside-20261208-060000", true)]
    [InlineData("Ogive/Ogive.portable", true)]                 // A portable copy's marker and data
    [InlineData("Ogive/OgiveData/rifles.json", true)]
    [InlineData("Ogive/OgiveData/temp/Ogive-pictures/x.png", true)]
    [InlineData("Ogive/Ogive.dll", false)]
    [InlineData("Ogive/READ ME.txt", false)]
    [InlineData("Ogive/Lang/en.json", false)]
    public void The_package_refuses_the_stores_damaged_and_too_big_copies(string entry, bool refused)
    {
        string script = File.ReadAllText(Path.Combine(Root(), "packaging", "package.sh"));
        var m = Regex.Match(script, @"^bad=\$\(print -r -- ""\$list"" \| grep -i -E '([^']+)'\)", RegexOptions.Multiline);
        Assert.True(m.Success, "package.sh has no must-not line");
        Assert.Equal(refused, Regex.IsMatch(entry, m.Groups[1].Value, RegexOptions.IgnoreCase));
    }
}

/// <summary>A print from the tests goes to TestHome's folder. Alone (no other test runs beside it), as it
/// swaps the printer seam and counts the real temp folder.</summary>
[Collection("Language")]
public class Round76PrivacyPrintTests
{
    [Fact]
    public async Task With_TestHome_set_a_card_print_writes_nothing_in_the_real_temp_folder()
    {
        string pid = Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
        static string[] Mine(string dir, string pid) => Directory.Exists(dir)
            ? Directory.GetDirectories(dir, TempFiles.PrintPrefix + pid + "-*") : [];
        string real = Path.GetTempPath();
        string realOgive = Path.Combine(real, "Ogive-pictures");
        var before = Mine(real, pid).Concat(Mine(realOgive, pid)).ToHashSet();
        var printsBefore = Directory.Exists(TestHome.PrintRoot) ? Directory.GetDirectories(TestHome.PrintRoot).Length : 0;

        var (start, verb) = (CardPrinter.Start, CardPrinter.HasPrintVerb);
        using var shell = TestHome.Shell();
        try
        {
            Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
            shell.Canvas.Show(shell.Session!.RunNow());
            foreach (var n in Ogive.Core.Notes.List(shell.Session.Doc)) Ogive.Core.Notes.Delete(shell.Session.Doc, n.Id);
            shell.Host = new NoHost();
            string? printed = null;
            CardPrinter.HasPrintVerb = () => true;
            CardPrinter.Start = i => { printed = i.FileName; return true; };
            await shell.PrintCardAsync();
            Assert.False(shell.CardExtra.IsOpen);   // nothing to ask: straight to the printer
            await shell.CardWork;
            Assert.NotNull(printed);
            Assert.True(File.Exists(printed));
            Assert.StartsWith(Path.GetFullPath(TestHome.PrintRoot) + Path.DirectorySeparatorChar, Path.GetFullPath(printed!));
            Assert.Equal(printsBefore + 1, Directory.GetDirectories(TestHome.PrintRoot).Length);
        }
        finally { (CardPrinter.Start, CardPrinter.HasPrintVerb) = (start, verb); }
        var after = Mine(real, pid).Concat(Mine(realOgive, pid)).ToHashSet();
        Assert.Equal(before, after);
    }

    sealed class NoHost : Ogive.Features.Shell.IShellHost
    {
        public Task<IReadOnlyList<string>> PickOpenAsync() => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> PickSaveAsync(string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveTableAsync(string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveCardAsync(string suggestedName) => Task.FromResult<string?>(null);
        public void SaveCard(LoadCardModel card, string path, CardPaper paper) => throw new InvalidOperationException("not in this test");
        public Task CopyTextAsync(string text) => Task.CompletedTask;
        public void ApplyTheme(bool dark) { }
        public void ApplyMotion(bool on) { }
    }
}
