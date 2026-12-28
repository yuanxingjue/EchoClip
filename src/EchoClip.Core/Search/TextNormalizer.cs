using System.Text;

namespace EchoClip.Core.Search;

public static class TextNormalizer
{
    /// <summary>
    /// Lowercases text and collapses every whitespace run to a single space.
    /// Used for search only; the original clipboard text is never normalized for storage.
    /// </summary>
    public static string NormalizeForSearch(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        var pendingSpace = false;
        foreach (var c in value)
        {
            if (char.IsWhiteSpace(c))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(char.ToLowerInvariant(c));
        }

        return builder.ToString();
    }

    /// <summary>Produces a compact, human-readable single-line preview.</summary>
    public static string CreateSnippet(string? value, int maxCharacters = 260)
    {
        if (string.IsNullOrEmpty(value) || maxCharacters < 1)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(Math.Min(value.Length, maxCharacters + 2));
        var pendingSpace = false;
        var truncated = false;
        foreach (var c in value)
        {
            if (char.IsWhiteSpace(c))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                // The pending space belongs to the visible text only when the next
                // non-whitespace character can also fit. Trailing/leading whitespace
                // must never make a complete snippet look truncated.
                if (builder.Length + 2 > maxCharacters)
                {
                    truncated = true;
                    break;
                }

                builder.Append(' ');
                pendingSpace = false;
            }

            if (builder.Length >= maxCharacters)
            {
                truncated = true;
                break;
            }

            builder.Append(c);
        }

        var snippet = builder.ToString();
        return truncated ? snippet + "…" : snippet;
    }
}
