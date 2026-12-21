using System.Globalization;
using Grt.Core;

namespace Ogive.Core;

/// <summary>What a key on a USB number pad or a foot pedal can do in range mode.</summary>
public static class HandsActions
{
    public const string Enter = "enter", Undo = "undo", Next = "next", Prev = "prev", Save = "save", Cool = "cooldown", Say = "say";

    /// <summary>Every action, in the order the Keys tab lists them.</summary>
    public static readonly IReadOnlyList<string> All = [Enter, Undo, Next, Prev, Save, Cool, Say];

    public static bool Known(string? action) => action != null && All.Contains(action);

    /// <summary>The action's name on screen.</summary>
    public static string Title(string action) => Loc.T(action switch
    {
        Enter => "RangeHands.Act.Enter", Undo => "RangeHands.Act.Undo", Next => "RangeHands.Act.Next", Prev => "RangeHands.Act.Prev",
        Save => "RangeHands.Act.Save", Cool => "RangeHands.Act.Cool", _ => "RangeHands.Act.Say",
    });
}

/// <summary>The modifier keys a binding may hold. Ctrl and ⌘ are never taken: Ogive's own shortcuts use them.</summary>
[Flags]
public enum HandsMods { None = 0, Shift = 1, Alt = 2, Ctrl = 4, Meta = 8 }

/// <summary>Why a key cannot be given to an action: Esc and Tab are the sheet's own, a modifier alone is not a key,
/// digits and the decimal point are for typing the speed, Ctrl and ⌘ are Ogive's shortcuts, Num Lock turns the pad's
/// digits off; or another action has the key already.</summary>
public enum KeyRefusal { None, Reserved, ModifierOnly, Typing, Shortcut, NumLock, Taken }

/// <summary>One key given to an action. <see cref="Key"/> is the key's name as Avalonia spells it (canonical: see
/// <see cref="RangeKeys.Canonical"/>), so no Avalonia type reaches the view model or the side file.</summary>
public sealed record HandsBinding(string Action, string Key, HandsMods Mods = HandsMods.None);

public static class RangeKeys
{
    static readonly HashSet<string> Reserved = new(StringComparer.Ordinal) { "None", "Escape", "Tab" };
    static readonly HashSet<string> Modifiers = new(StringComparer.Ordinal)
    {
        "LeftShift", "RightShift", "LeftCtrl", "RightCtrl", "LeftAlt", "RightAlt", "LWin", "RWin", "Apps", "FnLeftArrow",
        "System", "ImeProcessed", "DeadCharProcessed",
    };
    static readonly HashSet<string> Typing = new(StringComparer.Ordinal)
    {
        "D0", "D1", "D2", "D3", "D4", "D5", "D6", "D7", "D8", "D9",
        "NumPad0", "NumPad1", "NumPad2", "NumPad3", "NumPad4", "NumPad5", "NumPad6", "NumPad7", "NumPad8", "NumPad9",
        "Decimal", "OemPeriod", "OemComma", "Separator",
    };

    /// <summary>The default for a number pad: Enter logs the shot, − takes it back, + starts the next string, * says the
    /// string's SD and ES again, / starts a cool-down. A foot pedal is set on the Keys tab.</summary>
    public static readonly IReadOnlyList<HandsBinding> Defaults =
    [
        new(HandsActions.Enter, "Enter"), new(HandsActions.Undo, "Subtract"), new(HandsActions.Next, "Add"),
        new(HandsActions.Say, "Multiply"), new(HandsActions.Cool, "Divide"),
    ];

    /// <summary>One spelling for keys Avalonia names twice (Return is Enter, Prior is PageUp, …).</summary>
    public static string Canonical(string? key) => (key ?? "").Trim() switch
    {
        "Return" => "Enter", "Prior" => "PageUp", "Next" => "PageDown", "Capital" => "CapsLock", "Snapshot" => "PrintScreen",
        "HangulMode" or "KanaMode" => "KanaMode", "OemSemicolon" => "Oem1", "OemQuestion" => "Oem2", "OemTilde" => "Oem3",
        "OemOpenBrackets" => "Oem4", "OemPipe" => "Oem5", "OemCloseBrackets" => "Oem6", "OemQuotes" => "Oem7",
        "OemBackslash" => "Oem102", var k => k,
    };

