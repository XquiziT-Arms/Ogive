using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Ogive.Core;
using Ogive.Design;
using Ogive.Features.Shell;
using Page = Ogive.Features.Shell.Page;

namespace Ogive.Tests;

/// <summary>Listeners that grew with every load, page or sheet shown. Each test repeats the
/// thing 200 times and counts what is still held.</summary>
public sealed class LeakTests
{
    static void Settle() { for (int i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs(); }

    /// <summary>The live heap, read after compacting collections. A plain full collection need not compact, and
    /// <c>GC.GetTotalMemory(true)</c> then counts the gaps left in the old generation: in the card test that rose about
    /// 0.9 MB a cycle, up to some 24 MB, and fell back whenever the collector chose to compact, so a baseline taken just
    /// after a compaction against a reading taken just before one crossed 20 MB with nothing kept. Heap
    /// dumps taken at the low and the high point held the same live bytes.</summary>
    static long Heap()
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        return GC.GetTotalMemory(false);
    }

    static void Collect() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); Settle(); }

    /// <summary>Runs the UI thread's jobs until <paramref name="task"/> ends (at most 30 s), rather than blocking the
    /// thread the task may need.</summary>
    static void Pump(Task task)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), "the work did not end in 30 s");
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(2);
        }
        task.GetAwaiter().GetResult();
        Settle();
    }

    /// <summary>A <c>{l:T}</c> text in an item template (Measured's rows, a sheet's lines) listened to Loc for good, so
    /// every row ever made stayed alive: 40 to 80 more listeners per load opened. Now a text listens only while its
    /// element is in the window.</summary>
    [Fact]
    public void Texts_in_rows_let_go_when_the_rows_go()
    {
        HeadlessUi.Run(() =>
        {
            using var shell = TestHome.Shell();
            Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0]), Page.Measured, quiet: true));
            Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[2]), Page.Measured, quiet: true));
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 800 };
            window.Show();
            try
            {
                var (a, b) = (shell.Tabs[0], shell.Tabs[1]);
                void Both() { shell.Activate(a, Page.Measured); Settle(); shell.Activate(b, Page.Measured); Settle(); }
                Both();
                Collect();
                int before = Loc.Observing;
                for (int i = 0; i < 100; i++) Both();   // 200 load switches, each one making Measured's rows again
                Collect();
                Assert.InRange(Loc.Observing, 0, before + 10);
            }
            finally { window.Close(); }
        });
    }

    sealed class Target(object target) : IServiceProvider, IProvideValueTarget
    {
        public object TargetObject => target;
        public object TargetProperty => TextBlock.TextProperty;
        public object? GetService(Type serviceType) => serviceType == typeof(IProvideValueTarget) ? this : null;
    }

    /// <summary>The other side of the fix: a text out of the window misses no change of language, it reads the one in
    /// use when it comes back.</summary>
    [Fact]
    public void A_text_out_of_the_window_comes_back_in_the_language_in_use()
    {
        HeadlessUi.Run(() =>
        {
            var host = new StackPanel();
            var window = new Window { Content = host, Width = 400, Height = 300 };
            window.Show();
            try
            {
                var text = new TextBlock();
                text[!TextBlock.TextProperty] = (Avalonia.Data.BindingBase)new TExtension("Shell.Saved").ProvideValue(new Target(text));
                Assert.Equal(Loc.T("Shell.Saved"), text.Text);           // the text from the start
                // counted by key: the UI tests run one at a time, but earlier tests' windows still let go of their texts
                // as the UI thread's jobs run here (the whole count fell by 6 during this test in a full run; kept)
                int idle = Loc.ObservingKey("Shell.Saved");
                host.Children.Add(text);
                Settle();
                Assert.Equal(idle + 1, Loc.ObservingKey("Shell.Saved"));
                Loc.Use("de");
                Assert.Equal(Loc.Texts("de")["Shell.Saved"], text.Text);
                host.Children.Remove(text);
                Settle();
                Assert.Equal(idle, Loc.ObservingKey("Shell.Saved"));      // out of the window: not held
                Loc.Use("fi");
                host.Children.Add(text);
                Settle();
                Assert.Equal(Loc.Texts("fi")["Shell.Saved"], text.Text);  // back: the language in use now
            }
            finally
            {
                Loc.Use("en");
                window.Close();
            }
        });
    }

    /// <summary>The main window listened to its shell once per DataContext given, and never stopped.</summary>
    [Fact]
    public void A_window_given_its_shell_again_listens_once()
    {
        HeadlessUi.Run(() =>
        {
            using var shell = TestHome.Shell();
            var window = new MainWindow { Width = 1200, Height = 800 };
            int Heard() => (typeof(CommunityToolkit.Mvvm.ComponentModel.ObservableObject)
                .GetField("PropertyChanged", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(shell) as Delegate)?.GetInvocationList().Count(d => ReferenceEquals(d.Target, window)) ?? 0;
            for (int i = 0; i < 200; i++) { window.DataContext = shell; window.DataContext = null; }
            window.DataContext = shell;
            Assert.Equal(1, Heard());
            window.DataContext = null;
            Assert.Equal(0, Heard());
        });
    }

    /// <summary>The card sheet, opened and closed again and again (its previews drawn in the background),
    /// leaves no listeners or live window objects behind; the card's picture view that once drew the PNG is gone.</summary>
    [Fact]
    public void The_card_sheet_opened_and_closed_leaves_nothing_behind()
    {
        HeadlessUi.Run(() =>
        {
            using var shell = TestHome.Shell();
            Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0]), Page.Measured, quiet: true));
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 800 };
            window.Show();
            try
            {
                // The sheet draws its previews on a pool thread; memory is counted only once that
                // work has ended, or a preview still being drawn counted as kept
                void Cycle()
                {
                    Pump(shell.SaveCardAsync());
                    Assert.True(shell.CardExtra.IsOpen);
                    Pump(shell.CardExtra.Previewing);
                    shell.CardExtra.Close();
                    Pump(shell.CardExtra.Previewing);
                }
                Cycle();
                Collect();
                int before = Loc.Observing;
                long mem = Heap();
                for (int i = 0; i < 60; i++) Cycle();
                Collect();
                Assert.Equal(before, Loc.Observing);
                long kept = Heap() - mem;
                Assert.True(kept < 20_000_000, $"the card sheet kept memory: {kept / 1e6:F1} MB after 60 cycles");
                Assert.Null(typeof(ShellViewModel).Assembly.GetType("Ogive.Features.Card.LoadCardView"));
            }
            finally { window.Close(); }
        });
    }
}
