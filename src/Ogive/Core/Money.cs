using System.Globalization;

namespace Ogive.Core;

/// <summary>Money as the user writes it. Always <see cref="decimal"/>, never a floating-point number, and
/// never converted between currencies: a price is a number in the user's own currency, shown with the symbol, the
/// decimal sign and the number of currency digits of the user's own region (the system's formats, which is what the
/// user's other programs show money in). Rounding to the currency's digits is half away from zero (0.125 is 0.13), as
/// a till does it.</summary>
public static class Money
{
    static readonly CultureInfo SystemFormats = CultureInfo.CurrentCulture;

    /// <summary>The largest price kept (a typo of many digits is held here).</summary>
    public const decimal Max = 100_000_000m;

    /// <summary>Tests and the screenshot tool set a culture; null follows the system's region.</summary>
    public static CultureInfo? Override { get; set; }

    /// <summary>The culture money is written in: the system's region; where the system has none (the invariant culture),
    /// the formats of the language in use.</summary>
    public static CultureInfo Culture => Override ?? Chosen ?? (SystemFormats.Name.Length > 0 ? SystemFormats : Loc.Culture);

    /// <summary>The region the user picked for money (Preferences, <see cref="Prefs.MoneyRegion"/>); null
    /// follows the system's region. A test's <see cref="Override"/> comes first.</summary>
    public static CultureInfo? Chosen { get; set; }

    /// <summary>A region's culture by its name ("en-GB", "de-CH"): a specific culture with a currency; null when the name
    /// is not one (the system has no such culture, or it is a language without a region).</summary>
    public static CultureInfo? Region(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 35) return null;
        try
        {
            var c = CultureInfo.GetCultureInfo(name);
            return !c.IsNeutralCulture && c.Name.Length > 0 && IsoCode(c) != null && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase) ? c : null;
        }
        catch (CultureNotFoundException) { return null; }
    }

    /// <summary>Every region the system knows, by its name as the culture writes it: what the money list offers.</summary>
    public static IReadOnlyList<CultureInfo> Regions() =>
        CultureInfo.GetCultures(CultureTypes.SpecificCultures).Where(c => c.Name.Length > 0 && IsoCode(c) != null)
            .OrderBy(c => c.NativeName, StringComparer.CurrentCulture).ToList();

    /// <summary>The system's own money culture (what an empty <see cref="Prefs.MoneyRegion"/> follows).</summary>
    public static CultureInfo SystemCulture => SystemFormats.Name.Length > 0 ? SystemFormats : Loc.Culture;

    /// <summary>Rounded to the culture's currency digits (2 for the euro and the dollar, 0 for the yen, 3 for the dinar).</summary>
    public static decimal Round(decimal value, CultureInfo culture) =>
        Math.Round(value, Math.Clamp(culture.NumberFormat.CurrencyDecimalDigits, 0, 8), MidpointRounding.AwayFromZero);

    /// <summary>The amount as the culture writes money, rounded to its currency digits ("$1.25", "1,25 €", "¥125").</summary>
    public static string Show(decimal value, CultureInfo culture) => Round(value, culture).ToString("C", culture);
    public static string Show(decimal value) => Show(value, Culture);

    /// <summary>A price in a box: the number alone, in the culture's currency digits and decimal sign, no symbol.</summary>
    public static string Edit(decimal value, CultureInfo culture)
    {
        var nf = culture.NumberFormat;
        var plain = (NumberFormatInfo)nf.Clone();
        plain.NumberDecimalSeparator = nf.CurrencyDecimalSeparator;
        plain.NumberGroupSeparator = "";
        // the value as kept: a price typed with more digits than the currency has (a tenth of a cent) keeps them
        int digits = Math.Max(Math.Clamp(nf.CurrencyDecimalDigits, 0, 8), Scale(value));
        return value.ToString("F" + Math.Min(digits, 8), plain);
    }

    /// <summary>The culture's ISO currency code ("USD", "EUR"); null for a culture without a region.</summary>
    static string? IsoCode(CultureInfo culture)
    {
        if (culture.IsNeutralCulture || culture.Name.Length == 0) return null;
        try { return new RegionInfo(culture.Name).ISOCurrencySymbol; }
        catch (ArgumentException) { return null; }
    }

    static int Scale(decimal value)
    {
        value /= 1.000000000000000000000000000000000m;   // drops the trailing zeros
        return (decimal.GetBits(value)[3] >> 16) & 0xFF;
    }

    /// <summary>A typed price. The currency symbol may be typed or not; the culture's thousands separators are read only
    /// in whole groups of three (as <see cref="Format.TryParseShown"/> reads a number), its decimal sign is a decimal
    /// sign; other text is read by GMP's typing rules, as <see cref="Format.TryParseShown"/> does (a point is a decimal
    /// sign, so "41.5" typed to a German screen is 41.5, and so is a single comma, but "52,000" is never read as 52).
    /// Never negative, never more than <see cref="Max"/>. The text is read straight into a decimal; it never passes
    /// through a floating-point number.</summary>
    public static bool TryParse(string text, CultureInfo culture, out decimal value)
    {
        value = 0;
        var nf = culture.NumberFormat;
        string t = text.Trim().Replace('−', '-').Replace(' ', ' ').Replace(' ', ' ');
        if (nf.CurrencySymbol.Length > 0) t = t.Replace(nf.CurrencySymbol, "", StringComparison.Ordinal);
        if (IsoCode(culture) is { Length: > 0 } iso) t = t.Replace(iso, "", StringComparison.OrdinalIgnoreCase);
        t = t.Trim();
        if (t.Length == 0 || t.StartsWith('-')) return false;
        if (t.StartsWith('+')) t = t[1..];
        string dec = nf.CurrencyDecimalSeparator, group = nf.CurrencyGroupSeparator;
        if (group.Length == 1 && char.IsWhiteSpace(group[0]) || group is " " or " ") group = " ";
        // whole groups of three in the culture's own separator; text not written that way is read by GMP's typing rules
        bool grouped = false;
        if (group.Length > 0 && group != dec && t.Contains(group, StringComparison.Ordinal))
        {
            int at = dec.Length > 0 ? t.IndexOf(dec, StringComparison.Ordinal) : -1;
            string whole = at >= 0 ? t[..at] : t, part = at >= 0 ? t[(at + dec.Length)..] : "";
            var groups = whole.Split(group);
            grouped = groups.Length > 1 && groups[0].Length is >= 1 and <= 3 && groups.Skip(1).All(g => g.Length == 3)
                && groups.All(g => g.Length > 0 && g.All(char.IsAsciiDigit)) && part.All(char.IsAsciiDigit);
            if (grouped) t = string.Concat(groups) + (part.Length > 0 ? "." + part : "");
        }
        if (grouped) { }
        else if (dec != "." && dec.Length > 0 && t.Contains(dec, StringComparison.Ordinal) && !t.Contains('.'))
            t = t.Replace(dec, ".");
        else if (t.Count(c => c == ',') == 1 && !t.Contains('.'))
        {
            if (Format.LooksLikeThousands(t) && dec != ",") return false;
            t = t.Replace(',', '.');
        }
        if (t.Length == 0 || t.Any(c => !char.IsAsciiDigit(c) && c != '.') || t.Count(c => c == '.') > 1) return false;
        if (!decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) || v > Max) return false;
        value = v;
        return true;
    }
}
