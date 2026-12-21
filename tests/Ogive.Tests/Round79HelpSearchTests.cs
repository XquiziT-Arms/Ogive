using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Learn;

namespace Ogive.Tests;

/// <summary>The help's search box finds a phrase on every help
/// page and in the glossary, in all 27 languages, accents and case aside; each hit names its page and marks the words;
/// a hit opens its page with every match marked; the count line says how many. Also the CBTO paragraph of the bench page.</summary>
[Collection("Language")]   // sets the language
public class Round79HelpSearchTests
{
    static readonly string[] BlockKeys =
    [
        "HelpR79.SearchHint", "HelpR79.SearchName", "HelpR79.SearchHelpText", "HelpR79.TooShort", "HelpR79.None", "HelpR79.Count",
        "HelpR79.InGlossary", "HelpR79.HitSpoken", "HelpR79.HitsName", "HelpR79.OpenInGlossary", "HelpR79.PaletteSearch",
        "HelpR79.PaletteSearchDetail", "HelpR79.bench.Cbto", "KeysR79.SearchHelp", "KeysR79.FilterHint", "KeysR79.FilterName",
        "KeysR79.FilterHelp", "KeysR79.Count", "KeysR79.None", "KeysR79.Copy", "KeysR79.CopyTip", "KeysR79.Copied", "KeysR79.Print",
        "KeysR79.PrintTip", "KeysR79.NothingToPrint",
    ];

    static readonly Regex Banned = new(@"\b(safe|safer|safely|best|recommend\w*|optimal|optimum|CUP|GRT|Classic)\b", RegexOptions.IgnoreCase);
    static readonly Regex Holes = new(@"\{\d\}");

    /// <summary>A word of the language's help to look for: the longest word of the first page's second paragraph.</summary>
    static string AWord(string text) =>
        Regex.Matches(text, @"\p{L}{5,}").Select(m => m.Value).OrderByDescending(w => w.Length).ThenBy(w => w, StringComparer.Ordinal).First();

