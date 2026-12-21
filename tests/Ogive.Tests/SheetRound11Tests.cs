using System.Xml;
using Grt.Core;
using Ogive.Core;
using Xunit;

namespace Ogive.Tests;

/// <summary>Problems shown until closed and in calm words, questions with two
/// answers, the message at the foot timed by its length, and the details of Your entries.</summary>
public sealed class SheetRound11Tests
{
    [Fact]
    public async Task A_problem_opens_a_notice_with_only_Close_and_waits_behind_a_question()
    {
        using var shell = TestHome.Shell();
        var question = shell.ConfirmAsync("Question?", "", "Go on", "", null);
        shell.SayProblem("Couldn't save: first", new IOException("disk said no"));
        Assert.Equal("Question?", shell.ConfirmTitle);              // the question keeps the box
        shell.Answer("primary");
        Assert.True(question.IsCompleted);
        Assert.Equal("primary", await question);
        Assert.True(shell.ConfirmOpen);                              // then the problem
        Assert.Equal("Couldn't save: first", shell.ConfirmTitle);
        Assert.Equal("Details: disk said no", shell.ConfirmText);    // the system's text, as details only
        Assert.Equal("", shell.ConfirmPrimary);
        Assert.Equal("", shell.ConfirmSecondary);
        Assert.Equal("Close", shell.ConfirmCancelText);
        Assert.False(shell.ConfirmDanger);

        // a question asked while a problem shows comes first, and the problem returns after it
        var next = shell.ConfirmAsync("Another?", "", "Yes", "", "No", danger: true);
        Assert.Equal("Another?", shell.ConfirmTitle);
        Assert.Equal("No", shell.ConfirmCancelText);
        Assert.True(shell.ConfirmDanger);
        shell.Answer("cancel");
        Assert.True(next.IsCompleted);
        Assert.Equal("cancel", await next);
        Assert.Equal("Couldn't save: first", shell.ConfirmTitle);
        shell.Answer("cancel");
        Assert.False(shell.ConfirmOpen);

        shell.SayProblem("Plain");                                   // no exception: no details line
        Assert.Equal("Plain", shell.ConfirmSpoken);
        Assert.Equal("", shell.ConfirmText);
        Assert.True(shell.Escape());
        Assert.False(shell.ConfirmOpen);
    }

    [Fact]
    public void A_two_answer_question_has_no_Cancel_beside_its_No()
    {
        using var shell = TestHome.Shell();
        _ = shell.ConfirmAsync("Q", "T", "Delete", "", "Keep it", danger: true);
        Assert.Equal("Keep it", shell.ConfirmCancelText);
        Assert.Equal("", shell.ConfirmSecondary);
        Assert.True(shell.ConfirmDanger);
        shell.Answer("cancel");
        _ = shell.ConfirmAsync("Q", "T", "", "Set it anyway", null);  // the older form still has Cancel
        Assert.Equal("Cancel", shell.ConfirmCancelText);
        Assert.False(shell.ConfirmDanger);
        shell.Answer("cancel");
    }

    [Theory]
    [InlineData(typeof(UnauthorizedAccessException), false, "Denied")]
    [InlineData(typeof(FileNotFoundException), false, "Gone")]
    [InlineData(typeof(DirectoryNotFoundException), false, "Gone")]
    [InlineData(typeof(IOException), false, "Busy")]
    [InlineData(typeof(XmlException), false, "Damaged")]
    [InlineData(typeof(FormatException), false, "Damaged")]
    [InlineData(typeof(InvalidOperationException), false, "Damaged")]
    [InlineData(typeof(InvalidOperationException), true, "Calculation")]
    [InlineData(typeof(ArgumentOutOfRangeException), true, "Calculation")]
    [InlineData(typeof(NullReferenceException), false, "Other")]
    [InlineData(typeof(IOException), true, "Busy")]
    public void A_failure_is_named_in_calm_words_not_the_systems(Type kind, bool calculation, string expected)
    {
        var e = (Exception)Activator.CreateInstance(kind, "System text that must not show")!;
        Assert.Equal(expected, Trouble.Kind(e, calculation));
        Assert.Equal(expected, Trouble.Kind(new AggregateException(e), calculation));   // a task's wrapper
        string said = Trouble.Reason(e, calculation);
        Assert.NotEmpty(said);
        Assert.DoesNotContain("System text", said);
        Assert.DoesNotContain("Common.Trouble", said);              // the key is there in every language
    }

    [Theory]
    [InlineData("Copied", 2.5)]
    [InlineData("Saved the load card as /a/rather/long/folder/name/that/goes/on/6.5 Creedmoor 144 gr H4350.pdf", 4)]
    public void The_message_stays_longer_the_longer_it_is(string text, double atLeast)
    {
        var t = Ogive.Features.Shell.ShellViewModel.ToastTime(text).TotalSeconds;
        Assert.InRange(t, atLeast, 5);
        Assert.Equal(5, Ogive.Features.Shell.ShellViewModel.ToastTime(new string('x', 500)).TotalSeconds);
    }

    [Theory]
    [InlineData("1900-01-01", true)]
    [InlineData("1899-12-30", true)]
    [InlineData("1901-01-01", false)]
    [InlineData("2020-03-04", false)]
    public void A_date_of_1900_or_before_is_no_date_and_shows_empty(string stored, bool empty)
    {
        var x = EntryExtras.Of("caliber").Single(e => e.Column == "ciprevdate");
        string shown = EntryExtras.Show(x, stored, UnitSet.Metric);
        Assert.Equal(empty, shown.Length == 0);
    }

    [Fact]
    public async Task An_untouched_empty_date_keeps_its_stored_text_when_the_entry_is_saved()
    {
        using var shell = TestHome.Shell();
        shell.User.Add("caliber", DbEntry.Blank("caliber").With("cipname", "Test").With("ciprevdate", "1900-01-01"));
        await shell.OpenEntries("caliber");
        var view = shell.Entries;
        var date = view.Extras.Single(e => e.Extra.Column == "ciprevdate");
        Assert.Equal("", date.Text);
        var other = view.Extras.First(e => e.Extra.Kind == CaliberValueKind.Text && e.Extra.Column != "ciprevdate");
        other.Text = "changed";
        view.Save();
        Assert.False(view.HasProblem, view.Problem);
        Assert.Equal("1900-01-01", shell.User.Entries("caliber").Single().Get("ciprevdate"));
    }

    [Fact]
    public async Task A_new_entry_cannot_be_added_without_a_name_and_has_nothing_to_revert_to()
    {
        using var shell = TestHome.Shell();
        shell.User.Add("propellant", DbEntry.Blank("propellant").With("pname", "Mine").With("mname", "Maker"));
        await shell.OpenEntries("propellant");
        var view = shell.Entries;
        Assert.True(view.IsStored);
        await view.New();
        Assert.False(view.IsStored);                                 // Revert is hidden
        Assert.True(view.Dirty);
        Assert.False(view.CanSave);                                  // Add waits for a name
        view.Name = "Mine";
        view.Maker = "Maker";
        Assert.False(view.CanSave);                                  // a name that is taken
        view.Name = "Fresh";
        Assert.True(view.CanSave);
    }
}
