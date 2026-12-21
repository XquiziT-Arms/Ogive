using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>The fixes of (the pop-ups): footer buttons last in the
/// keys' and a screen reader's order (S1), About's first focus (S2), no restyle while a window under its least size is
/// dragged (S3), the caption buttons inside the bar as drawn (S4) and Import's unit choices named (S5).</summary>
public sealed class Review1321UiTests
{
    static void Settle(int rounds = 3)
    {
        for (int i = 0; i < rounds; i++) Dispatcher.UIThread.RunJobs();
    }

    static void Hit(Window w, PhysicalKey key)
    {
        w.KeyPressQwerty(key, RawInputModifiers.None);
        w.KeyReleaseQwerty(key, RawInputModifiers.None);
        Settle();
    }

    /// <summary>The controls Tab stops on under <paramref name="view"/>, in the order Tab (and a screen reader) takes
    /// them: the order they are laid out in the tree.</summary>
    static List<Control> Stops(Control view) => view.GetVisualDescendants().OfType<Control>()
        .Where(c => c.Focusable && KeyboardNavigation.GetIsTabStop(c) && c.IsEffectivelyVisible && c.Bounds.Width > 0
            && c is Button or TextBox or CheckBox or RadioButton or ComboBox or Slider or ToggleSwitch).ToList();

    /// <summary>What is out of order under <paramref name="view"/>: a control drawn under its scroller (the sheet's foot)
    /// that comes in the order before a control in the scroller (the sheet's content).</summary>
    static List<string> FootFirst(Window window, Control view, string name)
    {
        var bad = new List<string>();
        foreach (var scroller in view.GetVisualDescendants().OfType<ScrollViewer>().Where(s => s.IsEffectivelyVisible && s.Bounds.Height > 0).ToList())
        {
            // the sheet's own scroller, not a list's inside it: the outermost one under the view
            if (scroller.GetVisualAncestors().TakeWhile(a => a != view).OfType<ScrollViewer>().Any()) continue;
            var stops = Stops(view);
            var corner = scroller.TranslatePoint(new Point(0, scroller.Bounds.Height), window)!.Value;
            double bottom = corner.Y, left = corner.X, right = left + scroller.Bounds.Width;
            int lastInside = stops.FindLastIndex(c => scroller.IsVisualAncestorOf(c));
            if (lastInside < 0) continue;
            for (int i = 0; i < lastInside; i++)
            {
                var c = stops[i];
                if (scroller.IsVisualAncestorOf(c)) continue;
                // under it: below its bottom and across from it (not a column beside it, as Paper's three)
                var at = c.TranslatePoint(default, window)!.Value;
                if (at.Y >= bottom - 0.5 && at.X < right && at.X + c.Bounds.Width > left)
                    bad.Add($"{name}: {c.GetType().Name} \"{Avalonia.Automation.AutomationProperties.GetName(c) ?? (c as ContentControl)?.Content}\" under the content comes before it");
            }
        }
        return bad;
    }

    /// <summary>S1: the sheets that drew their foot before their content (a DockPanel's bottom part comes first in the
    /// tree) and the question box take their content first and their foot last, as Traces always did.</summary>
    [Fact]
    public void S1_the_foot_of_each_sheet_and_the_question_box_comes_last()
    {
        HeadlessUi.Run(() =>
        {
            var bad = new List<string>();
            int seen = 0;
            foreach (string which in new[] { "about", "bore", "card", "checklists", "import", "jump", "paper", "plan", "wildcat",
                         "assist", "assist-charge", "assist-start", "assist-temp", "autofit", "calib", "traces" })
            {
                var (window, shell, _) = FocusTests.Start();
                using var _shell = shell;
                var (open, close, view) = FocusTests.OpenSheet(which, window, shell);
                Settle(6);
                window.UpdateLayout();
                Assert.True(open(), which + " opens");
                var v = view();
                Assert.NotNull(v);
                bad.AddRange(FootFirst(window, v!, which));
                seen++;
                close();
                window.Close();
            }
            Assert.Equal(16, seen);
            Assert.True(bad.Count == 0, string.Join("\n", bad));
        });
    }