    [Fact]
    public void Every_language_has_the_new_words_with_their_holes_and_none_left_in_English()
    {
        var en = Loc.Texts("en");
        foreach (var key in BlockKeys) Assert.False(string.IsNullOrWhiteSpace(en[key]), key);
        foreach (var (code, _) in Loc.Languages)
        {
            var texts = Loc.Texts(code);
            foreach (var key in BlockKeys)
            {
                Assert.True(texts.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v), $"{code}: {key}");
                Assert.Equal(Holes.Matches(en[key]).Select(m => m.Value).Order(), Holes.Matches(v!).Select(m => m.Value).Order());
                Assert.DoesNotContain('­', v!);
                // the longer texts are real translations (short ones such as "Ctrl+F" may read the same)
                if (code != "en" && en[key].Length > 30) Assert.NotEqual(en[key], v);
            }
            foreach (var key in new[] { "Gloss.cbto.Text", "Gloss.oal.Text" })
                Assert.Contains("BBTO", texts[key]);
        }
        foreach (var key in BlockKeys.Append("Gloss.cbto.Text").Append("Gloss.oal.Text"))
            Assert.False(Banned.IsMatch(en[key]), $"{key}: {Banned.Match(en[key]).Value}");
    }

    [Fact]
    public void A_word_of_the_help_is_found_in_every_language_and_every_hit_marks_it()
    {
        try
        {
            foreach (var (code, _) in Loc.Languages)
            {
                Loc.Use(code);
                var page = HelpPages.All[0];
                string word = AWord(HelpSearch.Filled(page, null)[1]);
                var hits = HelpSearch.Find(word);
                Assert.True(hits.Count > 0, $"{code}: nothing for '{word}'");
                Assert.Contains(hits, h => h.PageId == page.Id && h.Block == 1);
                foreach (var h in hits)
                {
                    Assert.Contains(h.Excerpt, p => p.Marked);
                    foreach (var p in h.Excerpt.Where(p => p.Marked))
                        Assert.Equal(0, CultureInfo.InvariantCulture.CompareInfo.Compare(p.Text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth));
                }
                // the same word upper-cased and without its accents is found as well
                string plain = Strip(word).ToUpper(Loc.Culture);
                Assert.Equal(hits.Count, HelpSearch.Find(plain).Count);
                Assert.True(HelpSearch.PageCount(hits) >= 1 && HelpSearch.PageCount(hits) <= hits.Count);
            }
        }
        finally { Loc.Use("en"); }
    }

    static string Strip(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    [Theory]
    [InlineData("fr", "Vitesse élevée à la bouche", "ELEVEE", 1)]
    [InlineData("de", "Über die Hülse und die Hulse", "hulse", 2)]
    [InlineData("ru", "Давление и ДАВЛЕНИЕ", "давление", 2)]
    [InlineData("pl", "Prędkość wylotowa", "PREDKOSC", 1)]
    [InlineData("sv", "Kulans längd och LANGD", "längd", 2)]
    [InlineData("cs", "Délka nábojnice", "NABOJNICE", 1)]
    [InlineData("en", "line\nbreak and line break", "line break", 2)]
    public void Case_accents_and_line_breaks_do_not_hide_a_match(string code, string text, string query, int count)
    {
        try
        {
            Loc.Use(code);
            var found = HelpSearch.Matches(text, query);
            Assert.Equal(count, found.Count);
            var marked = HelpSearch.Mark(text, query);
            Assert.Equal(text, string.Concat(marked.Select(p => p.Text)));
            Assert.Equal(count, marked.Count(p => p.Marked));
        }
        finally { Loc.Use("en"); }
    }

    [Fact]
    public void One_letter_is_too_short_but_one_Chinese_Japanese_or_Korean_character_is_enough()
    {
        Assert.False(HelpSearch.Enough("a"));
        Assert.False(HelpSearch.Enough("   "));
        Assert.True(HelpSearch.Enough("ab"));
        Assert.True(HelpSearch.Enough("弹"));
        Assert.True(HelpSearch.Enough("가"));
        Assert.Empty(HelpSearch.Find("a"));
        Assert.Equal("a b", HelpSearch.Clean("  a \t\n b "));
        // Ignorable characters alone (soft hyphens, combining accents, zero-width spaces) find nothing
        foreach (var q in new[] { "\u00AD\u00AD", "\u0301\u0301", "\u200B\u200B" })
        {
            Assert.Empty(HelpSearch.Matches("Any text at all", q));
            Assert.Empty(HelpSearch.Find(q));
        }
        try
        {
            foreach (var code in new[] { "zh", "ja", "ko" })
            {
                Loc.Use(code);
                string title = HelpPages.All[0].Title;
                string one = title.First(c => c > '⺀').ToString();
                Assert.NotEmpty(HelpSearch.Find(one));
            }
        }
        finally { Loc.Use("en"); }
    }

    [Fact]
    public void The_excerpt_is_cut_round_the_first_match_and_says_where_it_was_cut()
    {
        string text = string.Join(" ", Enumerable.Range(0, 80).Select(i => "word" + i)) + " target " + string.Join(" ", Enumerable.Range(0, 80).Select(i => "more" + i));
        var excerpt = HelpSearch.Excerpt(text, "target");
        Assert.Equal("…", excerpt[0].Text);
        Assert.Equal("…", excerpt[^1].Text);
        Assert.Single(excerpt, p => p.Marked && p.Text == "target");
        Assert.True(string.Concat(excerpt.Select(p => p.Text)).Length < 200);
        // nothing matches: the whole text, unmarked
        Assert.Equal(text, Assert.Single(HelpSearch.Excerpt(text, "absent")).Text);
    }

    [Fact]
    public void BBTO_finds_the_bench_page_and_the_glossary_entry_and_the_glossary_comes_last()
    {
        Loc.Use("en");
        var hits = HelpSearch.Find("bbto");
        Assert.Contains(hits, h => h.PageId == "bench" && !h.IsGlossary);
        var gloss = Assert.Single(hits, h => h.TermId == "cbto");
        Assert.Equal(HelpSearch.GlossaryIcon, gloss.Icon);
        int firstGlossary = hits.ToList().FindIndex(h => h.IsGlossary);
        Assert.All(hits.Skip(firstGlossary), h => Assert.True(h.IsGlossary));
        // a page whose title holds the words comes first
        var byTitle = HelpSearch.Find(HelpPages.All.Single(p => p.Id == "bench").Title);
        Assert.Equal("bench", byTitle[0].PageId);
    }

    [Fact]
    public void The_sheet_lists_the_hits_counts_them_and_opens_one_with_every_match_marked()
    {
        Loc.Use("en");
        var vm = new LearnViewModel();
        vm.Open(UnitSet.Metric, LearnViewModel.HelpTab);
        Assert.False(vm.HasQuery);
        Assert.Equal("", vm.HelpCount);
        Assert.Equal(Loc.F("HelpR79.SearchHint", LearnViewModel.SearchKey), vm.SearchHint);

        vm.HelpQuery = "c";
        Assert.True(vm.HasQuery);
        Assert.False(vm.Searching);
        Assert.Empty(vm.Hits);
        Assert.Equal(Loc.T("HelpR79.TooShort"), vm.HelpCount);

        vm.HelpQuery = "zzqxzzqx";
        Assert.True(vm.Searching);
        Assert.Empty(vm.Hits);
        Assert.Equal(Loc.T("HelpR79.None"), vm.HelpCount);

        vm.HelpQuery = "comparator";
        var hits = HelpSearch.Find("comparator");
        Assert.Equal(hits.Count, vm.Hits.Count);
        Assert.Equal(Loc.F("HelpR79.Count", hits.Count, HelpSearch.PageCount(hits)), vm.HelpCount);
        var first = vm.Hits[0];
        Assert.Equal(Loc.F("HelpR79.HitSpoken", first.Title, first.Hit.Plain), first.Spoken);
        Assert.Contains(vm.Hits, h => h.Hit.IsGlossary && h.Title == Loc.F("HelpR79.InGlossary", h.Hit.PageTitle));

        int? shown = null;
        vm.ShowBlock += b => shown = b;
        Assert.True(vm.OpenFirstHit());
        Assert.Equal(first.Hit.PageId, vm.PageId);
        Assert.Equal(first.Hit.Block, shown);
        Assert.Contains(vm.Marked[first.Hit.Block].Pieces, p => p.Marked);
        int matches = vm.Marked.Sum(m => m.Pieces.Count(p => p.Marked));
        Assert.Equal(vm.Paragraphs.Sum(p => HelpSearch.Matches(p, "comparator").Count), matches);

        // a glossary hit shows its entry on the page side, and the button opens it in the glossary
        vm.OpenHit(vm.Hits.First(h => h.Hit.IsGlossary));
        Assert.True(vm.ShowsTerm);
        Assert.Contains(vm.Marked[0].Pieces, p => p.Marked);
        vm.ShowShownTerm();
        Assert.True(vm.IsGlossaryTab);

        // Esc empties the box first, then lets the sheet close; an empty box marks nothing
        vm.StartSearch();
        Assert.True(vm.IsHelpTab);
        Assert.True(vm.EscapeSearch());
        Assert.Equal("", vm.HelpQuery);
        Assert.False(vm.Searching);
        Assert.DoesNotContain(vm.Marked.SelectMany(m => m.Pieces), p => p.Marked);
        Assert.False(vm.EscapeSearch());
    }

    [Fact]
    public void Ctrl_F_or_the_palette_opens_the_help_with_the_keys_in_its_search_box_and_Esc_empties_it_first()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        int focused = 0;
        shell.Learn.FocusSearch += () => focused++;
        shell.SearchHelp();
        Assert.True(shell.Learn.IsOpen);
        Assert.True(shell.Learn.IsHelpTab);
        Assert.Equal(1, focused);
        shell.Learn.HelpQuery = "seating";
        Assert.True(shell.Escape());
        Assert.True(shell.Learn.IsOpen);
        Assert.Equal("", shell.Learn.HelpQuery);
        Assert.True(shell.Escape());
        Assert.False(shell.Learn.IsOpen);
        // the palette finds the line by its words
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("HelpR79.PaletteSearch");
        Assert.Contains(shell.Palette.Items, i => i.Title == Loc.T("HelpR79.PaletteSearch"));
        shell.Palette.Close();
    }

    // ── the CBTO paragraph (GMP's rewritten CBTO passage, checked in Ogive's own words) ────────────────────────────

    [Fact]
    public void The_bench_page_explains_CBTO_with_BBTO_and_what_the_engine_reads()
    {
        Loc.Use("en");
        var bench = HelpPages.All.Single(p => p.Id == "bench");
        Assert.Contains("HelpR79.bench.Cbto", bench.Extra);
        string cbto = Loc.T("HelpR79.bench.Cbto");
        Assert.Contains(cbto, bench.Paragraphs);
        foreach (var fact in new[] { "BBTO", "comparator insert", "Show all inputs", "the case length, less the CBTO, plus the BBTO", "COAL",
                                     "effective case volume", "seating depth", "ogives differ" })
            Assert.Contains(fact, cbto);
        Assert.Contains(Loc.T("Kinds.One.projectile"), cbto);
        // the glossary says it too, and both inputs' tips open its entry
        var term = Glossary.ById("cbto")!;
        Assert.Contains(Fields.Cbto, term.Fields);
        Assert.Contains(Fields.Bbto, term.Fields);
        Assert.Same(term, Glossary.For(Fields.Bbto));
        Assert.Contains("plus the BBTO", Loc.T("Gloss.cbto.Text"));
        Assert.Contains("bullet length", Loc.T("Gloss.oal.Text"));
        // every language draws the paragraph after the bench page's own
        foreach (var (code, _) in Loc.Languages)
        {
            var texts = Loc.Texts(code);
            Assert.Contains("CBTO", texts["HelpR79.bench.Cbto"]);
            Assert.Contains("BBTO", texts["HelpR79.bench.Cbto"]);
            Assert.DoesNotContain("\n", texts["HelpR79.bench.Cbto"]);
        }
    }
}
