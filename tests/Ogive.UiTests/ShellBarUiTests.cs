using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Page = Ogive.Features.Shell.Page;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>The search box's words "Search or jump to…" were cut on Windows in 25
/// languages, where the caption buttons take 150 of the bar. The box is now sized from its measured words: in every
/// language, with Windows' or the Mac's bar, at the default size and narrower, its words get all the room they measure
/// (or, in a window too narrow even for them, the box shows its magnifier only). These tests run with headless text
/// (its letters are wider than Inter's), so they check the sizing rule; the self-test and the shots <c>--fit</c> lay out
/// the other system's bar with the real font and also report a bar whose parts overlap (<c>FitAudit</c>).</summary>
public sealed class ShellBarUiTests
{
    static void Settle() { for (int i = 0; i < 4; i++) Dispatcher.UIThread.RunJobs(); }

    static double Measure(TextBlock t) => new TextLayout(t.Text ?? "", new Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch), t.FontSize, t.Foreground).Width;

    static Rect In(Control c, Visual to) => new(c.TranslatePoint(default, to)!.Value, c.Bounds.Size);

    public static TheoryData<string, int> Cases()
    {
        var data = new TheoryData<string, int>();
        foreach (string chrome in new[] { "windows", "mac" })
            foreach (int width in new[] { 1440, 1120, 960 })
                data.Add(chrome, width);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_search_words_are_never_cut_in_any_language(string chrome, int width)
    {
        HeadlessUi.Run(() =>
        {
            var was = MainWindow.Chrome;
            MainWindow.Chrome = chrome;
            var problems = new List<string>();
            try
            {
                foreach (var (code, _) in Loc.Languages)
                {
                    Loc.Use(code);
                    using var shell = TestHome.Shell();
                    var window = new MainWindow { DataContext = shell, Width = width, Height = 800 };
                    window.Show();
                    Settle();
                    var text = window.FindControl<TextBlock>("SearchText")!;
                    if (text.IsVisible && text.Bounds.Width + 0.5 < Measure(text))
                        problems.Add($"{code}: words get {text.Bounds.Width:0.#} of {Measure(text):0.#}");
                    window.Close();
                }
            }
            finally
            {
                MainWindow.Chrome = was;
                Loc.Use("en");
            }
            Assert.True(problems.Count == 0, string.Join("\n", problems));
        });
    }

    /// <summary>The places stay centred on the window while the box fits beside them.</summary>
    [Fact]
    public void The_places_stay_centred_when_there_is_room()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            var window = new MainWindow { DataContext = shell, Width = 2400, Height = 900 };
            window.Show();
            Settle();
            var places = window.FindControl<Control>("Places")!;
            var bar = window.FindControl<Control>("BarGrid")!;
            var p = In(places, bar);
            Assert.Equal(0, window.SearchFit.Shift);
            Assert.InRange(p.Center.X - bar.Bounds.Width / 2, -1, 1);
            Assert.True(window.SearchFit.Words && window.SearchFit.Key);
            window.Close();
        });
    }

    /// <summary>The search box keeps saying what it does when only its magnifier shows.</summary>
    [Fact]
    public void The_search_box_has_a_name_without_its_words()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 800 };
            window.Show();
            Settle();
            var button = window.FindControl<Button>("SearchButton")!;
            Assert.Equal(Loc.T("Shell.SearchOrJumpTo"), Avalonia.Automation.AutomationProperties.GetName(button));
            window.Close();
        });
    }
}

/// <summary>The command key with 1–4 goes to the places in the order the bar shows them (Canvas, Ladder,
/// Measured, Library), the keyboard sheet and the search box say the same, and the sheet lists F1 and, off the Mac,
/// Ctrl+Y.</summary>
public sealed class ShellKeysUiTests
{
    static void Settle() { for (int i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs(); }

    [Fact]
    public void The_number_keys_follow_the_order_of_the_places()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
            window.Show();
            Settle();
            Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
            Settle();
            var command = OperatingSystem.IsMacOS() ? Avalonia.Input.RawInputModifiers.Meta : Avalonia.Input.RawInputModifiers.Control;
            var order = new[] { Page.Canvas, Page.Ladder, Page.Measured, Page.Library };
            var keys = new[] { Avalonia.Input.PhysicalKey.Digit1, Avalonia.Input.PhysicalKey.Digit2, Avalonia.Input.PhysicalKey.Digit3, Avalonia.Input.PhysicalKey.Digit4 };
            for (int i = 0; i < 4; i++)
            {
                window.KeyPressQwerty(keys[i], command);
                window.KeyReleaseQwerty(keys[i], command);
                Settle();
                Assert.Equal(order[i], shell.Page);
            }
            // the places on the bar in the same order
            var buttons = window.FindControl<Avalonia.Controls.Control>("Places")!.GetVisualDescendants().OfType<Avalonia.Controls.Button>().ToList();
            Assert.Equal(4, buttons.Count);
            for (int i = 0; i < 4; i++)
            {
                buttons[i].Command!.Execute(buttons[i].CommandParameter);
                Settle();
                Assert.Equal(order[i], shell.Page);
            }
            window.Close();
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_keyboard_sheet_lists_the_places_in_their_order_with_F1_and_redo(bool mac)
    {
        Loc.Use("en");
        string cmd = mac ? "⌘" : "Ctrl";
        var lines = Shortcuts.Groups(mac).SelectMany(g => g.Lines).ToList();
        string Of(string key) => lines.Single(l => l.Keys.SequenceEqual([cmd, key])).Text;
        Assert.Equal(Loc.T("Shell.GoToCanvas"), Of("1"));
        Assert.Equal(Loc.T("Shell.GoToLadder"), Of("2"));
        Assert.Equal(Loc.T("Measure.GoToMeasured"), Of("3"));
        Assert.Equal(Loc.T("Shell.GoToLibrary"), Of("4"));
        Assert.Contains(lines, l => l.Keys.SequenceEqual(["F1"]) && l.Text == Loc.T("Keys.ThisSheet"));
        Assert.Equal(!mac, lines.Any(l => l.Keys.SequenceEqual(["Ctrl", "Y"]) && l.Text == Loc.T("Shell.Redo")));
    }
}
