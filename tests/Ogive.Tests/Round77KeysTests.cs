using System.Text.Json.Nodes;
using Avalonia.Input;
using Ogive.Core;
using Ogive.Features.Palette;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>Every key works where it is shown, the keyboard sheet lists every key, and a GMP
/// veteran finds GMP's tools by GMP's names in the search box. The Cancel-hiding focus tests are in
/// Round76KeysUiTests (they need a window).</summary>
[Collection("Language")]
public class Round77KeysTests
{
    static ShellViewModel LoadedShell()
    {
        var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        return shell;
    }

    static List<PaletteItem> Find(ShellViewModel shell, string query)
    {
        shell.ShowPalette();
        shell.Palette.Query = query;
        var items = shell.Palette.Items.ToList();
        shell.Palette.Close();
        return items;
    }

    // ── F11 and Ctrl+PgDn/PgUp on the keyboard sheet ─────────────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_sheet_lists_full_screen_and_every_tab_key(bool mac)
    {
        Loc.Use("en");
        var lines = Shortcuts.Groups(mac).SelectMany(g => g.Lines).ToList();
        Assert.Single(lines, l => l.Keys.SequenceEqual(["F11"]) && l.Text == Loc.T("Screens.FullScreen"));
        Assert.Single(lines, l => l.Keys.SequenceEqual(new CommandChord(Key.PageDown).Parts(mac)) && l.Text == Loc.T("Shell.NextTab"));
        Assert.Single(lines, l => l.Keys.SequenceEqual(new CommandChord(Key.PageUp).Parts(mac)) && l.Text == Loc.T("Shell.PreviousTab"));
        Assert.Single(lines, l => l.Keys.SequenceEqual(["Ctrl", "Tab"]) && l.Text == Loc.T("Shell.NextTab"));
        Assert.Single(lines, l => l.Keys.SequenceEqual(["Ctrl", "Shift", "Tab"]) && l.Text == Loc.T("Shell.PreviousTab"));
        // F11 is the full-screen key only in the View group, next to the other window keys
        var view = Shortcuts.Groups(mac).Single(g => g.Lines.Any(l => l.Text == Loc.T("Screens.FullScreen")));
        Assert.Contains(view.Lines, l => l.Text == Loc.T("Screens.NextWindow"));
    }

