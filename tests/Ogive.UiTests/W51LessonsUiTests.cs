using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Lessons;
using Xunit;
using static Ogive.Tests.FocusTests;

namespace Ogive.Tests;

/// <summary>The lessons sheet in the real window. It opens from the shell with the keys inside, the "teaching
/// example, not load data" banner shows on every lesson in both themes, every control has a name for a screen reader,
/// the arrows step the try-it-yourself, and Escape closes it and gives the keys back.</summary>
public sealed class W51LessonsUiTests
{
    static void Key(Window w, PhysicalKey key)
    {
        w.KeyPressQwerty(key, RawInputModifiers.None);
        w.KeyReleaseQwerty(key, RawInputModifiers.None);
        Settle();
    }

    [Fact]
    public void The_banner_shows_on_every_lesson_and_every_control_has_a_name_in_both_themes()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var was = Application.Current!.RequestedThemeVariant;
            var (window, shell, anchor) = Start();
            using var _shell = shell;
            try
            {
                shell.Lessons.Work = f => Task.FromResult(f());
                shell.ShowLessonsCommand.Execute(null);
                Settle();
                Assert.True(shell.Lessons.IsOpen);
                Assert.True(shell.AnyOverlay);
                var view = Find<LessonsView>(window)!;
                Assert.NotNull(view);
                Assert.True(Inside(window, view), "the keys are not in the lessons; focus is on " + window.FocusManager!.GetFocusedElement());
                var banner = view.FindControl<Border>("Banner")!;
                foreach (bool dark in new[] { false, true })
                {
                    shell.Dark = dark;
                    Settle();
                    Assert.Equal(dark ? ThemeVariant.Dark : ThemeVariant.Light, window.ActualThemeVariant);
                    Assert.True(window.TryFindResource("Ogive.WarnSoft", window.ActualThemeVariant, out var soft));
                    Assert.Equal(((ISolidColorBrush)soft!).Color, Assert.IsAssignableFrom<ISolidColorBrush>(banner.Background).Color);
                    var scroll = view.FindControl<ScrollViewer>("LessonScroll")!;
                    foreach (var line in shell.Lessons.Lines)
                    {
                        bool moves = line.Id != shell.Lessons.LessonId;
                        scroll.ScrollToEnd();
                        Settle();
                        shell.Lessons.ChooseLesson(line);
                        Settle();
                        if (moves) Assert.Equal(0, scroll.Offset.Y);   // a new lesson starts at its top
                        Assert.True(banner.IsEffectivelyVisible, line.Id + ": no banner");
                        Assert.Equal("Teaching example, not load data", AutomationProperties.GetName(banner));
                        Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Teaching example, not load data" && t.IsEffectivelyVisible);
                        Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Model estimate" && t.IsEffectivelyVisible);
                        Assert.True(view.FindControl<CurveChart>("Chart")!.IsEffectivelyVisible, line.Id + ": no chart");
                        Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(view.FindControl<CurveChart>("Chart")!)));
                        foreach (var b in view.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible))
                            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(b)), line.Id + ": a button with no name: " + b.Content);
                        var steps = view.GetVisualDescendants().OfType<SegButton>().Where(b => b.IsEffectivelyVisible).ToList();
                        Assert.Equal(shell.Lessons.Steps.Count, steps.Count);
                    }
                }
            }
            finally
            {
                shell.Lessons.Close();
                Application.Current.RequestedThemeVariant = was;
                window.Close();
            }
        });
    }

    [Fact]
    public void The_arrows_step_the_try_and_Escape_closes_the_sheet_and_gives_the_keys_back()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var (window, shell, anchor) = Start();
            using var _shell = shell;
            shell.Lessons.Work = f => Task.FromResult(f());
            string load = shell.Session!.Doc.Snapshot().ToString();
            shell.ShowLessonsCommand.Execute(null);
            Settle();
            shell.Lessons.ChooseLesson(shell.Lessons.Lines.Single(l => l.Id == "charge"));
            Settle();
            var view = Find<LessonsView>(window)!;
            var start = view.GetVisualDescendants().OfType<SegButton>().Single(b => b.IsOn);
            start.Focus(NavigationMethod.Tab);
            Settle();
            Assert.Equal(2, shell.Lessons.Step);
            Key(window, PhysicalKey.ArrowRight);
            Assert.Equal(3, shell.Lessons.Step);
            Assert.True(shell.Lessons.CanReset);
            Assert.Single(shell.Lessons.Chart.Overlays);
            Key(window, PhysicalKey.End);
            Assert.Equal(4, shell.Lessons.Step);
            Key(window, PhysicalKey.Home);
            Assert.Equal(0, shell.Lessons.Step);
            Assert.IsType<SegButton>(window.FocusManager!.GetFocusedElement());
            // Tab leaves the steps in one stop
            Key(window, PhysicalKey.Tab);
            Assert.IsNotType<SegButton>(window.FocusManager!.GetFocusedElement());
            Assert.True(Inside(window, view));

            Key(window, PhysicalKey.Escape);
            Assert.False(shell.Lessons.IsOpen);
            Assert.False(shell.AnyOverlay);
            Assert.Same(anchor, window.FocusManager!.GetFocusedElement());
            Assert.Equal(load, shell.Session!.Doc.Snapshot().ToString());   // the open load is as it was
            window.Close();
        });
    }

    [Fact]
    public void The_search_box_finds_the_lessons()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var (window, shell, _) = Start();
            using var _shell = shell;
            shell.Lessons.Work = f => Task.FromResult(f());
            shell.Palette.Open();
            shell.Palette.Query = "Lessons";
            Settle();
            var item = shell.Palette.Items.First(i => i.Title == Loc.T("Lessons.Title"));
            item.Run();
            Settle();
            Assert.True(shell.Lessons.IsOpen);
            shell.Lessons.Close();
            window.Close();
        });
    }
}
