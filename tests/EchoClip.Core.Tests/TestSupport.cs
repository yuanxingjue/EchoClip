using EchoClip.Core.Models;

namespace EchoClip.Core.Tests;

internal sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now;

    public ManualTimeProvider(DateTimeOffset start)
    {
        _now = start;
    }

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan delta) => _now = _now.Add(delta);
}

internal sealed class TestDirectory : IDisposable
{
    public TestDirectory()
    {
        Path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "EchoClipTests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Temporary test data is allowed to remain if a file is still releasing.
        }
    }
}

internal static class TestItems
{
    public static ClipboardItem Create(
        long id,
        string content,
        DateTimeOffset? lastActive = null,
        bool pinned = false,
        int copyCount = 1,
        int useCount = 0)
    {
        var timestamp = lastActive ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        return new ClipboardItem
        {
            Id = id,
            Content = content,
            CreatedAt = timestamp,
            LastCopiedAt = timestamp,
            CopyCount = copyCount,
            UseCount = useCount,
            IsPinned = pinned,
        };
    }
}
