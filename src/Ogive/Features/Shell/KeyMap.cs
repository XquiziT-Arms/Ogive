using Avalonia.Input;
using Ogive.Design;

namespace Ogive.Features.Shell;

/// <summary>Keys pressed together with the command key (⌘ on the Mac, Ctrl elsewhere), and maybe Shift and
/// Alt. Every shortcut the user can change has the command key, so typing in a box is never taken.</summary>
public readonly record struct KeyChord(Key Key, bool Shift = false, bool Alt = false)
{
    /// <summary>As the prefs keep it: "S", "Shift+S", "Shift+Alt+PageDown" (the command key is implied).</summary>
    public override string ToString() => (Shift ? "Shift+" : "") + (Alt ? "Alt+" : "") + Key;

    public static KeyChord? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Trim().Split('+');
        bool shift = false, alt = false;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (parts[i] == "Shift" && !shift) shift = true;
            else if (parts[i] == "Alt" && !alt) alt = true;
            else return null;
        }
        if (int.TryParse(parts[^1], out _) || !Enum.TryParse(parts[^1], ignoreCase: false, out Key key) || !KeyMap.Allowed(key)) return null;
        return new KeyChord(key, shift, alt);
    }

    /// <summary>The keys as the keyboard sheet shows them: ⌘ ⇧ ⌥ on the Mac, Ctrl, Shift, Alt elsewhere.</summary>
    public IReadOnlyList<string> Parts(bool mac)
    {
        var parts = new List<string> { mac ? "⌘" : "Ctrl" };
        if (Shift) parts.Add(mac ? "⇧" : "Shift");
        if (Alt) parts.Add(mac ? "⌥" : "Alt");
        parts.Add(KeyMap.Name(Key));
        return parts;
    }

    public string Text(bool mac) => mac ? string.Concat(Parts(true)) : string.Join("+", Parts(false));
}

/// <summary>One thing a shortcut does.</summary>
/// <param name="Id">Its name in the prefs (never shown).</param>
/// <param name="Label">The language key of what it does.</param>
/// <param name="WhileTyping">It runs while a text box has the keys (files, places, the search box, text size).</param>
/// <param name="BehindSheet">It runs while a sheet that holds the load is open (save, units, theme, text size).</param>
public sealed record KeyCommand(string Id, string Label, IReadOnlyList<KeyChord> Defaults, bool WhileTyping, bool BehindSheet);

/// <summary>A key with a fixed use inside one sheet, pressed without the command key. The shortcut editor lists it
/// with the sheet's name; it cannot be changed.</summary>
/// <param name="Sheet">The language key of the sheet's title.</param>
/// <param name="Label">The language key of what it does.</param>
/// <param name="Keys">The keys, as the editor shows them on the Mac and elsewhere.</param>
public sealed record FixedKey(string Sheet, string Label, Func<bool, string> Keys);

/// <summary>Which keys run which command. The defaults are the keys Ogive has always answered to; the user's
/// changes are kept in <see cref="Core.Prefs.KeyOverrides"/>.</summary>
public sealed class KeyMap
{
    static KeyChord G(Key k, bool shift = false) => new(k, shift);

