using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Screens;
using Ogive.Features.Shell;
using Page = Ogive.Features.Shell.Page;

namespace Ogive.Tests;

/// <summary>popped-out windows and the wall view in real (headless) windows. They show the open
/// load and change with it, close with the main window, take the keys in turn (Ctrl+F6), keep their places per monitor
/// setup (a made-up list of monitors), and come back on screen when a monitor goes.</summary>
public sealed class Round64ScreensUiTests
{
    static void Settle() { for (int i = 0; i < 4; i++) Dispatcher.UIThread.RunJobs(); }

    /// <summary>Puts the keys on the first stop of <paramref name="w"/>, as a click in that window does.</summary>
    static void KeysTo(Window w)
    {
        w.Activate();
        Settle();
        bool Inside() => w.FocusManager?.GetFocusedElement() is Visual v && w.IsVisualAncestorOf(v);
        if (!Inside())
        {
            var first = FocusManager.FindFirstFocusableElement(w) as InputElement;
            Assert.NotNull(first);
            first!.Focus();
            Settle();
        }
        Assert.True(Inside(), $"keys in {w.GetType().Name}: {w.FocusManager?.GetFocusedElement()} (first {FocusManager.FindFirstFocusableElement(w)})");
    }

    static void Until(Func<bool> done, int ms = 8000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (!done() && DateTime.UtcNow < end) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        Settle();
    }

    static ScreenInfo Screen(int x, int y, int w, int h, double scale = 1, bool primary = false) =>
        new(new PixelBox(x, y, w, h), new PixelBox(x, y, w, h - 40), scale, primary);

