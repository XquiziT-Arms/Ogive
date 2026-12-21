using System.Reflection;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Learn;
using Xunit;

namespace Ogive.Tests;

/// <summary>Charlie's tribute to Gordon is a page of Ogive's own help, his words as GMP's
/// help/en/tribute.txt has them, in English in every language.</summary>
[Collection("Language")]
public class TributeHelpTests
{
    const string Title = "Charlie's tribute to Gordon";

    /// <summary>GMP's DokuWiki markup as Ogive's plain help pages hold it: the ====== heading line is a plain line,
    /// **bold** and [[link]] lose their marks (the link's address stays, in full), and a trailing \\ is a line break.</summary>
    static string Converted(string markup)
    {
        string t = markup.Replace("\r\n", "\n");
        t = Regex.Replace(t, @"^======\s*(.*?)\s*======[ \t]*$", "$1", RegexOptions.Multiline);
        t = Regex.Replace(t, @"\*\*(.+?)\*\*", "$1");
        t = Regex.Replace(t, @"\[\[([^\]|]+)\]\]", "$1");
        t = Regex.Replace(t, @"\\\\[ \t]*\n", "\n");
        return t.Trim();
    }

    static string GmpTribute => File.ReadAllText(Path.Combine(GmpLoads.Root, "help", "en", "tribute.txt"));

    [Fact]
    public void The_page_is_there_listed_and_sits_just_above_Safety()
    {
        var all = HelpPages.All;
        Assert.Equal(HelpPages.Tribute, all[^2].Id);
        Assert.Equal(HelpPages.Safety, all[^1].Id);
        Assert.Contains(new LearnViewModel().Pages, l => l.Id == HelpPages.Tribute && l.Title == Title);
    }

    [Fact]
    public void The_text_is_GMPs_tribute_word_for_word_after_the_markup_is_converted()
    {
        string expected = Converted(GmpTribute);
        var page = HelpPages.ById(HelpPages.Tribute);
        Assert.Equal(Title, page.Title);
        Assert.Equal(expected, Loc.Texts("en")[page.BodyKey]);
        Assert.Equal(expected.Split("\n\n"), page.Paragraphs);
        Assert.DoesNotContain("**", expected);
        Assert.DoesNotContain("[[", expected);
        Assert.DoesNotContain("\\\\", expected);
        // his signature with the date, a line break between them, and the three web addresses in full
        Assert.EndsWith("Charlie Sears\n2026/12/18", expected);
        Assert.Contains("28.12.1975 - 19.01.2022", expected);
        foreach (var url in new[] { "https://atariuptodate.de/en/authors/richard-gordon-faika-1053", "https://www.grtools.de/doku.php?id=start" })
            Assert.Contains(url, expected);
        Assert.Equal(Regex.Matches(GmpTribute, @"\[\[").Count, Regex.Matches(expected, @"https://").Count);
    }

    [Fact]
    public void Every_language_shows_the_same_English_page_and_the_language_files_do_not_repeat_it()
    {
        string body = Loc.Texts("en")[HelpPages.ById(HelpPages.Tribute).BodyKey];
        var learn = new LearnViewModel { CurrentLoad = () => null };
        try
        {
            Assert.Equal(27, Loc.Languages.Count);
            foreach (var (code, _) in Loc.Languages)
            {
                Loc.Use(code);
                var page = HelpPages.ById(HelpPages.Tribute);
                Assert.Equal(Title, page.Title);
                Assert.Equal(body.Split("\n\n"), page.Paragraphs);
                learn.Open(UnitSet.Metric, LearnViewModel.HelpTab, page: HelpPages.Tribute);
                Assert.Equal(HelpPages.Tribute, learn.PageId);
                Assert.Equal(Title, learn.PageTitle);
                Assert.Equal(body.Split("\n\n"), learn.Paragraphs);
                learn.Close();
                if (code != "en")
                {
                    Assert.False(Loc.Texts(code).ContainsKey(page.TitleKey), $"{code}: {page.TitleKey}");
                    Assert.False(Loc.Texts(code).ContainsKey(page.BodyKey), $"{code}: {page.BodyKey}");
                }
            }
        }
        finally { Loc.Use("en"); }
    }

    [Fact]
    public void The_help_search_finds_the_page_by_its_title_and_by_a_word_of_the_text()
    {
        Loc.Use("en");
        Assert.Contains(HelpSearch.Find("Atari").Select(h => h.PageId), id => id == HelpPages.Tribute);
        Assert.Contains(HelpSearch.Find("tribute to Gordon").Select(h => h.PageId), id => id == HelpPages.Tribute);
    }
}