    /// <summary>Why <paramref name="key"/> with <paramref name="mods"/> cannot be given to an action (Taken is not
    /// checked here: <see cref="Refusal(IReadOnlyList{HandsBinding}, string, string, HandsMods)"/>).</summary>
    public static KeyRefusal Refusal(string key, HandsMods mods)
    {
        key = Canonical(key);
        if (key.Length == 0 || key.Length > 40 || Reserved.Contains(key)) return KeyRefusal.Reserved;
        if (Modifiers.Contains(key)) return KeyRefusal.ModifierOnly;
        if ((mods & (HandsMods.Ctrl | HandsMods.Meta)) != 0) return KeyRefusal.Shortcut;
        if (key == "NumLock") return KeyRefusal.NumLock;
        if (Typing.Contains(key)) return KeyRefusal.Typing;
        if (!key.All(c => char.IsAsciiLetterOrDigit(c))) return KeyRefusal.Reserved;
        return KeyRefusal.None;
    }

    /// <summary>As <see cref="Refusal(string, HandsMods)"/>, and Taken when another action has the key.</summary>
    public static KeyRefusal Refusal(IReadOnlyList<HandsBinding> bindings, string action, string key, HandsMods mods)
    {
        var r = Refusal(key, mods);
        if (r != KeyRefusal.None) return r;
        key = Canonical(key);
        return bindings.Any(b => b.Action != action && b.Key == key && b.Mods == Held(mods)) ? KeyRefusal.Taken : KeyRefusal.None;
    }

    /// <summary>The modifiers a binding keeps (Shift and Alt).</summary>
    public static HandsMods Held(HandsMods mods) => mods & (HandsMods.Shift | HandsMods.Alt);

    /// <summary>The action a key press is given to; null when none. The seam range mode's key handler calls.</summary>
    public static string? Resolve(IReadOnlyList<HandsBinding> bindings, string key, HandsMods mods)
    {
        key = Canonical(key);
        if ((mods & (HandsMods.Ctrl | HandsMods.Meta)) != 0) return null;
        var held = Held(mods);
        return bindings.FirstOrDefault(b => b.Key == key && b.Mods == held)?.Action;
    }

    /// <summary>The bindings with <paramref name="action"/> given <paramref name="key"/> (null clears it); one key per
    /// action, in the order of <see cref="HandsActions.All"/>.</summary>
    public static IReadOnlyList<HandsBinding> With(IReadOnlyList<HandsBinding> bindings, string action, string? key, HandsMods mods = HandsMods.None)
    {
        var list = bindings.Where(b => b.Action != action).ToList();
        if (key != null) list.Add(new(action, Canonical(key), Held(mods)));
        return list.OrderBy(b => HandsActions.All.ToList().IndexOf(b.Action)).ToList();
    }

    /// <summary>A key as the sheet names it: "Num +", "Enter", "Shift+F5".</summary>
    public static string Show(string key, HandsMods mods = HandsMods.None)
    {
        key = Canonical(key);
        string name = key switch
        {
            "Add" => Loc.F("RangeHands.KeyNum", "+"), "Subtract" => Loc.F("RangeHands.KeyNum", "−"),
            "Multiply" => Loc.F("RangeHands.KeyNum", "*"), "Divide" => Loc.F("RangeHands.KeyNum", "/"),
            "Enter" => Loc.T("RangeHands.KeyEnter"), "Space" => Loc.T("RangeHands.KeySpace"), "Back" => Loc.T("RangeHands.KeyBack"),
            "Up" => "↑", "Down" => "↓", "Left" => "←", "Right" => "→", "PageUp" => "Page Up", "PageDown" => "Page Down",
            "OemPlus" => "=", "OemMinus" => "-", "Oem1" => ";", "Oem2" => "/", "Oem3" => "`", "Oem4" => "[", "Oem5" => "\\",
            "Oem6" => "]", "Oem7" => "'", "Oem102" => "\\",
            _ when key.Length == 2 && key[0] == 'D' && char.IsAsciiDigit(key[1]) => key[1..],
            var k => k,
        };
        if ((mods & HandsMods.Alt) != 0) name = Loc.T("RangeHands.KeyAlt") + "+" + name;
        if ((mods & HandsMods.Shift) != 0) name = Loc.T("RangeHands.KeyShift") + "+" + name;
        return name;
    }
}

