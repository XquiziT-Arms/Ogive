using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Learn;
using Ogive.Features.Shell;
using Xunit;
using static Ogive.Tests.FocusTests;

namespace Ogive.Tests;

/// <summary>The help's search box from the keys (Ctrl+F, ⌘F on a Mac), its hits and their marks, and
/// the keyboard sheet's filter, with every key shown whole at 100, 150 and 200 per cent.</summary>
public sealed class Round79HelpUiTests
{
    static RawInputModifiers Cmd => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    static void Key(Window w, PhysicalKey key, RawInputModifiers mods = RawInputModifiers.None)
    {
        w.KeyPressQwerty(key, mods);
        w.KeyReleaseQwerty(key, mods);
        Settle();
    }

    static IInputElement? Focused(Window w) => w.FocusManager!.GetFocusedElement();

    [Fact]
    public void Ctrl_F_puts_the_keys_in_the_help_search_the_hits_show_and_Enter_opens_the_first_with_its_words_marked()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var (window, shell, _) = Start();
            using var _shell = shell;
            shell.OpenHelp(HelpPages.All[0].Id);
            Settle();
            var view = Find<LearnView>(window)!;
            var box = view.FindControl<TextBox>("HelpSearchBox")!;
            Key(window, PhysicalKey.F, Cmd);
            Assert.Same(box, Focused(window));
            Assert.Equal(Loc.T("HelpR79.SearchName"), AutomationProperties.GetName(box));
            Assert.Equal(Loc.F("HelpR79.SearchHint", LearnViewModel.SearchKey), box.PlaceholderText);

            window.KeyTextInput("comparator");
            Settle();
            Assert.Equal("comparator", shell.Learn.HelpQuery);
            var count = view.FindControl<TextBlock>("HelpCountLine")!;
            Assert.True(count.IsEffectivelyVisible);
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(count));
            Assert.Equal(shell.Learn.HelpCount, count.Text);
            var hits = view.FindControl<ItemsControl>("HitList")!;
            Assert.True(hits.IsEffectivelyVisible);
            Assert.False(view.FindControl<ScrollViewer>("PageListScroll")!.IsEffectivelyVisible);
            var buttons = hits.GetVisualDescendants().OfType<Button>().ToList();
            Assert.Equal(shell.Learn.Hits.Count, buttons.Count);
            Assert.Equal(shell.Learn.Hits[0].Spoken, AutomationProperties.GetName(buttons[0]));
            Assert.True(buttons[0].GetVisualDescendants().OfType<MarkedText>().Single().MarkCount > 0);

            // Down goes to the first hit and back up to the box
            Key(window, PhysicalKey.ArrowDown);
            Assert.Same(buttons[0], Focused(window));
            Key(window, PhysicalKey.ArrowUp);
            Assert.Same(box, Focused(window));

            Key(window, PhysicalKey.Enter);
            var first = shell.Learn.Hits[0].Hit;
            Assert.Equal(first.PageId, shell.Learn.PageId);
            var marked = view.FindControl<ItemsControl>("ParagraphList")!.GetVisualDescendants().OfType<MarkedText>().ToList();
            Assert.True(marked.Sum(m => m.MarkCount) > 0);
            Assert.Contains(marked, m => m.MarkCount > 0 && m.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Any(r => r.Classes.Contains("mark")));

            // Esc empties the box, then closes the sheet
            box.Focus();
            Settle();
            Key(window, PhysicalKey.Escape);
            Assert.True(shell.Learn.IsOpen);
            Assert.Equal("", shell.Learn.HelpQuery);
            Assert.True(view.FindControl<ScrollViewer>("PageListScroll")!.IsEffectivelyVisible);
            Assert.Equal(0, view.FindControl<ItemsControl>("ParagraphList")!.GetVisualDescendants().OfType<MarkedText>().Sum(m => m.MarkCount));
            Key(window, PhysicalKey.Escape);
            Assert.False(shell.Learn.IsOpen);
            window.Close();
        });
    }

    [Theory]
    [InlineData("en", 1.0)]
    [InlineData("en", 1.5)]
    [InlineData("en", 2.0)]
    [InlineData("de", 1.5)]
    [InlineData("ru", 2.0)]
    public void Every_key_of_the_keyboard_sheet_shows_whole_at_every_size_and_the_filter_takes_Ctrl_F(string code, double scale)
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use(code);
            try
            {
                var (window, shell, _) = Start();
                using var _shell = shell;
                double before = shell.TextScale;
                try
                {
                    shell.SetTextScale(scale);
                    Settle();
                    var (_, _, view) = OpenSheet("shortcuts", window, shell);
                    Settle();
                    var v = view()!;
                    var list = v.FindControl<ScrollViewer>("First")!;
                    Assert.Same(list, Focused(window));   // the list takes the keys first (K4)
                    AllKeysWhole(window, list, code, scale);

                    Key(window, PhysicalKey.F, Cmd);
                    var filter = v.FindControl<TextBox>("Filter")!;
                    Assert.Same(filter, Focused(window));
                    Assert.Equal(Loc.T("KeysR79.FilterName"), AutomationProperties.GetName(filter));
                    window.KeyTextInput("tab");
                    Settle();
                    var counted = v.FindControl<TextBlock>("FilterCount")!;
                    Assert.True(counted.IsEffectivelyVisible);
                    Assert.Equal(shell.ShortcutCount, counted.Text);
                    Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(counted));
                    AllKeysWhole(window, list, code, scale);
                    // Copy and Print sit inside the card
                    foreach (var name in new[] { "CopyKeys", "PrintKeys" })
                    {
                        var b = v.FindControl<Button>(name)!;
                        var right = b.TranslatePoint(new Point(b.Bounds.Width, 0), window)!.Value.X;
                        Assert.True(right <= window.Bounds.Width, $"{name} ends at {right}");
                        var label = b.GetVisualDescendants().OfType<TextBlock>().First();
                        Assert.True(label.DesiredSize.Width <= b.Bounds.Width + 0.5, $"{name}'s label is cut");
                    }
                    Key(window, PhysicalKey.ArrowDown);
                    Assert.Same(list, Focused(window));
                    Key(window, PhysicalKey.Escape);
                    Assert.True(shell.ShortcutsOpen);
                    Assert.Equal("", shell.ShortcutFilter);
                    Key(window, PhysicalKey.Escape);
                    Assert.False(shell.ShortcutsOpen);
                }
                finally { shell.SetTextScale(before); }
                window.Close();
            }
            finally { Loc.Use("en"); }
        });
    }

    /// <summary>Every key box of the list is as wide as its key's name and inside the list, left and right.</summary>
    static void AllKeysWhole(Window window, ScrollViewer list, string code, double scale)
    {
        var keys = list.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("key")).ToList();
        Assert.NotEmpty(keys);
        double left = list.TranslatePoint(new Point(0, 0), window)!.Value.X, right = list.TranslatePoint(new Point(list.Bounds.Width, 0), window)!.Value.X;
        foreach (var key in keys)
        {
            var text = (TextBlock)key.Child!;
            Assert.True(text.DesiredSize.Width <= text.Bounds.Width + 0.5, $"{code} {scale}: '{text.Text}' is cut ({text.DesiredSize.Width} in {text.Bounds.Width})");
            var at = key.TranslatePoint(new Point(0, 0), window)!.Value.X;
            var end = key.TranslatePoint(new Point(key.Bounds.Width, 0), window)!.Value.X;
            Assert.True(at >= left - 0.5 && end <= right + 0.5, $"{code} {scale}: '{text.Text}' runs out of the list ({at}–{end} in {left}–{right})");
        }
    }
}
