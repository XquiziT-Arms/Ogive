using System.Reflection;
using System.Text.RegularExpressions;
using Avalonia.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Privacy;
using Ogive.Core.Store;
using Ogive.Features.Learn;
using Ogive.Features.Privacy;
using Ogive.Features.Shell;
using Ogive.Features.Transfer;
using Xunit;

namespace Ogive.Tests;

/// <summary>Every sheet lands on a help page that names it, the help names the key the user has
/// now, Second opinion has a Library tile and Cases only one (N1), the help says where crash reports go, and the privacy
/// page and the move sheet say the drive in portable mode (N4).</summary>
[Collection("Language")]   // reads and sets the language: it must not run beside the ones that set it
public class Round77HelpTests
{
    /// <summary>The block of the keys: appended last in every language file, in this order.</summary>
    static readonly string[] NewKeys =
    [
        "HelpR77.NoKey", "HelpR77.start.Yours", "HelpR77.inputs.Assists", "HelpR77.inputs.BoreJump", "HelpR77.tools.Fit",
        "HelpR77.files.Card", "HelpR77.ifstops.Crash", "HelpR77.database.Entries", "HelpR77.database.Bnp1", "HelpR77.atrange.Group",
        "HelpR77.model.Synth", "HelpR77.SecondNoLoad", "HelpR77.Privacy.IntroPortable", "HelpR77.Privacy.StoredNamePortable",
        "HelpR77.Privacy.StoredCapsPortable", "HelpR77.Privacy.TempWhatPortable", "HelpR77.Transfer.WriteTextPortable",
    ];
    static readonly Regex Banned = new(@"\b(safe|best|recommend\w*|optimal|ideal)\b|CUP|GRT", RegexOptions.IgnoreCase);
    static readonly Regex Token = new(@"\{\{[^{}]*\}\}");

    static string Lang(string code) => Path.Combine(Round76PrivacyTests.Root(), "src", "Ogive", "Lang", code + ".json");

