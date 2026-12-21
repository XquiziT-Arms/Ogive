using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Ogive.SelfTest;

/// <summary>The fit check for the languages, shared by the shots tool (<c>--fit</c>) and the self-test, so both measure
/// with the same limits: each text on screen that is wider than its place (cut or ended in an ellipsis, unless its
/// tooltip, or a line of it, holds the whole text), has more lines than it may, is taller than its place, or runs past the edge of
/// something it sits in. Text is measured with the fonts the platform really has.</summary>
public static class FitAudit
{
    /// <summary>One line per text that does not fit: <c>FIT scene: "text" why</c>.</summary>
    public static IEnumerable<string> Check(Window win, string scene)
    {
        foreach (var line in Texts(win, win, scene)) yield return line;
        foreach (var line in Bar(win, scene)) yield return line;
        foreach (var line in Sheets(win, scene)) yield return line;
        foreach (var line in Popups(win, scene)) yield return line;
    }

    /// <summary>Only the pop-ups (every sheet's card and the question box): their texts, their place in the window
    /// and <see cref="Popups"/>. The shots tool runs it again at 150, 200 and 250 % display scale and in the least window.</summary>
    public static IEnumerable<string> CheckPopups(Window win, string scene)
    {
        foreach (var card in Cards(win))
            foreach (var line in Texts(win, card, scene)) yield return line;
        foreach (var line in Sheets(win, scene)) yield return line;
        foreach (var line in Popups(win, scene)) yield return line;
    }

    /// <summary>Whether a pop-up is open (a sheet's card or the question box).</summary>
    public static bool HasPopup(Window win) => Cards(win).Any();

