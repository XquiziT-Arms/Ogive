using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.RangeMode;
using Ogive.Features.Rifles;
using Ogive.Features.Shell;
using Ogive.Features.Workup;
using Ogive.SelfTest;
using Xunit;
using static Ogive.Tests.FocusTests;
using WorkupStore = Ogive.Core.Store.Workups;

namespace Ogive.Tests;

/// <summary>Rifles, the Workup guide and range mode opened, walked with Tab and closed
/// with the Esc key on the real main window; and the screens' own a11y fixes (A6 the past-stop note, A11 the model
/// velocity beside its box).</summary>
public sealed class Round25ScreensUiTests
{
    static void Esc(Window w)
    {
        w.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        w.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Settle();
    }

    static void Tabs(Window w, Control view, string which)
    {
        for (int i = 0; i < 25; i++)
        {
            Press(w, Key.Tab);
            Assert.True(Inside(w, view), $"{which}: Tab {i + 1} left it for {w.FocusManager!.GetFocusedElement()}");
        }
        for (int i = 0; i < 25; i++)
        {
            Press(w, Key.Tab, RawInputModifiers.Shift);
            Assert.True(Inside(w, view), $"{which}: Shift+Tab {i + 1} left it for {w.FocusManager!.GetFocusedElement()}");
        }
    }

    /// <summary>A workup on the open load with two steps shot and an ejector mark on the first: the second is above the
    /// flag. The guide is left open on it.</summary>
    static string FlaggedWorkup(ShellViewModel shell, SideStore store)
    {
        shell.Workup.Store = shell.Rifles.Store = () => store;
        shell.Workup.RunWork = work => Task.FromResult(work());
        shell.OpenWorkup();
        shell.Workup.NewWorkup();
        string id = shell.Workup.SelectedId;
        Assert.True(shell.Workup.Book().Change(f =>
        {
            var w = WorkupStore.Find(f, id)!;
            w.Strings.Add(new WorkupString { Id = "a", MassKg = 0.0025, Shots = [new WorkupShot { VelocityMs = 800, Ejector = true }] });
            w.Strings.Add(new WorkupString { Id = "b", MassKg = 0.0026, Shots = [new WorkupShot { VelocityMs = 812 }] });
        }, out _));
        shell.Workup.Close();
        Settle();
        shell.OpenWorkup();
        Settle();
        return id;
    }

