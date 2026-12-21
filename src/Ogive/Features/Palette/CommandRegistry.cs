using System.Windows.Input;
using Avalonia.Input;

namespace Ogive.Features.Palette;

/// <summary>Keys pressed together for a command. <see cref="Control"/> is the Control key on
/// every system (Ctrl+Tab, as in every tabbed Mac app); otherwise the command key (⌘ on the Mac, Ctrl elsewhere).</summary>
public readonly record struct CommandChord(Key Key, bool Shift = false, bool Control = false)
{
    public static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(System.Globalization.CultureInfo.InvariantCulture),
        Key.PageDown => "PgDn",
        Key.PageUp => "PgUp",
        _ => key.ToString(),
    };

    /// <summary>The keys as the keyboard sheet draws them, one cap each.</summary>
    public IReadOnlyList<string> Parts(bool mac)
    {
        string name = KeyName(Key);
        string first = Control || !mac ? "Ctrl" : "⌘";
        string shift = mac && !Control ? "⇧" : "Shift";
        return Shift ? [first, shift, name] : [first, name];
    }

    /// <summary>The keys as one short text ("Ctrl+Shift+S", "⇧⌘S"), as the search box and the tips write them.</summary>
    public string Text(bool mac) => mac && !Control ? (Shift ? "⇧⌘" : "⌘") + KeyName(Key) : "Ctrl+" + (Shift ? "Shift+" : "") + KeyName(Key);
}

/// <summary>One key of the shortcut map: which command it runs, where the keyboard sheet lists it (group and text
/// key), and when it runs: while a text box has the keys (<see cref="WhileTyping"/>) and behind a sheet that holds
/// the load (<see cref="BehindSheet"/>). <see cref="SheetKeys"/> draws one line for a pair of keys.</summary>
public sealed record CommandKey(string Id, CommandChord Chord, string Group, string Text, bool WhileTyping = false, bool BehindSheet = false,
    bool OnSheet = true, bool OffMacSheet = false)
{
    public Func<bool, IReadOnlyList<string>>? SheetKeys { get; init; }
}

/// <summary>The shortcut map, the one place a command's keys are written. The window's keys
/// (<see cref="Find"/>), the keyboard sheet (<see cref="Shell.Shortcuts.Groups"/>) and the search box's key chips all
/// read it. The ids are the command registry's (and the KeyMap's, so rebindable keys can feed it later).</summary>
public static class CommandKeys
{
    public const string Loads = "Keys.Loads", Places = "Keys.Places", View = "Keys.View";

    public static IReadOnlyList<CommandKey> All { get; } =
    [
        new("new", new(Key.N), Loads, "Library.NewLoad", WhileTyping: true),
        new("open", new(Key.O), Loads, "Library.OpenALoad", WhileTyping: true),
        new("save", new(Key.S), Loads, "Shell.Save", WhileTyping: true, BehindSheet: true),
        new("saveAs", new(Key.S, Shift: true), Loads, "Shell.SaveAs", WhileTyping: true, BehindSheet: true),
        new("close", new(Key.W), Loads, "Shell.CloseThisTab", WhileTyping: true),
        new("nextTab", new(Key.Tab, Control: true), Loads, "Shell.NextTab", WhileTyping: true),
        // one line on the sheet for the pair: ⌘⇧PgUp PgDn
        new("moveTabRight", new(Key.PageDown, Shift: true), Loads, "Keys.MoveTab")
            { SheetKeys = mac => [mac ? "⌘" : "Ctrl", mac ? "⇧" : "Shift", "PgUp", "PgDn"] },
        new("moveTabLeft", new(Key.PageUp, Shift: true), Loads, "Keys.MoveTab", OnSheet: false),
        new("undo", new(Key.Z), Loads, "Sturdy.UndoKeys"),
        new("redo", new(Key.Z, Shift: true), Loads, "Shell.Redo"),
        new("redo", new(Key.Y), Loads, "Shell.Redo", OffMacSheet: true),
        new("card", new(Key.P), Loads, "Card.Save"),
        // GMP's keys for the three pickers (with a load open)
        new("cartridge", new(Key.K, Shift: true), Loads, "Shell.ChangeCartridge", WhileTyping: true),
        new("bullet", new(Key.G, Shift: true), Loads, "Shell.ChangeBullet", WhileTyping: true),
        new("powder", new(Key.P, Shift: true), Loads, "Shell.ChangePowder", WhileTyping: true),
        // Every tab key is on the keyboard sheet
        new("prevTab", new(Key.Tab, Shift: true, Control: true), Loads, "Shell.PreviousTab", WhileTyping: true),
        new("nextTab", new(Key.PageDown), Loads, "Shell.NextTab", WhileTyping: true),
        new("prevTab", new(Key.PageUp), Loads, "Shell.PreviousTab", WhileTyping: true),
        new("palette", new(Key.K), Places, "Shell.SearchAndCommands", WhileTyping: true),
        new("canvas", new(Key.D1), Places, "Shell.GoToCanvas", WhileTyping: true),
        new("ladder", new(Key.D2), Places, "Shell.GoToLadder", WhileTyping: true),
        new("measured", new(Key.D3), Places, "Measure.GoToMeasured", WhileTyping: true),
        new("library", new(Key.D4), Places, "Shell.GoToLibrary", WhileTyping: true),
        new("pin", new(Key.D), View, "Shell.PinThisVariantToCompare"),
        new("units", new(Key.U), View, "Keys.SwitchUnits", BehindSheet: true),
        new("theme", new(Key.L, Shift: true), View, "Keys.SwitchTheme", BehindSheet: true),
        new("compare", new(Key.B, Shift: true), View, "Shell.CompareWithGordonsReloadingTool"),
    ];