    /// <summary>Every command, in the order the shortcut editor lists them.</summary>
    public static readonly IReadOnlyList<KeyCommand> Commands =
    [
        new("palette", "Shell.SearchAndCommands", [G(Key.K)], true, false),
        new("new", "Library.NewLoad", [G(Key.N)], true, false),
        new("open", "Library.OpenALoad", [G(Key.O)], true, false),
        new("save", "Shell.Save", [G(Key.S)], true, true),
        new("saveAs", "Shell.SaveAs", [G(Key.S, true)], true, true),
        new("close", "Shell.CloseThisTab", [G(Key.W)], true, false),
        new("undo", "Sturdy.UndoKeys", [G(Key.Z)], false, false),
        new("redo", "Shell.Redo", [G(Key.Z, true), G(Key.Y)], false, false),
        new("card", "Card.Save", [G(Key.P)], false, false),
        new("canvas", "Shell.GoToCanvas", [G(Key.D1)], true, false),
        new("ladder", "Shell.GoToLadder", [G(Key.D2)], true, false),
        new("measured", "Measure.GoToMeasured", [G(Key.D3)], true, false),
        new("library", "Shell.GoToLibrary", [G(Key.D4)], true, false),
        new("nextTab", "Yours.NextTab", [G(Key.PageDown)], true, false),
        new("prevTab", "Yours.PreviousTab", [G(Key.PageUp)], true, false),
        new("moveTabRight", "Yours.MoveTabRight", [G(Key.PageDown, true)], false, false),
        new("moveTabLeft", "Yours.MoveTabLeft", [G(Key.PageUp, true)], false, false),
        new("pin", "Shell.PinThisVariantToCompare", [G(Key.D)], false, false),
        new("units", "Keys.SwitchUnits", [G(Key.U)], false, true),
        new("theme", "Keys.SwitchTheme", [G(Key.L, true)], false, true),
        new("compare", "Shell.CompareWithGordonsReloadingTool", [G(Key.B, true)], false, false),
        // GMP's keys for the cartridge, bullet and powder pickers
        new("cartridge", "Shell.ChangeCartridge", [G(Key.K, true)], true, false),
        new("bullet", "Shell.ChangeBullet", [G(Key.G, true)], true, false),
        new("powder", "Shell.ChangePowder", [G(Key.P, true)], true, false),
        new("textBigger", "Yours.TextBigger", [G(Key.OemPlus)], true, true),
        new("textSmaller", "Yours.TextSmaller", [G(Key.OemMinus)], true, true),
        new("textReset", "Yours.TextReset", [G(Key.D0)], true, true),
        new("yours", "Yours.Title", [G(Key.OemComma)], true, true),
    ];

    /// <summary>The keys that belong to one sheet (range mode's keypad and strings,
    /// Enter in the boxes that add a row). <c>RangeModeView.OnKey</c> and the sheets' key bindings are the truth; a test
    /// checks this list against them.</summary>
    public static readonly IReadOnlyList<FixedKey> Fixed =
    [
        new("RangeMode.Title", "Yours.FixedDigits", _ => "0 – 9"),
        new("RangeMode.Title", "RangeMode.DecimalKey", _ => ".  ,"),
        new("RangeMode.Title", "RangeMode.Enter", mac => mac ? "↩" : "Enter"),
        new("RangeMode.Title", "RangeMode.BackKey", mac => mac ? "⌫" : "Backspace"),
        new("RangeMode.Title", "Yours.FixedClear", mac => mac ? "⌦" : "Delete"),
        new("RangeMode.Title", "RangeMode.Next", _ => "PgDn"),
        new("RangeMode.Title", "RangeMode.Prev", _ => "PgUp"),
        new("Rifles.Title", "Yours.FixedAddRow", mac => mac ? "↩" : "Enter"),
        new("Brass.Title", "Yours.FixedAddRow", mac => mac ? "↩" : "Enter"),
        new("Cases.Title", "Yours.FixedAddRow", mac => mac ? "↩" : "Enter"),
        new("Manual.Title", "Yours.FixedAddRow", mac => mac ? "↩" : "Enter"),
        new("BarrelPlan.Title", "Yours.FixedAddRow", mac => mac ? "↩" : "Enter"),
        new("Bullets.Title", "Yours.FixedAddRow", mac => mac ? "↩" : "Enter"),
    ];

    public static KeyCommand? Command(string id) => Commands.FirstOrDefault(c => c.Id == id);

    /// <summary>The commands whose keys run the command registry's line (<c>ShellViewModel.RunCommand</c>)
    /// rather than the window's own switch: the three pickers.</summary>
    public static bool FromRegistry(string id) => id is "cartridge" or "bullet" or "powder";

    /// <summary>Keys that are the system's or the text boxes' own (copy, paste, cut, select all, quit, hide, minimize),
    /// or that Ogive gives a fixed meaning (Tab, Esc, F1, F11, the arrows, Enter, ?).</summary>
    public static bool Reserved(KeyChord g) =>
        g.Key is Key.A or Key.C or Key.V or Key.X or Key.Q or Key.H or Key.M or Key.OemQuestion or Key.F1 or Key.F11
        || !Allowed(g.Key);

