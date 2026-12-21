using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using QRCoder;

namespace Ogive.Core;

/// <summary>Whether a label size is one of many on a sheet of office paper, or one label a page on a label printer's roll.</summary>
public enum LabelMedia { Sheet, Roll }

/// <summary>A label size: the page it is printed on and where its labels sit, every length in mm. <see cref="Code"/> is
/// the common stock number the size matches (shown as a hint, never a maker's name); <see cref="Inches"/>: the size is
/// an inch size, shown in inches.</summary>
public sealed record LabelFormat(string Id, LabelMedia Media, string Code, bool Inches, double PageWMm, double PageHMm,
    int Columns, int Rows, double LabelWMm, double LabelHMm, double LeftMm, double TopMm, double PitchXMm, double PitchYMm)
{
    public int PerPage => Columns * Rows;
    public bool IsLetterSheet => Media == LabelMedia.Sheet && Math.Abs(PageWMm - LabelFormats.LetterWMm) < 0.5;

    /// <summary>Label <paramref name="index"/>'s top left corner on its page (mm), counted across, then down.</summary>
    public (double X, double Y) Corner(int index) => (LeftMm + index % Columns * PitchXMm, TopMm + index / Columns % Rows * PitchYMm);
}

/// <summary>The label sizes Ogive prints: the common office label sheets on Letter and A4, and
/// label printer sizes (one label a page, the page the label's size).</summary>
public static class LabelFormats
{
    public const double In = 25.4, LetterWMm = 215.9, LetterHMm = 279.4, A4WMm = 210, A4HMm = 297;

    static LabelFormat LetterSheet(string id, string code, int cols, int rows, double w, double h, double left, double top, double px, double py) =>
        new(id, LabelMedia.Sheet, code, true, LetterWMm, LetterHMm, cols, rows, w * In, h * In, left * In, top * In, px * In, py * In);

    static LabelFormat A4Sheet(string id, string code, int cols, int rows, double w, double h, double left, double top, double px, double py) =>
        new(id, LabelMedia.Sheet, code, false, A4WMm, A4HMm, cols, rows, w, h, left, top, px, py);

    static LabelFormat Roll(string id, string code, bool inches, double w, double h) =>
        new(id, LabelMedia.Roll, code, inches, w, h, 1, 1, w, h, 0, 0, w, h);

    public static readonly IReadOnlyList<LabelFormat> All =
    [
        LetterSheet("letter-30", "5160", 3, 10, 2.625, 1, 0.1875, 0.5, 2.75, 1),
        LetterSheet("letter-10", "5163", 2, 5, 4, 2, 0.15625, 0.5, 4.1875, 2),
        LetterSheet("letter-6", "5164", 2, 3, 4, 10.0 / 3, 0.15625, 0.5, 4.1875, 10.0 / 3),
        A4Sheet("a4-24", "L7159", 3, 8, 63.5, 33.9, 7.21, 12.9, 66.04, 33.9),
        A4Sheet("a4-21", "L7160", 3, 7, 63.5, 38.1, 7.21, 15.15, 66.04, 38.1),
        A4Sheet("a4-14", "L7163", 2, 7, 99.1, 38.1, 4.65, 15.15, 101.6, 38.1),
        A4Sheet("a4-8", "L7165", 2, 4, 99.1, 67.7, 4.65, 13.1, 101.6, 67.7),
        Roll("roll-62x29", "DK-11209", false, 62, 29),
        Roll("roll-62x100", "DK-11202", false, 62, 100),
        Roll("roll-89x28", "30252", false, 89, 28),
        Roll("roll-57x32", "2.25 × 1.25 in", true, 2.25 * In, 1.25 * In),
        Roll("roll-102x152", "4 × 6 in", true, 4 * In, 6 * In),
    ];

    public static LabelFormat? Find(string? id) => All.FirstOrDefault(f => f.Id == id);

    /// <summary>The format with that id, else the first one on the paper the user prints on.</summary>
    public static LabelFormat Or(string? id, bool letter = false) => Find(id) ?? (letter ? All[0] : All.First(f => f.Id == "a4-21"));

    public static double Points(double mm) => mm * 72 / In;

    /// <summary>The label's size, in inches for an inch size and mm for the others.</summary>
    public static string SizeText(LabelFormat f)
    {
        static string N(double v) => v.ToString("0.##", Loc.Culture);
        return f.Inches ? $"{N(f.LabelWMm / In)} × {N(f.LabelHMm / In)} in" : $"{N(f.LabelWMm)} × {N(f.LabelHMm)} mm";
    }

