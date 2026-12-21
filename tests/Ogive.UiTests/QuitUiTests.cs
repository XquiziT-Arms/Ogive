using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>The OS's quit (Windows log off or shut down, the Mac's Quit, Cmd+Q, the Dock) goes
/// through <c>App.QuitAsked</c>, the handler the app hangs on <c>ShutdownRequested</c>. With unsaved work it holds
/// the request and asks; Cancel leaves a working window, Save writes the load and closes.</summary>
public sealed class QuitUiTests
{
    static void Settle() { for (int i = 0; i < 4; i++) Dispatcher.UIThread.RunJobs(); }

    static string Load(int i = 0)
    {
        string path = Path.Combine(TestHome.NewFolder("quit"), $"quit {i}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[i]), path);
        return path;
    }

    /// <summary>Avalonia's own desktop lifetime (never started, so it runs no loop of its own),
    /// with the app's wiring on it (<c>App.Wire</c>). Its <c>TryShutdown</c> raises the OS's quit request and, when
    /// nothing holds it, exits the way the app does.</summary>
    sealed class Lifetime(ClassicDesktopStyleApplicationLifetime real)
    {
        public ClassicDesktopStyleApplicationLifetime Real => real;
        /// <summary>How many tabs the shell still had when the request reached a handler after the app's own, and
        /// whether the app's handler held it.</summary>
        public int TabsAtRequest = -1;
        public bool HeldByApp;

        /// <summary>The app exits: the lifetime's own Exit event, raised as its shutdown raises it. (Its real shutdown
        /// would also end the dispatcher this headless session shares with the next test, so a request the app let
        /// through is stopped after the app's handler has seen it, and the exit is raised here.)</summary>
        public void Exit()
        {
            var field = typeof(ClassicDesktopStyleApplicationLifetime).GetField("Exit", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("the lifetime's Exit event is not where it was");
            (field.GetValue(real) as EventHandler<ControlledApplicationLifetimeExitEventArgs>)?.Invoke(real, new ControlledApplicationLifetimeExitEventArgs(0));
        }
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MainWindow, Lifetime> Lifetimes = new();

    static (ShellViewModel shell, MainWindow window) Start()
    {
        Loc.Use("en");
        var shell = TestHome.Shell();
        var window = new MainWindow { DataContext = shell, Width = 1200, Height = 800 };
        var life = new Lifetime(new ClassicDesktopStyleApplicationLifetime { ShutdownMode = Avalonia.Controls.ShutdownMode.OnExplicitShutdown });
        App.Wire(life.Real, window, shell);
        life.Real.ShutdownRequested += (_, e) =>   // after the app's handler
        {
            life.TabsAtRequest = shell.Tabs.Count;
            life.HeldByApp = e.Cancel;
            e.Cancel = true;   // the real shutdown would end the shared dispatcher; Exit() stands in for it
        };
        Lifetimes.Add(window, life);
        window.Show();
        Settle();
        return (shell, window);
    }

    static Lifetime Life(MainWindow window) => Lifetimes.TryGetValue(window, out var l) ? l : throw new InvalidOperationException();

    /// <summary>The OS asks to quit, through the handler <c>App.Wire</c> hung on the lifetime; true when it was held.</summary>
    static bool AskOs(MainWindow window)
    {
        var life = Life(window);
        Assert.False(life.Real.TryShutdown());   // stopped after the app's handler in every case (see Exit)
        Settle();
        return life.HeldByApp;
    }

    [Fact]
    public void The_OS_quit_with_an_unsaved_load_asks_and_Cancel_leaves_a_working_window()
    {
        HeadlessUi.Run(() =>
        {
            var (shell, window) = Start();
            using var _ = shell;
            string path = Load();
            Assert.True(shell.OpenPath(path));
            var s = shell.Session!;
            double charge = s.GetBase(Fields.Charge);
            s.SetBase(Fields.Charge, charge * 0.98);
            Assert.True(s.Changed);

            Assert.True(AskOs(window));                       // the OS's quit is held …
            Assert.True(shell.ConfirmOpen);                   // … and the person is asked
            Assert.Equal(Loc.F("Shell.SaveChangesTo0", s.Title), shell.ConfirmTitle);
            shell.Answer("cancel");
            Settle();

            // nothing was let go: the window, the tab, its edit, the database and the file handoff all still work
            Assert.True(window.IsVisible);
            Assert.Single(shell.Tabs);
            Assert.True(s.Changed);
            Assert.Equal(charge * 0.98, s.GetBase(Fields.Charge), 12);
            Assert.NotNull(s.RunNow());
            Handoff.Receive(window, shell, [Load(1)]);
            Settle();
            Assert.Equal(2, shell.Tabs.Count);
            // and the OS asking again asks again
            Assert.True(AskOs(window));
            Assert.True(shell.ConfirmOpen);
            shell.Answer("cancel");
            Settle();
            window.Close();   // the test's own close: answered by discarding below
            Settle();
            if (shell.ConfirmOpen) shell.Answer("secondary");
            Settle();
        });
    }

    [Fact]
    public void The_OS_quit_with_an_unsaved_load_and_Save_writes_it_and_closes()
    {
        HeadlessUi.Run(() =>
        {
            var (shell, window) = Start();
            using var _ = shell;
            string path = Load();
            Assert.True(shell.OpenPath(path));
            var s = shell.Session!;
            double charge = s.GetBase(Fields.Charge) * 0.98;
            s.SetBase(Fields.Charge, charge);
            byte[] before = File.ReadAllBytes(path);

            Assert.True(AskOs(window));
            Assert.True(shell.ConfirmOpen);
            shell.Answer("primary");                          // Save
            Settle();

            Assert.False(s.Changed);
            Assert.NotEqual(before, File.ReadAllBytes(path));
            using (var back = LoadSession.Open(path)) Assert.Equal(charge, back.GetBase(Fields.Charge), 9);
            Assert.False(window.IsVisible);                   // the window closed after the question
        });
    }

    /// <summary>A note being typed in a saved load (its box never left, so nothing is written
    /// yet) is unsaved work: the OS's quit asks, and Save writes the note into the file.</summary>
    [Fact]
    public void The_OS_quit_with_a_note_being_typed_asks_and_Save_writes_the_note()
    {
        HeadlessUi.Run(() =>
        {
            var (shell, window) = Start();
            using var _ = shell;
            string path = Load();
            Assert.True(shell.OpenPath(path));
            var s = shell.Session!;
            Ogive.Core.Notes.Add(s.Doc, "Range day", new DateOnly(2026, 12, 5));
            s.Save(path);
            Settle();
            Assert.False(s.Changed);
            shell.OpenNotes();
            Settle();
            shell.Notes.SelectCommand.Execute(shell.Notes.Rows.Last());
            shell.Notes.BodyText = "typed, the box never left";   // a draft: nothing written yet
            Assert.False(s.Changed);
            Assert.True(shell.MustAskToQuit);

            Assert.True(AskOs(window));                       // held …
            Assert.True(shell.ConfirmOpen);                   // … and asked, because closing the sheet wrote the note
            shell.Answer("primary");                          // Save
            Settle();
            Assert.False(window.IsVisible);
            using var back = LoadSession.Open(path);
            Assert.Contains(Ogive.Core.Notes.List(back.Doc), n => n.Title == "Range day" && n.Text == "typed, the box never left");
        });
    }

    [Fact]
    public void The_OS_quit_with_nothing_unsaved_goes_ahead_without_a_question()
    {
        HeadlessUi.Run(() =>
        {
            var (shell, window) = Start();
            using var _ = shell;
            Assert.True(shell.OpenPath(Load()));
            Assert.False(AskOs(window));
            Assert.False(shell.ConfirmOpen);
            Assert.Equal(1, Life(window).TabsAtRequest);      // not disposed by the request: Exit does that
            Assert.Single(shell.Tabs);
            window.Close();
            Settle();
            Life(window).Exit();                              // the app exits: now the shell is let go (App.Wire)
            Assert.Empty(shell.Tabs);
        });
    }
}
