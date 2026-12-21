using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Palette;
using Ogive.Features.Shell;
using Xunit;
using static Ogive.Tests.FocusTests;

namespace Ogive.Tests;

/// <summary>The chart's table scrolls from the keys and hands them on when it goes, the palette says
/// its moves and stars from the keys, a pop-out takes the keys, Cancel from Manual check leaves them somewhere, Tab
/// shows the ring on a one-control sheet, the sheets' X buttons say what they close, and GMP's picker keys.</summary>
public sealed class Round76KeysUiTests
{
    static RawInputModifiers Cmd => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    static void Key(Window w, PhysicalKey key, RawInputModifiers mods = RawInputModifiers.None)
    {
        w.KeyPressQwerty(key, mods);
        w.KeyReleaseQwerty(key, mods);
        Settle();
    }

    static IInputElement? Focused(Window w) => w.FocusManager!.GetFocusedElement();

    static bool Ring(object? c) => c is Control { } control && control.Classes.Contains(":focus-visible");

    static ManualChartModel Many => new(Enumerable.Range(0, 60).Select(i => new ManualPoint(40 + i * 0.1, 41 + i * 0.1, false)).ToList(), "gr")
    {
        PublishedName = "Published", ModelName = "Model estimate",
    };

    // ── K1, K2: the chart's table ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void K1_Tab_reaches_the_tables_scroller_which_scrolls_from_the_keys_and_K2_Show_as_chart_hands_the_keys_on()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            bool was = DrawnChart.TablesAlways;
            var chart = new ManualChart { Model = Many, Height = 220 };
            var after = new Button { Content = "After" };
            var window = new Window { Content = new StackPanel { Children = { chart, after } }, Width = 600, Height = 500 };
            window.Show();
            Settle();
            try
            {
                chart.ShowTable = true;
                Settle();
                var panel = chart.TablePanel!;
                var hide = panel.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("chart-table-hide"));
                var scroll = panel.GetVisualDescendants().OfType<ScrollViewer>().Single();
                hide.Focus(NavigationMethod.Tab);
                Press(window, Avalonia.Input.Key.Tab);
                Assert.Same(scroll, Focused(window));
                Assert.True(Ring(scroll));
                Assert.Equal("Chart as a table", AutomationProperties.GetName(scroll));
                Assert.True(scroll.Extent.Height > scroll.Viewport.Height);   // more rows than it shows
                Key(window, PhysicalKey.PageDown);
                double paged = scroll.Offset.Y;
                Assert.True(paged > 0);
                Key(window, PhysicalKey.End);
                Assert.True(scroll.Offset.Y > paged);
                Key(window, PhysicalKey.Home);
                Assert.Equal(0, scroll.Offset.Y);

                // K2: "Show as chart" while the table has the keys: they go to the next stop, with the ring
                chart.ShowTable = false;
                Settle();
                Assert.Null(chart.TablePanel);
                Assert.NotNull(Focused(window));
                Assert.Same(after, Focused(window));
                Assert.True(Ring(after));

                // from the chart's menu (Shift+F10 on the table): the same, once the menu has closed
                chart.ShowTable = true;
                Settle();
                scroll = chart.TablePanel!.GetVisualDescendants().OfType<ScrollViewer>().Single();
                scroll.Focus(NavigationMethod.Tab);
                Settle();
                Key(window, PhysicalKey.F10, RawInputModifiers.Shift);   // the menu from the keys
                if (chart.ContextMenu!.IsOpen != true) chart.ContextMenu.Open(chart);
                Settle();
                var item = Assert.IsType<MenuItem>(Assert.Single(chart.ContextMenu.Items));
                Assert.Equal("Show as chart", item.Header);
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                chart.ContextMenu.Close();
                Settle();
                Assert.Null(chart.TablePanel);
                Assert.Same(after, Focused(window));

