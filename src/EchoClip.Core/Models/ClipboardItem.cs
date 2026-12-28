namespace EchoClip.Core.Models;

/// <summary>One deduplicated plain-text clipboard entry. Instances are immutable.</summary>
public sealed record ClipboardItem
{
    public required long Id { get; init; }
    public required string Content { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required DateTimeOffset LastCopiedAt { get; init; }
    public DateTimeOffset? LastUsedAt { get; init; }
    public required int CopyCount { get; init; }
    public required int UseCount { get; init; }
    public required bool IsPinned { get; init; }

    public DateTimeOffset LastActiveAt =>
        LastUsedAt is { } used && used > LastCopiedAt ? used : LastCopiedAt;

    public int CharacterCount => Content.Length;
}

public enum CaptureStatus
{
    Added,
    Duplicate,
    TooLong,
    Ignored,
}

public sealed record CaptureResult(CaptureStatus Status, ClipboardItem? Item)
{
    public bool WasStored => Status is CaptureStatus.Added or CaptureStatus.Duplicate;
}

public sealed record HistoryOptions
{
    public int MaxHistoryItems { get; init; } = 500;
    public int RetentionDays { get; init; } = 90;
    public int MaxTextLength { get; init; } = 100_000;
    public EchoClip.Core.Search.SearchMode SearchMode { get; init; } =
        EchoClip.Core.Search.SearchMode.Fuzzy;
}
