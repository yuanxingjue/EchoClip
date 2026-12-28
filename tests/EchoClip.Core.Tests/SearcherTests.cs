using EchoClip.Core.Models;
using EchoClip.Core.Search;

namespace EchoClip.Core.Tests;

public sealed class SearcherTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void NormalizeForSearch_CollapsesWhitespaceAndLowercases()
    {
        Assert.Equal("hello world 你好", TextNormalizer.NormalizeForSearch("  HELLO\r\n\t World   你好  "));
        Assert.Equal(string.Empty, TextNormalizer.NormalizeForSearch(" \r\n\t "));
    }

    [Fact]
    public void CreateSnippet_IsSingleLineAndBounded()
    {
        var snippet = TextNormalizer.CreateSnippet("first line\r\n\r\n\tsecond     line", 24);

        Assert.DoesNotContain('\n', snippet);
        Assert.DoesNotContain('\r', snippet);
        Assert.DoesNotContain("  ", snippet);
        Assert.Equal("first line second line", snippet);
        Assert.DoesNotContain("…", snippet, StringComparison.Ordinal);
    }

    [Fact]
    public void CreateSnippet_ShortOrWhitespaceNormalizedText_DoesNotGetFalseEllipsis()
    {
        Assert.Equal("短文本", TextNormalizer.CreateSnippet("短文本  \r\n\t", 20));
        Assert.Equal("a b", TextNormalizer.CreateSnippet("  a   b  ", 3));
        Assert.Equal("abc", TextNormalizer.CreateSnippet("  abc  ", 3));
        Assert.Equal("a b", TextNormalizer.CreateSnippet("a b ", 3));
        Assert.DoesNotContain("…", TextNormalizer.CreateSnippet("hello\nworld", 260), StringComparison.Ordinal);
    }

    [Fact]
    public void CreateSnippet_MarksEllipsisOnlyWhenVisibleCharactersAreDropped()
    {
        Assert.Equal("abc…", TextNormalizer.CreateSnippet("abcdef", 3));
        Assert.Equal("a b…", TextNormalizer.CreateSnippet("a b c", 3));
        Assert.Equal("第一行 第二行…", TextNormalizer.CreateSnippet("第一行\r\n第二行\r\n第三行", 8));
        Assert.Equal(string.Empty, TextNormalizer.CreateSnippet(" \r\n\t ", 20));
    }

    [Fact]
    public void EmptyQuery_ShowsPinnedFirstThenRecentlyActive()
    {
        var items = new[]
        {
            TestItems.Create(1, "old", Now.AddDays(-3)),
            TestItems.Create(2, "pinned but old", Now.AddDays(-20), pinned: true),
            TestItems.Create(3, "newest", Now.AddMinutes(-1)),
        };

        var result = ClipboardSearcher.Search(items, "  ", Now);

        Assert.Equal(new long[] { 2, 3, 1 }, result.Select(item => item.Id));
    }

    [Fact]
    public void ChineseQueries_UseContiguousMatchingOnly()
    {
        var items = new[]
        {
            TestItems.Create(1, "这是一个剪贴板历史工具", Now),
            TestItems.Create(2, "剪切一张纸，贴到板子上", Now),
        };

        var result = ClipboardSearcher.Search(items, "剪贴板", Now);

        Assert.Equal(new long[] { 1 }, result.Select(item => item.Id));
    }

    [Fact]
    public void Search_IsCaseInsensitiveAndRanksEarlierAndWordBoundaryMatchesHigher()
    {
        var items = new[]
        {
            TestItems.Create(1, "git status", Now.AddMinutes(-1)),
            TestItems.Create(2, "use git for version control", Now.AddMinutes(-2)),
            TestItems.Create(3, "unrelated", Now),
        };

        var result = ClipboardSearcher.Search(items, "GIT", Now, SearchMode.Strict);

        Assert.Equal(new long[] { 1, 2 }, result.Select(item => item.Id));
    }

    [Fact]
    public void Search_Strict_DoesNotUseScatteredLetterSubsequenceMatching()
    {
        var items = new[]
        {
            TestItems.Create(1, "git commit -m \"message\"", Now),
            TestItems.Create(2, "grocery item", Now),
            TestItems.Create(3, "no match here", Now),
            TestItems.Create(4, "gcm configuration", Now),
        };

        var result = ClipboardSearcher.Search(items, "gcm", Now, SearchMode.Strict);

        Assert.Equal(new long[] { 4 }, result.Select(item => item.Id));
    }

    [Fact]
    public void Search_FuzzyIsDefault_AndKeepsLegacySubsequenceMatchesAfterContiguousOnes()
    {
        var items = new[]
        {
            TestItems.Create(1, "git commit -m \"message\"", Now),
            TestItems.Create(2, "grocery item", Now),
            TestItems.Create(3, "no match here", Now),
            TestItems.Create(4, "gcm configuration", Now),
        };

        var defaultResult = ClipboardSearcher.Search(items, "gcm", Now);
        var explicitFuzzy = ClipboardSearcher.Search(items, "gcm", Now, SearchMode.Fuzzy);
        var strict = ClipboardSearcher.Search(items, "gcm", Now, SearchMode.Strict);

        Assert.Equal(new long[] { 4, 1, 2 }, defaultResult.Select(item => item.Id));
        Assert.Equal(defaultResult.Select(item => item.Id), explicitFuzzy.Select(item => item.Id));
        Assert.Equal(new long[] { 4 }, strict.Select(item => item.Id));
    }

    [Fact]
    public void Search_Strict_GitHub_ReturnsOnlyItemsContainingTheContiguousKeyword()
    {
        var items = new[]
        {
            TestItems.Create(1, "https://github.com/example/repo", Now.AddDays(-3)),
            TestItems.Create(2, "GitHub CLI setup notes", Now.AddDays(-2)),
            TestItems.Create(3, "logging in through the user button", Now),
            TestItems.Create(4, "git status and hub configuration", Now.AddMinutes(-1)),
            TestItems.Create(5, "good ideas that help us build better tools", Now.AddSeconds(-30)),
        };

        var result = ClipboardSearcher.Search(items, "github", Now, SearchMode.Strict);

        Assert.Equal(new long[] { 2, 1 }, result.Select(item => item.Id));
    }

    [Fact]
    public void Search_Fuzzy_GitHub_PutsRealMatchesFirstThenLegacySubsequenceMatches()
    {
        var items = new[]
        {
            TestItems.Create(1, "https://github.com/example/repo", Now.AddDays(-3)),
            TestItems.Create(2, "GitHub CLI setup notes", Now.AddDays(-2)),
            TestItems.Create(3, "logging in through the user button", Now),
            TestItems.Create(4, "git status and hub configuration", Now.AddMinutes(-1)),
            TestItems.Create(5, "good ideas that help us build better tools", Now.AddSeconds(-30)),
        };

        var result = ClipboardSearcher.Search(items, "github", Now);

        Assert.Equal(new long[] { 2, 1 }, result.Take(2).Select(item => item.Id));
        Assert.Equal(new long[] { 3, 4, 5 }, result.Skip(2).Select(item => item.Id).OrderBy(id => id));
    }

    [Fact]
    public void MultiTermSearch_Strict_AllowsSeparateContiguousTermsInAnyOrder()
    {
        var items = new[]
        {
            TestItems.Create(1, "GitHub CLI setup notes", Now.AddMinutes(-2)),
            TestItems.Create(2, "git client with a separate hub tab", Now.AddMinutes(-1)),
            TestItems.Create(3, "going into the house without a backup", Now),
        };

        var result = ClipboardSearcher.Search(items, "git hub", Now, SearchMode.Strict);

        Assert.Equal(new long[] { 2, 1 }, result.Select(item => item.Id));
    }

    [Fact]
    public void MultiTermSearch_RequiresEveryTermInAnyOrder()
    {
        var items = new[]
        {
            TestItems.Create(1, "deploy production server", Now),
            TestItems.Create(2, "production database password", Now),
            TestItems.Create(3, "deploy staging", Now),
        };

        var result = ClipboardSearcher.Search(items, "deploy prod", Now, SearchMode.Strict);

        Assert.Equal(new long[] { 1 }, result.Select(item => item.Id));
    }

    [Fact]
    public void RecencyAndPins_BreakEqualQualityTiesButDoNotOverrideStrongerMatchQuality()
    {
        var items = new[]
        {
            TestItems.Create(1, "alpha", Now.AddDays(-60), pinned: true),
            TestItems.Create(2, "alpha", Now, useCount: 40),
            TestItems.Create(3, "pre-alpha-notes", Now),
        };

        var result = ClipboardSearcher.Search(items, "alpha", Now);

        Assert.Equal(3, result[2].Id);
        var freshUnpinned = TestItems.Create(10, "same quality", Now);
        var staleUnpinned = TestItems.Create(11, "same quality", Now.AddDays(-30));
        var tied = ClipboardSearcher.Search(new[] { staleUnpinned, freshUnpinned }, "quality", Now);
        Assert.Equal(10, tied[0].Id);

        var freshExact = TestItems.Create(1, "exact", Now);
        var oldPinnedContains = TestItems.Create(2, "contains exact inside", Now.AddDays(-200), pinned: true);
        var stronger = ClipboardSearcher.Search(new[] { oldPinnedContains, freshExact }, "exact", Now);

        Assert.Equal(1, stronger[0].Id);
    }

    [Fact]
    public void NoMatches_ReturnsEmpty()
    {
        var items = new[] { TestItems.Create(1, "hello", Now) };
        Assert.Empty(ClipboardSearcher.Search(items, "zzzz", Now));
    }
}
