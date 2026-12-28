using EchoClip.Core.Configuration;

namespace EchoClip.Core.Tests;

public sealed class ConfigurationTests
{
    [Theory]
    [InlineData("Alt+E", HotkeyModifiers.Alt, 0x45, "Alt+E")]
    [InlineData("shift+ctrl+v", HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x56, "Ctrl+Shift+V")]
    [InlineData("Ctrl + Alt + F12", HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x7B, "Ctrl+Alt+F12")]
    [InlineData("Win+Space", HotkeyModifiers.Windows, 0x20, "Win+Space")]
    [InlineData("alt+return", HotkeyModifiers.Alt, 0x0D, "Alt+Enter")]
    public void Parse_NormalizesValidGestures(
        string input,
        HotkeyModifiers expectedModifiers,
        uint expectedKey,
        string expectedCanonical)
    {
        var gesture = HotkeyGesture.Parse(input);

        Assert.Equal(expectedModifiers, gesture.Modifiers);
        Assert.Equal(expectedKey, gesture.VirtualKey);
        Assert.Equal(expectedCanonical, gesture.CanonicalText);
    }

    [Theory]
    [InlineData("")]
    [InlineData("E")]
    [InlineData("Alt")]
    [InlineData("Alt+")]
    [InlineData("Alt+E+F")]
    [InlineData("Alt+Alt+E")]
    [InlineData("Alt+Ctrl")]
    [InlineData("Alt+F25")]
    [InlineData("Hyper+E")]
    public void Parse_RejectsInvalidGestures(string input)
    {
        Assert.Throws<FormatException>(() => HotkeyGesture.Parse(input));
    }

    [Fact]
    public void SettingsStore_CreatesDefaultFileAndRoundTrips()
    {
        using var directory = new TestDirectory();
        var path = directory.File("config.json");
        var store = new SettingsStore(path);

        var defaults = store.LoadOrCreate();

        Assert.Equal("Alt+E", defaults.Hotkey);
        Assert.True(defaults.StartWithWindows);
        Assert.Equal("dark", defaults.Theme);
        Assert.Equal(0.94, defaults.Opacity, precision: 2);
        Assert.Equal("fuzzy", defaults.SearchMode);
        Assert.True(File.Exists(path));
        Assert.Contains("\"hotkey\": \"Alt+E\"", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Contains("\"maxTextLength\": 100000", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Contains("\"theme\": \"dark\"", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Contains("\"opacity\": 0.94", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Contains("\"searchMode\": \"fuzzy\"", File.ReadAllText(path), StringComparison.Ordinal);
    }

    [Fact]
    public void SettingsStore_AcceptsCommentsTrailingCommasAndNormalizesHotkey()
    {
        using var directory = new TestDirectory();
        var path = directory.File("config.json");
        File.WriteAllText(path,
            """
            {
              // A human-edited configuration file.
              "hotkey": "shift+ctrl+v",
              "startWithWindows": false,
              "maxHistoryItems": 42,
              "retentionDays": 0,
              "maxTextLength": 2048,
            }
            """);

        var settings = new SettingsStore(path).Load();

        Assert.Equal("Ctrl+Shift+V", settings.Hotkey);
        Assert.False(settings.StartWithWindows);
        Assert.Equal(42, settings.MaxHistoryItems);
        Assert.Equal(0, settings.RetentionDays);
        Assert.Equal(2048, settings.MaxTextLength);
        // Older config files without appearance fields remain valid and default to dark.
        Assert.Equal("dark", settings.Theme);
        Assert.Equal(0.94, settings.Opacity, precision: 2);
        // Configs written before searchMode existed keep the legacy fuzzy matching.
        Assert.Equal("fuzzy", settings.SearchMode);
    }

    [Theory]
    [InlineData("fuzzy", "fuzzy")]
    [InlineData(" FUZZY ", "fuzzy")]
    [InlineData("Strict", "strict")]
    [InlineData(" strict ", "strict")]
    public void Settings_NormalizesSearchMode(string input, string expected)
    {
        var settings = new AppSettings { SearchMode = input }.Validate();

        Assert.Equal(expected, settings.SearchMode);
    }

    [Fact]
    public void SettingsStore_LoadsStrictSearchModeFromJson()
    {
        using var directory = new TestDirectory();
        var path = directory.File("config.json");
        File.WriteAllText(path, "{\"searchMode\":\" STRICT \"}");

        var settings = new SettingsStore(path).Load();

        Assert.Equal("strict", settings.SearchMode);
    }

    [Theory]
    [InlineData("light", 0.30, "light", 0.30)]
    [InlineData(" DARK ", 1.0, "dark", 1.0)]
    [InlineData("Dark", 0.55, "dark", 0.55)]
    public void Settings_NormalizesThemeAndAcceptsOpacityBoundaries(
        string inputTheme,
        double inputOpacity,
        string expectedTheme,
        double expectedOpacity)
    {
        var settings = new AppSettings { Theme = inputTheme, Opacity = inputOpacity }.Validate();

        Assert.Equal(expectedTheme, settings.Theme);
        Assert.Equal(expectedOpacity, settings.Opacity, precision: 2);
        Assert.Equal("Alt+E", settings.Hotkey);
    }

    [Theory]
    [InlineData("{\"hotkey\":\"E\"}", "hotkey")]
    [InlineData("{\"maxHistoryItems\":0}", "maxHistoryItems")]
    [InlineData("{\"retentionDays\":-1}", "retentionDays")]
    [InlineData("{\"maxTextLength\":0}", "maxTextLength")]
    [InlineData("{\"maxTextLength\":5000001}", "maxTextLength")]
    [InlineData("{\"theme\":\"system\"}", "theme")]
    [InlineData("{\"theme\":\"\"}", "theme")]
    [InlineData("{\"opacity\":0.29}", "opacity")]
    [InlineData("{\"opacity\":1.01}", "opacity")]
    [InlineData("{\"searchMode\":\"regex\"}", "searchMode")]
    [InlineData("{\"searchMode\":\"exact\"}", "searchMode")]
    [InlineData("{\"searchMode\":\"\"}", "searchMode")]
    public void SettingsStore_RejectsInvalidValuesWithUsefulMessage(string json, string expectedFragment)
    {
        using var directory = new TestDirectory();
        var path = directory.File("config.json");
        File.WriteAllText(path, json);

        var error = Assert.Throws<SettingsException>(() => new SettingsStore(path).Load());

        Assert.Contains(expectedFragment, error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SettingsStore_RejectsBrokenJsonAndEmptyFiles()
    {
        using var directory = new TestDirectory();
        var path = directory.File("config.json");
        var store = new SettingsStore(path);

        File.WriteAllText(path, "{ nope");
        Assert.Throws<SettingsException>(() => store.Load());

        File.WriteAllText(path, "   ");
        Assert.Throws<SettingsException>(() => store.Load());
    }
}
