using Avalonia.Threading;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>The shell says when macOS runs Ogive from its hidden copy, and once a run when the
/// settings could not be saved.</summary>
public sealed class Round81FixesUiTests
{
    static void Settle() { for (int i = 0; i < 4; i++) Dispatcher.UIThread.RunJobs(); }

    [Fact]
    public void The_hidden_copy_is_said_with_what_to_do_and_an_ordinary_start_says_nothing()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            shell.TellHiddenCopy(false);
            Assert.False(shell.ConfirmOpen);
            shell.TellHiddenCopy(true);
            Assert.True(shell.ConfirmOpen);
            Assert.Equal(Loc.T("Mac.Translocated"), shell.ConfirmTitle);
            Assert.Contains("Ogive.app", shell.ConfirmTitle);
            Assert.Contains("Loads", shell.ConfirmTitle);
        });
    }

    [Fact]
    public void Settings_that_could_not_be_saved_are_said_once()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            string folder = TestHome.NewFolder("r81-prefs-ui");
            string blocker = Path.Combine(folder, "a file");
            File.WriteAllText(blocker, "");
            string nowhere = Path.Combine(blocker, "under a file", "prefs.json");
            shell.Prefs.Save(nowhere);
            Settle();
            Assert.True(shell.ConfirmOpen);
            Assert.StartsWith("Your settings could not be saved: ", shell.ConfirmTitle);
            Assert.Contains("lost when Ogive closes", shell.ConfirmTitle);
            string first = shell.ConfirmTitle;
            shell.Answer("cancel");
            Settle();
            shell.Prefs.Save(nowhere);   // every click saves: one notice is enough
            Settle();
            Assert.False(shell.ConfirmOpen);
        });
    }
}
