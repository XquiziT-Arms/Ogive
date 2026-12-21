using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Ogive.Controls;
using Ogive.SelfTest;
using Xunit;

namespace Ogive.Tests;

/// <summary>A heading with a soft hyphen (U+00AD) that breaks there shows a hyphen at the
/// end of its line ("Mündungs-" over "druck"), keeps its text as written, and shows no hyphen when it fits on one line. The
/// fit check lists a plain text that breaks at a soft hyphen (which Avalonia draws as nothing), and not this one.</summary>
public sealed class Round76HyphenUiTests
{
    const string Word = "Mündungs­druck";

    static T Make<T>(double width) where T : TextBlock, new() =>
        new() { Text = Word, Width = width, FontSize = 14, FontFamily = FontFamily.Default, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };

    static double Wide(string text) => new Avalonia.Media.TextFormatting.TextLayout(text, new Typeface(FontFamily.Default), 14, Brushes.Black).Width;

    static Window Show(params Control[] items)
    {
        var host = new StackPanel();
        foreach (var c in items) host.Children.Add(c);
        var window = new Window { Width = 900, Height = 700, Content = host };
        NameScope.SetNameScope(window, new NameScope());   // FitAudit looks for "Root"
        window.Show();
        for (int i = 0; i < 6; i++) Dispatcher.UIThread.RunJobs();
        return window;
    }

    static string Line(TextBlock t, int i, string drawn)
    {
        var line = t.TextLayout.TextLines[i];
        // the zero-width space after a hyphen shown draws nothing, at the end of a line or the start of the next
        return drawn.Substring(line.FirstTextSourceIndex, line.Length).Replace("\u200B", "");
    }

    [Fact]
    public void A_break_at_a_soft_hyphen_shows_a_hyphen_and_the_text_stays_as_written() => HeadlessUi.Run(() =>
    {
        // room for "Mündungs-" but not for the whole word
        double room = Wide("Mündungs-") + 2;
        Assert.True(room < Wide("Mündungsdruck"));
        var narrow = Make<HyphenText>(room);
        var wide = Make<HyphenText>(400);
        var window = Show(narrow, wide);

        Assert.Equal(Word, narrow.Text);
        Assert.Equal("Mündungs-\u200Bdruck", narrow.Drawn);
        Assert.Equal(2, narrow.TextLayout.TextLines.Count);
        Assert.Equal("Mündungs-", Line(narrow, 0, narrow.Drawn));
        Assert.Equal("druck", Line(narrow, 1, narrow.Drawn));
        Assert.True(narrow.TextLayout.TextLines[0].Width <= room + 0.5);

        // on one line the soft hyphen stays a soft hyphen: nothing drawn
        Assert.Equal(Word, wide.Drawn);
        Assert.Single(wide.TextLayout.TextLines);
        window.Close();
    });

    [Fact]
    public void The_fit_check_lists_a_plain_text_that_breaks_at_a_soft_hyphen_and_not_a_hyphen_text() => HeadlessUi.Run(() =>
    {
        double room = Wide("Mündungs-") + 2;
        var window = Show(Make<TextBlock>(room), Make<HyphenText>(room));
        var lines = FitAudit.Check(window, "t").Where(l => l.Contains("soft hyphen")).ToList();
        window.Close();
        Assert.Single(lines);
        Assert.Contains("breaks at a soft hyphen and shows no hyphen", lines[0]);
    });

    [Fact]
    public void A_hyphen_that_would_not_end_its_line_goes_back_to_a_soft_hyphen() => HeadlessUi.Run(() =>
    {
        // two soft hyphens; room for "Mündungs" but not "Mündungs-": the hyphen moves the break to the space before
        string text = "ab Mündungs­druck­wert";
        double room = Wide("ab Mündungs") + 0.5;
        var t = new HyphenText { Text = text, Width = room, FontSize = 14, FontFamily = FontFamily.Default, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        var window = Show(t);
        // each hyphen drawn ends a line, and no line ends at a soft hyphen
        var lines = Enumerable.Range(0, t.TextLayout.TextLines.Count).Select(i => Line(t, i, t.Drawn)).ToList();
        window.Close();
        Assert.All(lines.SkipLast(1), l => Assert.False(l.EndsWith('­')));
        Assert.All(lines, l => Assert.True(!l.Contains('-') || l.EndsWith('-'), l));
        Assert.Equal(text, t.Drawn.Replace(HyphenText.Shown, "­"));
    });

    [Theory]
    [InlineData(68.0)]
    [InlineData(60.0)]
    [InlineData(52.0)]
    public void A_right_aligned_header_capped_in_width_is_as_tall_as_its_lines(double cap) => HeadlessUi.Run(() =>
    {
        // Calibration's predicted column head: capped width, right-aligned, so it is arranged at its own widest line
        var head = new HyphenText { Text = "Vorher\u00ADgesagt (ft/\u2060s)", MaxWidth = cap, FontSize = 11, FontFamily = FontFamily.Default,
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Right, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        var window = Show(head);
        string lines = string.Join("|", head.TextLayout.TextLines.Select(x => head.Drawn.Substring(x.FirstTextSourceIndex, x.Length)));
        Assert.True(head.TextLayout.Height <= head.Bounds.Height + 0.5, $"drawn '{lines}' at {head.Bounds.Width:0.0}x{head.Bounds.Height:0.0}");
        Assert.All(head.TextLayout.TextLines, l => Assert.True(l.Width <= head.Bounds.Width + 0.5, lines));
        Assert.DoesNotContain(FitAudit.Check(window, "capped"), l => l.Contains("Vorher"));
        window.Close();
    });

    /// <summary>Two soft hyphens, at every width from too narrow to one line: no hyphen starts a line or stands alone, no
    /// line breaks at a soft hyphen unmarked (shown as text, or drawn after its line when it did not fit), and the text
    /// stays as written.</summary>
    [Theory]
    [InlineData(60)] [InlineData(70)] [InlineData(80)] [InlineData(90)] [InlineData(100)]
    [InlineData(110)] [InlineData(120)] [InlineData(130)] [InlineData(400)]
    public void Two_soft_hyphens_break_marked_at_any_width(double width) => HeadlessUi.Run(() =>
    {
        string text = "Mündungs\u00ADgeschwin\u00ADdigkeit (ft/\u2060s)";
        var t = new HyphenText { Text = text, Width = width, FontSize = 12, FontFamily = FontFamily.Default, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        var window = Show(t);
        Assert.Equal(text, t.Drawn.Replace(HyphenText.Shown, "\u00AD"));
        var lines = t.TextLayout.TextLines;
        var drawnAfter = HyphenText.SoftEnds(t.Drawn, t.TextLayout);
        for (int i = 0; i < lines.Count; i++)
        {
            int from = lines[i].FirstTextSourceIndex, end = Math.Min(t.Drawn.Length, from + lines[i].Length);
            string line = t.Drawn[from..end].Replace("\u200B", "");
            Assert.False(line.TrimStart().StartsWith('-'), $"line {i} \"{line}\" starts with a hyphen at {width}");
            if (i + 1 == lines.Count || end >= t.Drawn.Length) continue;
            bool atSoft = t.Drawn[end - 1] == HyphenText.Soft || t.Drawn[end] == HyphenText.Soft;
            Assert.True(!atSoft || drawnAfter.Contains(i), $"line {i} \"{line}\" breaks at a soft hyphen unmarked at {width}");
        }
        if (width >= 400) Assert.Equal(text, t.Drawn);   // one line
        Assert.DoesNotContain(FitAudit.Check(window, "two"), l => l.Contains("soft hyphen"));
        window.Close();
    });
}