/// <summary>A cool-down between shots or strings. It counts down from when it was started; <see cref="Tick"/>
/// says once that it has run out. Time comes from the caller, so tests need no clock.</summary>
public sealed class CoolDown
{
    /// <summary>The longest cool-downs a setting holds (seconds): an hour between shots, two between strings.</summary>
    public const int MaxShotS = 3600, MaxStringS = 7200;

    DateTimeOffset? _until;

    public bool Running => _until != null;
    /// <summary>The length it was last started with (seconds).</summary>
    public int Length { get; private set; }

    public void Start(DateTimeOffset now, int seconds)
    {
        Length = Math.Max(0, seconds);
        _until = seconds > 0 ? now.AddSeconds(seconds) : null;
    }

    public void Stop() => _until = null;

    /// <summary>Time left, whole seconds rounded up; 0 when not running.</summary>
    public int LeftS(DateTimeOffset now) => _until is { } u && u > now ? (int)Math.Ceiling((u - now).TotalSeconds) : 0;

    /// <summary>True once, when the cool-down has just run out.</summary>
    public bool Tick(DateTimeOffset now)
    {
        if (_until is not { } u || now < u) return false;
        _until = null;
        return true;
    }

    /// <summary>Seconds as "m:ss" ("1:05:00" past an hour).</summary>
    public static string Show(int seconds)
    {
        seconds = Math.Max(0, seconds);
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalMinutes}:{t.Seconds:00}");
    }

    /// <summary>A typed length: seconds ("90"), or minutes and seconds ("1:30"); empty is 0 (off). Null when it does not
    /// read or is longer than <paramref name="max"/>.</summary>
    public static int? Parse(string? text, int max)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return 0;
        var parts = t.Split(':');
        if (parts.Length > 3 || parts.Any(p => p.Length == 0 || p.Length > 5 || !p.All(char.IsAsciiDigit))) return null;
        long total = 0;
        foreach (var p in parts) total = total * 60 + long.Parse(p, CultureInfo.InvariantCulture);
        if (parts.Length > 1 && parts.Skip(1).Any(p => int.Parse(p, CultureInfo.InvariantCulture) > 59)) return null;
        return total <= max ? (int)total : null;
    }
}

/// <summary>What the voice says. The numbers are GMP's: SD and ES from GMP's <see cref="ChargeStats"/> (through
/// <see cref="Measurements.Summary"/>), written with GMP's <see cref="UnitConverter.Format"/> to one decimal as the
/// Measured page shows them, in the velocity unit shown, with the language's decimal mark and no thousands separator (a
/// voice reads "2,845" as two numbers in some languages).</summary>
public static class Spoken
{
    public static string Number(double value, CultureInfo culture) =>
        UnitConverter.Format(value, 1).Replace(".", culture.NumberFormat.NumberDecimalSeparator, StringComparison.Ordinal);

    public static string Velocity(double ms, UnitSet units, CultureInfo culture) => Number(units.Result(Quantity.Velocity).FromBase(ms), culture);

    /// <summary>GMP's reading of a string's speeds (m/s; zero or less is no speed).</summary>
    public static ChargeSummary Stats(IEnumerable<double> speedsMs) =>
        Measurements.Summary(new Charge("", 0, "", false, speedsMs.Select(v => new Shot("", v, 0, "")).ToList()));

    /// <summary>"Shot 3, 2845.5".</summary>
    public static string Shot(int n, double ms, UnitSet units) => Loc.F("RangeHands.SayShot", n, Velocity(ms, units, Loc.Culture));

    /// <summary>"SD 4.2, ES 11.0"; null under two speeds.</summary>
    public static string? StatsLine(ChargeSummary s, UnitSet units) =>
        s.SdMs is { } sd && s.EsMs is { } es ? Loc.F("RangeHands.SayStats", Velocity(sd, units, Loc.Culture), Velocity(es, units, Loc.Culture)) : null;

    /// <summary>What is said after a shot: the shot's speed and/or the string's SD and ES so far, as set; null when there
    /// is nothing to say.</summary>
    public static string? AfterShot(IReadOnlyList<double> speedsMs, int shotNumber, double? speedMs, bool sayShot, bool sayStats, UnitSet units)
    {
        var parts = new List<string>();
        if (sayShot && speedMs is double v && v > 0) parts.Add(Shot(shotNumber, v, units));
        if (sayStats && StatsLine(Stats(speedsMs), units) is { } line) parts.Add(line);
        return parts.Count > 0 ? string.Join(". ", parts) : null;
    }
}
