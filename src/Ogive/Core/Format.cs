using System.Globalization;
using Grt.Core;

namespace Ogive.Core;

/// <summary>Numbers as Ogive shows them, converted only by GMP's unit code (<see cref="UnitSet"/>,
/// <see cref="UnitDef"/>). Pressure is only ever shown in bar or psi; nothing here converts between
/// measuring methods (a CUP figure is never turned into psi).</summary>
public static class Format
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static UnitSet Units(bool imperial) => imperial ? UnitSet.Imperial : UnitSet.Metric;

    public static UnitDef UnitOf(FieldDef f, UnitSet u) => u[f.UnitKey, f.Quantity!.Value];

    /// <summary>The unit's label with proper superscripts and "gr" for grains.</summary>
    public static string Label(UnitDef u) => u.Symbol switch
    {
        "mm2" => "mm²", "cm2" => "cm²", "in2" => "in²", "cm3" => "cm³", "kg/m3" => "kg/m³", "g/cm3" => "g/cm³", "lb/ft3" => "lb/ft³", "gr/in3" => "gr/in³", "Cel" => "°C",
        "grain" => "gr", "grain H2O" => "gr H₂O", "g H2O" => "g H₂O", "mm3" => "mm³", "in3" => "in³", "lbsec" => "lbf·s",
        var s => s,
    };

    /// <summary>A text for a file, the clipboard or paper: without its soft hyphens (U+00AD). The words put them in long
    /// headings so the screen can break there (<c>Controls.HyphenText</c>); a spreadsheet or paper would show them,
    /// or a hidden character.</summary>
    public static string Plain(string text) => text.Replace("\u00AD", "");

    /// <summary>A text for a CSV file: without soft hyphens (U+00AD) and word joiners (U+2060). The screen's headings carry
    /// both (<see cref="Plain"/>, <see cref="Whole(string)"/>), and a spreadsheet would keep them as hidden characters in a
    /// heading, so every CSV writer passes its whole text through this.</summary>
    public static string FileText(string text) => text.Replace("\u00AD", "").Replace("\u2060", "");

    /// <summary>A unit kept on one line in a narrow heading on the screen: a word joiner (U+2060, not drawn) after its hyphen
    /// and its slash, so "ft-lb" and "ft/s" wrap whole, never as "ft/" over "s" (words F3; the 2.0
    /// access fix U12 did the hyphen for Downrange). For the screen only: files and the clipboard take <see cref="Label"/>.</summary>
    public static string Whole(string unit) => unit.Replace("-", "-\u2060").Replace("/", "/\u2060");

    /// <summary><see cref="Label"/> kept whole (<see cref="Whole(string)"/>), for a heading on the screen.</summary>
    public static string Whole(UnitDef u) => Whole(Label(u));

    public static string Number(double v, int decimals) => v.ToString("N" + Math.Clamp(decimals, 0, 6), Loc.Culture);

    /// <summary>A base-unit value in a display unit, with thousands separators and the unit's own decimals.</summary>
    public static string In(double baseValue, UnitDef unit, int? decimals = null) =>
        Number(unit.FromBase(baseValue), decimals ?? unit.Decimals);

    public static string Velocity(double ms, UnitSet u) => In(ms, u.Result(Quantity.Velocity), 0);
    /// <summary>A simulated muzzle velocity on a result (canvas, card, ladder, Batch), with GMP's
    /// mask for it ("0.0", Grt.App ResultView). Measured speeds and the planning screens keep <see cref="Velocity"/>.</summary>
    public static string MuzzleVelocity(double ms, UnitSet u) => In(ms, u.Result(Quantity.Velocity), 1);
    public static string Pressure(double bar, UnitSet u) => In(bar, u.Result(Quantity.Pressure), 0);
    public static string Energy(double j, UnitSet u) => In(j, u.Result(Quantity.Energy), 0);
    /// <summary>A charge: grains to a tenth (a hundredth when the value has one), grams to a hundredth.</summary>
    public static string Charge(double kg, UnitSet u)
    {
        var unit = ChargeUnit(u);
        return unit.FromBase(kg).ToString(unit.Symbol == "grain" ? "0.0#" : "0.00#", Loc.Culture);
    }
    public static UnitDef ChargeUnit(UnitSet u) => u["mc", Quantity.Mass];
    public static string Percent(double fraction, int decimals = 0) => (fraction * 100).ToString("F" + decimals, Loc.Culture);
    /// <summary>A peak pressure as a share of the limit (1 = the limit), rounded (86.64 % is "87", not
    /// "86"), to a tenth between 99 and 101 %. It never crosses a level of the badge beside it (<see cref="Simulation.Level"/>,
    /// <see cref="Status.AtLimit"/>): under the limit it stays under 100 ("99.9" at most), under "at the limit" (99.5 %)
    /// under 99.5, and at or over the limit it is never under 100 ("100.0").</summary>
    public static string OfLimit(double ratio)
    {
        double pct = ratio * 100;
        if (pct >= 99 && pct < 101)
        {
            double t = Math.Round(pct, 1, MidpointRounding.AwayFromZero);
            t = pct < 100 ? Math.Min(t, pct < 99.5 ? 99.4 : 99.9) : Math.Max(t, 100);
            return t.ToString("0.0", Loc.Culture);
        }
        return Math.Round(pct, MidpointRounding.AwayFromZero).ToString("0", Loc.Culture);
    }
    /// <summary>A signed figure as Ogive shows it: a real minus sign, and a space before the percent sign as
    /// everywhere else ("−1.67 %"). The digits are untouched.</summary>
    public static string Signed(string text) => text.Replace('-', '\u2212').Replace("%", " %").Replace("  %", " %");
    /// <summary>A barrel time (BT, BLT, a node's time) in ms with GMP's mask for it, "0.0000".</summary>
    public static string Milliseconds(double ms) => ms.ToString("0.0000", Loc.Culture);

    /// <summary>A shown number as it is typed: without the thousands separators ("62,000" is 62000; in German
    /// "62.000" is), so what the field shows always reads back as the same number.</summary>
    public static string Editable(string shown)
    {
        string group = Loc.Culture.NumberFormat.NumberGroupSeparator;
        if (group.Length > 0) shown = shown.Replace(group, "");
        return shown.Replace("\u00A0", "").Replace("\u202F", "");
    }

    /// <summary>A typed number, by GMP's rules (its FieldViewModel.TryParse): a point is the decimal sign, and a
    /// single comma is one too ("41,5" is 41.5). "62,000" (one to three digits, a comma, three digits) is refused
    /// where numbers are written the English way: there it is 62000 typed with a thousands separator, and taking it
    /// as 62 would be silently wrong. Where the comma is the decimal sign (<see cref="Loc.Culture"/>) it is 62. Anything that isn't a finite number (1e400) is refused.</summary>
    public static bool TryParse(string text, out double value) => TryParse(text, Loc.Culture, out value);

    public static bool TryParse(string text, CultureInfo culture, out double value)
    {
        var t = text.Trim().Replace('\u2212', '-');   // the real minus sign ICU writes in sv, fi, nb and others
        if (t.Count(c => c == ',') == 1 && !t.Contains('.'))
        {
            if (LooksLikeThousands(t) && culture.NumberFormat.NumberDecimalSeparator != ",") { value = 0; return false; }
            t = t.Replace(',', '.');
        }
        return double.TryParse(t, NumberStyles.Float, Inv, out value) && double.IsFinite(value);
    }

    /// <summary>A number as <see cref="Number"/> shows it in <paramref name="culture"/>, read back the same way: that
    /// culture's thousands separators (only in whole groups of three: German "4.300" is 4300, "4.3" is not a grouped
    /// number) and its decimal sign. Text that is not written that way is read by GMP's typing rules
    /// (<see cref="TryParse(string, CultureInfo, out double)"/>), so "41.5" said to a German screen is still 41.5. A
    /// real minus sign (U+2212, as ICU writes it in some languages) is a minus. This is how a screen reader's or a
    /// voice tool's text is read: the value it read out, said back, is the same number.</summary>
    public static bool TryParseShown(string text, CultureInfo culture, out double value)
    {
        var nf = culture.NumberFormat;
        string t = text.Trim().Replace('\u2212', '-');
        string group = nf.NumberGroupSeparator, dec = nf.NumberDecimalSeparator;
        // a space-like separator ("4 300" in French) may come back as any kind of space
        bool spaceGroup = group.Length == 1 && char.IsWhiteSpace(group[0]) || group is "\u00A0" or "\u202F";
        if (spaceGroup) { t = t.Replace('\u00A0', ' ').Replace('\u202F', ' '); group = " "; }
        if (group.Length > 0 && group != dec && t.Contains(group, StringComparison.Ordinal))
        {
            int at = dec.Length > 0 ? t.IndexOf(dec, StringComparison.Ordinal) : -1;
            string whole = at >= 0 ? t[..at] : t, part = at >= 0 ? t[(at + dec.Length)..] : "";
            string sign = whole.StartsWith('-') || whole.StartsWith('+') ? whole[..1] : "";
            var groups = whole[sign.Length..].Split(group);
            bool grouped = groups.Length > 1 && groups[0].Length is >= 1 and <= 3 && groups.Skip(1).All(g => g.Length == 3)
                && groups.All(g => g.Length > 0 && g.All(char.IsAsciiDigit)) && part.All(char.IsAsciiDigit);
            if (grouped)
                return double.TryParse(sign + string.Concat(groups) + (part.Length > 0 ? "." + part : ""), NumberStyles.Float, Inv, out value)
                    && double.IsFinite(value);
        }
        return TryParse(t, culture, out value);
    }

    /// <summary>"62,000", "-2,850": a whole number written with one thousands separator.</summary>
    public static bool LooksLikeThousands(string text)
    {
        var t = text.Trim();
        int i = t.Length > 0 && t[0] is '+' or '-' ? 1 : 0, comma = t.IndexOf(',');
        return t.Count(c => c == ',') == 1 && comma - i is >= 1 and <= 3 && t.Length - comma - 1 == 3 && t[i] != '0'
            && t.AsSpan(i, comma - i).IndexOfAnyExceptInRange('0', '9') < 0
            && t.AsSpan(comma + 1).IndexOfAnyExceptInRange('0', '9') < 0;
    }

    /// <summary>What to say about text <see cref="TryParse(string, out double)"/> refused.</summary>
    public static string NotANumberHint(string text)
    {
        var t = text.Trim();
        return LooksLikeThousands(t) && !t.Contains('.')
            ? Loc.F("Format.NotThousands", t.Replace(",", ""), t.Replace(',', '.'))
            : Loc.T("Format.NotANumber");
    }

    /// <summary>Windows' device names: CON, PRN, AUX, NUL, and COM and LPT with a digit 0 to 9 or a superscript 1, 2 or 3.</summary>
    static readonly string[] Reserved = ["CON", "PRN", "AUX", "NUL",
        .. new[] { "COM", "LPT" }.SelectMany(port => "0123456789\u00B9\u00B2\u00B3".Select(n => port + n))];

    /// <summary>A name every system takes as a file name: the characters Windows refuses (and control characters)
    /// become spaces, runs of spaces close up, no dot or space at the end, and never one of Windows' device names.
    /// The same on every system, so a load named on a Mac saves under the same name on Windows.</summary>
    public static string FileName(string name, string fallback = "Load")
    {
        var chars = name.Select(c => c < ' ' || c == 127 || "<>:\"/\\|?*".Contains(c) ? ' ' : c).ToArray();
        string clean = string.Join(" ", new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.', ' ');
        if (clean.Length == 0) return fallback;
        string stem = clean.Split('.')[0].Trim();
        if (Reserved.Contains(stem, StringComparer.OrdinalIgnoreCase)) clean = "_" + clean;
        if (clean.Length <= 120) return clean;
        return clean[..(char.IsHighSurrogate(clean[119]) ? 119 : 120)].TrimEnd('.', ' ');   // never half a surrogate pair
    }
}

/// <summary>The grouped numbers a sheet put in its own boxes ("52,869" in English, "52.869" in German), each with the
/// value it stood for. While a box still holds such a text it reads back as that value; anything else is read as
/// typed, by GMP's rules (<see cref="Format.TryParse(string, out double)"/>): a point is the decimal sign, so German
/// "0.150" is 0.15 and "41.500" is 41.5, and English "62,000" is refused with its hint. Thousands marks are never
/// guessed from typing, only matched against what the box itself showed.</summary>
public sealed class ShownNumbers
{
    readonly Dictionary<string, double> _shown = new(StringComparer.Ordinal);

    /// <summary>Notes a text the sheet shows in a box, and gives it back.</summary>
    public string Put(string text)
    {
        if (text.Trim().Length > 0 && Format.TryParseShown(text, Loc.Culture, out double v)) _shown[text.Trim()] = v;
        return text;
    }

    public void Clear() => _shown.Clear();

    /// <summary>The box's number: the shown value while the text is one the sheet put there, else as typed.</summary>
    public bool TryParse(string text, out double value) => _shown.TryGetValue(text.Trim(), out value) || Format.TryParse(text, out value);
}
