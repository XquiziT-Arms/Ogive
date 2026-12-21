using Avalonia.Input;
using Ogive.Core;
using Ogive.Design;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>One line of the keyboard sheet: the keys as they are pressed together, and what they do.</summary>
public sealed record ShortcutLine(IReadOnlyList<string> Keys, string Text);

public sealed record ShortcutGroup(string Title, IReadOnlyList<ShortcutLine> Lines);

/// <summary>One column of the sheet.</summary>
public sealed record ShortcutColumn(IReadOnlyList<ShortcutGroup> Groups);

/// <summary>What the command key does with another key, as far as it can be said without a window, and the list
/// of every key the app answers to (the keyboard sheet is drawn from it).</summary>
public static class Shortcuts
{
    /// <summary>With the caret in a text box the command key still opens the palette, files and places; it does not
    /// pin a variant, switch units or theme, or undo the load (the box has its own undo). Read off the shortcut
    /// map.</summary>
    public static bool RunsWhileTyping(Key key, bool shift) => CommandKeys.RunsWhileTyping(key, shift);

    /// <summary>The tab's × says its key too (0.11, A7): "Close (Ctrl+W)", "Close (⌘W)" on the Mac.</summary>
    public static string CloseTabTip => $"{Loc.T("About.Close")} ({(OperatingSystem.IsMacOS() ? "⌘W" : "Ctrl+W")})";

    /// <summary>The key that opens the sheet: "?" (or "/", the same key unshifted) and F1, never while typing.</summary>
    public static bool OpensSheet(Key key, bool command, bool typing) =>
        key == Key.F1 || (key == Key.OemQuestion && (command || !typing));

    /// <summary>Every shortcut, grouped as the sheet shows them. Key names follow the system: ⌘ and ⇧ on the Mac.
    /// The command keys come from <paramref name="map"/> (the user's own keys; today's when null). the shortcut map (<see
    /// cref="CommandKeys"/>) runs the same ids; its Control-only keys (Ctrl+Tab) are written here.</summary>
    public static IReadOnlyList<ShortcutGroup> Groups(bool mac, KeyMap? map = null)
    {
        map ??= new KeyMap();
        string cmd = mac ? "⌘" : "Ctrl", shift = mac ? "⇧" : "Shift", alt = mac ? "⌥" : "Alt";
        ShortcutLine K(string text, params string[] keys) => new(keys, Loc.T(text));
        // one line per key of the command; Ctrl+Y for redo is not shown on the Mac, where ⌘⇧Z is the habit
        IEnumerable<ShortcutLine> C(string id, string? text = null) => map.Keys(id)
            .Where(g => !(mac && id == "redo" && g == new KeyChord(Avalonia.Input.Key.Y)))
            .Select(g => new ShortcutLine(g.Parts(mac), Loc.T(text ?? KeyMap.Command(id)!.Label)));
        // two commands that are one line while both keep their own keys (a pair of keys on one line)
        IEnumerable<ShortcutLine> Pair(string a, string b, string text, string aText, string bText)
        {
            if (map.IsDefault(a) && map.IsDefault(b))
            {
                var ka = map.Keys(a)[0].Parts(mac);
                return [new([.. ka.Take(ka.Count - 1), KeyMap.Name(map.Keys(b)[0].Key), KeyMap.Name(map.Keys(a)[0].Key)], Loc.T(text))];
            }
            return [.. C(a, aText), .. C(b, bText)];
        }
        return
        [
            new(Loc.T("Keys.Loads"),
            [
                .. C("new"), .. C("open"), .. C("save"), .. C("saveAs"),
                .. C("close"), K("Shell.NextTab", "Ctrl", "Tab"), K("Shell.PreviousTab", "Ctrl", "Shift", "Tab"),
                // Ctrl+PgDn/PgUp step the tabs too, shown always (the user's own keys once changed)
                .. C("nextTab", "Shell.NextTab"), .. C("prevTab", "Shell.PreviousTab"),
                .. Pair("moveTabRight", "moveTabLeft", "Keys.MoveTab", "Yours.MoveTabRight", "Yours.MoveTabLeft"),
                .. C("undo"), .. C("redo"),
                .. C("card"),
                .. C("cartridge"), .. C("bullet"), .. C("powder"),   // GMP's picker keys
            ]),
            new(Loc.T("Keys.Places"),
            [
                .. C("palette"), .. C("canvas"), .. C("ladder"), .. C("measured"),
                .. C("library"),
                K("Keys.ThisSheet", "?"), K("Keys.ThisSheet", "F1"),
                K("Keys.SheetHelp", "F1"), K("Keys.TipGlossary", "F1"),   // What F1 does inside a sheet and on a tip
                K("Keys.CloseWhatIsOpen", "Esc"),
                K("KeysR79.SearchHelp", cmd, "F"),   // Inside the help, its search box
            ]),
            new(Loc.T("Keys.View"),
            [
                .. C("pin"), .. C("units"), .. C("theme"),
                .. C("compare"),
                .. Pair("textBigger", "textSmaller", "Yours.TextSizeKeys", "Yours.TextBigger", "Yours.TextSmaller"),
                .. C("textReset"), .. C("yours"),
                K("Screens.NextWindow", "Ctrl", "F6"),   // The next Ogive window (Control on the Mac too)
                K("Screens.FullScreen", "F11"),          // Full screen on and off
            ]),
            new(Loc.T("Keys.Numbers"),
            [
                K("Keys.OneStep", "↑", "↓"), K("Keys.TenSteps", shift, "↑"), K("Keys.TenthOfAStep", alt, "↑"),
                K("Keys.TypeAValue", "Enter"), K("Keys.KeepOrCancel", "Enter", "Esc"),
                // GMP's keys that Ogive does not answer the same way, under a note of their own
                .. FromGmp(mac),
            ]),
        ];
    }