    /// <summary>The keys a shortcut may end on: letters, digits, F2 to F12, Page Up and Down, Home, End and a few signs.</summary>
    public static bool Allowed(Key k) =>
        k is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.F2 and <= Key.F12
            or Key.PageUp or Key.PageDown or Key.Home or Key.End
            or Key.OemPlus or Key.OemMinus or Key.OemComma or Key.OemPeriod or Key.OemOpenBrackets or Key.OemCloseBrackets or Key.OemSemicolon or Key.OemQuotes;

    /// <summary>A key's name on the sheet.</summary>
    public static string Name(Key k) => k switch
    {
        >= Key.D0 and <= Key.D9 => ((int)(k - Key.D0)).ToString(System.Globalization.CultureInfo.InvariantCulture),
        Key.PageUp => "PgUp",
        Key.PageDown => "PgDn",
        Key.OemPlus => "=",
        Key.OemMinus => "-",
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.OemOpenBrackets => "[",
        Key.OemCloseBrackets => "]",
        Key.OemSemicolon => ";",
        Key.OemQuotes => "'",
        _ => k.ToString(),
    };

    readonly Dictionary<string, IReadOnlyList<KeyChord>> _keys = new(StringComparer.Ordinal);

    /// <summary>The keys in use: the defaults with <paramref name="overrides"/> (from the prefs) laid over them. A key
    /// that cannot be read or is reserved is dropped; a default the user gave to another command goes from its own.</summary>
    public KeyMap(IReadOnlyDictionary<string, string>? overrides = null)
    {
        var taken = new HashSet<KeyChord>();
        // the user's own keys are claimed first, so a default they took over goes from its old command
        foreach (var c in Commands)
            if (overrides != null && overrides.TryGetValue(c.Id, out var text))
                _keys[c.Id] = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(KeyChord.Parse).OfType<KeyChord>()
                    .Where(g => !Reserved(g) && taken.Add(g)).Take(3).ToList();
        foreach (var c in Commands)
            if (!_keys.ContainsKey(c.Id)) _keys[c.Id] = c.Defaults.Where(taken.Add).ToList();
    }

    public IReadOnlyList<KeyChord> Keys(string id) => _keys.TryGetValue(id, out var k) ? k : [];

    public bool IsDefault(string id) => Command(id) is { } c && Keys(id).SequenceEqual(c.Defaults);

    /// <summary>The command that has <paramref name="g"/>, if any.</summary>
    public KeyCommand? Owner(KeyChord g) => Commands.FirstOrDefault(c => Keys(c.Id).Contains(g));

    /// <summary>The command a key press with the command key runs, or null. As the window always did, Alt and then Shift
    /// are let go of when no command has the keys as pressed (⌘⇧K still opens the search box); a command that may not
    /// run here (typing, or behind a sheet) passes the press on to the next way of reading it.</summary>
    public KeyCommand? Find(Key key, bool shift, bool alt, bool typing, bool behindSheet)
    {
        foreach (var g in Candidates(key, shift, alt))
            if (Owner(g) is { } c)
            {
                if ((!typing || c.WhileTyping) && (!behindSheet || c.BehindSheet)) return c;
                if (c.Id is "undo" or "redo") return null;   // the box has its own undo: Shift+Z never falls back to undo
            }
        return null;
    }

    static IEnumerable<KeyChord> Candidates(Key key, bool shift, bool alt)
    {
        yield return new(key, shift, alt);
        if (alt) yield return new(key, shift, false);
        if (shift) yield return new(key, false, false);
    }

    /// <summary>The prefs' entry for a command after the user changed its keys to <paramref name="keys"/>; null when
    /// they are its defaults again (the entry is then removed).</summary>
    public static string? Entry(string id, IEnumerable<KeyChord> keys)
    {
        var list = keys.ToList();
        if (Command(id) is { } c && list.SequenceEqual(c.Defaults)) return null;
        return string.Join(" ", list.Select(g => g.ToString()));
    }
}
