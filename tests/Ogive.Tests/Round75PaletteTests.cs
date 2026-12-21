using System.Globalization;
using System.Text;
using System.Text.Json;
using Avalonia.Input;
using Ogive.Core;
using Ogive.Features.Palette;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>The command palette. One command registry feeds the search box, the window's keys,
/// the toolbar and the keyboard sheet; the box finds a command by its title in any of the 27 languages with typos,
/// without accents, or by an English alias; recent commands come first; and a screen reader hears the count.</summary>
[Collection("Language")]
public class Round75PaletteTests
{
    static string Load(int i) => GmpLoads.Path_(GmpLoads.Examples[i]);

    static ShellViewModel LoadedShell()
    {
        var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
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

    // ── the match ─────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Réglages", "reglages")]
    [InlineData("ÉCHELLE", "echelle")]
    [InlineData("Ёлка", "елка")]
    [InlineData("Σκοπός", "σκοποσ")]
    [InlineData("Straße", "strasse")]
    [InlineData("ＡＢＣ１２３", "abc123")]
    [InlineData("Øl  —  Ærø", "ol aero")]
    [InlineData("Ładunek", "ladunek")]
    public void Folding_drops_accents_case_and_width(string text, string folded) => Assert.Equal(folded, FuzzyMatch.Fold(text));

    [Theory]
    [InlineData("Go to Ladder", "ladr")]          // a letter left out
    [InlineData("Go to Ladder", "laddre")]        // two swapped
    [InlineData("Go to Ladder", "lsdder")]        // one wrong
    [InlineData("Go to Ladder", "laddder")]       // one extra
    [InlineData("Switch to the dark theme", "drak thme")]
    [InlineData("Zur Leiter wechseln", "leitre")]
    [InlineData("Перейти к лестнице", "лесница")]
    [InlineData("Μετάβαση στη σκάλα", "σκαλα")]
    [InlineData("새 로드", "새 로드")]
    [InlineData("梯子へ移動", "梯子")]
    [InlineData("转到梯度表", "梯度")]
    [InlineData("Save as", "svas")]               // letters in order, as before
    public void A_typo_or_a_missing_accent_still_matches(string title, string query) => Assert.True(FuzzyMatch.Score(title, query) >= 0, query);

    [Theory]
    [InlineData("Go to Ladder", "lion")]
    [InlineData("Save", "zzz")]
    [InlineData("Go to Canvas", "x")]
    public void Unrelated_words_do_not_match(string title, string query) => Assert.True(FuzzyMatch.Score(title, query) < 0, query);

    [Fact]
    public void The_whole_title_ranks_before_a_typo_and_a_typo_before_letters_in_order()
    {
        int whole = FuzzyMatch.Score("Go to Ladder", "go to ladder");
        int typo = FuzzyMatch.Score("Go to Ladder", "go to laddre");
        int order = FuzzyMatch.Score("Go to Ladder", "gtl");
        Assert.Equal(0, whole);
        Assert.True(whole < typo && typo < order, $"{whole} {typo} {order}");
    }

    // ── every title, every language, with typos (fuzzed) ──────────────────────────────────────────────────────

    /// <summary>One typo of the kind a hand makes: a letter (a jamo in Korean) changed, left out, doubled or swapped
    /// with the next, in one word long enough to carry it. Made on the folded title, where one letter is one letter
    /// (ß is "ss" there, and a Korean syllable its jamo), so the typo is one edit.
    /// A slip that leaves a plain piece of other lines' words is no longer a typo of this one: "angre"
    /// with its r left out is "ange", written in "range" and "change", and the box rightly lists the lines that hold a
    /// query as written before any typo match, and shows 7. A slip written in that many other lines is passed over for
    /// the next (<paramref name="elsewhere"/>).</summary>
    static string? Typo(string title, Random random, Func<string, bool>? elsewhere = null)
    {
        for (int tries = 0; tries < 12; tries++)
            if (OneTypo(title, random) is var (typo, word) && typo != null && (elsewhere == null || !elsewhere(word!))) return typo;
        return null;
    }

    static (string? Typo, string? Word) OneTypo(string title, Random random)
    {
        var words = FuzzyMatch.Fold(title).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var fit = Enumerable.Range(0, words.Length).Where(i => words[i].All(char.IsLetter)
            && (words[i].Any(FuzzyMatch.IsCjk) ? words[i].Length >= 4 : words[i].Length >= 5)).ToList();
        if (fit.Count == 0) return (null, null);
        int w = fit[random.Next(fit.Count)];
        var chars = words[w].ToList();
        int at = random.Next(1, chars.Count - 1);   // not the first letter: a word is rarely mistyped at its start
        switch (random.Next(4))
        {
            case 0: chars[at] = chars[at + 1] != chars[at] ? chars[at + 1] : chars[0] != chars[at] ? chars[0] : 'q'; break;
            case 1: chars.RemoveAt(at); break;
            case 2: chars.Insert(at, chars[at]); break;
            default: (chars[at], chars[at + 1]) = (chars[at + 1], chars[at]); break;
        }
        words[w] = new string(chars.ToArray());
        return (string.Join(' ', words), words[w]);
    }

    /// <summary>How many lines the box shows (ShellViewModel.CommandLines).</summary>
    const int Shown = 7;

    /// <summary>A seed that is the same on every run and machine (string.GetHashCode is not).</summary>
    static int StableSeed(string s)
    {
        uint h = 2166136261;
        foreach (char c in s) h = (h ^ c) * 16777619;
        return (int)(h & 0x7fffffff);
    }

    static string NoAccents(string s) => new(s.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());

    [Fact]
    public void Every_command_is_found_in_every_language_typed_whole_without_accents_and_with_a_typo()
    {
        using var shell = LoadedShell();
        var missed = new List<string>();
        int tried = 0;
        try
        {
            foreach (var (code, _) in Loc.Languages)
            {
                Loc.Use(code);
                var lines = shell.Commands.Lines().ToList();
                var texts = lines.Select(l => (l.Item.Id, Words: l.Words.Prepend(l.Item.Title).Select(FuzzyMatch.Fold).ToList())).ToList();
                foreach (var line in lines)
                {
                    string title = line.Item.Title, id = line.Item.Id!;
                    var queries = new List<string> { title, title.ToUpper(Loc.Culture), NoAccents(title) };
                    // Each line draws its own typos (seeded from its language and id), so a command
                    // added elsewhere no longer changes every later line's typos; a slip that is written in another line
                    // is passed over (see Typo)
                    var random = new Random(StableSeed(code + "|" + id));
                    bool Elsewhere(string word) => texts.Count(t => t.Id != id && t.Words.Any(w => w.Contains(word, StringComparison.Ordinal))) >= Shown;
                    for (int n = 0; n < 2; n++) if (Typo(title, random, Elsewhere) is { } typo) queries.Add(typo);
                    foreach (var q in queries.Distinct())
                    {
                        tried++;
                        if (!Find(shell, q).Any(i => i.Id == id)) missed.Add($"{code}: \"{q}\" did not find \"{title}\"");
                    }
                }
            }
        }
        finally { Loc.Use("en"); }
        Assert.True(tried > 27 * 100 * 3, tried.ToString(CultureInfo.InvariantCulture));
        Assert.Empty(missed);
    }

    [Theory]
    [InlineData("de", "new ladder", "ladder")]
    [InlineData("fi", "export card", "card")]
    [InlineData("ja", "dark theme", "theme")]
    [InlineData("ru", "go to library", "library")]   // the English title counts too
    [InlineData("el", "keyboard shortcuts", "keys")]
    [InlineData("zh", "new ladder", "ladder")]
    [InlineData("ko", "exprot card", "card")]          // an English alias with a typo
    public void English_aliases_find_commands_in_any_language(string code, string query, string id)
    {
        using var shell = LoadedShell();
        try
        {
            Loc.Use(code);
            var items = Find(shell, query);
            Assert.Equal(id, items.First().Id);
        }
        finally { Loc.Use("en"); }
    }

    // ── recent commands ───────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_command_run_from_the_box_comes_first_next_time_in_its_own_group()
    {
        Loc.Use("en");
        using var shell = LoadedShell();
        shell.ShowPalette();
        shell.Palette.Query = "metric";
        var units = shell.Palette.Items.First(i => i.Id == "units");
        shell.Palette.Run(units);
        Assert.Equal("units", shell.Prefs.RecentCommands[0]);

        shell.ShowPalette();
        var first = shell.Palette.Items[0];
        Assert.Equal("units", first.Id);
        Assert.Equal(Loc.T("Commands.Recent"), first.Header);
        Assert.Equal(Loc.T("Shell.Actions"), shell.Palette.Items[1].Header);
        Assert.Single(shell.Palette.Items, i => i.Id == "units");   // not listed twice
        shell.Palette.Close();

        // a recent command goes a little ahead of an equal match
        for (int i = 0; i < 12; i++) shell.Prefs.RecentCommands.Insert(0, "x" + i);
        Assert.True(shell.Prefs.RecentCommands.Count > ShellViewModel.MaxRecentCommands);
        shell.ShowPalette();
        shell.Palette.Query = "seating depth";
        shell.Palette.Run(shell.Palette.Items.First(i => i.Id == "ladderSeating"));
        Assert.Equal(ShellViewModel.MaxRecentCommands, shell.Prefs.RecentCommands.Count);
        shell.ShowPalette();
        shell.Palette.Query = "ladder by";
        Assert.Equal("ladderSeating", shell.Palette.Items[0].Id);
        shell.Palette.Close();
    }

    [Fact]
    public void Recent_commands_are_a_new_prefs_key_and_every_other_key_stays_as_it_was()
    {
        string folder = TestHome.NewFolder("recent-commands");
        string file = Path.Combine(folder, "prefs.json");
        // a prefs.json from an earlier version: no RecentCommands
        var before = new Prefs { Theme = "light", Language = "fi", CardPaper = "letter", TourDone = true };
        before.Save(file);
        var old = JsonDocument.Parse(File.ReadAllBytes(file)).RootElement.EnumerateObject().Where(p => p.Name != "RecentCommands")
            .ToDictionary(p => p.Name, p => p.Value.GetRawText());
        var prefs = Prefs.Load(file);
        Assert.Equal(PrefsProblem.None, prefs.Problem);
        Assert.Empty(prefs.RecentCommands);
        prefs.RecentCommands.AddRange(["theme", "card", "key:Brass.Title"]);
        prefs.Save(file);
        var after = JsonDocument.Parse(File.ReadAllBytes(file)).RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetRawText());
        Assert.Equal(old.Keys.Order(), after.Keys.Where(k => k != "RecentCommands").Order());
        foreach (var (key, value) in old) Assert.Equal(value, after[key]);
        Assert.Equal(new[] { "theme", "card", "key:Brass.Title" }, Prefs.Load(file).RecentCommands);
    }