    /// <summary>The keys of one command, the first the one shown in the search box.</summary>
    public static IEnumerable<CommandChord> Of(string id) => All.Where(k => k.Id == id).Select(k => k.Chord);

    /// <summary>The text of a command's first keys ("Ctrl+N", "⌘N"); empty when it has none.</summary>
    public static string TextOf(string id, bool mac) => All.FirstOrDefault(k => k.Id == id) is { } k ? k.Chord.Text(mac) : "";

    /// <summary>The key line that answers <paramref name="key"/> now, or null. Shift is let go when no key wants it
    /// (Ctrl+Shift+N is still a new load), as the window always did; a key that may not run while typing or behind
    /// a sheet is passed over.</summary>
    public static CommandKey? Find(Key key, bool shift, bool control, bool command, bool typing, bool behindSheet)
    {
        foreach (bool s in shift ? new[] { true, false } : [false])
            foreach (var k in All)
                if (k.Chord.Key == key && k.Chord.Shift == s && (k.Chord.Control ? control : command)
                    && (!typing || k.WhileTyping) && (!behindSheet || k.BehindSheet))
                    return k;
        return null;
    }

    /// <summary>Whether a command key runs while a text box has the keys (the window's old rule, now read off the map).</summary>
    public static bool RunsWhileTyping(Key key, bool shift) => Find(key, shift, control: true, command: true, typing: true, behindSheet: false) != null;
}

/// <summary>One command of Ogive. <see cref="TitleKey"/> is the language key of its name (or
/// <see cref="Title"/> gives a name that changes, "Switch to the dark theme"); <see cref="Aliases"/> are English
/// words it is found by in every language; its keys come from <see cref="CommandKeys"/> by id.
/// <see cref="Shown"/> says whether the search box lists it now, <see cref="Enabled"/> whether it runs now (by key,
/// box or button).</summary>
public sealed class AppCommand(string id, string titleKey, string icon, Action run)
{
    public string Id { get; } = id;
    public string TitleKey { get; } = titleKey;
    public string Icon { get; } = icon;
    public Action Action { get; } = run;
    public string? DetailKey { get; init; }
    public Func<string>? Title { get; init; }
    public Func<string>? Detail { get; init; }
    /// <summary>An icon that changes with the state (the theme's sun or moon).</summary>
    public Func<string>? Glyph { get; init; }
    public IReadOnlyList<string> Aliases { get; init; } = [];
    public Func<bool> Shown { get; init; } = () => true;
    public Func<bool> Enabled { get; init; } = () => true;
    /// <summary>More for a key or a button than for the box (the places stay put while a sheet is open; the box
    /// itself is one, and is closed before its command runs).</summary>
    public Func<bool> Ready { get; init; } = () => true;
    /// <summary>A hint for keys the map does not run itself ("?" for the keyboard sheet).</summary>
    public string? KeysText { get; init; }
    /// <summary>False for the palette's own command: the box does not list itself.</summary>
    public bool InPalette { get; init; } = true;

