using System.Text.Json.Serialization;

namespace EchoClip.Core.Configuration;

public sealed record AppSettings
{
    public string Hotkey { get; init; } = "Alt+E";
    public bool StartWithWindows { get; init; } = true;
    public int MaxHistoryItems { get; init; } = 500;
    public int RetentionDays { get; init; } = 90;
    public int MaxTextLength { get; init; } = 100_000;
    public string Theme { get; init; } = "dark";
    public double Opacity { get; init; } = 0.94;
    public string SearchMode { get; init; } = "fuzzy";

    [JsonIgnore]
    public HotkeyGesture HotkeyGesture => HotkeyGesture.Parse(Hotkey);

    /// <summary>Validates ranges and returns a normalized copy.</summary>
    public AppSettings Validate()
    {
        if (string.IsNullOrWhiteSpace(Hotkey))
        {
            throw new SettingsException("hotkey 不能为空，示例：\"Alt+E\"。");
        }

        HotkeyGesture parsed;
        try
        {
            parsed = HotkeyGesture.Parse(Hotkey);
        }
        catch (FormatException ex)
        {
            throw new SettingsException($"hotkey 无效：{ex.Message}");
        }

        if (MaxHistoryItems is < 1 or > 100_000)
        {
            throw new SettingsException("maxHistoryItems 必须在 1 到 100000 之间。");
        }

        if (RetentionDays is < 0 or > 3650)
        {
            throw new SettingsException("retentionDays 必须在 0 到 3650 之间；0 表示不按时间清理。");
        }

        if (MaxTextLength is < 1 or > 5_000_000)
        {
            throw new SettingsException("maxTextLength 必须在 1 到 5000000 之间。");
        }

        var normalizedTheme = Theme?.Trim().ToLowerInvariant();
        if (normalizedTheme is not ("dark" or "light"))
        {
            throw new SettingsException("theme 必须是 \"dark\" 或 \"light\"，默认使用 \"dark\"。");
        }

        if (double.IsNaN(Opacity) || double.IsInfinity(Opacity) || Opacity is < 0.30 or > 1.0)
        {
            throw new SettingsException("opacity 必须在 0.30 到 1.0 之间；1.0 为完全不透明，0.30 为最透明。");
        }

        var normalizedSearchMode = SearchMode?.Trim().ToLowerInvariant();
        if (normalizedSearchMode is not ("fuzzy" or "strict"))
        {
            throw new SettingsException("searchMode 必须是 \"fuzzy\" 或 \"strict\"，默认使用 \"fuzzy\"。");
        }

        return this with
        {
            Hotkey = parsed.CanonicalText,
            Theme = normalizedTheme,
            SearchMode = normalizedSearchMode,
        };
    }
}

public sealed class SettingsException : Exception
{
    public SettingsException(string message) : base(message)
    {
    }

    public SettingsException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
