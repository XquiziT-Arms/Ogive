using System.Globalization;
using System.Text.RegularExpressions;

namespace Ogive.Core;

/// <summary>A date of a user entry in the language's own short form. GMP stores a date as text "yyyy-mm-dd" (its
/// Cartridge Designer labels the column so, and <c>UserDb</c> stamps <c>cdate</c> and <c>mdate</c> that way), so that
/// is what is stored whatever is shown; text that is not a date is shown and stored as it is.</summary>
public static partial class EntryDates
{
    [GeneratedRegex(@"^(\d{4})-(\d{1,2})-(\d{1,2})$")]
    private static partial Regex Iso();
    [GeneratedRegex("(?<!y)yy(?!y)")]
    private static partial Regex TwoDigitYear();

    /// <summary>GMP's stored form.</summary>
    public static string Stored(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The stored text as a date, or null when it is not a "yyyy-mm-dd" one.</summary>
    public static DateTime? Parse(string? stored)
    {
        var m = Iso().Match((stored ?? "").Trim());
        if (!m.Success) return null;
        return int.TryParse(m.Groups[1].Value, out int y) && int.TryParse(m.Groups[2].Value, out int mo) && int.TryParse(m.Groups[3].Value, out int d)
            && y >= 1 && mo is >= 1 and <= 12 && d >= 1 && d <= DateTime.DaysInMonth(y, mo) ? new DateTime(y, mo, d) : null;
    }

    [GeneratedRegex("(?<!d)dd(?!d)")]
    private static partial Regex TwoDigitDay();
    [GeneratedRegex("(?<!M)MM(?!M)")]
    private static partial Regex TwoDigitMonth();

    /// <summary>The culture's date format on the Gregorian calendar, whatever calendar the system's regional formats
    /// use: GMP's dates are Gregorian, and a Thai Buddhist, Hijri, Persian or Japanese era calendar would show other
    /// years (and fails outside its own range). A culture with no Gregorian calendar at all shows GMP's own form.</summary>
    static (DateTimeFormatInfo Format, string Pattern) Of(CultureInfo culture)
    {
        var f = culture.DateTimeFormat;
        if (f.Calendar is not GregorianCalendar)
        {
            if (culture.OptionalCalendars.OfType<GregorianCalendar>().FirstOrDefault() is not { } gregorian)
                return (CultureInfo.InvariantCulture.DateTimeFormat, "yyyy-MM-dd");
            f = (DateTimeFormatInfo)f.Clone();
            f.Calendar = gregorian;
        }
        return (f, TwoDigitYear().Replace(f.ShortDatePattern, "yyyy"));
    }

    /// <summary>The culture's short date pattern, always with a four-digit year (so a typed year is not guessed).</summary>
    public static string Pattern(CultureInfo culture) => Of(culture).Pattern;

    /// <summary>The stored text in the culture's short date; anything that is not a stored date as it is.</summary>
    public static string Show(string stored, CultureInfo culture)
    {
        if (Parse(stored) is not { } d) return stored;
        var (format, pattern) = Of(culture);
        try { return d.ToString(pattern, format); }
        catch (Exception e) when (e is ArgumentOutOfRangeException or FormatException) { return stored; }
    }

    /// <summary>A typed date as GMP stores it: the culture's short form (a day or month may drop its leading zero) or
    /// "yyyy-mm-dd", always with day, month and a four-digit year; null when it is neither (the caller keeps the text as
    /// typed). Nothing is guessed: "31.12.26", "Dec 2026" and "5 6 2026" are not dates.</summary>
    public static string? Store(string typed, CultureInfo culture)
    {
        var t = typed.Trim();
        if (Parse(t) is { } iso) return Stored(iso);
        var (format, pattern) = Of(culture);
        string relaxed = TwoDigitMonth().Replace(TwoDigitDay().Replace(pattern, "d"), "M");
        return DateTime.TryParseExact(t, [pattern, relaxed], format, DateTimeStyles.None, out var d) ? Stored(d) : null;
    }

    /// <summary>A date to show as an example of what to type.</summary>
    public static string Example(CultureInfo culture) => Show("2026-12-31", culture);
}