    [Fact]
    public void The_new_keys_are_one_block_at_the_end_of_every_language_file_in_the_same_order()
    {
        var en = Loc.Texts("en");
        foreach (var (code, _) in Loc.Languages)
        {
            var keys = Regex.Matches(File.ReadAllText(Lang(code)), "^  \"([^\"]+)\":", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();
            int at = keys.IndexOf(NewKeys[0]);
            Assert.True(at >= 0, $"{code}: no {NewKeys[0]}");
            Assert.Equal(NewKeys, keys.Skip(at).Take(NewKeys.Length).ToArray());   // the block, whole and in order (later blocks may follow)
            var texts = Loc.Texts(code);
            foreach (var key in NewKeys)
            {
                Assert.False(string.IsNullOrWhiteSpace(texts[key]), $"{code}: {key}");
                Assert.False(Regex.IsMatch(texts[key], @"\bGRT\b|CUP"), $"{code}: {key}");
                Assert.Equal(Token.Matches(en[key]).Select(m => m.Value).Order(), Token.Matches(texts[key]).Select(m => m.Value).Order());
                if (code != "en" && key != "HelpR77.Privacy.StoredCapsPortable") Assert.NotEqual(en[key], texts[key]);
            }
        }
        foreach (var key in NewKeys) Assert.False(Banned.IsMatch(en[key]), $"{key}: {Banned.Match(en[key]).Value}");
    }

    /// <summary>Every token in any text names a KeyMap command or a text that is there, so no page can show it raw.</summary>
    [Fact]
    public void Every_token_names_a_key_command_or_a_text_that_is_there()
    {
        int seen = 0;
        foreach (var (code, _) in Loc.Languages)
            foreach (var (key, text) in Loc.Texts(code))
                foreach (var (kind, arg) in HelpFill.Tokens(text))
                {
                    seen++;
                    if (kind == "key") Assert.True(KeyMap.Command(arg) != null, $"{code}: {key}: no command {arg}");
                    else if (kind == "t") Assert.True(Loc.Texts(code).ContainsKey(arg), $"{code}: {key}: no text {arg}");
                    else Assert.Equal("crashfolder", kind);
                }
        Assert.True(seen > 27 * 10, "the tokens are found at all");
    }

    /// <summary>A page names the key the user set, and a command with none, or a name that is no command, reads
    /// "no key" and never the token.</summary>
    [Fact]
    public void A_key_token_names_the_rebound_key_and_never_shows_raw()
    {
        Loc.Use("en");
        try
        {
            using var shell = TestHome.Shell();
            string before = shell.KeyHint("pin");
            Assert.NotEqual("", before);
            shell.SetKeys("pin", [new KeyChord(Key.J, true)]);
            string now = shell.KeyHint("pin");
            Assert.NotEqual(before, now);
            Assert.Equal($"Pin with {now}.", HelpFill.Fill("Pin with {{key:pin}}.", shell.KeyHint));
            Assert.Equal($"Pin with {now}.", HelpFill.Fill("Pin with {key:pin}.", shell.KeyHint));   // the single-braced form too

            // the help page itself, opened from the shell, names the new key
            shell.OpenHelp("start");
            Assert.True(shell.Learn.IsOpen);
            Assert.Contains(shell.Learn.Paragraphs, p => p.Contains(now));
            Assert.DoesNotContain(shell.Learn.Paragraphs, p => p.Contains("{{") || p.Contains("{key:"));
            shell.Learn.Close();

            shell.SetKeys("pin", []);
            Assert.Equal("", shell.KeyHint("pin"));
            Assert.Equal($"Pin with {Loc.T("HelpR77.NoKey")}.", HelpFill.Fill("Pin with {{key:pin}}.", shell.KeyHint));
            Assert.Equal(Loc.T("HelpR77.NoKey"), HelpFill.Fill("{{key:no-such-command}}", shell.KeyHint));
            Assert.Equal(Loc.T("HelpR77.NoKey"), HelpFill.Fill("{{key:pin}}", _ => throw new InvalidOperationException()));
            Assert.Equal(Loc.T("HelpR77.NoKey"), HelpFill.Fill("{{key:pin}}", null));
            Assert.Equal("", HelpFill.Fill("{{t:No.Such.Key}}", null));
            Assert.Equal("plain {0} text", HelpFill.Fill("plain {0} text", null));   // no token: unchanged
            Assert.Equal(Loc.T("Yours.Title"), HelpFill.Fill("{{t:Yours.Title}}", null));
        }
        finally { Loc.Use("en"); }
    }

    /// <summary>Every extra paragraph is there, and in every language no page shows a token raw;
    /// the page on when Ogive stops says where crash reports are.</summary>
    [Fact]
    public void Every_page_fills_its_tokens_in_every_language_and_ifstops_names_the_crash_folder()
    {
        var learn = new LearnViewModel { CurrentLoad = () => null };
        try
        {
            foreach (var (code, _) in Loc.Languages)
            {
                Loc.Use(code);
                foreach (var page in HelpPages.All)
                {
                    foreach (var key in page.Extra) Assert.True(Loc.Texts(code).ContainsKey(key), $"{code}: {key}");
                    learn.Open(UnitSet.Metric, LearnViewModel.HelpTab, page: page.Id);
                    Assert.Equal(page.Id, learn.PageId);
                    Assert.Equal(page.Paragraphs.Count, learn.Paragraphs.Count);
                    foreach (var p in learn.Paragraphs)
                    {
                        Assert.False(p.Contains("{{") || p.Contains("}}"), $"{code}: {page.Id}: {p}");
                        Assert.False(Regex.IsMatch(p, @"\{(key|t):|\{crashfolder\}"), $"{code}: {page.Id}: {p}");
                    }
                    learn.Close();
                }
                learn.Open(UnitSet.Metric, LearnViewModel.HelpTab, page: HelpPages.IfStops);
                Assert.Contains(learn.Paragraphs, p => p.Contains(AppPaths.DataFolder) && p.Contains("crash-"));
                learn.Close();
            }
        }
        finally { Loc.Use("en"); }
    }

    /// <summary>Each sheet of 1.0 and Make it yours lands on the page whose extra paragraph names it.</summary>
    [Fact]
    public void The_sheets_of_1_0_land_on_the_page_that_names_them()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        var expect = new (string Sheet, string Page, string Extra)[]
        {
            ("Entry", HelpPages.Database, "HelpR77.database.Entries"), ("Entries", HelpPages.Database, "HelpR77.database.Entries"),
            ("BurnRate", HelpPages.Database, "HelpR77.database.Bnp1"), ("Bnp1List", HelpPages.Database, "HelpR77.database.Bnp1"),
            ("Jump", "inputs", "HelpR77.inputs.BoreJump"), ("Bore", "inputs", "HelpR77.inputs.BoreJump"),
            ("AssistPcd", "inputs", "HelpR77.inputs.Assists"), ("AssistCharge", "inputs", "HelpR77.inputs.Assists"),
            ("AssistStartPressure", "inputs", "HelpR77.inputs.Assists"), ("AssistTempCoeff", "inputs", "HelpR77.inputs.Assists"),
            ("AssistTail", "inputs", "HelpR77.inputs.Assists"),
            ("Synth", "model", "HelpR77.model.Synth"), ("Group", "atrange", "HelpR77.atrange.Group"),
            ("CardExtra", "files", "HelpR77.files.Card"), ("Yours", "start", "HelpR77.start.Yours"),
            ("Calib", "tools", "HelpR77.tools.Fit"), ("AutoFit", "tools", "HelpR77.tools.Fit"),
        };
        Assert.Null(shell.OpenSheetHelpPage);
        foreach (var (sheet, page, extra) in expect)
        {
            var vm = typeof(ShellViewModel).GetProperty(sheet, BindingFlags.Public | BindingFlags.Instance)!.GetValue(shell)!;
            var isOpen = vm.GetType().GetProperty("IsOpen")!;
            isOpen.SetValue(vm, true);
            try
            {
                Assert.Equal((sheet, page), (sheet, shell.OpenSheetHelpPage));
                Assert.Contains(extra, HelpPages.ById(page).Extra);
            }
            finally { isOpen.SetValue(vm, false); }
        }
        Assert.Null(shell.OpenSheetHelpPage);
    }