    public string Name => Title?.Invoke() ?? Loc.T(TitleKey);
    public string Subtitle => Detail?.Invoke() ?? (DetailKey != null ? Loc.T(DetailKey) : "");
}

/// <summary>Every command of Ogive in one list, in the order the search box lists them. The window's keys,
/// the toolbar's buttons and the search box run them from here by id; a feature adds its commands with one line
/// (<see cref="Add"/>, or <see cref="AddFeature"/> for a feature's existing palette lines). Ogive has no menu bar:
/// the search box, the toolbar and the keys are its menus.</summary>
public sealed class CommandRegistry
{
    readonly List<object> _entries = [];   // AppCommand, or a feature's Func<string, IEnumerable<PaletteItem>>
    readonly Dictionary<string, AppCommand> _byId = new(StringComparer.Ordinal);
    readonly Dictionary<string, ICommand> _icommands = new(StringComparer.Ordinal);

    /// <summary>The group name the box shows over the commands (the shell's "Actions").</summary>
    public Func<string> Group { get; set; } = () => Loc.T("Shell.Actions");
    /// <summary>Called after a command ran from the search box (the shell keeps it among the recent commands).</summary>
    public Action<string> Ran { get; set; } = _ => { };
    public bool Mac { get; set; } = OperatingSystem.IsMacOS();
    /// <summary>The user's own keys of a command (the Make it yours), or null for the map's defaults.</summary>
    public Func<string, string?>? KeyText { get; set; }

    public AppCommand Add(AppCommand command)
    {
        if (!_byId.TryAdd(command.Id, command)) throw new ArgumentException("Two commands with one id: " + command.Id);
        _entries.Add(command);
        return command;
    }

    /// <summary>One line for a feature whose palette lines already exist: they are listed in their place, found with
    /// the same typo-tolerant match and English aliases, and kept among the recent commands by id.</summary>
    public void AddFeature(Func<string, IEnumerable<PaletteItem>> lines) => _entries.Add(lines);

    /// <summary>More English words for a line already registered, by its id (a command's, or a feature
    /// line's "key:Downrange.Title"), so GMP's menu names find Ogive's tools without touching the feature's own file.</summary>
    public void AliasFor(string id, params string[] words)
    {
        if (!_more.TryGetValue(id, out var list)) _more[id] = list = [];
        list.AddRange(words);
    }
    readonly Dictionary<string, List<string>> _more = new(StringComparer.Ordinal);

    /// <summary>The words <see cref="AliasFor"/> added to a line (tests read them).</summary>
    public IReadOnlyList<string> MoreAliases(string id) => _more.TryGetValue(id, out var list) ? list : [];

    public AppCommand? this[string id] => _byId.GetValueOrDefault(id);
    public IReadOnlyCollection<AppCommand> Commands => _byId.Values;
    public bool Has(string id) => _byId.ContainsKey(id);

    /// <summary>Runs a command when it is enabled (and, from a key or button, ready). False when there is no such
    /// command or it cannot run now.</summary>
    public bool Run(string id, bool fromBox = false)
    {
        if (!_byId.TryGetValue(id, out var c) || !c.Enabled() || (!fromBox && !c.Ready())) return false;
        c.Action();
        return true;
    }

    /// <summary>A button's command for an id (ICommand), so a toolbar button runs the registry's command.</summary>
    public ICommand For(string id)
    {
        if (!_icommands.TryGetValue(id, out var command))
            _icommands[id] = command = new CommunityToolkit.Mvvm.Input.RelayCommand(() => Run(id));
        return command;
    }

