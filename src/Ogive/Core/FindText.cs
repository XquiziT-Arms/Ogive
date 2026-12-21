using System.Globalization;
using System.Text;

namespace Ogive.Core;

/// <summary>The text side of Find, the same in all 27 languages. Text is folded before it is
/// compared (compatibility decomposition, accents and other marks dropped, lower case, ß = ss, æ = ae, ø = o, ł = l,
/// katakana = hiragana, final sigma = sigma), cut into words (letters and digits; "6.5" and "0,308" stay whole) and Chinese
/// or Japanese runs are kept whole and matched inside. A Korean syllable folds into its letters (jamo), so one wrong letter
/// in a syllable is one typo, not a whole new syllable.</summary>
public static class FindText
{
    /// <summary>Text folded for comparing.</summary>
    public static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        string d = text.Normalize(NormalizationForm.FormKD);
        var sb = new StringBuilder(d.Length);
        foreach (char raw in d)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(raw);
            if (cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark) continue;
            char c = char.ToLowerInvariant(raw);
            switch (c)
            {
                case 'ß': sb.Append("ss"); continue;
                case 'æ': sb.Append("ae"); continue;
                case 'œ': sb.Append("oe"); continue;
                case 'þ': sb.Append("th"); continue;
                case 'ø': c = 'o'; break;
                case 'ł': c = 'l'; break;
                case 'đ': c = 'd'; break;
                case 'ı': c = 'i'; break;
                case 'ς': c = 'σ'; break;
            }
            if (c is >= 'ァ' and <= 'ヶ') c = (char)(c - 0x60);   // katakana as hiragana
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Chinese characters and Japanese kana: written without spaces, so a run of them is one word that a query
    /// is matched inside.</summary>
    public static bool IsDense(char c) =>
        c is (>= '぀' and <= 'ヿ') or (>= '㐀' and <= '䶿') or (>= '一' and <= '鿿') or (>= '豈' and <= '﫿') or 'ー';

    static bool IsWordChar(char c) => char.IsLetterOrDigit(c) && !IsDense(c);

    /// <summary>The words of folded text, in order (repeats kept).</summary>
    public static List<string> Words(string folded)
    {
        var words = new List<string>();
        int i = 0, n = folded.Length;
        while (i < n)
        {
            char c = folded[i];
            if (IsDense(c))
            {
                int s = i;
                while (i < n && IsDense(folded[i])) i++;
                words.Add(folded[s..i]);
            }
            else if (IsWordChar(c))
            {
                int s = i;
                while (i < n && (IsWordChar(folded[i])
                    || (folded[i] is '.' or ',' && i > s && char.IsDigit(folded[i - 1]) && i + 1 < n && char.IsDigit(folded[i + 1])))) i++;
                words.Add(folded[s..i]);
            }
            else if (c is '.' or ',' && i + 1 < n && char.IsDigit(folded[i + 1]))
            {
                int s = i++;   // ".308"
                while (i < n && (IsWordChar(folded[i]) || (folded[i] is '.' or ',' && i + 1 < n && char.IsDigit(folded[i + 1])))) i++;
                words.Add(folded[s..i]);
            }
            else i++;
        }
        return words;
    }

    /// <summary>The typos a query word may have: none up to 2 letters (and in Chinese or Japanese up to 3), one up to 5,
    /// two from 6; a word with a digit in it (a calibre, a lot number) none up to 5 characters and one from 6.</summary>
    public static int Allowed(string word)
    {
        if (word.Length > 0 && IsDense(word[0])) return word.Length >= 4 ? 1 : 0;
        if (word.Any(char.IsDigit)) return word.Length >= 6 ? 1 : 0;   // "308" is not "338", "6.5" not "6.8"
        return word.Length <= 2 ? 0 : word.Length <= 5 ? 1 : 2;
    }

    /// <summary>How a query word matches a word of the text: 0 the same, 1 its start, 2 inside it, 3 with typos (at the
    /// start of it or the whole word, letters swapped counting as one typo), -1 not at all.</summary>
    public static int Match(string query, string word)
    {
        if (query.Length == 0) return 0;
        if (word.Length == query.Length && word == query) return 0;
        if (word.StartsWith(query, StringComparison.Ordinal)) return 1;
        bool dense = IsDense(query[0]);
        if ((query.Length >= 2 || dense) && word.Contains(query, StringComparison.Ordinal)) return 2;
        int k = Allowed(query);
        if (k == 0 || word.Length < query.Length - k) return -1;
        if (dense) return SubstringDistance(query, word, k) <= k ? 3 : -1;
        return PrefixDistance(query, word, k) <= k ? 3 : -1;
    }

    /// <summary>The fewest edits (a letter added, dropped, changed, or two side by side swapped) that make the query a
    /// start of the word; anything over the bound comes back as bound + 1.</summary>
    public static int PrefixDistance(string q, string w, int bound)
    {
        int m = q.Length, n = Math.Min(w.Length, m + bound);
        Span<int> prev2 = stackalloc int[n + 1], prev = stackalloc int[n + 1], cur = stackalloc int[n + 1];
        for (int j = 0; j <= n; j++) prev[j] = j;
        for (int i = 1; i <= m; i++)
        {
            cur[0] = i;
            int rowMin = cur[0];
            for (int j = 1; j <= n; j++)
            {
                int cost = q[i - 1] == w[j - 1] ? 0 : 1;
                int v = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + cost);
                if (i > 1 && j > 1 && q[i - 1] == w[j - 2] && q[i - 2] == w[j - 1]) v = Math.Min(v, prev2[j - 2] + 1);
                cur[j] = v;
                if (v < rowMin) rowMin = v;
            }
            if (rowMin > bound) return bound + 1;
            var t = prev2; prev2 = prev; prev = cur; cur = t;
        }
        int best = bound + 1;
        for (int j = Math.Max(0, m - bound); j <= n; j++) best = Math.Min(best, prev[j]);
        return best;
    }

    /// <summary>The fewest edits that make the query appear anywhere inside the word (for Chinese and Japanese runs).</summary>
    public static int SubstringDistance(string q, string w, int bound)
    {
        int m = q.Length, n = w.Length;
        Span<int> prev = stackalloc int[n + 1], cur = stackalloc int[n + 1];
        prev.Clear();
        for (int i = 1; i <= m; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= n; j++)
                cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + (q[i - 1] == w[j - 1] ? 0 : 1));
            var t = prev; prev = cur; cur = t;
        }
        int best = bound + 1;
        for (int j = 0; j <= n; j++) best = Math.Min(best, prev[j]);
        return best;
    }
}
