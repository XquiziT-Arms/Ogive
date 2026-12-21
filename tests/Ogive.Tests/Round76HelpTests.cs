using System.Text.RegularExpressions;
using Ogive.Core;

namespace Ogive.Tests;

/// <summary>The help pages for the sheets to 75 and the glossary's bench words (WN5),
/// in all 27 languages.</summary>
[Collection("Language")]   // reads the languages: it must not run beside the ones that set them
public class Round76HelpTests
{
    static readonly string[] NewPages = ["bench", "gear", "atrange", "model", "yourfiles"];
    static readonly string[] NewTerms = ["cbto", "baseogive", "comparator", "bearing", "jump", "lots"];
    static readonly string[] TileKeys = ["LibraryTiles.PaperText", "LibraryTiles.MoveInText", "LibraryTiles.BarrelNoLoad"];
    static readonly Regex Banned = new(@"\b(safe|best|recommend|optimal|CUP|GRT)\b", RegexOptions.IgnoreCase);

    [Fact]
    public void Every_help_page_has_a_title_and_a_body_of_two_paragraphs_or_more_in_all_27_languages()
    {
        Assert.Equal(27, Loc.Languages.Count);
        foreach (var id in NewPages) Assert.Contains(HelpPages.All, p => p.Id == id);
        Assert.Equal(HelpPages.Safety, HelpPages.All[^1].Id);
        var english = Loc.Texts("en");
        foreach (var (code, _) in Loc.Languages)
        {
            var texts = Loc.Texts(code);
            foreach (var page in HelpPages.All.Where(p => !p.EnglishOnly))
            {
                Assert.True(texts.TryGetValue(page.TitleKey, out var title) && !string.IsNullOrWhiteSpace(title), $"{code}: {page.TitleKey}");
                Assert.True(texts.TryGetValue(page.BodyKey, out var body) && !string.IsNullOrWhiteSpace(body), $"{code}: {page.BodyKey}");
                Assert.True(body.Split("\n\n").Length >= 2, $"{code}: {page.BodyKey} has one paragraph");
            }
            foreach (var id in NewPages)
                Assert.True(english[$"Guide.{id}.Body"].Split("\n\n").Length == texts[$"Guide.{id}.Body"].Split("\n\n").Length, $"{code}: {id}'s paragraphs");
            foreach (var key in TileKeys)
                Assert.True(texts.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v), $"{code}: {key}");
        }
    }

    [Fact]
    public void Every_new_glossary_term_has_a_term_and_a_text_in_all_27_languages()
    {
        foreach (var id in NewTerms) Assert.NotNull(Glossary.ById(id));
        Assert.NotNull(Glossary.ById("lot"));   // the brass lot stays as it was
        var english = Loc.Texts("en");
        foreach (var (code, _) in Loc.Languages)
        {
            var texts = Loc.Texts(code);
            foreach (var id in NewTerms)
            {
                Assert.True(texts.TryGetValue($"Gloss.{id}.Term", out var term) && !string.IsNullOrWhiteSpace(term), $"{code}: Gloss.{id}.Term");
                Assert.True(texts.TryGetValue($"Gloss.{id}.Text", out var text) && !string.IsNullOrWhiteSpace(text), $"{code}: Gloss.{id}.Text");
                if (code != "en") Assert.NotEqual(english[$"Gloss.{id}.Text"], text);
            }
            Assert.NotEqual(texts["Gloss.lot.Term"], texts["Gloss.lots.Term"]);
        }
    }

    [Fact]
    public void The_english_help_gives_no_advice_and_says_the_numbers_are_estimates()
    {
        var en = Loc.Texts("en");
        foreach (var page in HelpPages.All.Where(p => !p.EnglishOnly))
            foreach (var key in new[] { page.TitleKey, page.BodyKey })
                Assert.False(Banned.IsMatch(en[key]), $"{key}: {Banned.Match(en[key]).Value}");
        foreach (var id in NewTerms)
            foreach (var key in new[] { $"Gloss.{id}.Term", $"Gloss.{id}.Text" })
                Assert.False(Banned.IsMatch(en[key]), $"{key}: {Banned.Match(en[key]).Value}");
        foreach (var key in TileKeys) Assert.False(Banned.IsMatch(en[key]), key);
        foreach (var id in NewPages)
        {
            string body = en[$"Guide.{id}.Body"];
            Assert.Contains("model estimate", body);
            Assert.Contains("never load advice", body);
            Assert.Contains("F1", body);
        }
        // the words the new sheets show are explained on their page
        Assert.Contains("CBTO", en["Guide.bench.Body"]);
        Assert.Contains("comparator offset", en["Guide.bench.Body"]);
        Assert.Contains("less the model", en["Guide.bench.Body"]);
        Assert.Contains("Measured less the model", en["Guide.model.Body"]);
        foreach (var chip in new[] { "Trust.Chip.Backed", "Trust.Chip.Partly", "Trust.Chip.NotYet" })
            Assert.Contains(en[chip], en["Guide.model.Body"]);
    }
}