    // ── the sheet's filter ─────────────────────────────────────────────────────────

    /// <summary>The names a key answers to in the filter besides its own: "cmd" finds ⌘, "shift" finds ⇧, "up" finds ↑.
    /// Ctrl and ⌘ answer to each other's names, so "ctrl+s" finds Save on a Mac and "cmd+s" on Windows and
    /// Linux (the Mac's own Control keys, Ctrl Tab, still answer to "ctrl").</summary>
    static IEnumerable<string> Names(string key) => key switch
    {
        "⌘" => ["⌘", "cmd", "command", "ctrl", "control"],
        "⇧" => ["⇧", "shift"],
        "⌥" => ["⌥", "alt", "option", "opt"],
        "Ctrl" => ["Ctrl", "control", "cmd", "command", "⌘"],
        "Esc" => ["Esc", "escape"],
        "↑" => ["↑", "up"],
        "↓" => ["↓", "down"],
        "←" => ["←", "left"],
        "→" => ["→", "right"],
        "Enter" => ["Enter", "return", "↵"],
        "PgUp" => ["PgUp", "page up", "pageup", "up"],   // "page up" is two words of the filter
        "PgDn" => ["PgDn", "page down", "pagedown", "down"],
        _ => [key],
    };

    /// <summary>The filter's words: split at spaces and "+" (so "ctrl+s" and "ctrl s" are the same), each folded as the help
    /// search folds (case, accents).</summary>
    public static IReadOnlyList<string> Words(string? filter) =>
        (filter ?? "").Split([' ', '+', '\t'], StringSplitOptions.RemoveEmptyEntries).ToList();

    static readonly System.Globalization.CompareOptions Fold = System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace
        | System.Globalization.CompareOptions.IgnoreKanaType | System.Globalization.CompareOptions.IgnoreWidth;

    static bool Holds(string text, string word) => System.Globalization.CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, word, Fold) >= 0;   // as the help search: accents aside in every language

    /// <summary>Whether a line answers every word of the filter: in what it does, its group's title, or its keys (a key
    /// word matches a key's name whole, so "s" does not find every key with an S in its name).</summary>
    public static bool Answers(ShortcutLine line, string groupTitle, IReadOnlyList<string> words) =>
        words.All(w => !KeyOnly(w) && (Holds(line.Text, w) || Holds(groupTitle, w))
            || line.Keys.Any(k => Names(k).Any(n => string.Compare(n, w, System.Globalization.CultureInfo.InvariantCulture, Fold) == 0 || n.Length > 2 && w.Length > 2 && Holds(n, w))));

    /// <summary>One letter or digit is a key's name ("s" of "ctrl+s"), never looked for in the words, where nearly every
    /// line has it; one character of Chinese, Japanese or Korean is a word and is looked for.</summary>
    static bool KeyOnly(string word) => word.Length == 1 && word[0] < '⺀';

    /// <summary>The groups with only the lines the filter keeps (every line when it is empty). A note line with no keys
    /// (the "From GMP" heading) stays when a line under it does.</summary>
    public static IReadOnlyList<ShortcutGroup> Filter(IReadOnlyList<ShortcutGroup> groups, string? filter)
    {
        var words = Words(filter);
        if (words.Count == 0) return groups;
        return groups.Select(g =>
        {
            var kept = new List<ShortcutLine>();
            ShortcutLine? note = null;
            foreach (var l in g.Lines)
            {
                if (l.Keys.Count == 0) { note = l; if (Answers(l, g.Title, words)) { kept.Add(l); note = null; } continue; }
                if (!Answers(l, g.Title, words)) continue;
                if (note != null) { kept.Add(note); note = null; }
                kept.Add(l);
            }
            return new ShortcutGroup(g.Title, kept);
        }).ToList();
    }

    /// <summary>The lines as text to paste: the title, then each group's heading and its lines ("what it does", a tab,
    /// the keys), a blank line between groups.</summary>
    public static string Text(string title, IReadOnlyList<ShortcutGroup> groups)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(title).Append('\n');
        foreach (var g in groups.Where(g => g.Lines.Count > 0))
        {
            sb.Append('\n').Append(g.Title).Append('\n');
            foreach (var l in g.Lines)
            {
                sb.Append(Format.Plain(l.Text));
                if (l.Keys.Count > 0) sb.Append('\t').Append(string.Join(" ", l.Keys));
                sb.Append('\n');
            }
        }
        return sb.ToString();
    }

    /// <summary>The sheet's "From GMP" note: its heading line (no keys), then GMP's keys that do something
    /// else here or nothing (Ogive reruns as you type; Ctrl+F6 stays Ogive's key for the next window).</summary>
    public static IReadOnlyList<ShortcutLine> FromGmp(bool mac)
    {
        string cmd = mac ? "⌘" : "Ctrl", shift = mac ? "⇧" : "Shift";
        return
        [
            new([], Loc.T("Keys.FromGmp")),
            new([cmd, "R"], Loc.T("Keys.FromGmpRerun")),
            // Where the datasheet is in Ogive, in place of the "No key" note
            new([cmd, shift, "D"], Loc.T("KeysR77.FromGmpDatasheet")),
            new([cmd, shift, "R"], Loc.T("Keys.FromGmpReport")),
            new(["Ctrl", "F6"], Loc.T("Keys.FromGmpWindows")),
        ];
    }
}
