using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Notes;
using Ogive.Features.Shell;
using Ogive.Features.Stock;
using Ogive.Tests.Journeys;
using Xunit;

namespace Ogive.Tests;

/// <summary> in the window: the result's tools sit in the canvas's pin row on the default Curves view
/// and give up their words, never their buttons, in a small window (U1, U2); Notes' delete comes back with the platform's
/// undo key inside the sheet (U5); Stock opens with the keys on its first box (U15).</summary>
public sealed class WaysInUiTests
{
    static void Settle() { for (int i = 0; i < 4; i++) Dispatcher.UIThread.RunJobs(); }

    /// <summary>The system's own gesture for Undo or Redo (the headless platform names Ctrl's), else the given one.</summary>
    static KeyGesture Gesture(Func<Avalonia.Input.Platform.PlatformHotkeyConfiguration, List<KeyGesture>> pick, KeyGesture fallback) =>
        Application.Current?.PlatformSettings?.HotkeyConfiguration is { } hot && pick(hot) is { Count: > 0 } g ? g[0] : fallback;

    static void Press(Window w, KeyGesture g)
    {
        var key = Enum.Parse<PhysicalKey>(g.Key.ToString());
        var mods = (RawInputModifiers)(int)g.KeyModifiers;
        w.KeyPressQwerty(key, mods);
        w.KeyReleaseQwerty(key, mods);
        Settle();
    }

    static readonly string[] ToolKeys = ["Downrange.Title", "Spreads.Title", "Explorer.Title", "Learn.Title"];

