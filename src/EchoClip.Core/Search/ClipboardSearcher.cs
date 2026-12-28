using EchoClip.Core.Models;

namespace EchoClip.Core.Search;

/// <summary>A history item plus its cached normalized search text.</summary>
public sealed record SearchDocument(ClipboardItem Item, string NormalizedText)
{
    public static SearchDocument Create(ClipboardItem item) =>
        new(item, TextNormalizer.NormalizeForSearch(item.Content));
}

/// <summary>
/// Deterministic, local-only ranking. Match quality always dominates small recency,
/// frequency and pin boosts. Every query term must occur contiguously in the
/// normalized text (case-insensitive); multiple terms may occur in any order.
/// Fuzzy mode additionally accepts ordered ASCII subsequences after all contiguous
/// matches; Strict mode accepts only contiguous terms.
/// </summary>
public static class ClipboardSearcher
{
    public static IReadOnlyList<ClipboardItem> Search(
        IEnumerable<ClipboardItem> items,
        string? query,
        DateTimeOffset now,
        SearchMode mode = SearchMode.Fuzzy)
    {
        return SearchDocuments(items.Select(SearchDocument.Create), query, now, mode);
    }

    public static IReadOnlyList<ClipboardItem> SearchDocuments(
        IEnumerable<SearchDocument> documents,
        string? query,
        DateTimeOffset now,
        SearchMode mode = SearchMode.Fuzzy)
    {
        var normalizedQuery = TextNormalizer.NormalizeForSearch(query);
        if (normalizedQuery.Length == 0)
        {
            return documents
                .Select(document => document.Item)
                .OrderByDescending(item => item.IsPinned)
                .ThenByDescending(item => item.LastActiveAt)
                .ThenByDescending(item => item.Id)
                .ToArray();
        }

        var terms = normalizedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var ranked = new List<(ClipboardItem Item, double Score)>();
        foreach (var document in documents)
        {
            var total = 0.0;
            var matched = true;
            foreach (var term in terms)
            {
                var termScore = ScoreTerm(document.NormalizedText, term, mode);
                if (termScore < 0)
                {
                    matched = false;
                    break;
                }

                total += termScore;
            }

            if (!matched)
            {
                continue;
            }

            var quality = total / terms.Length;
            var boost = ComputeBoost(document.Item, now);
            ranked.Add((document.Item, quality + boost));
        }

        return ranked
            .OrderByDescending(pair => pair.Score)
            .ThenByDescending(pair => pair.Item.LastActiveAt)
            .ThenByDescending(pair => pair.Item.Id)
            .Select(pair => pair.Item)
            .ToArray();
    }

    private static double ComputeBoost(ClipboardItem item, DateTimeOffset now)
    {
        var ageDays = Math.Max(0, (now - item.LastActiveAt).TotalDays);
        var recency = 20.0 * Math.Pow(0.5, ageDays / 7.0);
        var activity = Math.Min(15.0, Math.Log2(1 + item.UseCount * 2 + item.CopyCount) * 2.5);
        var pin = item.IsPinned ? 12.0 : 0.0;
        return recency + activity + pin;
    }

    /// <returns>A score, or -1 when the term does not match.</returns>
    private static double ScoreTerm(string text, string term, SearchMode mode)
    {
        if (text.Length == 0)
        {
            return -1;
        }

        if (string.Equals(text, term, StringComparison.Ordinal))
        {
            return 1000;
        }

        var index = text.IndexOf(term, StringComparison.Ordinal);
        if (index == 0)
        {
            return 850;
        }

        if (index > 0)
        {
            if (IsWordBoundary(text, index))
            {
                return 700 - Math.Min(60, index / 8.0);
            }

            return 560 - Math.Min(80, index / 4.0);
        }

        if (mode == SearchMode.Fuzzy && term.Length >= 2 && IsPrintableAscii(term))
        {
            return ScoreSubsequence(text, term);
        }

        return -1;
    }

    private static double ScoreSubsequence(string text, string term)
    {
        var termIndex = 0;
        var first = -1;
        var last = -1;
        var gaps = 0;
        var currentRun = 0;
        var bestRun = 0;

        for (var textIndex = 0; textIndex < text.Length && termIndex < term.Length; textIndex++)
        {
            if (text[textIndex] != term[termIndex])
            {
                continue;
            }

            if (first < 0)
            {
                first = textIndex;
                currentRun = 1;
            }
            else if (textIndex == last + 1)
            {
                currentRun++;
            }
            else
            {
                gaps++;
                currentRun = 1;
            }

            bestRun = Math.Max(bestRun, currentRun);
            last = textIndex;
            termIndex++;
        }

        if (termIndex != term.Length)
        {
            return -1;
        }

        var span = last - first + 1;
        var density = 100.0 * term.Length / span;
        var score = 300.0 + density + bestRun * 4 - Math.Min(80, gaps * 6.0) - Math.Min(50, first / 20.0);
        return Math.Clamp(score, 250, 440);
    }

    private static bool IsWordBoundary(string text, int index)
    {
        var previous = text[index - 1];
        return previous == ' ' || previous is '_' or '-' or '/' or '\\' or '.' or ':' or ';' or ',' or '='
            or '(' or '[' or '{' or '<' or '|' or '+' or '"' or '\'';
    }

    private static bool IsPrintableAscii(string value)
    {
        foreach (var c in value)
        {
            if (c is < '!' or > '~')
            {
                return false;
            }
        }

        return true;
    }

}
