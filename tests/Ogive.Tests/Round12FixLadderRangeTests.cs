using Grt.Core;
using Ogive.Core;
using Ogive.Features.Ladder;
using Xunit;

namespace Ogive.Tests;

/// <summary>The ladder's From and To boxes refuse a value that is not a number and cap a huge one,
/// so no ladder step is rounded to the same number as its neighbour.</summary>
public sealed class Round12FixLadderRangeTests
{
    const string Brux = "003 Brux-01 284 Shehane 180 RL16-Lapua 8.5T.grtload";

    [Theory]
    [InlineData("1e308")]
    [InlineData("1e300")]
    [InlineData("99999999999999999999")]
    public void A_huge_from_or_to_is_capped(string text)
    {
        var ladder = new LadderViewModel { Post = a => a() };
        foreach (var box in new[] { ladder.From, ladder.To })
        {
            Assert.True(box.Commit(text));
            Assert.Equal(RangeValue.Largest, double.Parse(box.Text, Loc.Culture), 3);
        }
        ladder.From.Nudge(1e300);
        Assert.True(double.Parse(ladder.From.Text, Loc.Culture) <= RangeValue.Largest);
    }

    [Theory]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("NaN")]
    [InlineData("1e400")]
    public void A_from_or_to_that_is_not_a_finite_number_is_refused_and_left_as_it_was(string text)
    {
        var ladder = new LadderViewModel { Post = a => a() };
        foreach (var box in new[] { ladder.From, ladder.To })
        {
            string before = box.Text;
            var said = new List<string>();
            box.Refused = said.Add;
            Assert.False(box.Commit(text));
            Assert.Equal(before, box.Text);
            Assert.Single(said);
        }
    }

    [Fact]
    public void A_ladder_run_with_a_huge_range_returns()
    {
        using var session = LoadSession.Open(GmpLoads.Path_(Brux));
        var ladder = new LadderViewModel { Post = a => a() };
        ladder.Attach(session, UnitSet.Metric);
        ladder.From.Commit("1e308");
        ladder.To.Commit("1e308");
        ladder.RefreshNow();   // returns, whatever it shows
        Assert.True(ladder.From.Text.Length > 0);
    }
}