    static IEnumerable<Border> Cards(Window win) =>
        win.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("overlay") && b.IsEffectivelyVisible && b.Bounds.Width > 0).ToList();

    static string SheetName(Border card) => card.Name is "ConfirmBox" ? "question" : card.Name is "ModelCard" ? "model"
        : card.DataContext?.GetType().Name.Replace("ViewModel", "") ?? "sheet";

    /// <summary>The text as drawn is laid out at <paramref name="room"/> and its lines are inside its height and width.</summary>
    static bool DrawnFits(TextBlock t, double room) =>
        t.TextLayout is { } drawn && Math.Abs(drawn.MaxWidth - room) < 0.5 && drawn.Height <= t.Bounds.Height + 2 && drawn.WidthIncludingTrailingWhitespace <= room + 1;

    /// <summary>The texts under <paramref name="root"/> that do not fit.</summary>
    static IEnumerable<string> Texts(Window win, Avalonia.Visual root, string scene)
    {
        var frame = Frame(win);
        foreach (var t in root.GetVisualDescendants().OfType<TextBlock>())
        {
            string text = t.Text ?? t.Inlines?.Text ?? "";
            if (text.Length == 0 || !t.IsEffectivelyVisible || t.Bounds.Width <= 0) continue;
            // (words F2): a text that shows its soft-hyphen breaks is measured as it draws them
            var own = t is Controls.HyphenText h && h.Drawn.Length > 0 && h.Drawn.Replace(Controls.HyphenText.Shown, "\u00AD") == text ? h : null;
            if (own != null) text = own.Drawn;
            var face = new Avalonia.Media.Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch);
            bool wraps = t.TextWrapping != Avalonia.Media.TextWrapping.NoWrap;
            double room = t.Bounds.Width - t.Padding.Left - t.Padding.Right;
            var layout = new Avalonia.Media.TextFormatting.TextLayout(text, face, t.FontSize, t.Foreground,
                textWrapping: t.TextWrapping, maxWidth: wraps ? Math.Max(1, room) : double.PositiveInfinity, letterSpacing: t.LetterSpacing, lineHeight: t.LineHeight);
            // A text that shows its soft-hyphen breaks is measured by the lines it draws (laid out again,
            // the hyphen it took room for can fall to a line of its own)
            // (only when it changed a line: a text it draws as written is laid out again like any other)
            if (own != null && wraps && (own.Drawn.Contains(Controls.HyphenText.Shown) || Controls.HyphenText.SoftEnds(own.Drawn, own.TextLayout).Count > 0))
                layout = own.TextLayout;
            else own = null;
            string? why = null;
            if (own != null && wraps)
            {
                // a hyphen that did not fit as text is drawn after its line, so it counts in that line's width
                var soft = Controls.HyphenText.SoftEnds(text, layout);
                double dash = 0;
                if (soft.Count > 0) { using var d = new Avalonia.Media.TextFormatting.TextLayout("-", face, t.FontSize, t.Foreground); dash = d.Width; }
                double widest = layout.TextLines.Select((l, i) => l.Width + (soft.Contains(i) ? dash : 0)).Max();
                if (widest > room + 1) why = $"wider by {widest - room:0}";
            }
            // ended in an ellipsis with the whole text in its tooltip (the tooltip itself, or one of its lines) is fine
            bool tipped = t.TextTrimming != Avalonia.Media.TextTrimming.None && ToolTip.GetTip(t) is string tip
                && (tip == text || tip.Split('\n').Contains(text));
            if (why != null) { }
            else if (!wraps && layout.Width > room + 1 && !tipped) why = $"wider by {layout.Width - room:0}";
            // So is a text held to its lines that ends in an ellipsis with the whole text in its tooltip (Learn's input cards)
            else if (wraps && t.MaxLines > 0 && layout.TextLines.Count > t.MaxLines && !tipped) why = $"{layout.TextLines.Count} lines, room for {t.MaxLines}";
            // At 200 and 250 % a text laid out again at its width can break a line the text as drawn did not (a line a
            // hair under its room); what is drawn, laid out at this width and inside its height, is what counts
            else if (wraps && layout.Height > t.Bounds.Height + 2 && !DrawnFits(t, room)) why = $"taller by {layout.Height - t.Bounds.Height:0}";
            // One line in a place lower than its letters (a fixed height under a larger text, a 250 % display scale)
            else if (!wraps && layout.Height > t.Bounds.Height - t.Padding.Top - t.Padding.Bottom + 1.5)
                why = $"letters cut at the bottom by {layout.Height - (t.Bounds.Height - t.Padding.Top - t.Padding.Bottom):0}";
            // (words F2): a plain text breaks a line at a soft hyphen and draws no hyphen there
            else if (wraps && t is not Controls.HyphenText && Controls.HyphenText.BreaksAtSoftHyphen(text, layout)) why = "breaks at a soft hyphen and shows no hyphen";
            // A heading's word too long for its place is broken inside it ("Opublikow / ane")
            else if (wraps && Heading(text) && Worded(t) && BrokenWord(text, layout) is { } word) why = $"breaks inside \"{word}\"";
            // A box's placeholder sits in the box's scroller, so it is measured against what shows
            else if (!wraps && Placeholder(t) is { } shown && layout.Width > shown + 1 && Worded(t)) why = $"placeholder cut by {layout.Width - shown:0}";
            else
            {
                // past the edge of something it sits in (a button, a card, a column)
                var at = t.TranslatePoint(default, frame);
                // The right edge as drawn, so a text a Viewbox shrinks is measured at its drawn width
                double right = t.TranslatePoint(new Avalonia.Point(t.Bounds.Width, 0), frame)?.X ?? (at?.X ?? 0) + t.Bounds.Width;
                Avalonia.Visual? up = t.GetVisualParent();
                while (at != null && up != null && up != win && up != frame && why == null)
                {
                    // what a scroller holds can be scrolled to (the pages in a window smaller than they are laid out for)
                    if (up is ScrollViewer or Avalonia.Controls.Presenters.ScrollContentPresenter) break;
                    var edge = up.TranslatePoint(default, frame);
                    double edgeRight = up.TranslatePoint(new Avalonia.Point(up.Bounds.Width, 0), frame)?.X ?? (edge?.X ?? 0) + up.Bounds.Width;
                    if (edge != null && up.Bounds.Width > 0 && up is Control
                        && (right > edgeRight + 1.5 || at.Value.X < edge.Value.X - 1.5))
                        why = $"past the edge of {up.GetType().Name}";
                    up = up.GetVisualParent();
                }
            }
            if (why != null) yield return $"FIT {scene}: \"{text.Replace("\n", " ")}\" {why}";
        }
    }

    /// <summary>The sheets whose headings and placeholders the two word checks cover (the 3.4 sheets
    /// the words audit read: Batch, Cases, Manual check, Make it yours with its key editor). The other sheets still break
    /// a few headings in some languages (a known gap); <see cref="WordsEverywhere"/> (shots <c>--fit-words</c>)
    /// lists those too.</summary>
    static readonly HashSet<string> WordSheets = ["BatchView", "CasesView", "ManualView", "YoursView"];

    /// <summary>Run the word checks on every sheet, not only <see cref="WordSheets"/>.</summary>
    public static bool WordsEverywhere { get; set; }

    static bool Worded(Avalonia.Visual t) => WordsEverywhere || t.GetVisualAncestors().Any(a => WordSheets.Contains(a.GetType().Name));

    /// <summary>A heading or a label: a few words, not a sentence (a sentence may have to break a long path or a unit).</summary>
    static bool Heading(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length <= 4;

    /// <summary>The word a wrapped text is broken inside, or null. A line may end at a space, a
    /// hyphen or a dash; anywhere else between two letters of one word is a break inside it. Scripts written without
    /// spaces between words (Chinese, Japanese, Korean, Thai) break between their letters and are not counted.</summary>
    internal static string? BrokenWord(string text, Avalonia.Media.TextFormatting.TextLayout layout)
    {
        var lines = layout.TextLines;
        for (int i = 0; i + 1 < lines.Count; i++)
        {
            int end = lines[i].FirstTextSourceIndex + lines[i].Length;   // the first letter of the next line
            if (end <= 0 || end >= text.Length) continue;
            char before = text[end - 1], after = text[end];
            if (char.IsWhiteSpace(before) || char.IsWhiteSpace(after) || before is '-' or '\u00AD' or '\u200B' or '\u2010' or '\u2013' or '\u2014'
                || after is '\u00AD' || before == '/' && end >= 2 && text[end - 2] == '-' || BreaksAnywhere(before) || BreaksAnywhere(after)) continue;   // A line can end just before a soft hyphen, or after "-/" (da "Krudt-/hylstervolumen")
            int from = end, to = end;
            while (from > 0 && !char.IsWhiteSpace(text[from - 1])) from--;
            while (to < text.Length && !char.IsWhiteSpace(text[to])) to++;
            return text[from..to];
        }
        return null;
    }

    /// <summary>Letters of the scripts that break between any two of them.</summary>
    static bool BreaksAnywhere(char c) => c is >= '\u0E00' and <= '\u0E7F' or >= '\u1100' and <= '\u11FF' or >= '\u2E80' and <= '\u9FFF'
        or >= '\uAC00' and <= '\uD7AF' or >= '\uF900' and <= '\uFAFF' or >= '\uFF00' and <= '\uFFEF';

    /// <summary>The width a text box shows of its placeholder, or null for any other text. The
    /// placeholder is laid out at its full width inside the box's scroller, so it never looks wider than its place.</summary>
    static double? Placeholder(TextBlock t) =>
        t.Name is "PART_Placeholder" or "PART_Watermark" && t.TemplatedParent is TextBox && t.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault() is { } view
            && view.Bounds.Width > 0 ? view.Bounds.Width - t.Margin.Left - t.Margin.Right : null;

    /// <summary>What the checks measure in: the window's content inside the text size's transform (its own
    /// units, so a card at 200 % is measured against the room it is laid out in), or the window when there is none.</summary>
    static Avalonia.Visual Frame(Window win) => win.FindControl<Control>("Root") is { } root ? root : win;

    /// <summary>A sheet's card lies inside the window, and nothing on it is laid out past the place
    /// it sits in. A row too short for what it must hold (a picture with a least height, a list) otherwise draws over
    /// its neighbours or runs off the card, with every text in it still "fitting". What a scroller holds is laid out at
    /// its full length and may be scrolled to; a negative margin may reach as far as it says.</summary>
    internal static IEnumerable<string> Sheets(Window win, string scene)
    {
        var frame = Frame(win);
        var size = frame == win ? win.ClientSize : frame.Bounds.Size;
        foreach (var card in Cards(win))
        {
            string name = SheetName(card);
            // a card on a page that is itself laid out wider than the window can be scrolled to with the page
            if (card.TranslatePoint(default, frame) is { } at && !card.GetVisualAncestors().OfType<ScrollViewer>().Any())
            {
                var r = new Rect(at, card.Bounds.Size);
                if (r.X < -1 || r.Y < -1 || r.Right > size.Width + 1 || r.Bottom > size.Height + 1)
                    yield return $"FIT {scene}: the {name} sheet ({r.Width:0}×{r.Height:0} at {r.X:0},{r.Y:0}) runs past the window ({size.Width:0}×{size.Height:0})";
            }
            var seen = new HashSet<string>();
            foreach (var c in card.GetVisualDescendants().OfType<Control>())
            {
                if (!c.IsEffectivelyVisible || c.GetVisualParent() is not Control up || up.Bounds.Width <= 0) continue;
                // a control's own template parts (a check box's box and words) are its maker's business: the control is checked
                if (up is Avalonia.Controls.Presenters.ScrollContentPresenter or Canvas || c.RenderTransform != null || c.TemplatedParent != null) continue;
                var m = c.Margin;
                var room = new Rect(-Math.Max(0, -m.Left), -Math.Max(0, -m.Top),
                    up.Bounds.Width + Math.Max(0, -m.Left) + Math.Max(0, -m.Right), up.Bounds.Height + Math.Max(0, -m.Top) + Math.Max(0, -m.Bottom));
                var b = c.Bounds;
                string? why = b.Bottom > room.Bottom + 1.5 ? $"{b.Bottom - room.Bottom:0} below" : b.Y < room.Y - 1.5 ? $"{room.Y - b.Y:0} above"
                    : b.Right > room.Right + 1.5 ? $"{b.Right - room.Right:0} right of" : b.X < room.X - 1.5 ? $"{room.X - b.X:0} left of" : null;
                if (why == null) continue;
                string what = c.Name is { Length: > 0 } n ? n : c is TextBlock t ? $"\"{t.Text}\"" : c.GetType().Name;
                if (Environment.GetEnvironmentVariable("OGIVE_FIT_PATH") != null)   // where it sits, to find it in the view
                    what += " in " + string.Join("/", c.GetVisualAncestors().TakeWhile(v => v != card).Reverse().Select(v => v is Control k && k.Name is { Length: > 0 } kn ? kn : v.GetType().Name));
                string line = $"FIT {scene}: {what} on the {name} sheet runs {why} its {up.GetType().Name}";
                if (seen.Add(line)) yield return line;
            }
        }
    }

    /// <summary>What made a pop-up hard to use at 250 % display scale on Windows (the Import sheet): a scroll bar
    /// drawn over what it scrolls; the buttons that end a sheet (its primary button, Cancel, Close, Done and the buttons
    /// beside them) out of view or cut off, scrolled away with the content instead of kept under it; choices of which
    /// none is on, drawn as plain words; and one text drawn over another. Font-free, so the UI tests run it too.</summary>
    public static IEnumerable<string> Popups(Window win, string scene)
    {
        foreach (var card in Cards(win))
        {
            string name = SheetName(card);
            var seen = new HashSet<string>();
            foreach (var line in Bars(card, name, scene).Concat(Ends(card, name, scene)).Concat(Choices(card, name, scene)).Concat(Overlaps(card, name, scene)))
                if (seen.Add(line)) yield return line;
        }
    }

    static Rect? In(Avalonia.Visual v, Avalonia.Visual to) => v.TranslatePoint(default, to) is { } p ? new Rect(p, v.Bounds.Size) : null;

    static IEnumerable<string> Bars(Border card, string name, string scene)
    {
        foreach (var sv in card.GetVisualDescendants().OfType<ScrollViewer>().Where(v => v.IsEffectivelyVisible && v.Bounds.Width > 0))
        {
            if (sv.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>().FirstOrDefault(p => p.TemplatedParent == sv) is not { } content
                || In(content, sv) is not { } c) continue;
            foreach (var bar in sv.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ScrollBar>()
                         .Where(b => b.TemplatedParent == sv && b.IsEffectivelyVisible && b.Bounds.Width > 0 && b.Bounds.Height > 0))
            {
                if (In(bar, sv) is not { } r || !c.Intersects(r)) continue;
                double over = bar.Orientation == Avalonia.Layout.Orientation.Vertical ? c.Right - r.X : c.Bottom - r.Y;
                if (over > 0.5) yield return $"FIT {scene}: the scroll bar on the {name} sheet lies {over:0} over what it scrolls";
            }
        }
    }

    static readonly string[] EndWords = ["Close", "Cancel", "Done"];

    /// <summary>The buttons that end the sheet: shown, its own (not a list row's), primary or Cancel/Close/Done by their
    /// command's name on the sheet's view model, and the buttons in the same row as one of those.</summary>
    internal static List<Button> EndButtons(Border card)
    {
        var vm = card.DataContext;
        var names = new Dictionary<System.Windows.Input.ICommand, string>(ReferenceEqualityComparer.Instance);
        if (vm != null)
            foreach (var p in vm.GetType().GetProperties().Where(p => typeof(System.Windows.Input.ICommand).IsAssignableFrom(p.PropertyType) && p.GetIndexParameters().Length == 0))
                if (p.GetValue(vm) is System.Windows.Input.ICommand cmd) names.TryAdd(cmd, p.Name);
        bool Shown(Button b) => b.IsEffectivelyVisible && b.Bounds.Width > 0 && b.TemplatedParent == null && ReferenceEquals(b.DataContext, vm);
        bool Ends(Button b) => b.Classes.Contains("primary")
            || b.Command is { } c && names.TryGetValue(c, out var n) && EndWords.Any(w => n.StartsWith(w, StringComparison.Ordinal));
        var all = card.GetVisualDescendants().OfType<Button>().Where(Shown).ToList();
        var ends = new HashSet<Button>(all.Where(Ends));
        // the header's close button sits at the top, alone: only a row of two or more (or a primary button) ends a sheet
        ends.RemoveWhere(b => !b.Classes.Contains("primary") && (b.GetVisualParent() as Panel)?.Children.OfType<Button>().Count(Shown) is null or < 2);
        foreach (var b in ends.ToList())
            if (b.GetVisualParent() is Panel row) foreach (var o in row.Children.OfType<Button>().Where(Shown)) ends.Add(o);
        return all.Where(ends.Contains).ToList();
    }

    static IEnumerable<string> Ends(Border card, string name, string scene)
    {
        foreach (var b in EndButtons(card))
        {
            string what = b.Content is string s ? $"\"{s}\"" : AutomationName(b) is { Length: > 0 } a ? $"\"{a}\"" : b.Name ?? "a button";
            if (In(b, card) is not { } r) continue;
            var scroller = b.GetVisualAncestors().TakeWhile(v => v != card).OfType<ScrollViewer>().FirstOrDefault();
            if (scroller == null)
            {
                if (r.Bottom > card.Bounds.Height + 1 || r.Right > card.Bounds.Width + 1 || r.Y < -1 || r.X < -1)
                    yield return $"FIT {scene}: {what} on the {name} sheet runs past its card";
                continue;
            }
            // a button in the middle of what scrolls (a Run with its results under it) scrolls with them; the row that
            // ends a sheet stays under the scroller, in view
            // (a Run beside its fields is part of the form: only a row of buttons alone is a sheet's end)
            if (b.GetVisualParent() is not Panel row || row.Children.Any(o => o.IsVisible && o is not Button) || !Last(b, scroller)) continue;
            if (scroller.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>().FirstOrDefault(p => p.TemplatedParent == scroller) is not { } content
                || In(content, scroller) is not { } view || In(b, scroller) is not { } at) continue;
            double out_ = Math.Max(Math.Max(at.Bottom - view.Bottom, view.Y - at.Y), Math.Max(at.Right - view.Right, view.X - at.X));
            if (out_ > 1) yield return $"FIT {scene}: {what} on the {name} sheet is {out_:0} out of view: it scrolls with the content instead of staying under it";
        }
    }

    /// <summary>Whether nothing shown follows <paramref name="b"/> in what <paramref name="scroller"/> holds.</summary>
    static bool Last(Control b, ScrollViewer scroller)
    {
        for (Avalonia.Visual v = b; v.GetVisualParent() is Avalonia.Visual up && v != scroller && up is not Avalonia.Controls.Presenters.ScrollContentPresenter; v = up)
            if (up is Panel panel && panel.Children.Any(o => o != v && o.IsVisible && o.Bounds.Height > 0 && o.Bounds.Top >= v.Bounds.Bottom - 1))
                return false;
        return true;
    }

    static string? AutomationName(Control c) => Avalonia.Automation.AutomationProperties.GetName(c);

    static IEnumerable<string> Choices(Border card, string name, string scene)
    {
        foreach (var g in card.GetVisualDescendants().OfType<Controls.SegGroup>().Where(g => g.IsEffectivelyVisible && g.Bounds.Width > 0))
        {
            var segs = g.Segments();
            if (segs.Count > 1 && !segs.Any(b => b.IsOn))
                yield return $"FIT {scene}: the choices \"{AutomationName(g) ?? g.Name}\" on the {name} sheet have none on, so they look like words, not choices";
        }
    }

    static IEnumerable<string> Overlaps(Border card, string name, string scene)
    {
        var texts = new List<(TextBlock t, Rect r)>();
        foreach (var t in card.GetVisualDescendants().OfType<TextBlock>())
        {
            if (!t.IsEffectivelyVisible || t.Bounds.Width <= 0 || t.Bounds.Height <= 0 || string.IsNullOrEmpty(t.Text ?? t.Inlines?.Text) || t.Opacity <= 0) continue;
            if (t.GetVisualAncestors().TakeWhile(v => v != card).Any(v => v is Canvas || v is Visual { Opacity: <= 0 } || (v as Control)?.RenderTransform != null)) continue;
            // only the part a scroller shows: what it has scrolled away lies under its neighbours and is not drawn
            if (In(t, card) is not { } r) continue;
            foreach (var sv in t.GetVisualAncestors().TakeWhile(v => v != card).OfType<ScrollViewer>())
                if (sv.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>().FirstOrDefault(p => p.TemplatedParent == sv) is { } content
                    && In(content, card) is { } view) r = r.Intersect(view);
            if (r.Width > 0 && r.Height > 0) texts.Add((t, r));
        }
        for (int i = 0; i < texts.Count; i++)
            for (int j = i + 1; j < texts.Count; j++)
            {
                var both = texts[i].r.Intersect(texts[j].r);
                if (both.Width > 2 && both.Height > 2)
                    yield return $"FIT {scene}: \"{texts[i].t.Text}\" and \"{texts[j].t.Text}\" on the {name} sheet are drawn over each other";
            }
    }

    /// <summary>The top bar's three parts (the name and model, the places, the search box and its tools) never
    /// run into each other, on either system's title bar.</summary>
    static IEnumerable<string> Bar(Window win, string scene)
    {
        Rect? At(string name) => win.FindControl<Control>(name) is { IsEffectivelyVisible: true } c && c.Bounds.Width > 0
            && c.TranslatePoint(default, Frame(win)) is { } p ? new Rect(p, c.Bounds.Size) : null;
        if (At("Brand") is not { } brand || At("Places") is not { } places || At("BarTools") is not { } tools) yield break;
        if (places.X < brand.Right - 0.5) yield return $"FIT {scene}: the places run {brand.Right - places.X:0} into the name";
        if (tools.X < places.Right - 0.5) yield return $"FIT {scene}: the search box runs {places.Right - tools.X:0} into the places";
    }
}