    /// <summary>The command a key runs now, or null (the map's line, then the command's own enabled-check).</summary>
    public AppCommand? ForKey(Key key, bool shift, bool control, bool command, bool typing, bool behindSheet) =>
        CommandKeys.Find(key, shift, control, command, typing, behindSheet) is { } k ? this[k.Id] : null;

    /// <summary>Every line the box can list now, in order: each listed and enabled command, and each feature's lines.
    /// Lines carry their id, their keys and the words they are found by (title, aliases, English title).</summary>
    public IEnumerable<CommandLine> Lines()
    {
        string g = Group();
        var english = Loc.Language == "en" ? null : Loc.Texts("en");
        foreach (var entry in _entries)
        {
            if (entry is AppCommand c)
            {
                if (!c.InPalette || !c.Shown() || !c.Enabled()) continue;
                string keys = c.KeysText ?? KeyText?.Invoke(c.Id) ?? CommandKeys.TextOf(c.Id, Mac);
                var item = new PaletteItem(c.Glyph?.Invoke() ?? c.Icon, c.Name, c.Subtitle, "", g, () => { if (Run(c.Id, fromBox: true)) Ran(c.Id); }) { Id = c.Id, Shortcut = keys };
                var words = new List<string>(c.Aliases);
                words.AddRange(MoreAliases(c.Id));
                if (english != null && c.Title == null && english.TryGetValue(c.TitleKey, out var en)) words.Add(en);
                yield return new CommandLine(item, words);
            }
            else if (entry is Func<string, IEnumerable<PaletteItem>> feature)
            {
                foreach (var line in feature(g))
                {
                    // a feature's line: its id from its title's key, so it stays one id in every language
                    string? key = line.Id ?? KeyOf(line.Title);
                    string id = line.Id ?? (key != null ? "key:" + key : "line:" + line.Icon + ":" + line.Title);
                    var words = new List<string>(line.Aliases);
                    words.AddRange(MoreAliases(id));
                    if (english != null && key != null && english.TryGetValue(key, out var en)) words.Add(en);
                    var run = line.Run;
                    yield return new CommandLine(line with { Id = id, Run = () => { run(); Ran(id); } }, words);
                }
            }
        }
    }

    // the key of a title in the language in use (feature lines carry only their text)
    Dictionary<string, string>? _keys;
    string? _keysLanguage;
    string? KeyOf(string title)
    {
        if (_keys == null || _keysLanguage != Loc.Language)
        {
            _keys = new(StringComparer.Ordinal);
            foreach (var (k, v) in Loc.Texts("en")) _keys.TryAdd(Loc.T(k), k);
            _keysLanguage = Loc.Language;
        }
        return _keys.GetValueOrDefault(title);
    }

    /// <summary>The lines that match a query, best first: the localized title, the English aliases and the English
    /// title all count; <paramref name="bonus"/> lifts a line (the recent commands).</summary>
    public List<(PaletteItem Item, int Score)> Match(string query, Func<string, int>? bonus = null)
    {
        string q = FuzzyMatch.Fold(query);
        var found = new List<(PaletteItem, int)>();
        foreach (var line in Lines())
        {
            int best = FuzzyMatch.ScoreFolded(FuzzyMatch.Fold(line.Item.Title), q);
            foreach (var w in line.Words)
            {
                int s = FuzzyMatch.ScoreFolded(FuzzyMatch.Fold(w), q);
                if (s >= 0 && (best < 0 || s + 2 < best)) best = s + 2;   // a hair behind the line's own title
            }
            // late merge: a line whose title does not match is still found by every word of the query in
            // its detail ("text size" finds Make it yours), ranked below every title match
            if (best < 0 && PaletteViewModel.Score(line.Item.Title, line.Item.Subtitle, query) is var d and >= 1000) best = d;
            if (best < 0) continue;
            if (bonus != null && line.Item.Id != null) best = Math.Max(0, best - bonus(line.Item.Id));
            found.Add((line.Item, best));
        }
        return found.Select((x, i) => (x, i)).OrderBy(t => t.x.Item2).ThenBy(t => t.i).Select(t => t.x).ToList();
    }
}

/// <summary>One line of the registry for the box, with the extra words it is found by.</summary>
public sealed record CommandLine(PaletteItem Item, IReadOnlyList<string> Words);