    // ── the registry, the keys and the sheet ──────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_key_of_the_map_runs_a_registered_command_and_no_two_lines_share_keys()
    {
        using var shell = TestHome.Shell();
        foreach (var k in CommandKeys.All) Assert.True(shell.Commands.Has(k.Id), k.Id);
        Assert.Equal(CommandKeys.All.Count, CommandKeys.All.Select(k => k.Chord).Distinct().Count());
        // the ids of the KeyMap, so rebindable keys can feed this map later
        var keyMapIds = new[] { "palette", "new", "open", "save", "saveAs", "close", "undo", "redo", "card", "canvas", "ladder", "measured", "library",
            "nextTab", "prevTab", "moveTabRight", "moveTabLeft", "pin", "units", "theme", "compare",
            "cartridge", "bullet", "powder" };   // GMP's picker keys
        Assert.Equal(keyMapIds.Order(), CommandKeys.All.Select(k => k.Id).Distinct().Order());
    }

    [Fact]
    public void Ctrl_K_belongs_to_the_palette_alone_and_runs_while_typing()
    {
        var k = Assert.Single(CommandKeys.All, k => k.Chord.Key == Key.K && !k.Chord.Shift);
        Assert.Equal("palette", k.Id);
        Assert.Equal("palette", CommandKeys.Find(Key.K, shift: false, control: true, command: true, typing: true, behindSheet: false)!.Id);
        // Ctrl+Shift+K is GMP's cartridge key now, no longer the palette with Shift let go
        Assert.Equal("cartridge", CommandKeys.Find(Key.K, shift: true, control: true, command: true, typing: false, behindSheet: false)!.Id);
        Assert.Null(CommandKeys.Find(Key.K, shift: false, control: false, command: false, typing: false, behindSheet: false));
    }

