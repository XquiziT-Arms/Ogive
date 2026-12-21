using System.Globalization;
using System.Text;

namespace Ogive.Core;

/// <summary>The typo-tolerant match of the command box. Works the same in all 27 languages:
/// accents and case fold away (é = e, Ё = Е, ά = α, ß = ss), full-width and half-width forms fold to one, and a word
/// with a letter wrong, missing, extra or swapped still finds its command. Chinese and Japanese, written without
/// spaces, match anywhere in the title; Korean folds to its letters (jamo), so one wrong letter is one typo there too.
/// Pure: no Avalonia, no language state.</summary>
public static class FuzzyMatch
{
    /// <summary>The text as it is compared: no accents, lower case, letters and digits in words split by one space.</summary>
    public static string Fold(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        string d = text.Normalize(NormalizationForm.FormKD);
        var sb = new StringBuilder(d.Length);
        bool space = true;
        foreach (char raw in d)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(raw);
            if (cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark) continue;
            char c = char.ToLowerInvariant(raw);
            string? two = c switch { 'ß' => "ss", 'æ' => "ae", 'œ' => "oe", _ => null };
            if (two != null) { sb.Append(two); space = false; continue; }
            c = c switch { 'ς' => 'σ', 'ø' => 'o', 'ł' => 'l', 'đ' => 'd', 'ı' => 'i', 'ħ' => 'h', _ => c };
            if (char.IsLetterOrDigit(c)) { sb.Append(c); space = false; }
            else if (!space) { sb.Append(' '); space = true; }
        }
        if (sb.Length > 0 && sb[^1] == ' ') sb.Length--;
        return sb.ToString();
    }

    /// <summary>Han, kana and the CJK marks: written without spaces, so a word of them is looked for anywhere.</summary>
    public static bool IsCjk(char c) =>
        c is >= '぀' and <= 'ヿ'      // hiragana, katakana
        or >= '㐀' and <= '䶿'        // Han extension A
        or >= '一' and <= '鿿'        // Han
        or >= '豈' and <= '﫿'        // Han compatibility
        or >= 'ㇰ' and <= 'ㇿ';       // katakana extension

    /// <summary>How many typos a query word may carry: none in a short word, where one changed letter is another word.</summary>
    public static int Budget(string word)
    {
        if (word.Any(IsCjk)) return word.Length >= 3 ? 1 : 0;
        if (word.All(char.IsDigit)) return 0;
        return word.Length switch { <= 3 => 0, <= 6 => 1, _ => 2 };
    }

    /// <summary>How well <paramref name="query"/> matches <paramref name="text"/>: -1 for no match, otherwise lower is
    /// better. Every query word must be found in the text, as written (best at a word's start), with a few typos, or
    /// at worst as its letters in order. A text that is the query itself ranks first. Both are folded here.</summary>
    public static int Score(string text, string query) => ScoreFolded(Fold(text), Fold(query));

    /// <summary><see cref="Score"/> for text and query already folded with <see cref="Fold"/>.</summary>
    public static int ScoreFolded(string text, string query)
    {
        if (query.Length == 0) return 0;
        if (text.Length == 0) return -1;
        if (text == query) return 0;
        string[] words = text.Split(' ');
        int score = text.StartsWith(query, StringComparison.Ordinal) ? 1 : 5;
        foreach (var word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int s = WordScore(text, words, word);
            if (s < 0) return -1;
            score += s;
        }
        return score;
    }

    static int WordScore(string text, string[] words, string word)
    {
        int at = text.IndexOf(word, StringComparison.Ordinal);
        if (at == 0) return 0;
        if (at > 0) return text[at - 1] == ' ' ? 1 : 4;
        int budget = Budget(word);
        if (budget > 0)
        {
            if (word.Any(IsCjk))
            {
                // a character left out ranks before one changed: the word's characters all in the text, in order
                int d = Distance(word, text, anywhere: true);
                if (d <= budget) return 10 + 6 * d + (InOrder(word, text) ? 0 : 2);
            }
            else
            {
                // a typo of a whole word ranks before the same typo of a longer word's start ("luodti": "luodit"
                // before "luodin hinta")
                int best = int.MaxValue;
                foreach (var w in words)
                {
                    // late merge: a word too short to carry a typo itself (the, of) is not a typo of a longer one ("thme" is
                    // not "the"), so "drak thme" finds the theme command before Follow the system's light or dark look
                    if (w.Length < word.Length && Budget(w) == 0) continue;
                    var (start, whole) = Distances(word, w, anywhere: false);
                    best = Math.Min(best, 2 * Math.Min(start, whole) + (whole <= start ? 0 : 1));
                }
                if (best / 2 <= budget) return 10 + 6 * (best / 2) + 2 * (best % 2);
            }
        }
        // letters in order ("svas" finds "save as"); a single letter must be found as itself
        if (word.Length < 2) return -1;
        return InOrder(word, text) ? 40 : -1;
    }

    static bool InOrder(string word, string text)
    {
        int i = 0;
        foreach (char c in text) if (i < word.Length && c == word[i]) i++;
        return i == word.Length;
    }

    /// <summary>The fewest edits (a letter changed, left out, added, or two swapped) that turn <paramref name="word"/>
    /// into the start of <paramref name="target"/> or, with <paramref name="anywhere"/>, into any stretch of it.</summary>
    public static int Distance(string word, string target, bool anywhere) => Distances(word, target, anywhere).Best;

    /// <summary><see cref="Distance"/>, and the edits that turn the word into the whole target.</summary>
    static (int Best, int Whole) Distances(string word, string target, bool anywhere)
    {
        int m = word.Length, n = target.Length;
        if (m == 0) return (0, n);
        if (n == 0) return (m, m);
        var d = new int[m + 1, n + 1];
        for (int i = 0; i <= m; i++) d[i, 0] = i;
        for (int j = 0; j <= n; j++) d[0, j] = anywhere ? 0 : j;
        for (int i = 1; i <= m; i++)
            for (int j = 1; j <= n; j++)
            {
                int cost = word[i - 1] == target[j - 1] ? 0 : 1;
                int v = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && word[i - 1] == target[j - 2] && word[i - 2] == target[j - 1]) v = Math.Min(v, d[i - 2, j - 2] + 1);
                d[i, j] = v;
            }
        // the word against any start (or stretch) of the target: the best of the last row
        int best = m;
        for (int j = 1; j <= n; j++) best = Math.Min(best, d[m, j]);
        return (best, d[m, n]);
    }
}