    [Fact]
    public void Every_tab_key_of_the_map_is_on_the_sheet()
    {
        // the rule (every OnSheet line of the map has a sheet line) now covers the tab keys too
        Assert.All(CommandKeys.All.Where(k => k.Id is "nextTab" or "prevTab"), k => Assert.True(k.OnSheet, k.Id + " " + k.Chord.Key));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Changed_tab_keys_show_the_users_own_keys_on_the_sheet(bool mac)
    {
        Loc.Use("en");
        var map = new KeyMap(new Dictionary<string, string> { ["nextTab"] = KeyMap.Entry("nextTab", [new KeyChord(Key.J, true)])! });
        var lines = Shortcuts.Groups(mac, map).SelectMany(g => g.Lines).ToList();
        Assert.Contains(lines, l => l.Keys.SequenceEqual(new KeyChord(Key.J, true).Parts(mac)) && l.Text == Loc.T("Shell.NextTab"));
        Assert.DoesNotContain(lines, l => l.Keys.SequenceEqual(new CommandChord(Key.PageDown).Parts(mac)));
    }

    // ── GMP's menu names in the search box ───────────────────────────────────────────────────────────────

    [Fact]
    public void The_from_gmp_datasheet_line_says_where_it_is_in_ogive()
    {
        Loc.Use("en");
        var lines = Shortcuts.FromGmp(false);
        Assert.Contains(lines, l => l.Text == Loc.T("KeysR77.FromGmpDatasheet"));
        Assert.DoesNotContain(lines, l => l.Text == Loc.T("Keys.FromGmpDatasheet"));
        Assert.Contains(Loc.T("Shell.YourEntries").TrimEnd('…'), Loc.T("KeysR77.FromGmpDatasheet"));
        Assert.Contains(Loc.T("Entries.Col.cippdf"), Loc.T("KeysR77.FromGmpDatasheet"));
    }

    public static TheoryData<string, string> Aliases => new()
    {
        { "datasheet", "datasheet" },
        { "caliber datasheet", "datasheet" },
        { "ballistic calculator", "key:Downrange.Title" },
        { "report designer", "key:Paper.ReportAction" },
    };

    [Theory]
    [MemberData(nameof(Aliases))]
    public void Gmp_menu_names_find_ogives_tool_first_in_every_language(string query, string id)
    {
        using var shell = LoadedShell();
        var missed = new List<string>();
        try
        {
            foreach (var (code, _) in Loc.Languages)
            {
                Loc.Use(code);
                var items = Find(shell, query);
                if (items.FirstOrDefault()?.Id != id) missed.Add($"{code}: \"{query}\" gave {items.FirstOrDefault()?.Id ?? "nothing"}");
            }
        }
        finally { Loc.Use("en"); }
        Assert.Empty(missed);
    }

    [Fact]
    public void Optimal_barrel_time_finds_the_barrel_time_view_and_explorer_first_in_every_language()
    {
        using var shell = LoadedShell();
        var missed = new List<string>();
        try
        {
            foreach (var (code, _) in Loc.Languages)
            {
                Loc.Use(code);
                var top = Find(shell, "optimal barrel time").Take(2).Select(i => i.Id).ToList();
                if (!top.Contains("barrelTime") || !top.Contains("key:Explorer.Title")) missed.Add($"{code}: {string.Join(", ", top)}");
            }
        }
        finally { Loc.Use("en"); }
        Assert.Empty(missed);
    }

    [Fact]
    public void The_aliases_are_english_words_added_to_the_lines()
    {
        using var shell = LoadedShell();
        Assert.Contains("ballistic calculator", shell.Commands.MoreAliases("key:Downrange.Title"));
        Assert.Contains("optimal barrel time", shell.Commands.MoreAliases("key:Explorer.Title"));
        Assert.Contains("report designer", shell.Commands.MoreAliases("key:Paper.ReportAction"));
        Assert.Empty(shell.Commands.MoreAliases("nothing"));
    }

    [Fact]
    public async Task The_datasheet_command_opens_your_entries_on_the_cartridges()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        await shell.OpenEntries("propellant");
        Assert.Equal("propellant", shell.Entries.Table);
        await shell.Entries.Close();
        Assert.True(shell.Commands.Run("datasheet", fromBox: true));
        for (int i = 0; i < 50 && !shell.Entries.IsOpen; i++) await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.True(shell.Entries.IsOpen);
        Assert.Equal("caliber", shell.Entries.Table);
    }

    // ── the words ─────────────────────────────────────────────────────────────────────────────────────────────

    static readonly string[] Block = ["KeysR77.FromGmpDatasheet", "KeysR77.DatasheetDetail"];

