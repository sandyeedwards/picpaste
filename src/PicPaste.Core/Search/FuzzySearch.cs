namespace PicPaste.Core.Search;

/// <summary>
/// Case-insensitive fuzzy matching on "folder names + file name".
/// The query is split on spaces; every word must match (in any order).
/// A word matches if its letters appear in order (subsequence). Scores favour
/// exact substrings, matches at the start of a word, and consecutive letters.
/// </summary>
public static class FuzzySearch
{
    /// <summary>Returns a score > 0 for a match (higher is better) or 0 for no match.</summary>
    public static int Score(string query, string text)
    {
        if (string.IsNullOrWhiteSpace(query)) return 1;
        if (string.IsNullOrEmpty(text)) return 0;

        var t = text.ToLowerInvariant();
        int total = 0;
        foreach (var word in query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var s = ScoreWord(word, t);
            if (s == 0) return 0;
            total += s;
        }
        return total;
    }

    private static int ScoreWord(string word, string t)
    {
        // 1) Exact substring: best. Extra points at a word start, and for the text starting with it.
        int idx = t.IndexOf(word, StringComparison.Ordinal);
        if (idx >= 0)
        {
            int s = 1000 + word.Length * 10;
            if (IsWordStart(t, idx)) s += 300;
            if (idx == 0) s += 100;
            return s - Math.Min(idx, 50);
        }

        // 2) Subsequence: every letter in order. Bonus for consecutive letters and word starts.
        int score = 0, ti = 0, prev = -2;
        foreach (var c in word)
        {
            int found = t.IndexOf(c, ti);
            if (found < 0) return 0;
            score += 10;
            if (found == prev + 1) score += 15;
            if (IsWordStart(t, found)) score += 20;
            prev = found;
            ti = found + 1;
        }
        // Penalise spread-out matches.
        return Math.Max(1, score - (prev - word.Length));
    }

    private static bool IsWordStart(string t, int i) =>
        i == 0 || !char.IsLetterOrDigit(t[i - 1]) || (char.IsDigit(t[i]) && !char.IsDigit(t[i - 1]));

    /// <summary>Filters and orders items by score (best first; ties keep their original order).</summary>
    public static List<T> Filter<T>(IEnumerable<T> items, string query, Func<T, string> text)
    {
        if (string.IsNullOrWhiteSpace(query)) return items.ToList();
        return items
            .Select((item, i) => (item, i, score: Score(query, text(item))))
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score)
            .ThenBy(x => x.i)
            .Select(x => x.item)
            .ToList();
    }
}
