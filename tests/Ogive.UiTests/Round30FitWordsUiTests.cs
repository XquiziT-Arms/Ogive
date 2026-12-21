using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Ogive.SelfTest;

namespace Ogive.Tests;

/// <summary>The fit check finds a heading broken inside a word ("Opublikow / ane (ft/s)") and a box
/// whose placeholder is cut, on the 3.4 sheets. Breaks at spaces, after a hyphen, and inside Chinese or Japanese text
/// (which breaks anywhere) are fine, and so is a sentence (a long path or a unit may have to break).</summary>
public sealed class Round30FitWordsUiTests
{
    /// <summary>Named like the Cases sheet, so the word checks look inside it without the shots' <c>--fit-words</c>.</summary>
    sealed class CasesView : StackPanel { }

    sealed class OtherView : StackPanel { }

    static TextBlock Heading(string text, double width) =>
        new() { Text = text, Width = width, FontSize = 14, FontFamily = FontFamily.Default, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };

    /// <summary>The width a word takes in a heading's font (the headless font is wider than Inter).</summary>
    static double Wide(string text) => new Avalonia.Media.TextFormatting.TextLayout(text, new Typeface(FontFamily.Default), 14, Brushes.Black).Width;

    static List<string> Check(Panel host, params Control[] items)
    {
        foreach (var c in items) host.Children.Add(c);
        var window = new Window { Width = 900, Height = 700, Content = host };
        Avalonia.Controls.NameScope.SetNameScope(window, new Avalonia.Controls.NameScope());   // FitAudit looks for "Root"
        window.Show();
        for (int i = 0; i < 6; i++) Dispatcher.UIThread.RunJobs();
        var lines = FitAudit.Check(window, "t").ToList();
        window.Close();
        return lines;
    }

    [Fact]
    public void A_heading_broken_inside_a_word_is_reported_and_breaks_at_spaces_are_not() => HeadlessUi.Run(() =>
    {
        var lines = Check(new CasesView(),
            Heading("Veröffentlichter Druck", 40),
            Heading("ab cd ef gh", 30),
            Heading("Druck-Differenz", Math.Max(Wide("Druck-"), Wide("Differenz")) + 2),   // room for each half, not both
            Heading("已发布已发布已发布已发布", 40),
            Heading("A sentence, not a heading: /var/folders/a-very-long-path-without-spaces", 60));
        Assert.Contains(lines, l => l.Contains("\"Veröffentlichter Druck\" breaks inside \"Veröffentlichter\""));
        Assert.DoesNotContain(lines, l => l.Contains("ab cd ef gh") || l.Contains("已发布") || l.Contains("sentence"));
        Assert.DoesNotContain(lines, l => l.Contains("Druck-Differenz") && l.Contains("breaks inside"));
    });

    [Fact]
    public void A_cut_placeholder_is_reported_and_one_that_fits_is_not() => HeadlessUi.Run(() =>
    {
        var lines = Check(new CasesView(),
            new TextBox { Width = 70, PlaceholderText = "Values in in, separated by spaces", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left },
            new TextBox { Width = 400, PlaceholderText = "Note", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left });
        Assert.Contains(lines, l => l.Contains("\"Values in in, separated by spaces\" placeholder cut by"));
        Assert.DoesNotContain(lines, l => l.Contains("\"Note\""));
    });

    [Fact]
    public void The_word_checks_keep_to_the_three_four_sheets_unless_asked() => HeadlessUi.Run(() =>
    {
        var lines = Check(new OtherView(), Heading("Veröffentlichter Druck", 40),
            new TextBox { Width = 70, PlaceholderText = "Values in in, separated by spaces" });
        Assert.DoesNotContain(lines, l => l.Contains("breaks inside") || l.Contains("placeholder cut"));
    });

    [Fact]
    public void A_line_break_inside_a_word_is_found_from_the_layout()
    {
        // the pure part: the lines a layout made, and where they split
        HeadlessUi.Run(() =>
        {
            var face = new Typeface(FontFamily.Default);
            var broken = new Avalonia.Media.TextFormatting.TextLayout("Opublikowane (ft/s)", face, 13, Brushes.Black, textWrapping: TextWrapping.Wrap, maxWidth: 30);
            Assert.Equal("Opublikowane", FitAudit.BrokenWord("Opublikowane (ft/s)", broken));
            var spaced = new Avalonia.Media.TextFormatting.TextLayout("Model\n(ft/s)", face, 13, Brushes.Black, textWrapping: TextWrapping.Wrap, maxWidth: 400);
            Assert.Null(FitAudit.BrokenWord("Model\n(ft/s)", spaced));
        });
    }
}
