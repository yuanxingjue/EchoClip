using System.Text.Encodings.Web;
using System.Text.Json;

namespace EchoClip.Core.Configuration;

/// <summary>Loads and saves the human-editable JSON configuration.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public SettingsStore(string filePath)
    {
        FilePath = Path.GetFullPath(filePath);
    }

    public string FilePath { get; }

    public AppSettings LoadOrCreate()
    {
        if (!File.Exists(FilePath))
        {
            var defaults = new AppSettings();
            Save(defaults);
            return defaults;
        }

        return Load();
    }

    public AppSettings Load()
    {
        string json;
        try
        {
            json = File.ReadAllText(FilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SettingsException($"无法读取配置文件：{ex.Message}", ex);
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            throw new SettingsException("配置文件为空。");
        }

        AppSettings? settings;
        try
        {
            settings = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions);
        }
        catch (JsonException ex)
        {
            throw new SettingsException($"配置文件不是有效的 JSON：{ex.Message}", ex);
        }

        if (settings is null)
        {
            throw new SettingsException("配置文件内容无效。");
        }

        return settings.Validate();
    }

    public void Save(AppSettings settings)
    {
        var validated = settings.Validate();
        var directory = Path.GetDirectoryName(FilePath)
            ?? throw new SettingsException("无法确定配置目录。");
        Directory.CreateDirectory(directory);

        var json = JsonSerializer.Serialize(validated, SerializerOptions) + Environment.NewLine;
        var tempPath = FilePath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(tempPath, json, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tempPath, FilePath, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (IOException)
            {
                // The temp file is harmless and can be removed on a later run.
            }
        }
    }
}