                // no stop after the chart: the chart takes the keys itself, never nowhere
                window.Content = null;
                var alone = new ManualChart { Model = Many, Height = 220 };
                window.Content = alone;
                Settle();
                alone.ShowTable = true;
                Settle();
                alone.TablePanel!.GetVisualDescendants().OfType<ScrollViewer>().Single().Focus(NavigationMethod.Tab);
                alone.ShowTable = false;
                Settle();
                Assert.NotNull(Focused(window));
                Assert.Same(alone, Focused(window));
            }
            finally
            {
                DrawnChart.TablesAlways = was;
                window.Close();
            }
        });
    }

    // ── K5, K6: the palette ──────────────────────────────────────────────────────────────────────────────────────

    static readonly ReloadingDb NoLibrary = ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"));

    [Fact]
    public void K5_moving_the_palette_selection_says_the_lines_name_politely()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var (window, shell, _) = Start();
            using var _shell = shell;
            Key(window, PhysicalKey.K, Cmd);
            Assert.True(shell.Palette.IsOpen);
            Settle();
            var view = window.GetVisualDescendants().OfType<PaletteView>().Single();
            var moved = view.FindControl<TextBlock>("Moved")!;
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(moved));
            Assert.Equal("", moved.Text);
            Assert.True(shell.Palette.Items.Count > 1);
            Key(window, PhysicalKey.ArrowDown);
            Assert.Equal(1, shell.Palette.SelectedIndex);
            string second = shell.Palette.Items[1].ToString();
            Assert.Equal(second, shell.Palette.MovedText);
            Assert.Equal(second, moved.Text);
            Assert.Equal(second, AutomationProperties.GetName(moved));
            Key(window, PhysicalKey.ArrowUp);
            Assert.Equal(shell.Palette.Items[0].ToString(), moved.Text);
            shell.Palette.Query = "save";   // new lines: the count is said, the move text is cleared
            Settle();
            Assert.Equal("", moved.Text);
            window.Close();
        });
    }

    [Fact]
    public void K6_the_star_key_stars_and_unstars_the_chosen_picker_line_and_the_window_does_not_pin()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var user = new UserDb(TestHome.NewFolder("r76-userdb"));
            var prefs = Prefs.Load(Path.Combine(TestHome.NewFolder("r76-prefs"), "prefs.json"));
            var shell = new ShellViewModel(prefs, NoLibrary, TestHome.NewFolder("r76-loads"), user);
            using var _shell = shell;
            Assert.True(shell.OpenPath(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")));
            var (maker, _, lot) = UserEntries.Names("propellant", shell.Session!.Doc);
            UserEntries.Save(user, NoLibrary, "propellant", shell.Session.Doc, maker, "Alpha", lot);
            UserEntries.Save(user, NoLibrary, "propellant", shell.Session.Doc, maker, "Bravo", lot);
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 800 };
            window.Show();
            Settle();
            int pins = shell.Canvas.Pins.Count;

            shell.ShowPalette("propellant");
            Settle();
            Assert.True(shell.Palette.IsOpen);
            Assert.True(shell.Palette.SelectedHasStar);
            var view = window.GetVisualDescendants().OfType<PaletteView>().Single();
            var chip = view.FindControl<StackPanel>("StarKeys")!;
            Assert.True(chip.IsEffectivelyVisible);   // the footer shows the key
            Assert.Contains(chip.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == shell.Palette.StarKey);
            Assert.Contains(chip.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == Loc.T("Palette.StarKey"));

            int bravo = shell.Palette.Items.ToList().FindIndex(i => i.Title.Contains("Bravo"));
            while (shell.Palette.SelectedIndex != bravo) Key(window, PhysicalKey.ArrowDown);
            Key(window, PhysicalKey.D, Cmd);
            Assert.Equal([Favourites.PowderKey(maker, "Bravo")], prefs.FavPowders);
            Assert.True(shell.Palette.IsOpen);
            Assert.Contains("Bravo", shell.Palette.Items[shell.Palette.SelectedIndex].Title);   // still the chosen line
            Assert.True(shell.Palette.Items[shell.Palette.SelectedIndex].Starred);
            Key(window, PhysicalKey.D, Cmd);
            Assert.Empty(prefs.FavPowders);
            Assert.Equal(pins, shell.Canvas.Pins.Count);   // the window's pin never ran

            // a line with no star: the key does nothing, and still does not pin
            shell.Palette.Close();
            Settle();
            Key(window, PhysicalKey.K, Cmd);
            Assert.True(shell.Palette.IsOpen);
            Settle();
            Assert.False(shell.Palette.SelectedHasStar);
            Assert.False(chip.IsEffectivelyVisible);
            Key(window, PhysicalKey.D, Cmd);
            Assert.Equal(pins, shell.Canvas.Pins.Count);
            Assert.Empty(prefs.FavPowders);
            window.Close();
        });
    }

    // ── K7: a popped-out window takes the keys ─────────────────────────────────────────────────────────────────

    [Fact]
    public void K7_a_popped_out_window_puts_the_keys_on_its_first_stop_quietly_and_a_second_one_takes_them_too()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            Assert.True(shell.OpenPath(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")));
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 800 };
            window.Show();
            Settle();
            try
            {
                var pop = window.PopOuts!;
                pop.PopOut("canvas.pressure");
                Settle();
                var a = pop.Windows[0];
                Assert.True(Focused(a) is Visual inA && a.IsVisualAncestorOf(inA), "the popped-out window's first stop has the keys");
                Assert.False(Ring(Focused(a)), "no ring until Tab");
                pop.PopOut("canvas.burn");
                Settle();
                var b = pop.Windows[1];
                Assert.True(Focused(b) is Visual inB && b.IsVisualAncestorOf(inB), "the second window takes the keys too");
                // a window that had them once is not moved to its first stop again: stepping back to it finds them
                // where they were left in it
                pop.Step(b, back: true);
                Settle();
                Assert.Same(a, pop.Current);
                Assert.True(Focused(a) is Visual again && a.IsVisualAncestorOf(again), "the keys are in the window stepped to");
            }
            finally
            {
                window.Close();
                Settle();
                if (shell.ConfirmOpen) shell.Answer("secondary");
                Settle();
            }
        });
    }

    // ── K8: Manual check ▸ Powder calibration ▸ Cancel ───────────────────────────────────────────────────────────

    [Fact]
    public void K8_Cancel_on_the_calibration_question_from_Manual_check_leaves_the_keys_on_a_real_control()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var (window, shell, anchor) = Start();
            using var _shell = shell;
            var (open, close, view) = OpenSheet("manual", window, shell);
            Settle();
            Assert.True(open());
            Assert.True(Inside(window, view()));
            shell.Manual.OpenCalibration!();
            Settle();
            Assert.True(shell.ConfirmOpen);       // asked while Manual check is still open
            Assert.True(shell.Manual.IsOpen);
            shell.Answer("cancel");
            Settle();
            Assert.False(shell.ConfirmOpen);
            Assert.True(shell.Manual.IsOpen);
            var focused = Assert.IsAssignableFrom<Control>(Focused(window));
            Assert.True(focused.IsEffectivelyVisible && focused.IsAttachedToVisualTree());
            Assert.True(Inside(window, view()));  // the keys are back in Manual check
            close();
            Settle();

            // the window's anchor takes the keys when nothing holds them
            window.Focus();
            Settle();
            shell.KeysHome!();
            Settle();
            Assert.Same(anchor, Focused(window));
            window.Close();
        });
    }

    // ── K9: Tab on a one-control sheet ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public void K9_Tab_on_a_one_control_sheet_opened_by_a_click_shows_the_ring()
    {
        HeadlessUi.Run(() =>
        {
            var only = new Button { Content = "Only" };
            var card = new Border { Child = only };
            card.Classes.Add("overlay");
            KeyboardNavigation.SetTabNavigation(card, KeyboardNavigationMode.Cycle);
            var sheet = new UserControl { Content = card, IsVisible = false };
            NameScope.SetNameScope(sheet, new NameScope());
            var window = new Window { Content = new Grid { Children = { sheet } }, Width = 400, Height = 300 };
            window.Show();
            Settle();
            SheetFocus.FocusFirstOnShow(sheet);
            window.MouseDown(new Point(5, 5), MouseButton.Left);   // the last press was a click
            window.MouseUp(new Point(5, 5), MouseButton.Left);
            sheet.IsVisible = true;
            Settle();
            Assert.Same(only, Focused(window));
            Assert.False(Ring(only));                // opened by a click: quietly
            Press(window, Avalonia.Input.Key.Tab);
            Assert.Same(only, Focused(window));
            Assert.True(Ring(only));                 // Tab shows where the keys are
            Press(window, Avalonia.Input.Key.Tab, RawInputModifiers.Shift);
            Assert.Same(only, Focused(window));
            Assert.True(Ring(only));
            window.Close();
        });
    }

    // ── K10: the X buttons say what they close ───────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("card")]
    [InlineData("import")]
    public void K10_no_two_stops_on_the_card_or_import_sheet_are_both_named_Cancel(string which)
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var (window, shell, _) = Start();
            using var _shell = shell;
            var (open, close, view) = OpenSheet(which, window, shell);
            Settle();
            Assert.True(open());
            var stops = view()!.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.IsTabStop).ToList();
            string Name(Button b) => AutomationProperties.GetName(b) is { Length: > 0 } n ? n : b.Content as string ?? "";
            Assert.True(stops.Count(b => Name(b) == Loc.T("CardExtra.Cancel")) <= 1);
            Assert.Contains(stops, b => Name(b) == Loc.T(which == "card" ? "CardExtra.CloseSheet" : "Import.CloseSheet"));
            close();
            window.Close();
        });
    }

    // ── GMP's picker keys and the note on the sheet ────────────────────────────────────────────────────────

    [Fact]
    public void W06_Ctrl_Shift_K_G_P_open_the_three_pickers_with_a_load_and_do_nothing_without_one()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var (window, shell, _) = Start();
            using var _shell = shell;
            foreach (var (key, scope) in new[] { (PhysicalKey.K, "caliber"), (PhysicalKey.G, "projectile"), (PhysicalKey.P, "propellant") })
            {
                Key(window, key, Cmd | RawInputModifiers.Shift);
                Assert.True(shell.Palette.IsOpen, scope);
                Assert.Equal(scope, shell.Palette.Scope);
                shell.Palette.Close();
                Settle();
            }

            var empty = TestHome.Shell();
            using var _empty = empty;
            var bare = new MainWindow { DataContext = empty, Width = 1200, Height = 800 };
            bare.Show();
            Settle();
            Assert.Null(empty.Session);
            foreach (var key in new[] { PhysicalKey.K, PhysicalKey.G, PhysicalKey.P })
            {
                Key(bare, key, Cmd | RawInputModifiers.Shift);
                Assert.False(empty.Palette.IsOpen, key.ToString());
                Assert.False(empty.CardExtra.IsOpen);
            }
            bare.Close();
            window.Close();
        });
    }

    [Fact]
    public void W06_the_shortcuts_sheet_lists_the_picker_keys_and_the_From_GMP_note()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var (window, shell, _) = Start();
            using var _shell = shell;
            string cmd = OperatingSystem.IsMacOS() ? "⌘" : "Ctrl", shift = OperatingSystem.IsMacOS() ? "⇧" : "Shift";
            var lines = shell.ShortcutGroups.SelectMany(g => g.Lines).ToList();
            foreach (var (key, text) in new[] { ("K", "Shell.ChangeCartridge"), ("G", "Shell.ChangeBullet"), ("P", "Shell.ChangePowder") })
                Assert.Contains(lines, l => l.Keys.SequenceEqual([cmd, shift, key]) && l.Text == Loc.T(text));
            Assert.Contains(lines, l => l.Keys.Count == 0 && l.Text == Loc.T("Keys.FromGmp"));
            Assert.Contains(lines, l => l.Keys.SequenceEqual([cmd, "R"]) && l.Text == Loc.T("Keys.FromGmpRerun"));
            Assert.Contains(lines, l => l.Keys.SequenceEqual(["Ctrl", "F6"]) && l.Text == Loc.T("Keys.FromGmpWindows"));

            var (open, close, view) = OpenSheet("shortcuts", window, shell);
            Settle();
            Assert.True(open());
            var texts = view()!.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
            foreach (var k in new[] { "Shell.ChangeCartridge", "Shell.ChangeBullet", "Shell.ChangePowder", "Keys.FromGmp", "Keys.FromGmpRerun", "KeysR77.FromGmpDatasheet", "Keys.FromGmpReport", "Keys.FromGmpWindows" })
                Assert.Contains(Loc.T(k), texts);
            close();
            window.Close();
        });
    }

    // ── Cancel that hides with the keys on it hands them on ─────────────────────────────

    /// <summary>While Insights reads the patterns, Cancel is the only button that takes the keys. When
    /// the reading ends, or Cancel is pressed, it hides; the keys go to Refresh (on again), not out of the sheet. The
    /// reading is held here until the keys are on Cancel, so the order is fixed.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void R77_Insights_cancel_hiding_with_the_keys_hands_them_to_refresh(bool pressCancel)
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            Func<Ogive.Core.InsightsResult>? pending = null;
            TaskCompletionSource<Ogive.Core.InsightsResult>? gate = null;
            shell.Insights.RunWork = work => { pending = work; gate = new(); return gate.Task; };
            var store = new Ogive.Core.Store.SideStore(TestHome.NewFolder("r77-keys-insights"));
            shell.Insights.Store = () => store;
            shell.OpenInsights();
            Settle();
            Assert.True(shell.Insights.Running);
            var view = window.GetVisualDescendants().OfType<Ogive.Features.Insights.InsightsView>().First();
            var cancel = view.FindControl<Button>("InsightsCancel")!;
            var refresh = view.FindControl<Button>("InsightsRefresh")!;
            Assert.False(refresh.IsEffectivelyEnabled);
            Assert.True(cancel.Focus(NavigationMethod.Tab));
            Settle();

            if (pressCancel) { cancel.Command!.Execute(null); gate!.SetCanceled(); }
            else gate!.SetResult(pending!());
            Settle();

            Assert.False(shell.Insights.Running);
            Assert.False(cancel.IsVisible);
            Assert.Same(refresh, Focused(window));
            Assert.True(Ring(refresh), "the ring comes along: the keys reached Cancel by Tab");
            shell.Insights.Close();
            Settle();
            window.Close();
        });
    }

    /// <summary>Batch's Cancel, reached by Tab while a run goes, hands the keys to Run when the run
    /// ends or is cancelled. Rehome (BatchView) does this; this pins the Tab case the audit named.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void R77_Batch_cancel_hiding_with_the_keys_hands_them_to_run(bool pressCancel)
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var (_, _, view) = OpenSheet("batch", window, shell);
            Settle();
            var vm = shell.Batch;
            var v = (Ogive.Features.Batch.BatchView)view()!;
            var gate = new TaskCompletionSource();
            vm.RunWork = async work => { await gate.Task; return work(); };
            vm.VariationsText = "name,temperature [°C]\ncold,-10\nwarm,20\n";
            var run = v.FindControl<Button>("RunButton")!;
            var cancel = v.FindControl<Button>("CancelButton")!;
            var running = vm.RunCommand.ExecuteAsync(null);
            Settle();
            Assert.True(vm.Running);
            Assert.True(cancel.Focus(NavigationMethod.Tab));
            Settle();

            if (pressCancel) { cancel.Command!.Execute(null); gate.SetCanceled(); }
            else gate.SetResult();
            for (int i = 0; i < 2000 && !running.IsCompleted; i++) { Settle(); Thread.Sleep(5); }
            Assert.True(running.IsCompleted, "the run did not finish");
            Settle();

            Assert.False(vm.Running);
            Assert.False(cancel.IsVisible);
            Assert.Same(run, Focused(window));
            vm.Close();
            Settle();
            window.Close();
        });
    }
}