    static (MainWindow Window, ShellViewModel Shell) Start(string load = "000 6.5 CM 144 H4350.grtload")
    {
        Loc.Use("en");
        var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(GmpLoads.Path_(load)));
        var window = new MainWindow { DataContext = shell, Width = 1200, Height = 800 };
        window.Show();
        Settle();
        return (window, shell);
    }

    static void Close(MainWindow window, ShellViewModel shell)
    {
        window.Close();
        Settle();
        if (shell.ConfirmOpen) shell.Answer("secondary");
        Settle();
    }

    static IEnumerable<TextBlock> Texts(Visual root) => root.GetVisualDescendants().OfType<TextBlock>();

    [Fact]
    public void A_popped_out_tile_shows_the_open_load_and_changes_with_it()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell) = Start();
            using var _ = shell;
            var pop = window.PopOuts!;
            Assert.Same(pop, shell.PopOuts);
            pop.PopOut("canvas.numbers");
            Settle();
            var numbers = Assert.Single(pop.Windows);
            Assert.True(numbers.IsVisible);
            Assert.Equal(shell.Session!.Title, numbers.Model!.LoadTitle);
            Assert.Contains(shell.Session.Title, numbers.Title);
            Until(() => shell.Canvas.VelocityText.Length > 0 && Texts(numbers).Any(t => t.Text == shell.Canvas.VelocityText));
            string before = shell.Canvas.VelocityText;
            Assert.Contains(Texts(numbers), t => t.Text == before);
            // popping it out again brings the same window forward
            pop.PopOut("canvas.numbers");
            Assert.Single(pop.Windows);

            // the load changes: the window shows the new numbers
            shell.Session.SetBase(Fields.Charge, shell.Session.GetBase(Fields.Charge) * 0.97);
            Until(() => shell.Canvas.VelocityText != before && Texts(numbers).Any(t => t.Text == shell.Canvas.VelocityText));
            Assert.NotEqual(before, shell.Canvas.VelocityText);
            Assert.Contains(Texts(numbers), t => t.Text == shell.Canvas.VelocityText);

            // another load opens in a tab: the window follows it
            Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[1])));
            Settle();
            Assert.Equal(shell.Session!.Title, numbers.Model!.LoadTitle);

            // the theme follows the main window's
            shell.Dark = !shell.Dark;
            Settle();
            Assert.Equal(window.RequestedThemeVariant, numbers.RequestedThemeVariant);
            Close(window, shell);
            Assert.Empty(pop.Windows);
        });
    }

    [Fact]
    public void A_popped_out_ladder_runs_with_the_load_while_the_canvas_shows()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell) = Start();
            using var _ = shell;
            Assert.Equal(Page.Canvas, shell.Page);
            window.PopOuts!.PopOut("ladder.table");
            Until(() => shell.Ladder.Rows.Count > 0);
            Assert.NotEmpty(shell.Ladder.Rows);
            var table = Assert.Single(window.PopOuts.Windows);
            Until(() => Texts(table).Any(t => t.Text == shell.Ladder.Rows[0].Charge));
            Assert.Contains(Texts(table), t => t.Text == shell.Ladder.Rows[0].Charge);
            string first = shell.Ladder.Rows[0].Velocity;
            shell.Session!.SetBase(Fields.Ba, shell.Session.GetBase(Fields.Ba) * 1.05);
            // the shell runs the ladder only on its own page; the popped-out table asks for a run after a short pause
            Assert.True(window.PopOuts.Waiting);
            window.PopOuts.RunWaiting();
            Until(() => shell.Ladder.Rows.Count > 0 && shell.Ladder.Rows[0].Velocity != first);
            Assert.NotEqual(first, shell.Ladder.Rows[0].Velocity);
            Close(window, shell);
        });
    }

    [Fact]
    public void Closing_the_main_window_closes_every_popped_out_window_and_keeps_their_places()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell) = Start();
            using var _ = shell;
            var pop = window.PopOuts!;
            pop.PopOut("canvas.pressure");
            pop.PopOut("canvas.velocity");
            pop.ShowWall();
            Settle();
            var all = pop.Windows.ToList();
            Assert.Equal(3, all.Count);
            Assert.Equal(3, pop.Count);
            Close(window, shell);
            Assert.Empty(pop.Windows);
            Assert.All(all, w => Assert.False(w.IsVisible));
            Assert.Null(all[0].Shown);   // the tiles let go of the shell's view models
        });
    }

    [Fact]
    public void With_nothing_popped_out_the_service_runs_nothing_of_its_own()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell) = Start();
            using var _ = shell;
            var pop = window.PopOuts!;
            // a timer made with its tick starts at once: the ladder would then run with no ladder window open
            Assert.False(pop.Waiting);
            shell.Session!.SetBase(Fields.Charge, shell.Session.GetBase(Fields.Charge) * 0.97);
            Settle();
            Assert.False(pop.Waiting);
            Assert.Null(shell.Ladder.Sweep);
            Close(window, shell);
        });
    }

    [Fact]
    public void Closing_with_nothing_popped_out_leaves_prefs_json_alone()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell) = Start();
            using var _ = shell;
            string file = Prefs.DefaultFile;
            var before = File.Exists(file) ? File.GetLastWriteTimeUtc(file) : (DateTime?)null;
            shell.Prefs.WallTiles = ["ladder.chart"];   // a change in memory only: never saved by a close with no windows
            Close(window, shell);
            Assert.Equal(before, File.Exists(file) ? File.GetLastWriteTimeUtc(file) : null);
            Assert.DoesNotContain("ladder.chart", File.Exists(file) ? File.ReadAllText(file) : "");
        });
    }

    [Fact]
    public void Ctrl_F6_steps_the_keys_through_every_Ogive_window()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell) = Start();
            using var _ = shell;
            var pop = window.PopOuts!;
            // with no window popped out the key does nothing
            window.KeyPressQwerty(PhysicalKey.F6, RawInputModifiers.Control);
            window.KeyReleaseQwerty(PhysicalKey.F6, RawInputModifiers.Control);
            Settle();
            Assert.Same(window, pop.Current);
            pop.PopOut("canvas.pressure");
            pop.PopOut("canvas.burn");
            Settle();
            var (a, b) = (pop.Windows[0], pop.Windows[1]);
            pop.Step(window, back: false);
            Assert.Same(a, pop.Current);
            pop.Step(a, back: false);
            Assert.Same(b, pop.Current);
            pop.Step(b, back: false);
            Assert.Same(window, pop.Current);
            pop.Step(window, back: true);
            Assert.Same(b, pop.Current);
            // the keys themselves: Ctrl+F6 in the main window and in a popped-out one, Shift for the previous. Headless
            // takes every window as active and sends a key to the one focused control, wherever it is (a popped-out
            // window takes the keys on its first stop since the K7), so each press first puts the keys in the
            // window it is pressed in, as a click there would.
            KeysTo(window);
            window.KeyPressQwerty(PhysicalKey.F6, RawInputModifiers.Control);
            window.KeyReleaseQwerty(PhysicalKey.F6, RawInputModifiers.Control);
            Settle();
            Assert.Same(a, pop.Current);
            KeysTo(a);
            a.KeyPressQwerty(PhysicalKey.F6, RawInputModifiers.Control | RawInputModifiers.Shift);
            a.KeyReleaseQwerty(PhysicalKey.F6, RawInputModifiers.Control | RawInputModifiers.Shift);
            Settle();
            Assert.Same(window, pop.Current);
            // a minimised window comes back when it gets the keys
            b.WindowState = WindowState.Minimized;
            pop.Step(a, back: false);
            Assert.Same(b, pop.Current);
            Assert.Equal(WindowState.Normal, b.WindowState);
            // the search box offers the next window while one is popped out
            Assert.Contains(Shortcuts.Groups(false).SelectMany(g => g.Lines), l => l.Text == Loc.T("Screens.NextWindow"));
            Close(window, shell);
        });
    }

    [Fact]
    public void Places_are_kept_per_monitor_setup_and_a_lost_monitor_brings_the_window_back()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
            var laptop = Screen(0, 0, 1920, 1080, 1, primary: true);
            var big = Screen(1920, -200, 3840, 2160, 2);   // a 4K monitor at 200 %, right of the laptop and higher
            var screens = new FixedScreens(laptop, big);
            var main = new Window { Width = 1200, Height = 800, Position = new PixelPoint(100, 100) };
            main.Show();
            var pop = new ScreenWindows(main, shell, screens);
            shell.PopOuts = pop;

            // the first time: the middle of the other screen, sized for its scale
            pop.PopOut("canvas.pressure");
            Settle();
            var w = Assert.Single(pop.Windows);
            Assert.True(w.Position.X >= 1920, w.Position.ToString());
            var place = w.NormalPlace;
            Assert.True(ScreenFit.OnScreen(place, screens.All), place.ToString());
            Assert.Equal(1920 + (3840 - (int)Math.Round(900 * 2.0)) / 2, w.Position.X);

            // moved, then closed: kept under this setup
            w.Position = new PixelPoint(2500, 0);
            Settle();
            w.Close();
            Settle();
            string both = ScreenFit.SetupKey(screens.All);
            Assert.Equal(2500, ScreenFit.Recall(shell.Prefs.WindowPlaces, both, "canvas.pressure")!.X);

            // reopened on the same setup: where it was
            pop.PopOut("canvas.pressure");
            Settle();
            w = Assert.Single(pop.Windows);
            Assert.Equal(new PixelPoint(2500, 0), w.Position);

            // the big monitor is unplugged while the window is on it: it comes back on the laptop
            screens.All = [laptop];
            pop.Refit();
            Settle();
            Assert.True(w.Position.X < 1920, w.Position.ToString());
            Assert.True(ScreenFit.OnScreen(w.NormalPlace, screens.All), w.NormalPlace.ToString());
            w.Close();
            Settle();
            // on the laptop alone it is kept apart, and the two-monitor place is still there for when it comes back
            Assert.NotNull(ScreenFit.Recall(shell.Prefs.WindowPlaces, ScreenFit.SetupKey([laptop]), "canvas.pressure"));
            Assert.Equal(2500, ScreenFit.Recall(shell.Prefs.WindowPlaces, both, "canvas.pressure")!.X);

            // a kept place on a monitor that is gone never opens off screen
            ScreenFit.Remember(shell.Prefs.WindowPlaces, ScreenFit.SetupKey([laptop]), "canvas.velocity", new WindowPlace { X = 6000, Y = 3000, Width = 900, Height = 560 });
            pop.PopOut("canvas.velocity");
            Settle();
            w = Assert.Single(pop.Windows);
            Assert.True(ScreenFit.OnScreen(w.NormalPlace, [laptop]), w.NormalPlace.ToString());
            Assert.InRange(w.Position.X, 0, 1920 - 900);

            // one screen, nothing kept: a step down and right of the main window
            pop.PopOut("canvas.burn");
            Settle();
            var burn = pop.Find("canvas.burn")!;
            Assert.True(burn.Position.X > main.Position.X && burn.Position.Y > main.Position.Y, burn.Position.ToString());

            pop.CloseAll();
            pop.Dispose();
            main.Close();
            Settle();
        });
    }

    [Fact]
    public void A_window_closed_full_screen_comes_back_full_screen()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
            var screens = new FixedScreens(Screen(0, 0, 1920, 1080, 1, primary: true));
            var main = new Window { Width = 1200, Height = 800 };
            main.Show();
            var pop = new ScreenWindows(main, shell, screens);
            pop.ShowWall();
            Settle();
            var wall = pop.Find(ScreenTiles.WallId)!;
            wall.Model!.ToggleFullScreenCommand.Execute(null);
            Settle();
            Assert.Equal(WindowState.FullScreen, wall.WindowState);
            Assert.True(wall.Model.FullScreen);
            Assert.Equal(Loc.T("Screens.LeaveFullScreen"), wall.Model.FullScreenLabel);
            wall.Close();
            Settle();
            pop.ShowWall();
            Settle();
            wall = pop.Find(ScreenTiles.WallId)!;
            Assert.Equal(WindowState.FullScreen, wall.WindowState);
            pop.CloseAll();
            pop.Dispose();
            main.Close();
            Settle();
        });
    }

    [Fact]
    public void The_wall_shows_the_chosen_tiles_and_keeps_at_least_one()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell) = Start();
            using var _ = shell;
            var pop = window.PopOuts!;
            pop.ShowWall();
            Settle();
            var wall = pop.Find(ScreenTiles.WallId)!;
            Assert.True(wall.Model!.IsWall);
            Assert.Equal(Loc.T("Screens.Wall"), wall.Model.Heading);
            var grid = Assert.IsType<UniformGrid>(wall.Shown);
            Assert.Equal(ScreenTiles.WallDefault.Count, grid.Children.Count);
            Assert.Equal(2, grid.Columns);
            Assert.Equal(ScreenTiles.All.Count, wall.Model.Choices.Count);
            Assert.Equal(ScreenTiles.WallDefault, wall.Model.Choices.Where(c => c.IsOn).Select(c => c.Id));

            // a tile added and one taken away: kept in Ogive's preferences
            wall.Model.Choices.First(c => c.Id == "canvas.nodes").IsOn = true;
            wall.Model.Choices.First(c => c.Id == "canvas.numbers").IsOn = false;
            Settle();
            Assert.Equal(["canvas.pressure", "canvas.velocity", "canvas.nodes", "ladder.chart"], shell.Prefs.WallTiles);
            grid = Assert.IsType<UniformGrid>(wall.Shown);
            Assert.Equal(4, grid.Children.Count);

            // every tile off but one: the last one stays
            foreach (var c in wall.Model.Choices) c.IsOn = false;
            Settle();
            Assert.Single(wall.Model.Choices, c => c.IsOn);
            Assert.Single(shell.Prefs.WallTiles);
            Assert.Single(Assert.IsType<UniformGrid>(wall.Shown).Children);
            Close(window, shell);
        });
    }

    [Fact]
    public void Every_tile_pops_out_in_both_themes_and_says_when_no_load_is_open()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 800 };
            window.Show();
            Settle();
            var pop = window.PopOuts!;
            // no load: a tile that needs one says so; Your data's compare needs none
            pop.PopOut("canvas.pressure");
            pop.PopOut("yourdata.compare");
            Settle();
            Assert.Equal(Loc.T("Screens.NoLoad"), pop.Find("canvas.pressure")!.Model!.Note);
            Assert.Equal("", pop.Find("yourdata.compare")!.Model!.Note);
            Assert.Contains(Texts(pop.Find("yourdata.compare")!), t => t.Text == Loc.T("Screens.CompareEmpty") && t.IsEffectivelyVisible);
            // a load opens: the note goes
            Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
            Settle();
            Assert.Equal("", pop.Find("canvas.pressure")!.Model!.Note);
            pop.CloseAll();
            Settle();
            shell.SecondOpinion.RunWork = work => Task.FromResult(work());
            foreach (bool dark in new[] { false, true })
            {
                shell.Dark = dark;
                Settle();
                foreach (var tile in ScreenTiles.All)
                {
                    pop.PopOut(tile.Id);
                    Settle();
                    var w = pop.Find(tile.Id)!;
                    Assert.Equal(dark ? ThemeVariant.Dark : ThemeVariant.Light, w.ActualThemeVariant);
                    Assert.NotNull(w.Shown);
                    Assert.Equal(tile.Title, w.Model!.Heading);
                    w.Close();
                    Settle();
                }
            }
            // the second opinion window runs the models of its own and drops them when it closes
            pop.PopOut("second.compare");
            var opinion = pop.Opinion();
            opinion.Working.GetAwaiter().GetResult();
            Settle();
            Assert.True(opinion.HasResult);
            Assert.False(shell.SecondOpinion.IsOpen);   // the sheet in the main window is left as it was
            pop.Find("second.compare")!.Close();
            Settle();
            Assert.False(opinion.IsOpen);
            Close(window, shell);
        });
    }

    [Fact]
    public void The_words_change_with_the_language()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell) = Start();
            using var _ = shell;
            try
            {
                window.PopOuts!.PopOut("ladder.chart");
                Settle();
                var w = window.PopOuts.Find("ladder.chart")!;
                Assert.Equal("Ladder chart", w.Model!.Heading);
                Loc.Use("de");
                Settle();
                Assert.Equal(Loc.T("Screens.Tile.LadderChart"), w.Model.Heading);
                Assert.NotEqual("Ladder chart", w.Model.Heading);
                Assert.Contains(w.Model.Heading, w.Title);
            }
            finally
            {
                Loc.Use("en");
                Close(window, shell);
            }
        });
    }
}