    /// <summary>Pages for <paramref name="count"/> labels from position <paramref name="start"/> (0-based) on the first.</summary>
    public static int Pages(LabelFormat f, int count, int start) => count <= 0 ? 0 : (Math.Clamp(start, 0, f.PerPage - 1) + count + f.PerPage - 1) / f.PerPage;
}

/// <summary>A QR code fitted to a label: the text it holds and its modules (true: dark), without the quiet zone.</summary>
public sealed record LabelQr(string Text, bool[,] Modules)
{
    public int Size => Modules.GetLength(0);
}

/// <summary>What an ammo box label's QR code holds. Only plain text, never a link: the text starts
/// with Ogive's own line, every value is stripped of anything a phone could open (an address with a scheme, a "www."
/// name, a domain name, an e-mail address) and the whole is checked again before it is encoded. Nothing in it is a
/// charge Ogive chose: only what the load holds and what the user typed.</summary>
public static partial class AmmoLabelText
{
    /// <summary>The first line of every label QR code (never translated, never a scheme).</summary>
    public const string Header = "Ogive";
    /// <summary>The most characters a label's QR code holds; lines past it are left off.</summary>
    public const int MaxQr = 220;
    /// <summary>The smallest QR module printed (mm): smaller does not scan from a box.</summary>
    public const double MinModuleMm = 0.38;
    /// <summary>The quiet zone round the code, in modules on each side, as the QR standard asks.</summary>
    public const int QuietModules = 4;

