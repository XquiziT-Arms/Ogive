using System.Globalization;
using Grt.Core;
using Ogive.Core;
using Xunit;

namespace Ogive.Tests;

/// <summary>The words branch's wiring in code. A unit in a heading on the screen keeps its slash
/// and hyphen on one line (F3), and the soft hyphens the words put in long headings (F2) never reach a file or paper.</summary>
[Collection("Language")]
public sealed class Round76IntegTests
{
    [Theory]
    [InlineData("ft/s", "ft/⁠s")]
    [InlineData("m/s", "m/⁠s")]
    [InlineData("ft-lb", "ft-⁠lb")]
    [InlineData("bar", "bar")]
    public void A_unit_in_a_heading_on_the_screen_breaks_neither_at_its_slash_nor_at_its_hyphen(string unit, string whole)
    {
        Assert.Equal(whole, Format.Whole(unit));
        // the Downrange heading's own helper (2.0 access, U12) is the same
        Assert.Equal(whole, Ogive.Features.Downrange.DownrangeViewModel.Whole(unit));
        // and the word joiner is only for the screen: the plain label is what a file gets
        Assert.Equal(unit, Format.Whole(unit).Replace("⁠", ""));
    }

    [Fact]
    public void A_soft_hyphen_never_reaches_a_ladder_file()
    {
        try
        {
            Loc.Use("af");
            // af writes the load ratio "Ladings­verhouding" with a soft hyphen for the screen
            Assert.Contains('­', Loc.T("Ladder.CaseFill"));
            var sweep = LadderCsvTests.Sweep();
            string csv = LadderExport.Csv(sweep, UnitSet.Metric, "t", CultureInfo.InvariantCulture);
            Assert.Contains(Loc.T("Ladder.CaseFill").Replace("­", ""), csv);
            Assert.DoesNotContain('­', csv);
            Assert.DoesNotContain('­', LadderExport.Tabbed(sweep, UnitSet.Metric, "t", CultureInfo.InvariantCulture));
        }
        finally { Loc.Use("en"); }
        Assert.Equal("Mündungsdruck", Format.Plain("Mündungs­druck"));
    }

    /// <summary>A soft hyphen sits inside a word, between two letters: never at an end, beside a space or another one.</summary>
    [Fact]
    public void Every_soft_hyphen_in_the_language_files_sits_between_two_letters()
    {
        var bad = new List<string>();
        foreach (var (code, texts) in Review170WordsTests.Languages())
            foreach (var (key, text) in texts)
                for (int i = text.IndexOf('­'); i >= 0; i = text.IndexOf('­', i + 1))
                    if (i == 0 || i == text.Length - 1 || !char.IsLetter(text[i - 1]) || !char.IsLetter(text[i + 1]))
                        bad.Add($"{code} {key}");
        Assert.Empty(bad);
    }
}