    [Fact]
    public void The_map_keeps_the_windows_old_rules()
    {
        CommandKey? F(Key key, bool shift = false, bool typing = false, bool behind = false, bool control = true, bool command = true) =>
            CommandKeys.Find(key, shift, control, command, typing, behind);
        Assert.Equal("new", F(Key.N, shift: true)!.Id);               // Shift let go when no key wants it
        Assert.Equal("redo", F(Key.Z, shift: true)!.Id);
        Assert.Equal("redo", F(Key.Y)!.Id);
        Assert.Null(F(Key.Z, typing: true));                          // the text box has its own undo
        Assert.Null(F(Key.U, typing: true));
        Assert.Equal("units", F(Key.U, behind: true)!.Id);            // units, theme and save run behind a sheet
        Assert.Equal("theme", F(Key.L, shift: true, behind: true)!.Id);
        Assert.Equal("saveAs", F(Key.S, shift: true, behind: true)!.Id);
        Assert.Null(F(Key.D1, behind: true));
        Assert.Null(F(Key.L));                                        // the theme wants Shift
        Assert.Equal("moveTabRight", F(Key.PageDown, shift: true)!.Id);
        Assert.Equal("nextTab", F(Key.PageDown, shift: true, typing: true)!.Id);
        Assert.Equal("nextTab", F(Key.Tab, command: false)!.Id);      // Ctrl+Tab is Control on the Mac too
        Assert.Null(F(Key.N, control: true, command: false));         // the Mac's Control+N is not ⌘N
        foreach (var key in new[] { Key.K, Key.N, Key.O, Key.S, Key.W, Key.D1, Key.D2, Key.D3, Key.D4, Key.PageDown, Key.PageUp })
            Assert.True(Shortcuts.RunsWhileTyping(key, false), key.ToString());
        foreach (var key in new[] { Key.Z, Key.Y, Key.D, Key.U, Key.P, Key.B })
            Assert.False(Shortcuts.RunsWhileTyping(key, false), key.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_keyboard_sheet_lists_every_line_of_the_map(bool mac)
    {
        Loc.Use("en");
        var lines = Shortcuts.Groups(mac).SelectMany(g => g.Lines).ToList();
        foreach (var k in CommandKeys.All.Where(k => k.OnSheet && !(mac && k.OffMacSheet)))
            Assert.Contains(lines, l => l.Keys.SequenceEqual(k.SheetKeys?.Invoke(mac) ?? k.Chord.Parts(mac)) && l.Text == Loc.T(k.Text));
    }

    [Fact]
    public void The_box_shows_every_commands_keys_and_reads_them_out()
    {
        Loc.Use("en");
        using var shell = LoadedShell();
        bool mac = OperatingSystem.IsMacOS();
        var items = Find(shell, "");
        foreach (var item in items.Where(i => i.Id != null && CommandKeys.Of(i.Id).Any()))
        {
            Assert.Equal(CommandKeys.TextOf(item.Id!, mac), item.Shortcut);
            Assert.Contains(Loc.F("Commands.Shortcut", item.Shortcut), item.ToString());
        }
        Assert.Equal(ShellViewModel.Key("N"), items.First(i => i.Id == "new").Shortcut);
        Assert.Equal(ShellViewModel.ShiftKey("S"), Find(shell, "save as").First(i => i.Id == "saveAs").Shortcut);
        Assert.DoesNotContain(items, i => i.Id == "palette");        // the box does not list itself
        Assert.Equal("?", Find(shell, Loc.T("Keys.Title")).First(i => i.Id == "keys").Shortcut);
    }

    [Fact]
    public void A_feature_adds_its_commands_with_one_line()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        int ran = 0;
        shell.Commands.AddFeature(g => [new PaletteItem("info", "Zephyr probe", "", "", g, () => ran++)]);
        var item = Find(shell, "zephr prob").First();               // typos and all
        Assert.Equal("Zephyr probe", item.Title);
        shell.ShowPalette();
        shell.Palette.Query = "zephyr";
        shell.Palette.RunSelected();
        Assert.Equal(1, ran);
        Assert.Equal(item.Id, shell.Prefs.RecentCommands[0]);
        // and a command of its own, run by id from a key, a button or the box
        bool on = false;
        shell.Commands.Add(new AppCommand("probe", "Shell.AboutOgive", "info", () => on = !on) { Title = () => "Quokka probe", Aliases = ["marsupial"] });
        Assert.Equal("probe", Find(shell, "marsupial").First().Id);
        Assert.True(shell.RunCommand("probe"));
        Assert.True(on);
        shell.Commands.For("probe").Execute(null);
        Assert.False(on);
        Assert.Throws<ArgumentException>(() => shell.Commands.Add(new AppCommand("probe", "Shell.AboutOgive", "info", () => { })));
    }

    [Fact]
    public void A_feature_line_keeps_one_id_in_every_language_where_its_title_is_its_own()
    {
        using var shell = LoadedShell();
        var ids = new Dictionary<string, HashSet<string>>();
        var codes = new[] { "en", "de", "ja", "ru", "ko", "el" };
        try
        {
            foreach (var code in codes)
            {
                Loc.Use(code);
                ids[code] = shell.Commands.Lines().Select(l => l.Item.Id!).ToHashSet();
            }
        }
        finally { Loc.Use("en"); }
        // a line's id is its title's key, found from the text in the language in use; where that language gives the
        // same words to several keys ("Hülse" is three keys in German), the id can differ (a known gap)
        var missing = new List<string>();
        int same = 0;
        foreach (var id in ids["en"].Where(id => id.StartsWith("key:", StringComparison.Ordinal)))
        {
            string key = id[4..];
            foreach (var code in codes.Skip(1))
            {
                var texts = Loc.Texts(code);
                if (!texts.TryGetValue(key, out var text) || texts.Count(t => t.Value == text) > 1) continue;
                if (ids[code].Contains(id)) same++;
                else missing.Add($"{code}: {id}");
            }
        }
        Assert.Empty(missing);
        Assert.True(same > 300, same.ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void The_count_is_said_as_the_list_changes()
    {
        Loc.Use("en");
        using var shell = LoadedShell();
        shell.ShowPalette();
        Assert.Equal(Loc.F("Commands.Count", shell.Palette.Items.Count), shell.Palette.CountText);
        shell.Palette.Query = "ladder";
        Assert.Equal($"Results: {shell.Palette.Items.Count}", shell.Palette.CountText);
        shell.Palette.Query = "qqqqqqqqqqqq";
        Assert.Equal("Results: 0", shell.Palette.CountText);
        shell.Palette.Close();
    }

    [Fact]
    public void The_toolbar_runs_the_registrys_commands()
    {
        Loc.Use("en");
        using var shell = LoadedShell();
        bool dark = shell.Dark;
        shell.ToggleThemeCommand.Execute(null);
        Assert.NotEqual(dark, shell.Dark);
        Assert.True(shell.RunCommand("theme"));
        Assert.Equal(dark, shell.Dark);
        shell.GoLadderCommand.Execute(null);
        Assert.Equal(Page.Ladder, shell.Page);
        shell.OpenPaletteCommand.Execute(null);
        Assert.True(shell.Palette.IsOpen);
        // a disabled command does not run: no tab to close without a load
        using var empty = TestHome.Shell();
        Assert.False(empty.RunCommand("close"));
        Assert.False(empty.RunCommand("canvas"));
        Assert.False(empty.RunCommand("no-such-command"));
    }
}
