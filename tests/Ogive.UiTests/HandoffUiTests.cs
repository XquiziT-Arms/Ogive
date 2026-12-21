using Avalonia.Threading;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>A file handed over by a second start of Ogive opens as a tab in the running window,
/// waits while a question is open, and a crash from last time is told once, calmly, with Open folder.</summary>
public sealed class HandoffUiTests
{
    static void Settle() { for (int i = 0; i < 4; i++) Dispatcher.UIThread.RunJobs(); }

    static string Load(string name)
    {
        string path = Path.Combine(TestHome.NewFolder("handoff"), name);
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        return path;
    }

    [Fact]
    public void A_handed_over_load_opens_in_the_running_window()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 800 };
            window.Show();
            Settle();
            string path = Load("handed.grtload");
            Handoff.Receive(window, shell, [path]);
            Settle();
            Assert.Single(shell.Tabs);
            Assert.True(shell.HasLoad);
            Handoff.Receive(window, shell, [path]);   // the same file again shows its tab, no second one
            Settle();
            Assert.Single(shell.Tabs);
            window.Close();
        });
    }

    [Fact]
    public void A_file_that_is_not_a_load_gets_a_calm_word_and_a_load_that_will_not_open_does_too()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 800 };
            window.Show();
            Settle();
            Handoff.Receive(window, shell, [Path.Combine(TestHome.NewFolder("handoff"), "notes.txt")]);
            Settle();
            Assert.Equal(Loc.T("Shell.ThatIsntALoadFile"), shell.Toast);
            Assert.Empty(shell.Tabs);
            Handoff.Receive(window, shell, [Path.Combine(TestHome.NewFolder("handoff"), "gone.grtload")]);
            Settle();
            Assert.True(shell.ConfirmOpen);   // a failed open is the notice
            Assert.Equal(Loc.F("Shell.CouldntOpen0Because1", "gone.grtload", Loc.T("Common.Trouble.Gone")), shell.ConfirmTitle);
            shell.Answer("cancel");
            Assert.Empty(shell.Tabs);
            window.Close();
        });
    }

    [Fact]
    public void A_handed_over_load_waits_for_an_open_question()
    {
        HeadlessUi.RunAsync(async () =>
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 800 };
            window.Show();
            Settle();
            shell.SayProblem("A problem");   // opens the question box
            Settle();
            Assert.True(shell.ConfirmOpen);
            Handoff.Receive(window, shell, [Load("waiting.grtload")]);
            Settle();
            Assert.Empty(shell.Tabs);
            // A sign that the file came and waits (the toast shows over the question)
            Assert.True(shell.ToastOpen);
            Assert.Equal(Loc.F("Shell.FilesWaitingToOpen0", 1), shell.Toast);
            // It waits as long as the question stays open (it used to be dropped after a time)
            for (int i = 0; i < 15; i++) { await Task.Delay(100); Settle(); }
            Assert.Empty(shell.Tabs);
            shell.Answer("cancel");
            // the wait polls every 400 ms: wait for the tab itself (the ceiling only catches a wait that never ends)
            var end = DateTime.UtcNow.AddSeconds(20);
            while (shell.Tabs.Count == 0 && DateTime.UtcNow < end) { await Task.Delay(50); Settle(); }
            Assert.Single(shell.Tabs);
            window.Close();
        });
    }

    [Fact]
    public void A_handed_over_file_that_does_not_open_is_always_named_and_files_past_the_limit_are_counted()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 800 };
            window.Show();
            Settle();
            // a load and a file that is not one: the load opens, and the other is named (it used to vanish)
            Handoff.Receive(window, shell, [Load("good.grtload"), Path.Combine(TestHome.NewFolder("handoff"), "notes.txt")]);
            Settle();
            Assert.Single(shell.Tabs);
            Assert.True(shell.ConfirmOpen);
            Assert.Equal(Loc.F("Shell.CouldntOpen0ItDoesnt", "notes.txt"), shell.ConfirmTitle);
            shell.Answer("cancel");
            Settle();
            // a start that named more files than one hand-over carries: the ones left over are told
            Handoff.Receive(window, shell, new Handover([Path.Combine(TestHome.NewFolder("handoff"), "a.txt"), Path.Combine(TestHome.NewFolder("handoff"), "b.txt")], NotSent: 8));
            Settle();
            Assert.True(shell.ConfirmOpen);
            Assert.Equal(Loc.F("Shell.FilesCouldntBeOpened", 2), shell.ConfirmTitle);
            shell.Answer("cancel");
            Settle();
            Assert.True(shell.ConfirmOpen);
            Assert.Equal(Loc.F("Shell.TooManyFiles01", 8, SingleInstance.MaxPaths), shell.ConfirmTitle);
            shell.Answer("cancel");
            Settle();
            Assert.False(shell.ConfirmOpen);
            // nothing handed over (a start with no file): only the window comes forward
            Handoff.Receive(window, shell, new Handover([]));
            Settle();
            Assert.False(shell.ConfirmOpen);
            Assert.Single(shell.Tabs);
            window.Close();
        });
    }

    [Fact]
    public void A_crash_from_last_time_is_told_once_with_an_Open_folder_button()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 800 };
            window.Show();
            Settle();
            string folder = TestHome.NewFolder("crash");
            shell.SayCrashFromLastTime(folder);
            Settle();
            Assert.False(shell.ConfirmOpen);   // no report, nothing said

            CrashLog.Write(new InvalidOperationException("x"), folder, new DateTime(2026, 2, 3, 4, 5, 6));
            shell.SayCrashFromLastTime(folder);
            Settle();
            Assert.True(shell.ConfirmOpen);
            Assert.Equal(Loc.T("Shell.CrashNotice"), shell.ConfirmTitle);
            Assert.Equal(Loc.T("Shell.OpenCrashFolder"), shell.ConfirmPrimary);
            Assert.Equal(Loc.T("About.Close"), shell.ConfirmCancelText);
            shell.Answer("cancel");
            Settle();
            shell.SayCrashFromLastTime(folder);   // told once
            Settle();
            Assert.False(shell.ConfirmOpen);
            window.Close();
        });
    }
}
