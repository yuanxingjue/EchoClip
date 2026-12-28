namespace EchoClip.Core.Search;

/// <summary>Controls whether ASCII terms may fall back to scattered-letter matching.</summary>
public enum SearchMode
{
    /// <summary>Legacy behavior: contiguous matches rank first, ordered subsequences are a fallback.</summary>
    Fuzzy,

    /// <summary>Every term must occur as a contiguous keyword.</summary>
    Strict,
}