    // a word that starts with letters then a colon ("https:", "Lot:"); only a scheme a phone acts on counts (SchemeWords)
    [GeneratedRegex(@"^([\p{L}][\p{L}\p{N}+.\-]{1,31}):", RegexOptions.CultureInvariant)]
    private static partial Regex Scheme();
    [GeneratedRegex(@"(^|[^\p{L}\p{N}])www\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Www();
    // a host name: two or more dotted parts of letters, digits and hyphens, then a path, a port or the end (it is a domain
    // only when its last part is a top-level domain, so "Win.Mag." or "Lapua.Scenar" stay)
    [GeneratedRegex(@"(?:^|[^\p{L}\p{N}\-.])((?:[\p{L}\p{N}\-]+\.)+([\p{L}]{2,}))\.?(?=$|[/?#:]|[^\p{L}\p{N}\-.])", RegexOptions.CultureInvariant)]
    private static partial Regex Host();

    /// <summary>The schemes a phone or reader acts on when a word starts with one and a colon (a label's
    /// "OAL:2.800in" or "Lot:A12" is not one and stays).</summary>
    static readonly HashSet<string> SchemeWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "http", "https", "ftp", "ftps", "file", "data", "javascript", "vbscript", "blob", "mailto", "tel", "telprompt", "callto",
        "sms", "smsto", "mms", "mmsto", "facetime", "facetime-audio", "geo", "maps", "wifi", "begin", "mecard", "bizcard", "matmsg",
        "market", "intent", "itms-services", "bitcoin", "ethereum", "lightning", "magnet", "skype", "sip", "sips", "xmpp", "whatsapp",
        "tg", "otpauth", "upi", "urn",
    };

    /// <summary>Top-level domains a phone links a dotted word on. The common generic ones count in any
    /// case; the others, and any country's two letters, only in lower case as an address is written ("bit.ly", "x.co"), so
    /// "Win.Mag.", "308.Win", "Nosler.BT" or "Sierra.MK", capitalised as names are, stay.</summary>
    static readonly HashSet<string> AnyCaseTlds = new(StringComparer.OrdinalIgnoreCase)
    {
        "com", "net", "org", "info", "biz", "edu", "gov", "mil", "int", "arpa", "io", "app", "dev", "xyz", "online", "site",
        "website", "shop", "store", "tech", "cloud", "mobi", "onion", "email", "blog",
    };
    static readonly HashSet<string> LowerTlds = new(StringComparer.Ordinal)
    {
        "top", "club", "link", "click", "live", "news", "page", "web", "name", "pro", "asia", "museum", "travel", "jobs", "coop",
        "aero", "cat", "tel", "local", "localhost", "lan", "home", "corp", "zip", "mov", "lol", "fun", "art", "one", "win", "bid",
        "vip", "work", "world", "space", "today", "group", "media", "network", "digital", "global", "agency", "center", "company",
        "solutions", "services", "store", "shop", "wiki", "chat", "social", "video", "photo", "photos", "tube", "game", "games",
    };

    static bool IsTld(string part) =>
        AnyCaseTlds.Contains(part) || LowerTlds.Contains(part) || (part.Length == 2 && part.All(c => c is >= 'a' and <= 'z'));

    static bool HasDomain(string w)
    {
        foreach (Match m in Host().Matches(w))
            if (IsTld(m.Groups[2].Value)) return true;
        return false;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>A word a phone's camera could take for something to open.</summary>
    public static bool LooksLikeLink(string word)
    {
        string w = word.Trim().Trim('"', '\'', '(', ')', '[', ']', '<', '>', '«', '»', '“', '”');
        if (w.Length == 0) return false;
        if (w.Contains("://", StringComparison.Ordinal) || w.Contains(":\\\\", StringComparison.Ordinal) || w.StartsWith("//", StringComparison.Ordinal)
            || w.StartsWith("\\\\", StringComparison.Ordinal)) return true;   // a network share
        // "mailto:x", "tel:123", "WIFI:S:…", "geo:1,2": a known scheme, a colon, then more; a label's "Lot:", "OAL:2.800in"
        // and "12:30" stay
        if (StartsWithScheme(w, out int at) && at < w.Length) return true;
        if (Www().IsMatch(w)) return true;
        if (w.Contains('@') && w.IndexOf('.', w.IndexOf('@')) > 0) return true;
        if (HasDomain(w)) return true;
        return false;
    }

    /// <summary>The text without its link-like words, on one line.</summary>
    public static string NoLinks(string? text) =>
        string.Join(" ", Spaces().Split((text ?? "").Trim()).Where(w => w.Length > 0 && !LooksLikeLink(w))).Trim();

    /// <summary>The word starts with a scheme a phone acts on and its colon; <paramref name="end"/> is just past the colon.</summary>
    static bool StartsWithScheme(string w, out int end)
    {
        end = 0;
        if (Scheme().Match(w) is not { Success: true } m || !SchemeWords.Contains(m.Groups[1].Value)) return false;
        end = m.Length;
        return true;
    }

    /// <summary>True when no word of the text could be taken for a link and it does not start with a scheme.</summary>
    public static bool IsPlain(string text) =>
        !StartsWithScheme(text.TrimStart(), out _) && Spaces().Split(text).All(w => !LooksLikeLink(w));

    /// <summary>The QR text of the label's lines (label and value, the most needed first), at most <paramref name="take"/>
    /// of them and <see cref="MaxQr"/> characters: Ogive's line, then "label: value" lines with every link-like word left
    /// out. A line with nothing left is left off.</summary>
    public static string QrText(IReadOnlyList<(string Label, string Value)> lines, int take = int.MaxValue)
    {
        var sb = new StringBuilder(Header);
        foreach (var (label, value) in lines.Take(Math.Max(0, take)))
        {
            string v = NoLinks(value), l = NoLinks(label);
            if (v.Length == 0) continue;
            string line = l.Length > 0 ? l + ": " + v : v;
            if (sb.Length + 1 + line.Length > MaxQr) break;
            sb.Append('\n').Append(line);
        }
        string text = sb.ToString();
        return IsPlain(text) ? text : Header;
    }

    /// <summary>The QR modules of a plain text (QRCoder, error correction level M), without the quiet zone; null
    /// for a text that is not plain or too long to encode.</summary>
    public static bool[,]? Matrix(string text)
    {
        if (!IsPlain(text)) return null;
        try
        {
            using var data = QRCodeGenerator.GenerateQrCode(text, QRCodeGenerator.ECCLevel.M, forceUtf8: true);
            int size = data.ModuleMatrix.Count, core = 21 + 4 * (data.Version - 1), pad = (size - core) / 2;
            if (core <= 0 || pad < 0) return null;
            var m = new bool[core, core];
            for (int y = 0; y < core; y++)
                for (int x = 0; x < core; x++)
                    m[y, x] = data.ModuleMatrix[y + pad][x + pad];
            return m;
        }
        catch (Exception e) when (e is QRCoder.Exceptions.DataTooLongException or ArgumentException) { return null; }
    }

    /// <summary>The fullest QR code that fits a square of <paramref name="sideMm"/> with a quiet zone of four modules and
    /// modules no smaller than <see cref="MinModuleMm"/>: the lines are left off from the end until it fits, down to the
    /// first one. Null when not even that fits.</summary>
    public static LabelQr? Fit(IReadOnlyList<(string Label, string Value)> lines, double sideMm)
    {
        for (int take = lines.Count; take >= 1; take--)
        {
            string text = QrText(lines, take);
            if (text == Header) return null;   // nothing of the load left to hold
            if (Matrix(text) is not { } m) continue;
            if (sideMm / (m.GetLength(0) + 2 * QuietModules) >= MinModuleMm) return new(text, m);
        }
        return null;
    }

    /// <summary>A date as kept, in the language's short form; "" for none.</summary>
    public static string Date(string stored, CultureInfo culture) => stored.Length > 0 ? EntryDates.Show(stored, culture) : "";
}
