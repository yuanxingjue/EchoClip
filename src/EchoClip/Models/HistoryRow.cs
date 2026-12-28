using EchoClip.Core.Models;
using EchoClip.Core.Search;
using Microsoft.UI.Xaml;

namespace EchoClip.Models;

public sealed class HistoryRow
{
    private HistoryRow(ClipboardItem item, DateTimeOffset now)
    {
        Item = item;
        Id = item.Id;
        Snippet = TextNormalizer.CreateSnippet(item.Content, 260);
        Meta = BuildMeta(item, now);
        PinVisibility = item.IsPinned ? Visibility.Visible : Visibility.Collapsed;
    }

    public ClipboardItem Item { get; }
    public long Id { get; }
    public string Snippet { get; }
    public string Meta { get; }
    public Visibility PinVisibility { get; }

    public static HistoryRow FromItem(ClipboardItem item, DateTimeOffset now) => new(item, now);

    public override string ToString() => Snippet;

    private static string BuildMeta(ClipboardItem item, DateTimeOffset now)
    {
        var relative = FormatRelativeTime(item.LastActiveAt, now);
        var text = $"{relative}  ·  {item.CharacterCount:N0} 字符";
        if (item.UseCount > 0)
        {
            text += $"  ·  已用 {item.UseCount} 次";
        }

        return text;
    }

    private static string FormatRelativeTime(DateTimeOffset timestamp, DateTimeOffset now)
    {
        var age = now - timestamp;
        if (age < TimeSpan.Zero || age.TotalSeconds < 60)
        {
            return "刚刚";
        }

        if (age.TotalMinutes < 60)
        {
            return $"{(int)age.TotalMinutes} 分钟前";
        }

        if (age.TotalHours < 24)
        {
            return $"{(int)age.TotalHours} 小时前";
        }

        if (age.TotalDays < 7)
        {
            return $"{(int)age.TotalDays} 天前";
        }

        var local = timestamp.ToLocalTime();
        return local.Year == now.ToLocalTime().Year
            ? local.ToString("MM-dd HH:mm")
            : local.ToString("yyyy-MM-dd");
    }
}
