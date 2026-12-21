using System.Globalization;
using System.Text;

namespace Ogive.Core;

/// <summary>A piece of a text as the help search draws it: <see cref="Marked"/> pieces hold the words searched
/// for, the rest is the text around them.</summary>
public sealed record TextPiece(string Text, bool Marked);

/// <summary>One hit of the help search: a passage of a help page (<see cref="Block"/> is its paragraph, -1 the
/// page's title) or a glossary entry (<see cref="TermId"/>), with the passage cut down around the words and the words
/// marked.</summary>
public sealed record HelpHit(string PageId, string PageTitle, string Icon, int Block, string TermId, IReadOnlyList<TextPiece> Excerpt)
{
    public bool IsGlossary => TermId.Length > 0;
    /// <summary>The excerpt as plain text (a screen reader's name for the hit).</summary>
    public string Plain => string.Concat(Excerpt.Select(p => p.Text));
}

/// <summary>Searches the text of every one of Ogive's own help pages
/// (<see cref="HelpPages"/>, their tokens filled as the page draws them) and the glossary. The words typed are one phrase:
/// spaces squashed, case, accents, kana and width left aside in every language alike (the root order, so
/// "a" also finds ä in Finnish and Swedish, where ä is a letter of its own). Each passage that holds the phrase is one hit; pages whose
/// title holds it come first. No Avalonia types: the sheet draws the pieces.</summary>
public static class HelpSearch
{
    /// <summary>The fewest characters searched for; one is enough in a script without spaces (Chinese, Japanese, Korean).</summary>
    public const int MinLength = 2;
    const int Before = 60, After = 120;
    const CompareOptions How = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth;

    /// <summary>The query as it is searched for: trimmed, every run of spaces one space.</summary>
    public static string Clean(string? query)
    {
        var sb = new StringBuilder();
        foreach (var ch in (query ?? "").Trim())
        {
            if (char.IsWhiteSpace(ch)) { if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' '); }
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    /// <summary>Whether the query is long enough to search for.</summary>
    public static bool Enough(string? query)
    {
        string q = Clean(query);
        return q.Length >= MinLength || q.Any(Wide);
    }

    /// <summary>A character of a script written without spaces between words (CJK, kana, hangul).</summary>
    static bool Wide(char c) => c is >= '⺀' and <= '鿿' or >= '가' and <= '힯' or >= '豈' and <= '﫿';

    /// <summary>Where the phrase is in <paramref name="text"/>: (start, length) in the text as it is, every one.</summary>
    public static IReadOnlyList<(int Start, int Length)> Matches(string text, string? query)
    {
        var found = new List<(int, int)>();
        string q = Clean(query);
        if (!Enough(q) || string.IsNullOrEmpty(text)) return found;
        // any space of the text (a line break, a no-break space) is a plain space here, the length kept, so the places
        // found are places in the text as it is
        var flat = string.Create(text.Length, text, (span, t) => { for (int i = 0; i < t.Length; i++) span[i] = char.IsWhiteSpace(t[i]) ? ' ' : t[i]; });
        // the root order, not the language's: Polish, Czech or Swedish order ą, č or å as letters of their own, but a
        // word typed without its accents is still that word to someone searching
        var cmp = CultureInfo.InvariantCulture.CompareInfo;
        for (int at = 0; at < flat.Length;)
        {
            int i = cmp.IndexOf(flat.AsSpan(at), q, How, out int length);
            if (i < 0 || length == 0) break;   // A query of ignorable characters only (soft hyphens, combining accents) finds nothing
            found.Add((at + i, length));
            at += i + length;
        }
        return found;
    }

    /// <summary>The whole text in pieces, every match marked.</summary>
    public static IReadOnlyList<TextPiece> Mark(string text, string? query) => Pieces(text, Matches(text, query), 0, text.Length, false, false);

    /// <summary>The text cut down around its first match (60 characters before it, 120 after, cut at a space where there
    /// is one, "…" where it was cut), every match in it marked; the whole text, unmarked, when nothing matches.</summary>
    public static IReadOnlyList<TextPiece> Excerpt(string text, string? query)
    {
        var all = Matches(text, query);
        if (all.Count == 0) return [new TextPiece(text, false)];
        var (first, len) = all[0];
        int from = Math.Max(0, first - Before), to = Math.Min(text.Length, first + len + After);
        if (from > 0) { int sp = text.IndexOf(' ', from, first - from); if (sp >= 0) from = sp + 1; }
        if (to < text.Length) { int sp = text.LastIndexOf(' ', to - 1, to - (first + len)); if (sp > first + len) to = sp; }
        return Pieces(text, all, from, to, from > 0, to < text.Length);
    }

    static IReadOnlyList<TextPiece> Pieces(string text, IReadOnlyList<(int Start, int Length)> marks, int from, int to, bool cutStart, bool cutEnd)
    {
        var pieces = new List<TextPiece>();
        void Add(string s, bool marked) { if (s.Length > 0) pieces.Add(new TextPiece(s, marked)); }
        int at = from;
        if (cutStart) Add("…", false);
        foreach (var (s, l) in marks)
        {
            int e = Math.Min(s + l, to);
            if (e <= at || s >= to) continue;
            int b = Math.Max(s, at);
            Add(text[at..b], false);
            Add(text[b..e], true);
            at = e;
        }
        Add(text[at..to], false);
        if (cutEnd) Add("…", false);
        return pieces;
    }

    /// <summary>The page's paragraphs as the sheet draws them: the tokens filled (<paramref name="key"/> gives a command's
    /// keys, as <see cref="HelpFill.Fill"/>).</summary>
    public static IReadOnlyList<string> Filled(HelpPage page, Func<string, string>? key) => page.Paragraphs.Select(p => HelpFill.Fill(p, key)).ToList();

    /// <summary>Every hit of the phrase: the help's pages (those whose title holds it first, then in reading order), each
    /// passage once, then the glossary's entries in the language's order. Empty when the query is too short.</summary>
    public static IReadOnlyList<HelpHit> Find(string? query, Func<string, string>? key = null)
    {
        var hits = new List<HelpHit>();
        if (!Enough(query)) return hits;
        var pages = HelpPages.All.Select(p => (Page: p, Title: p.Title)).ToList();
        foreach (var (page, title) in pages.Where(p => Matches(p.Title, query).Count > 0).Concat(pages.Where(p => Matches(p.Title, query).Count == 0)))
        {
            int before = hits.Count;
            var paragraphs = Filled(page, key);
            for (int i = 0; i < paragraphs.Count; i++)
                if (Matches(paragraphs[i], query).Count > 0) hits.Add(new HelpHit(page.Id, title, page.Icon, i, "", Excerpt(paragraphs[i], query)));
            if (hits.Count == before && Matches(title, query).Count > 0) hits.Add(new HelpHit(page.Id, title, page.Icon, -1, "", Mark(title, query)));
        }
        foreach (var t in Glossary.Sorted())
        {
            bool inText = Matches(t.Text, query).Count > 0;
            if (inText || Matches(t.Term, query).Count > 0)
                hits.Add(new HelpHit("", t.Term, GlossaryIcon, 0, t.Id, inText ? Excerpt(t.Text, query) : Mark(t.Term, query)));
        }
        return hits;
    }

    /// <summary>The icon a glossary hit shows.</summary>
    public const string GlossaryIcon = "info";

    /// <summary>How many pages the hits are on (the glossary counts as one).</summary>
    public static int PageCount(IReadOnlyList<HelpHit> hits) => hits.Select(h => h.IsGlossary ? "\u0001glossary" : h.PageId).Distinct().Count();
}