    [Fact]
    public void The_keys_words_are_one_block_in_every_language_found_by_its_first_key()
    {
        DirectoryInfo? d = new(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        string dir = Path.Combine(d!.FullName, "src", "Ogive", "Lang");
        var files = Directory.GetFiles(dir, "*.json");
        Assert.Equal(27, files.Length);
        var en = Read(Path.Combine(dir, "en.json"));
        foreach (var file in files)
        {
            var lang = Read(file);
            int first = lang.FindIndex(p => p.Key == Block[0]);
            Assert.True(first >= 0, Path.GetFileName(file));
            Assert.Equal(Block, lang.Skip(first).Take(Block.Length).Select(p => p.Key));
            foreach (var (key, text) in lang.Skip(first).Take(Block.Length))
            {
                Assert.False(string.IsNullOrWhiteSpace(text), Path.GetFileName(file) + " " + key);
                if (!file.EndsWith("en.json", StringComparison.Ordinal))
                    Assert.NotEqual(en.Single(p => p.Key == key).Text, text);   // no English placeholders
            }
        }

        static List<(string Key, string Text)> Read(string file) =>
            JsonNode.Parse(File.ReadAllText(file))!.AsObject().Select(p => (p.Key, Text: p.Value!.GetValue<string>())).ToList();
    }

    // ── The sheet's filter, Copy and Print ─────────────────────────────

    /// <summary>Ctrl and ⌘ answer to each other's names, and the box's example is the system's own Save,
    /// found on that system in every language.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ctrl_and_cmd_find_each_other_and_the_example_finds_Save_on_its_own_system(bool mac)
    {
        try
        {
            Loc.Use("en");
            var groups = Shortcuts.Groups(mac);
            string save = mac ? "⌘" : "Ctrl";
            foreach (var filter in new[] { "ctrl+s", "cmd+s", "control s", "command+s" })
            {
                var lines = Shortcuts.Filter(groups, filter).SelectMany(g => g.Lines).ToList();
                Assert.Contains(lines, l => l.Keys.Contains(save) && l.Keys.Contains("S"));
            }
            if (mac)   // the Mac's own Control keys still answer to "ctrl"
                Assert.Contains(Shortcuts.Filter(groups, "ctrl tab").SelectMany(g => g.Lines), l => l.Keys.Contains("Ctrl"));
            foreach (var code in Loc.Languages.Select(l => l.Code))
            {
                Loc.Use(code);
                string hint = Loc.T(mac ? "KeysR79.FilterHintMac" : "KeysR79.FilterHint");
                string example = mac ? "cmd+s" : "ctrl+s";
                Assert.Contains(example, hint);
                Assert.Contains(Shortcuts.Filter(Shortcuts.Groups(mac), example).SelectMany(g => g.Lines), l => l.Keys.Contains(save) && l.Keys.Contains("S"));
            }
        }
        finally { Loc.Use("en"); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_filter_finds_a_line_by_its_words_or_its_keys_and_keeps_the_rest_out(bool mac)
    {
        Loc.Use("en");
        var groups = Shortcuts.Groups(mac);
        int all = groups.Sum(g => g.Lines.Count);
        Assert.Same(groups, Shortcuts.Filter(groups, "  "));
        // by the keys, "+" or a space between them, the Mac's names too
        foreach (var filter in mac ? new[] { "cmd+s", "⌘ S", "command s" } : new[] { "ctrl+s", "Ctrl S", "control+s" })
        {
            var lines = Shortcuts.Filter(groups, filter).SelectMany(g => g.Lines).ToList();
            Assert.NotEmpty(lines);
            Assert.True(lines.Count < all, filter);
            Assert.All(lines, l => Assert.Contains("S", l.Keys));
        }
        // "s" alone is a key's name whole: not every line with an S in its words, nor every key with an S in its name
        Assert.All(Shortcuts.Filter(groups, "s").SelectMany(g => g.Lines), l => Assert.Contains("S", l.Keys));
        // by what a line does, case and accents aside
        var escape = Shortcuts.Filter(groups, "ESC").SelectMany(g => g.Lines).ToList();
        Assert.Contains(escape, l => l.Keys.Contains("Esc"));
        Assert.NotEmpty(Shortcuts.Filter(groups, "page up").SelectMany(g => g.Lines));
        Assert.NotEmpty(Shortcuts.Filter(groups, Loc.T("Shell.NextTab").ToUpperInvariant()).SelectMany(g => g.Lines));
        Assert.All(Shortcuts.Filter(groups, "zzqx").SelectMany(g => g.Lines), _ => Assert.Fail("a line for nonsense"));
        // a group's title finds all its lines
        var first = groups[0];
        Assert.Equal(first.Lines.Count, Shortcuts.Filter(groups, first.Title).First(g => g.Title == first.Title).Lines.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_sheet_names_the_helps_search_key(bool mac)
    {
        Loc.Use("en");
        var line = Shortcuts.Groups(mac).SelectMany(g => g.Lines).Single(l => l.Text == Loc.T("KeysR79.SearchHelp"));
        Assert.Equal(new[] { mac ? "⌘" : "Ctrl", "F" }, line.Keys);
    }

    [Fact]
    public void The_shell_filters_counts_and_hands_over_the_lines_shown_and_Esc_empties_the_filter_first()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        var host = new CopyHost();
        shell.Host = host;
        shell.ShowShortcuts();
        Assert.False(shell.ShortcutFiltered);
        Assert.Equal("", shell.ShortcutCount);
        int focused = 0;
        shell.FocusShortcutFilter += () => focused++;
        shell.StartShortcutFilter();
        Assert.Equal(1, focused);

        shell.ShortcutFilter = OperatingSystem.IsMacOS() ? "cmd+s" : "ctrl+s";
        int shown = shell.ShortcutsShown.Sum(g => g.Lines.Count(l => l.Keys.Count > 0));
        Assert.True(shell.ShortcutFiltered);
        Assert.Equal(Loc.F("KeysR79.Count", shown), shell.ShortcutCount);
        Assert.All(shell.ShortcutColumns.SelectMany(c => c.Groups), g => Assert.NotEmpty(g.Lines));
        shell.CopyShortcutsCommand.Execute(null);
        Assert.NotNull(host.Copied);
        var lines = host.Copied!.Split('\n');
        Assert.Equal(Loc.T("Keys.Title"), lines[0]);
        Assert.Equal(shell.ShortcutsText(), host.Copied);
        foreach (var l in shell.ShortcutsShown.SelectMany(g => g.Lines).Where(l => l.Keys.Count > 0))
            Assert.Contains(Format.Plain(l.Text) + "\t" + string.Join(" ", l.Keys), lines);
        Assert.Equal(Loc.T("KeysR79.Copied"), shell.Toast);

        shell.ShortcutFilter = "zzqx";
        Assert.True(shell.ShortcutsNone);
        Assert.Equal(Loc.T("KeysR79.None"), shell.ShortcutCount);
        Assert.Empty(shell.ShortcutColumns.SelectMany(c => c.Groups));
        host.Copied = null;
        shell.CopyShortcutsCommand.Execute(null);
        Assert.Null(host.Copied);
        shell.PrintShortcutsCommand.Execute(null);
        Assert.Equal(Loc.T("KeysR79.NothingToPrint"), shell.Toast);

        Assert.True(shell.Escape());
        Assert.True(shell.ShortcutsOpen);
        Assert.Equal("", shell.ShortcutFilter);
        Assert.True(shell.Escape());
        Assert.False(shell.ShortcutsOpen);
        // the filter is empty when the sheet opens again
        shell.ShortcutFilter = "tab";
        shell.ShowShortcuts();
        shell.ShortcutsOpen = false;
        Assert.Equal("", shell.ShortcutFilter);
    }

    sealed class CopyHost : IShellHost
    {
        public string? Copied;
        public Task<IReadOnlyList<string>> PickOpenAsync() => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> PickSaveAsync(string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveTableAsync(string suggestedName) => Task.FromResult<string?>(null);
        public Task CopyTextAsync(string text) { Copied = text; return Task.CompletedTask; }
        public Task<string?> PickSaveCardAsync(string suggestedName) => Task.FromResult<string?>(null);
        public void SaveCard(Ogive.Features.Card.LoadCardModel card, string path, Ogive.Features.Card.CardPaper paper) { }
        public void ApplyTheme(bool dark) { }
        public void ApplyMotion(bool on) { }
    }

    [Theory]
    [InlineData("en", false, Ogive.Features.Card.CardPaper.Letter)]
    [InlineData("de", false, Ogive.Features.Card.CardPaper.A4)]
    [InlineData("fi", true, Ogive.Features.Card.CardPaper.A4)]
    [InlineData("ru", false, Ogive.Features.Card.CardPaper.Letter)]
    [InlineData("ja", true, Ogive.Features.Card.CardPaper.A4)]
    public void The_printed_sheet_holds_every_line_and_key_on_its_pages(string code, bool mac, Ogive.Features.Card.CardPaper paper)
    {
        try
        {
            Loc.Use(code);
            var groups = Shortcuts.Groups(mac);
            string title = Loc.T("Keys.Title");
            var pages = ShortcutsPdf.PageTexts(title, groups, paper);
            var drawn = pages.SelectMany(p => p).ToList();
            foreach (var g in groups)
            {
                Assert.Contains(g.Title, drawn);
                foreach (var l in g.Lines)
                {
                    foreach (var k in l.Keys) Assert.Contains(k, drawn);
                    // the text may wrap: its words are drawn in order
                    Assert.Contains(Format.Plain(l.Text).Replace(" ", ""), string.Concat(drawn).Replace(" ", ""));
                }
            }
            foreach (var (bottom, height) in ShortcutsPdf.PageFits(title, groups, paper))
                Assert.True(bottom <= height, $"{code}: drawn to {bottom} on a page {height} high");
            var rows = ShortcutsPdf.Rows(groups);
            foreach (var (from, count) in ShortcutsPdf.Pages(title, rows, paper))
                Assert.False(rows[from + count - 1].Heading && from + count < rows.Count, $"{code}: a heading alone at a page's foot");
            var bytes = ShortcutsPdf.ToBytes(title, groups, paper);
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
            // a filtered sheet prints only its lines
            var one = Shortcuts.Filter(groups, mac ? "cmd+s" : "ctrl+s");
            Assert.Single(ShortcutsPdf.PageTexts(title, one, paper));
        }
        finally { Loc.Use("en"); }
    }
}
