using Avalonia.Controls;
using Avalonia.Media.TextFormatting;

namespace Ogive.Controls;

/// <summary>A text that shows a hyphen where it breaks a line at a soft hyphen (U+00AD).
/// Avalonia 12.1 breaks a line there but draws nothing, so "Geschwin­digkeit" showed as "Geschwin" over "digkeit". Its text
/// is never changed (a screen reader and a copy get the words as written); only the lines drawn are: a soft hyphen a line
/// ends at becomes "-" and a zero-width space (U+200B, drawn as nothing, so the hyphen shown is told from one written),
/// and the text is laid out again, so the hyphen has its room. Avalonia cannot do this for every text: its text layout takes only its own lines (a line from a
/// formatter of ours is refused), so the texts that carry soft hyphens and wrap use this control, and the fit check
/// (<see cref="SelfTest.FitAudit"/>) lists any plain text that breaks at a soft hyphen. Styled as a TextBlock.</summary>
public class HyphenText : TextBlock
{
    public const char Soft = '­';

    /// <summary>What a soft hyphen a line ends at is drawn as: a hyphen, then a break that draws nothing.</summary>
    public const string Shown = "-​";

    protected override Type StyleKeyOverride => typeof(TextBlock);

    /// <summary>The text as last drawn: with <see cref="Shown"/> at each soft hyphen a line ends at.</summary>
    public string Drawn { get; private set; } = "";

    protected override TextLayout CreateTextLayout(string? text)
    {
        var layout = base.CreateTextLayout(text);
        Drawn = text ?? "";
        // text from inlines is laid out from its runs, not from text; those texts do not use this control
        if (text is null || text.IndexOf(Soft) < 0 || Inlines is { Count: > 0 }) return layout;
        var (drawn, laid) = Lay(text, layout, base.CreateTextLayout);
        Drawn = drawn;
        return laid;
    }

    /// <summary>The text with <see cref="Shown"/> at each soft hyphen a line ends at, and its layout. <paramref name="first"/>
    /// is <paramref name="text"/> laid out; <paramref name="lay"/> lays out a text the same way. A hyphen takes room, so the
    /// text is laid out again until no line ends at a soft hyphen and each hyphen shown ends its line. A hyphen that does not
    /// end its line (it did not fit, so the line broke before it, or the line no longer breaks there) goes back to the soft
    /// hyphen for good; if a line still ends at that one, <see cref="RenderTextLayout"/> draws its hyphen.</summary>
    public static (string Drawn, TextLayout Layout) Lay(string text, TextLayout first, Func<string, TextLayout> lay)
    {
        var at = new List<int>();
        for (int i = text.IndexOf(Soft); i >= 0; i = text.IndexOf(Soft, i + 1)) at.Add(i);
        var shown = new bool[at.Count];
        var stuck = new bool[at.Count];
        string drawn = text;
        var layout = first;
        for (int round = 0; round < 8; round++)
        {
            var ends = LineEnds(layout);
            bool changed = false;
            var was = (bool[])shown.Clone();
            for (int k = 0, shift = 0; k < at.Count; shift += was[k] ? Shown.Length - 1 : 0, k++)
            {
                int i = at[k] + shift;   // where hyphen k is in the text drawn
                if (shown[k] && (ends.Contains(i) || !ends.Contains(i + 1) && !ends.Contains(i + Shown.Length)))   // the break falls after the hyphen or after the space, not before it
                    (shown[k], stuck[k], changed) = (false, true, true);
                else if (!shown[k] && !stuck[k] && (ends.Contains(i + 1) || ends.Contains(i)))   // a line ends at it, or just before it
                    (shown[k], changed) = (true, true);
            }
            if (!changed) return (drawn, layout);
            var b = new System.Text.StringBuilder(text.Length + at.Count);
            for (int k = 0, from = 0; k <= at.Count; k++)
            {
                int to = k < at.Count ? at[k] : text.Length;
                b.Append(text, from, to - from);
                if (k < at.Count) b.Append(shown[k] ? Shown : Soft.ToString());
                from = to + 1;
            }
            if (!ReferenceEquals(layout, first)) layout.Dispose();
            drawn = b.ToString();
            layout = lay(drawn);
        }
        return (drawn, layout);
    }

    /// <summary>The lines (by index) that end at a soft hyphen still: their hyphen is drawn after the line.</summary>
    public static IReadOnlyList<int> SoftEnds(string text, TextLayout layout)
    {
        var lines = layout.TextLines;
        var list = new List<int>();
        for (int i = 0; i + 1 < lines.Count; i++)
        {
            int end = lines[i].FirstTextSourceIndex + lines[i].Length;
            if (end > 0 && end < text.Length && (text[end - 1] == Soft || text[end] == Soft)) list.Add(i);
        }
        return list;
    }

    protected override void RenderTextLayout(Avalonia.Media.DrawingContext context, Avalonia.Point origin)
    {
        base.RenderTextLayout(context, origin);
        var layout = TextLayout;
        if (Drawn.IndexOf(Soft) < 0 || layout is null) return;
        var soft = SoftEnds(Drawn, layout);
        if (soft.Count == 0) return;
        // a hyphen that did not fit as text: drawn after its line, on the same baseline
        using var dash = new TextLayout("-", new Avalonia.Media.Typeface(FontFamily, FontStyle, FontWeight, FontStretch), FontSize, Foreground);
        double y = origin.Y;
        var lines = layout.TextLines;
        for (int i = 0, s = 0; i < lines.Count && s < soft.Count; y += lines[i].Height, i++)
            if (soft[s] == i)
            {
                dash.Draw(context, new Avalonia.Point(origin.X + lines[i].Start + lines[i].Width, y + lines[i].Baseline - dash.Baseline));
                s++;
            }
    }

    /// <summary>Where each line but the last ends: the index of the first character of the next line.</summary>
    static HashSet<int> LineEnds(TextLayout layout)
    {
        var lines = layout.TextLines;
        var ends = new HashSet<int>();
        for (int i = 0; i + 1 < lines.Count; i++) ends.Add(lines[i].FirstTextSourceIndex + lines[i].Length);
        return ends;
    }

    /// <summary>True when <paramref name="layout"/> of <paramref name="text"/> ends a line at a soft hyphen: drawn by a
    /// plain text, that line shows no hyphen (the fit check's line).</summary>
    public static bool BreaksAtSoftHyphen(string text, TextLayout layout) => SoftEnds(text, layout).Count > 0;
}
