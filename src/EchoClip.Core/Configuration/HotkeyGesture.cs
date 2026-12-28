using System.Globalization;

namespace EchoClip.Core.Configuration;

[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Windows = 0x0008,
}

/// <summary>A validated, normalized global hotkey gesture.</summary>
public sealed record HotkeyGesture(HotkeyModifiers Modifiers, uint VirtualKey, string CanonicalText)
{
    private static readonly Dictionary<string, uint> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Space"] = 0x20,
        ["Enter"] = 0x0D,
        ["Return"] = 0x0D,
        ["Tab"] = 0x09,
        ["Backspace"] = 0x08,
        ["Insert"] = 0x2D,
        ["Delete"] = 0x2E,
        ["Home"] = 0x24,
        ["End"] = 0x23,
        ["PageUp"] = 0x21,
        ["PageDown"] = 0x22,
        ["Up"] = 0x26,
        ["Down"] = 0x28,
        ["Left"] = 0x25,
        ["Right"] = 0x27,
        ["Escape"] = 0x1B,
        ["Esc"] = 0x1B,
        ["Minus"] = 0xBD,
        ["Equal"] = 0xBB,
        ["Comma"] = 0xBC,
        ["Period"] = 0xBE,
        ["Slash"] = 0xBF,
        ["Backtick"] = 0xC0,
        ["Semicolon"] = 0xBA,
        ["Apostrophe"] = 0xDE,
        ["LeftBracket"] = 0xDB,
        ["RightBracket"] = 0xDD,
        ["Backslash"] = 0xDC,
    };

    private static readonly Dictionary<uint, string> KeyNames = BuildKeyNames();

    public static HotkeyGesture Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new FormatException("快捷键不能为空。示例：Alt+E");
        }

        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Any(string.IsNullOrEmpty))
        {
            throw new FormatException("快捷键格式无效。示例：Alt+E 或 Ctrl+Shift+V");
        }

        var modifiers = HotkeyModifiers.None;
        string? keyName = null;
        foreach (var rawPart in parts)
        {
            var part = rawPart.Trim();
            HotkeyModifiers? modifier = part.ToLowerInvariant() switch
            {
                "alt" => HotkeyModifiers.Alt,
                "ctrl" or "control" => HotkeyModifiers.Control,
                "shift" => HotkeyModifiers.Shift,
                "win" or "windows" => HotkeyModifiers.Windows,
                _ => null,
            };

            if (modifier is { } value)
            {
                if (modifiers.HasFlag(value))
                {
                    throw new FormatException($"快捷键修饰键“{part}”重复。");
                }

                modifiers |= value;
                continue;
            }

            if (keyName is not null)
            {
                throw new FormatException("快捷键只能包含一个普通按键。示例：Alt+E");
            }

            keyName = part;
        }

        if (modifiers == HotkeyModifiers.None)
        {
            throw new FormatException("全局快捷键至少需要一个修饰键（Alt、Ctrl、Shift 或 Win）。");
        }

        if (keyName is null || !TryParseKey(keyName, out var virtualKey))
        {
            throw new FormatException($"不支持的快捷键按键“{keyName ?? "(缺少)"}”。");
        }

        // Modifier keys cannot serve as the main key of a global shortcut.
        if (virtualKey is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5)
        {
            throw new FormatException("快捷键需要指定一个非修饰键。");
        }

        var canonical = BuildCanonical(modifiers, virtualKey);
        return new HotkeyGesture(modifiers, virtualKey, canonical);
    }

    public static bool TryParse(string? text, out HotkeyGesture? gesture, out string? error)
    {
        try
        {
            gesture = Parse(text);
            error = null;
            return true;
        }
        catch (FormatException ex)
        {
            gesture = null;
            error = ex.Message;
            return false;
        }
    }

    private static bool TryParseKey(string text, out uint virtualKey)
    {
        virtualKey = 0;
        if (text.Length == 1)
        {
            var c = char.ToUpperInvariant(text[0]);
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                virtualKey = c;
                return true;
            }
        }

        if (text.Length is 2 or 3 && (text[0] is 'F' or 'f') &&
            int.TryParse(text.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var functionNumber) &&
            functionNumber is >= 1 and <= 24)
        {
            virtualKey = (uint)(0x70 + functionNumber - 1);
            return true;
        }

        return NamedKeys.TryGetValue(text, out virtualKey);
    }

    private static string BuildCanonical(HotkeyModifiers modifiers, uint virtualKey)
    {
        var pieces = new List<string>(5);
        if (modifiers.HasFlag(HotkeyModifiers.Control))
        {
            pieces.Add("Ctrl");
        }

        if (modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            pieces.Add("Alt");
        }

        if (modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            pieces.Add("Shift");
        }

        if (modifiers.HasFlag(HotkeyModifiers.Windows))
        {
            pieces.Add("Win");
        }

        pieces.Add(KeyNames.TryGetValue(virtualKey, out var keyName)
            ? keyName
            : ((char)virtualKey).ToString());
        return string.Join('+', pieces);
    }

    private static Dictionary<uint, string> BuildKeyNames()
    {
        var names = new Dictionary<uint, string>();
        for (var c = 'A'; c <= 'Z'; c++)
        {
            names[(uint)c] = c.ToString();
        }

        for (var c = '0'; c <= '9'; c++)
        {
            names[(uint)c] = c.ToString();
        }

        for (var n = 1; n <= 24; n++)
        {
            names[(uint)(0x70 + n - 1)] = $"F{n}";
        }

        foreach (var pair in NamedKeys)
        {
            names.TryAdd(pair.Value, CanonicalNamedName(pair.Key));
        }

        return names;
    }

    private static string CanonicalNamedName(string input) => input switch
    {
        "Return" => "Enter",
        "Esc" => "Escape",
        _ => input,
    };
}