    [Fact]
    public void Rifles_opens_with_the_keys_inside_keeps_Tab_there_and_the_Esc_key_gives_them_back()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, anchor) = Start();
            using var _shell = shell;
            var store = new SideStore(TestHome.NewFolder("r25-ui-rifles"));
            shell.Rifles.Store = () => store;
            shell.OpenRifles();
            shell.Rifles.NewRifle();
            Settle();
            var view = Find<RiflesView>(window)!;
            Assert.NotNull(view);
            Assert.True(Inside(window, view), "the keys are not in Rifles: " + window.FocusManager!.GetFocusedElement());
            Tabs(window, view, "Rifles");
            Esc(window);
            Assert.False(shell.Rifles.IsOpen);
            Assert.Same(anchor, window.FocusManager!.GetFocusedElement());
            window.Close();
        });
    }

    [Fact]
    public void The_Workup_guide_opens_with_the_keys_inside_keeps_Tab_there_and_the_Esc_key_gives_them_back()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, anchor) = Start();
            using var _shell = shell;
            FlaggedWorkup(shell, new SideStore(TestHome.NewFolder("r25-ui-workup")));
            var view = Find<WorkupView>(window)!;
            Assert.NotNull(view);
            Assert.True(Inside(window, view), "the keys are not in the guide: " + window.FocusManager!.GetFocusedElement());
            Tabs(window, view, "Workup guide");
            Esc(window);
            Assert.False(shell.Workup.IsOpen);
            Assert.Same(anchor, window.FocusManager!.GetFocusedElement());
            window.Close();
        });
    }

    [Fact]
    public void Range_mode_opens_over_the_guide_and_the_Esc_key_goes_back_to_the_Workup_guide_with_the_keys_in_it()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            FlaggedWorkup(shell, new SideStore(TestHome.NewFolder("r25-ui-range")));
            shell.Workup.OpenRangeMode();
            Settle();
            Assert.True(shell.RangeMode.IsOpen);
            Assert.False(shell.Workup.IsOpen);
            var view = Find<RangeModeView>(window)!;
            Assert.NotNull(view);
            Assert.True(view.FindControl<Button>("EnterButton")!.IsEffectivelyVisible);
            // where the keys are on open is A2's: see Range_mode_takes_the_keys_and_keeps_Tab_inside. Here they are
            // put on Enter, where range mode means them to be, and the Esc key is pressed there
            view.FindControl<Button>("EnterButton")!.Focus(NavigationMethod.Tab);
            Settle();
            Assert.True(Inside(window, view));
            Esc(window);
            Assert.False(shell.RangeMode.IsOpen);
            Assert.True(shell.Workup.IsOpen, "range mode did not go back to the guide");
            Settle();
            Assert.True(Inside(window, Find<WorkupView>(window)), "the keys did not go to the guide: " + window.FocusManager!.GetFocusedElement());
            window.Close();
        });
    }

    /// <summary>Found here: opened from the guide, range mode posts the keys to Enter, then the guide's close gives them back
    /// to Search behind it (range mode is no <c>Border.overlay</c>, so the sheet focus does not know it is open).</summary>
    [Fact]
    public void Range_mode_takes_the_keys_and_keeps_Tab_inside()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            FlaggedWorkup(shell, new SideStore(TestHome.NewFolder("r25-ui-range-tab")));
            shell.Workup.OpenRangeMode();
            Settle();
            var view = Find<RangeModeView>(window)!;
            Assert.True(Inside(window, view), "the keys are not in range mode: " + window.FocusManager!.GetFocusedElement());
            Tabs(window, view, "range mode");
            window.Close();
        });
    }

    [Fact]
    public void Range_mode_fits_the_least_window()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            window.Width = 960;
            window.Height = 540;
            Settle();
            FlaggedWorkup(shell, new SideStore(TestHome.NewFolder("r25-ui-range-least")));
            shell.Workup.OpenRangeMode();
            Settle(); Settle();
            var found = FitAudit.Sheets(window, "range").Where(l => l.Contains("past the window") || l.Contains(" below ") || l.Contains(" above ")).ToList();
            Assert.True(found.Count == 0, string.Join("\n", found));
            window.Close();
        });
    }

    /// <summary>At the least window in German the texts of Rifles, the Workup guide and range mode fit
    /// their places, not only their boxes the window (the stop rule's "keine Regel", the column headings, Add shot). The
    /// stand-in font measures here; the Shots tool's --fit run checks the real fonts in all 27 languages.</summary>
    [Fact]
    public void Rifles_the_Workup_guide_and_range_mode_fit_their_texts_at_the_least_window_in_German()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("de");
            try
            {
                var (window, shell, _) = Start();
                using var _shell = shell;
                window.Width = 960;
                window.Height = 540;
                Settle();
                var store = new SideStore(TestHome.NewFolder("r25-ui-fit-de"));
                var bad = new List<string>();
                // the texts the review found cut; the stand-in font is wider than the real ones, so the rest of each
                // sheet is left to the --fit run
                var named = new HashSet<string>(new[]
                {
                    "Rifles.VelocityCaps", "Rifles.LandsCaps", "Rifles.MvCaps", "Rifles.AirTempCaps", "Rifles.PressureCaps", "Rifles.HumidityCaps",
                    "Workup.ColCharge", "Workup.ColModel", "Workup.ColLogged", "Workup.ColMeasured", "Workup.ColSigns",
                }.Select(Loc.T));
                void Check(string scene)
                {
                    var found = FitAudit.Check(window, scene).Where(l => named.Any(t => l.Contains($"\"{t}\""))).ToList();
                    bad.AddRange(found);
                }
                shell.Rifles.Store = () => store;
                shell.OpenRifles();
                shell.Rifles.NewRifle();
                Settle(); Settle();
                Check("rifles");
                shell.Rifles.Close();
                Settle();
                FlaggedWorkup(shell, store);
                Settle(); Settle();
                foreach (var o in shell.Workup.PrimerRules.Concat(shell.Workup.BoltRules)) named.Add(o.Title);
                Assert.Contains(Loc.T("Workup.ColLogged"), Find<WorkupView>(window)!.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
                Check("workup");
                shell.Workup.OpenRangeMode();
                Settle(); Settle();
                Assert.True(shell.RangeMode.IsOpen);
                Check("range");
                // Add shot: the stand-in font is wider than the real ones, so its two lines are the --fit run's to check
                // (clean in de, it, pl and ru); here the least window gives the plus icon's room to the words
                var enter = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "EnterButton");
                Assert.DoesNotContain(enter.GetVisualDescendants().OfType<Ogive.Controls.Icon>(), c => c.IsVisible);
                Assert.True(bad.Count == 0, string.Join("\n", bad));
                window.Close();
            }
            finally { Loc.Use("en"); }
        });
    }

    [Fact]
    public void A6_the_past_stop_note_is_full_strength_muted_text_on_each_row_above_the_flag_only()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            FlaggedWorkup(shell, new SideStore(TestHome.NewFolder("r25-ui-a6")));
            var view = Find<WorkupView>(window)!;
            Assert.Equal([false, true], shell.Workup.Rows.Select(r => r.PastNote));
            var notes = view.GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.Classes.Contains("micro") && t.Classes.Contains("muted") && t.IsEffectivelyVisible && t.DataContext is WorkupRowItem && t.Text is { Length: > 0 }).ToList();
            var note = Assert.Single(notes);
            Assert.True(((WorkupRowItem)note.DataContext!).PastNote);
            Assert.Equal(1, note.Opacity);
            Assert.True(window.TryFindResource("Ogive.TextMuted", window.ActualThemeVariant, out var muted));
            Assert.Equal(((ISolidColorBrush)muted!).Color, ((ISolidColorBrush)note.Foreground!).Color);
            window.Close();
        });
    }

    [Fact]
    public void A7_the_rows_buttons_and_shot_fields_say_their_charge_or_shot_and_a_flagged_shot_keeps_its_number()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            FlaggedWorkup(shell, new SideStore(TestHome.NewFolder("r25-ui-a7")));
            shell.Workup.LogShots(shell.Workup.Rows[0]);
            Settle();
            var view = Find<WorkupView>(window)!;
            string Name(Control c) => Avalonia.Automation.AutomationProperties.GetName(c) ?? "";
            var buttons = view.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.DataContext is WorkupRowItem && c is Button).Select(Name).ToList();
            Assert.Contains("Log " + shell.Workup.Rows[0].Charge, buttons);
            Assert.Contains("Pick " + shell.Workup.Rows[1].Charge, buttons);
            Assert.Equal(buttons.Count, buttons.Distinct().Count());
            var shot = Assert.Single(shell.Workup.Shots);
            Assert.True(shot.Flagged);
            var fields = view.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.DataContext == shot && c is TextBox or ComboBox or CheckBox or Button).Select(Name).ToList();
            Assert.Contains("Shot 1, Velocity", fields);
            Assert.Contains("Shot 1, Ejector mark", fields);
            Assert.Equal(6, fields.Distinct().Count());
            Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.DataContext == shot && t.Text == "1");
            window.Close();
        });
    }

    [Fact]
    public void A11_the_model_velocity_is_muted_text_beside_its_box_not_a_placeholder()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var store = new SideStore(TestHome.NewFolder("r25-ui-a11"));
            shell.Rifles.Store = () => store;
            shell.OpenRifles();
            shell.Rifles.NewRifle();
            for (int waited = 0; waited < 20_000 && shell.Rifles.VelocityHint.Length == 0; waited += 20) { Thread.Sleep(20); Settle(); }
            Settle();
            var view = Find<RiflesView>(window)!;
            var box = view.FindControl<TextBox>("VelocityBox")!;
            Assert.True(string.IsNullOrEmpty(box.PlaceholderText));
            var words = view.FindControl<TextBlock>("ModelVelocity")!;
            Assert.Contains("muted", words.Classes);
            Assert.Equal(shell.Rifles.VelocityHint, words.Text);
            Assert.StartsWith("Model: ", words.Text);
            Assert.Equal(shell.Rifles.VelocityHint, Avalonia.Automation.AutomationProperties.GetHelpText(box));
            window.Close();
        });
    }
}