    /// <summary>The Library has one Cases tile and a Second opinion tile, so the count of tiles is the same.</summary>
    [Fact]
    public void The_Library_has_one_Cases_tile_and_a_Second_opinion_tile()
    {
        string xaml = File.ReadAllText(Path.Combine(Round76PrivacyTests.Root(), "src", "Ogive", "Features", "Library", "LibraryView.axaml"));
        Assert.Single(Regex.Matches(xaml, @"AutomationProperties\.Name=""\{l:T Cases\.Title\}"""));   // one tile named Cases
        Assert.Single(Regex.Matches(xaml, @"Command=""\{Binding OpenAllCasesCommand\}"""));
        Assert.DoesNotContain("OpenCasesFromLibraryCommand", xaml);
        Assert.Single(Regex.Matches(xaml, @"Command=""\{Binding OpenSecondOpinionTileCommand\}"""));
        Assert.Single(Regex.Matches(xaml, @"AutomationProperties\.Name=""\{l:T Second\.Title\}"""));
        var commands = Regex.Matches(xaml, @"<Button Classes=""o tile"" Command=""\{Binding (\w+)\}""").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(commands.Count, commands.Distinct().Count());
        Assert.Contains("OpenSecondOpinionTileCommand", commands);
        Assert.Contains("OpenAllCasesCommand", commands);
    }

    /// <summary>With no load open the tile says what it needs; with one it opens Second opinion.</summary>
    [Fact]
    public void The_Second_opinion_tile_needs_a_load()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        shell.SecondOpinion.RunWork = work => Task.FromResult(work());
        shell.OpenSecondOpinionTileCommand.Execute(null);
        Assert.False(shell.SecondOpinion.IsOpen);
        Assert.Equal(Loc.T("HelpR77.SecondNoLoad"), shell.Toast);
        Assert.Contains(Loc.T("Second.Title"), Loc.T("HelpR77.SecondNoLoad"));
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        shell.OpenSecondOpinionTileCommand.Execute(null);
        Assert.True(shell.SecondOpinion.IsOpen);
        shell.SecondOpinion.Close();
    }

    /// <summary>N4: in portable mode the privacy page says the drive; otherwise it says this computer as before.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_privacy_page_says_the_drive_in_portable_mode(bool portable)
    {
        Loc.Use("en");
        var store = new SideStore(TestHome.NewFolder("r77-privacy"));
        var vm = new PrivacyViewModel { Store = () => store, Portable = () => portable };
        vm.Open();
        Assert.Equal(Loc.T(portable ? "HelpR77.Privacy.IntroPortable" : "Privacy.Intro"), vm.Intro);
        Assert.Equal(Loc.T(portable ? "HelpR77.Privacy.StoredCapsPortable" : "Privacy.StoredCaps"), vm.StoredCaps);
        Assert.Equal(Loc.T(portable ? "HelpR77.Privacy.StoredNamePortable" : "Privacy.StoredName"), vm.StoredName);
        var temp = PrivacyInventory.Items.Single(i => i.Id == "temp");
        Assert.Equal(Loc.T(portable ? "HelpR77.Privacy.TempWhatPortable" : temp.WhatKey), vm.Stored.Single(r => r.Id == "temp").What);
        Assert.Contains("HelpR77.Privacy.TempWhatPortable", PrivacyInventory.Keys);
        if (portable)
        {
            Assert.DoesNotContain("this computer", vm.Intro + vm.StoredName + vm.Stored.Single(r => r.Id == "temp").What);
            Assert.Contains("OgiveData", vm.Stored.Single(r => r.Id == "temp").What);
        }
        else Assert.Equal(Loc.T("Privacy.Intro"), vm.Intro);
        vm.Close();
    }

    /// <summary>N4: the move sheet's line on what a move file takes says the drive in portable mode.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_move_sheet_says_the_drive_in_portable_mode(bool portable)
    {
        Loc.Use("en");
        var vm = new TransferViewModel();
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.IsPortable = portable;
        Assert.Equal(Loc.T(portable ? "HelpR77.Transfer.WriteTextPortable" : "Transfer.WriteText"), vm.WriteText);
        if (portable) Assert.Contains(nameof(TransferViewModel.WriteText), changed);
        Assert.NotEqual(Loc.T("Transfer.WriteText"), Loc.T("HelpR77.Transfer.WriteTextPortable"));
    }
}