    /// <summary>S1: the question box reads its title and words, then its answers; Enter and Esc still answer it.</summary>
    [Fact]
    public void S1_the_question_box_takes_its_words_first_and_still_answers_Enter_and_Esc()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = FocusTests.Start();
            using var _shell = shell;
            var asked = shell.ConfirmAsync("A question", string.Join("\n", Enumerable.Range(1, 40).Select(i => $"Line {i}")), "Keep these", "Something else", null);
            Settle(6);
            window.UpdateLayout();
            var box = window.FindControl<Border>("ConfirmBox")!;
            var scroll = window.FindControl<ScrollViewer>("ConfirmScroll")!;
            var cancel = window.FindControl<Button>("ConfirmCancel")!;
            var order = box.GetVisualDescendants().ToList();
            Assert.True(order.IndexOf(scroll) < order.IndexOf(cancel), "the words come before the answers");
            Assert.Empty(FootFirst(window, box, "question"));
            Assert.Same(cancel, window.FocusManager!.GetFocusedElement());
            Hit(window, PhysicalKey.Escape);
            Assert.True(asked.IsCompleted, "Esc answers the question");
            Assert.Equal("cancel", asked.Result);

            var again = shell.ConfirmAsync("A question", "Words", "Keep these", "Something else", null);
            Settle(6);
            Assert.Same(cancel, window.FocusManager.GetFocusedElement());
            Hit(window, PhysicalKey.Enter);
            Assert.True(again.IsCompleted, "Enter works the answer the keys are on");
            Assert.Equal("cancel", again.Result);
            window.Close();
        });
    }

    /// <summary>S2: About opens on its first content button, not on "Choose language" in its foot.</summary>
    [Fact]
    public void S2_About_opens_on_its_content_not_on_Choose_language()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = FocusTests.Start();
            using var _shell = shell;
            shell.ShowAboutCommand.Execute(null);
            Settle(6);
            var about = FocusTests.Find<Ogive.Features.About.AboutView>(window)!;
            var focused = window.FocusManager!.GetFocusedElement() as Button;
            Assert.NotNull(focused);
            Assert.True(about.IsVisualAncestorOf(focused!));
            Assert.NotSame(shell.ChooseLanguageCommand, focused!.Command);
            Assert.NotSame(shell.CloseAboutCommand, focused.Command);
            Assert.Same(Stops(about)[0], focused);   // the first stop, which is now the content's first button
            window.Close();
        });
    }

    /// <summary>S3: a window under its least size drawn smaller follows a drag of its edge with one transform whose
    /// scale changes; nothing restyles (no styles added or removed, the transform kept), at any step.</summary>
    [Fact]
    public void S3_dragging_a_window_under_its_least_size_restyles_nothing()
    {
        HeadlessUi.Run(() =>
        {
            using var shell = TestHome.Shell();
            var window = new MainWindow { DataContext = shell };
            (window.MinWidth, window.MinHeight, window.Width, window.Height) = (700, 400, 900, 500);
            window.Show();
            Settle();
            var scaled = window.FindControl<LayoutTransformControl>("Scaled")!;
            var transform = scaled.LayoutTransform;
            Assert.NotNull(transform);
            double first = window.DrawnScale;
            Assert.True(first < 1);
            int changes = 0;
            window.Styles.CollectionChanged += (_, _) => changes++;
            Application.Current!.Styles.CollectionChanged += (_, _) => changes++;
            for (int w = 899; w >= 860; w--) { window.Width = w; window.Height = w * 500 / 900.0; Settle(); }
            Assert.Equal(0, changes);
            Assert.Same(transform, scaled.LayoutTransform);
            Assert.True(window.DrawnScale < first - 0.02, $"drawn at {window.DrawnScale} after {first}");
            Assert.Equal(Math.Min(860 / 960.0, window.Height / 540), window.DrawnScale, 3);
            window.Close();
        });
    }

    /// <summary>S3 (and the review's nit on measuring text): a tooltip in a window drawn smaller is written smaller, by a
    /// value the one style follows, and its words measure that much narrower; at full size it is the theme's.</summary>
    [Fact]
    public void S3_a_tooltip_follows_the_size_drawn_and_its_words_measure_smaller()
    {
        HeadlessUi.Run(() =>
        {
            using var shell = TestHome.Shell();
            var window = new MainWindow { DataContext = shell, Width = 1100, Height = 700 };
            window.Show();
            Settle();
            var anchor = window.FindControl<Button>("SearchButton")!;
            var tip = new ToolTip { Content = "Words of a tooltip" };
            ToolTip.SetTip(anchor, tip);
            ToolTip.SetIsOpen(anchor, true);
            Settle();
            double full = tip.FontSize;
            Assert.InRange(full, 11, 15);   // the theme's, not the drawn size's
            var words = tip.GetVisualDescendants().OfType<TextBlock>().First();
            words.Measure(Size.Infinity);
            double wide = words.DesiredSize.Width;
            ToolTip.SetIsOpen(anchor, false);
            int changes = 0;
            window.Styles.CollectionChanged += (_, _) => changes++;

            (window.MinWidth, window.MinHeight, window.Width, window.Height) = (700, 400, 768, 412);
            Settle();
            double s = window.DrawnScale;
            Assert.Equal(412 / 540.0, s, 3);
            ToolTip.SetIsOpen(anchor, true);
            Settle();
            Assert.Equal(Math.Round(13 * s, 1), tip.FontSize, 3);
            words.Measure(Size.Infinity);
            Assert.True(words.DesiredSize.Width < wide * (s + 0.05), $"{words.DesiredSize.Width} of {wide} at {s}");
            ToolTip.SetIsOpen(anchor, false);

            (window.Width, window.Height) = (1100, 700);
            Settle();
            ToolTip.SetIsOpen(anchor, true);
            Settle();
            Assert.Equal(full, tip.FontSize, 3);
            Assert.Equal(0, changes);
            window.Close();
        });
    }

    /// <summary>Review nit: a window let go below its least size on a 1080p screen at 250 % (768×412) grows back to the
    /// least size when moved to a screen at 100 % with room, and is drawn at full size again.</summary>
    [Fact]
    public void A_window_under_its_least_size_grows_back_on_a_screen_with_room()
    {
        var (_, size, least) = MainWindow.DpiMove(new PixelPoint(0, 0), new Size(768, 412), new PixelRect(0, 0, 1920, 1032), 1.0, new Size(960, 540));
        Assert.Equal(new Size(960, 540), size);
        Assert.Equal(new Size(960, 540), least);
        Assert.Equal(1, TextScale.Effective(1, size.Width, size.Height, 1280, 672, 960, 540), 9);
        // and back on the 250 % screen it is cut to that screen again
        (_, size, least) = MainWindow.DpiMove(new PixelPoint(0, 0), size, new PixelRect(0, 0, 1920, 1032), 2.5, new Size(960, 540));
        Assert.Equal(new Size(768, 412.8), size);
        Assert.Equal(new Size(768, 412.8), least);
    }

    /// <summary>S4: on Windows' title bar the caption buttons and the drag area are the bar's height as drawn, so at
    /// 768×412 (drawn at about 76 %) they stay inside the bar and off the tab strip; back at full size they are 48.</summary>
    [Fact]
    public void S4_the_caption_buttons_stay_inside_the_bar_as_drawn()
    {
        HeadlessUi.Run(() =>
        {
            var was = MainWindow.Chrome;
            MainWindow.Chrome = "windows";
            try
            {
                using var shell = TestHome.Shell();
                var window = new MainWindow { DataContext = shell };
                (window.MinWidth, window.MinHeight, window.Width, window.Height) = (700, 400, 768, 412);
                window.Show();
                Settle();
                var bar = window.FindControl<Border>("TopBar")!;
                double drawn = bar.Bounds.Height * window.DrawnScale;
                Assert.True(window.DrawnScale < 0.8);
                Assert.True(window.ExtendClientAreaTitleBarHeightHint <= drawn + 0.5, $"title bar {window.ExtendClientAreaTitleBarHeightHint} over a bar drawn {drawn:0.#} high");
                Assert.True(window.Resources["CaptionButtonHeight"] is double h && h <= drawn + 0.5, "caption buttons inside the bar");
                Assert.True(Application.Current!.Resources["CaptionButtonHeight"] is double a && a <= drawn + 0.5, "the app's too");

                (window.Width, window.Height) = (1100, 700);
                Settle();
                Assert.Equal(48, window.ExtendClientAreaTitleBarHeightHint);
                Assert.Equal(48.0, window.Resources["CaptionButtonHeight"]);
                window.Close();
            }
            finally { MainWindow.Chrome = was; }
        });
    }

    /// <summary>S5: Import's unit choices say their question as the group's name, so a screen reader says what the
    /// choice is about before its options.</summary>
    [Fact]
    public void S5_Import_unit_choices_are_named_groups()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = FocusTests.Start();
            using var _shell = shell;
            shell.OpenImport();
            Settle(6);
            var view = FocusTests.Find<Ogive.Features.Import.ImportView>(window)!;
            foreach (var (name, key) in new[] { ("ProUnits", "Import.UnitsQuestion"), ("GarminUnits", "Import.GarminUnitsQuestion") })
            {
                // the panel that holds the group's radio buttons (by their group name, so this runs on any build)
                var group = view.GetVisualDescendants().OfType<RadioButton>().First(r => r.GroupName == name).GetVisualParent<StackPanel>()!;
                var peer = ControlAutomationPeer.CreatePeerForElement(group);
                Assert.Equal(Loc.T(key), peer.GetName());
                Assert.True(peer.IsControlElement(), name + " is read as a control");
                Assert.Equal(AutomationControlType.Group, peer.GetAutomationControlType());
            }
            window.Close();
        });
    }
}
