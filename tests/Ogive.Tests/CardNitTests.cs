using Grt.Core;
using Ogive.Core;
using Ogive.Features.Card;
using Ogive.Features.Group;
using Xunit;

namespace Ogive.Tests;

/// <summary>Nits 17-20: the card's following pages (title, fit), an unnamed group's name and "and n more".</summary>
public sealed class CardNitTests
{
    static string Example => GmpLoads.Path_(GmpLoads.Examples[0]);

    static readonly string LongTitle = string.Join(" ", Enumerable.Repeat("Sierra MatchKing 6.5 Creedmoor Hodgdon H4350 ladder", 6));

    [Fact]
    public void A_following_pages_long_title_is_cut_before_its_continued_mark()
    {
        string mark = Loc.F("CardExtra.Continued", "\u0001");
        string before = mark[..mark.IndexOf('\u0001')], after = mark[(mark.IndexOf('\u0001') + 1)..];
        var lines = CardPdf.ContinuedTitle(LongTitle);
        Assert.Equal(2, lines.Count);
        string text = string.Join(" ", lines);
        Assert.StartsWith(before, text);
        Assert.EndsWith("…" + after, text);
        // a short title is left whole
        Assert.Equal([Loc.F("CardExtra.Continued", "Short")], CardPdf.ContinuedTitle("Short"));
    }

    [Fact]
    public void Every_page_of_the_card_fits_its_paper_even_with_a_long_title_and_four_boxes()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Example));
        var session = shell.Session!;
        var vm = new GroupViewModel { Prefs = new Prefs() };
        vm.Open(session, false);
        vm.NewSheetCommand.Execute(null);
        vm.Pick(0.5, 0.5, remove: false);
        for (int g = 1; g < 15; g++)                 // fifteen groups: one box on page 1, four on page 2
        {
            vm.AddGroupCommand.Execute(null);
            vm.Pick(0.2 + g * 0.04, 0.5, remove: false);
        }
        var doc = session.Doc;
        ShotGroups.SetShowInReport(doc, ShotGroups.Sheets(doc)[0].Id, true);
        shell.Canvas.Show(session.RunNow());
        var choices = CardExtras.GroupChoices(doc);
        var card = shell.LoadCard(false, true, new(null, new HashSet<string>(choices.Select(c => c.Key))))! with { Title = LongTitle };
        // a wordier language: the ES lines of the following page's boxes wrap
        var sg = card.ShotGroup!;
        card = card with { ShotGroup = sg with { Continued = sg.Continued.Select(b => b with { Lines = b.Lines.Select(l => l with { Es = l.Es + " " + l.Es + " " + l.Es }).ToList() }).ToList() } };
        Assert.Single(CardPdf.MorePages(card));
        foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
            foreach (var (needed, height) in CardPdf.PageFits(card, paper))
                Assert.True(needed <= height + 0.01, $"{paper}: a page needs {needed:0} of {height:0}");
    }

    [Fact]
    public void An_unnamed_group_has_the_same_name_on_the_card_as_in_the_save_sheet()
    {
        using var session = LoadSession.Open(Example);
        var vm = new GroupViewModel { Prefs = new Prefs() };
        vm.Open(session, false);
        vm.NewSheetCommand.Execute(null);
        vm.Pick(0.5, 0.5, remove: false);
        vm.AddGroupCommand.Execute(null);
        vm.Pick(0.6, 0.5, remove: false);
        var doc = session.Doc;
        var tab = ShotGroups.Sheets(doc)[0];
        var sheet = tab.Sheet with { Groups = tab.Sheet.Groups.Select(g => g with { Name = "" }).ToList() };
        Assert.True(ShotGroups.Write(doc, tab.Id, sheet));
        ShotGroups.SetShowInReport(doc, tab.Id, true);
        var choices = CardExtras.GroupChoices(doc);
        var card = CardExtras.ShotGroup(doc, false)!;
        Assert.Equal(2, card.Lines.Count);
        Assert.Equal(Loc.F("Group.GroupName", 2), card.Lines[1].Name);
        Assert.EndsWith(card.Lines[1].Name, choices[1].Text);
    }
}