    [Theory]
    [InlineData(2400, 1200, true)]   // (the headless font is wider than Inter: at 1440 its words already give way)
    [InlineData(960, 540, false)]
    public void The_results_tools_are_on_the_Curves_view_and_keep_their_buttons_when_the_window_is_small(double w, double h, bool words) => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home().Seed(p => p.TourDone = true);
        string file = home.CopyExample(GmpLoads.Examples[0]);
        using var run = home.Start(width: w, height: h);
        Assert.True(run.Shell.OpenPath(file));
        await run.Computed();
        var tools = run.Find<StackPanel>(p => p.Name == "Tools", "the canvas's tools");
        foreach (var key in ToolKeys)
        {
            var b = tools.GetVisualDescendants().OfType<Button>().Single(x => AutomationProperties.GetName(x) == Loc.T(key));
            Assert.True(b.IsEffectivelyVisible && b.IsEffectivelyEnabled, key + " is not usable");
            Assert.NotNull(ToolTip.GetTip(b));
            Assert.True(b.Bounds.Width >= 24, key + " is too narrow to press");
        }
        var labels = tools.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("toollabel")).ToList();
        Assert.Equal(3, labels.Count);
        var pinRow = tools.GetVisualAncestors().OfType<Grid>().First(g => g.Name == "PinRow");
        var seg = pinRow.GetVisualDescendants().OfType<Control>().First(c => c.Name == "ViewSeg");
        // In a small window the view switch gives up its words first; the tools keep theirs while they fit
        var shownWords = run.Window.GetVisualDescendants().OfType<Ogive.Features.Canvas.CanvasView>().Single().WordsShown;
        Assert.True(words ? shownWords == (true, true) : !shownWords.View, $"pin row {pinRow.Bounds.Width}, view switch {seg.Bounds.Width}, tools {tools.Bounds.Width}");
        Assert.True(labels.All(l => l.IsEffectivelyVisible) || labels.All(l => !l.IsEffectivelyVisible));
        // the tools stay inside the pin row, beside the view switch, not over it (the page scrolls sideways in a small
        // window, as it did before; Tab brings them into view)
        double right = tools.TranslatePoint(new Point(tools.Bounds.Width, 0), pinRow)!.Value.X;
        double left = tools.TranslatePoint(new Point(0, 0), pinRow)!.Value.X;
        Assert.True(right <= pinRow.Bounds.Width + 0.5, $"the tools end at {right}, past the pin row's {pinRow.Bounds.Width}");
        Assert.True(left >= seg.Bounds.Right, $"the tools start at {left}, over the view switch ending at {seg.Bounds.Right}");
        // Below 1280 px wide (PageFloor) the page keeps its width and scrolls sideways, so the tools are
        // past the window's right edge until it scrolls; Tab to a tool brings it into view
        var scroll = run.Window.FindControl<ScrollViewer>("PageScroll")!;
        Rect InView(Control c) => new(c.TranslatePoint(default, scroll)!.Value, c.Bounds.Size);
        var last = tools.GetVisualDescendants().OfType<Button>().Single(x => AutomationProperties.GetName(x) == Loc.T(ToolKeys[^1]));
        bool shown = InView(last).Right <= scroll.Bounds.Width + 0.5;
        Assert.Equal(w >= 1280, shown);
        if (!shown)
        {
            last.Focus(NavigationMethod.Tab);
            for (int i = 0; i < 3; i++) Settle();
            Assert.True(scroll.Offset.X > 0, "Tab to the tool did not scroll the page");
            Assert.True(InView(last).Right <= scroll.Bounds.Width + 0.5 && InView(last).X >= 0, $"the tool is at {InView(last)} in a view {scroll.Bounds.Size} wide");
        }
    });

    [Fact]
    public void A_deleted_note_comes_back_with_the_undo_key_inside_the_sheet_and_the_redo_key_deletes_it_again()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var shell = TestHome.Shell();
            using var _ = shell;
            string path = Path.Combine(TestHome.NewFolder("ways-notes-ui"), "notes.grtload");
            File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
            Assert.True(shell.OpenPath(path));
            foreach (var t in new[] { "Alpha", "Bravo", "Charlie" }) Notes.Add(shell.Session!.Doc, t, new DateOnly(2026, 12, 5));
            var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
            window.Show();
            Settle();
            shell.OpenNotes();
            Settle();
            var view = window.GetVisualDescendants().OfType<NotesView>().First(v => v.IsEffectivelyVisible);
            var vm = shell.Notes;
            vm.SelectCommand.Execute(vm.Rows.Single(r => r.Title == "Bravo"));
            Settle();
            vm.DeleteCommand.Execute(null);
            Settle();
            Assert.DoesNotContain(vm.Rows, r => r.Title == "Bravo");
            // the keys on a row of the list, not in a box that would undo its own typing
            var row = view.GetVisualDescendants().OfType<SegButton>().First(b => b.IsEffectivelyVisible && b.DataContext is NoteRow);
            row.Focus(NavigationMethod.Tab);
            Settle();
            Press(window, Gesture(h => h.Undo, OperatingSystem.IsMacOS() ? new KeyGesture(Key.Z, KeyModifiers.Meta) : new KeyGesture(Key.Z, KeyModifiers.Control)));
            Assert.Contains(vm.Rows, r => r.Title == "Bravo");
            Assert.True(vm.IsOpen);   // still in the sheet
            Press(window, Gesture(h => h.Redo, OperatingSystem.IsMacOS() ? new KeyGesture(Key.Z, KeyModifiers.Meta | KeyModifiers.Shift) : new KeyGesture(Key.Y, KeyModifiers.Control)));
            Settle();
            Assert.DoesNotContain(vm.Rows, r => r.Title == "Bravo");
            // the header's buttons do the same, and say what they do
            var undo = view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == Loc.T("Notes.Undo"));
            Assert.True(undo.IsEffectivelyEnabled);
            undo.Command!.Execute(null);
            Settle();
            Assert.Contains(vm.Rows, r => r.Title == "Bravo");
            vm.Close();
            Settle();
            window.Close();
        });
    }

    [Fact]
    public void Stock_opens_with_the_keys_on_its_powder_box()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var shell = TestHome.Shell();
            using var _ = shell;
            string path = Path.Combine(TestHome.NewFolder("ways-stock-ui"), "stock.grtload");
            File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
            Assert.True(shell.OpenPath(path));
            var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
            window.Show();
            Settle();
            shell.OpenStock();   // with a load open: what a round of it costs, its powder first
            Settle();
            Assert.True(shell.Stock.IsOpen);
            var view = window.GetVisualDescendants().OfType<StockView>().First(v => v.IsEffectivelyVisible);
            var first = view.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "First");
            Assert.True(first.IsEffectivelyVisible, "the powder box is not shown");
            Assert.Same(first, window.FocusManager!.GetFocusedElement());
            shell.Stock.Close();
            Settle();
            window.Close();
        });
    }
}
