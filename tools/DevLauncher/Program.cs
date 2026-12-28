using System.Diagnostics;
using System.Text.Json;

// Development-only helper: cua.getApp cannot pass command-line arguments, while
// EchoClip supports --data-dir for isolated UI verification.
var configPath = Path.Combine(AppContext.BaseDirectory, "launch.json");
if (!File.Exists(configPath))
{
    return;
}

var config = JsonSerializer.Deserialize<LaunchSettings>(File.ReadAllText(configPath));
if (config is null || !File.Exists(config.Executable))
{
    return;
}

var startInfo = new ProcessStartInfo(config.Executable)
{
    UseShellExecute = false,
    WorkingDirectory = config.WorkingDirectory ?? Path.GetDirectoryName(config.Executable) ?? AppContext.BaseDirectory,
};
if (!string.IsNullOrEmpty(config.DataDirectory))
{
    startInfo.ArgumentList.Add("--data-dir");
    startInfo.ArgumentList.Add(config.DataDirectory);
}
if (config.NoAutostart)
{
    startInfo.ArgumentList.Add("--no-autostart");
}
foreach (var argument in config.ExtraArguments ?? [])
{
    startInfo.ArgumentList.Add(argument);
}

Process.Start(startInfo);

internal sealed class LaunchSettings
{
    public string Executable { get; set; } = string.Empty;
    public string? WorkingDirectory { get; set; }
    public string? DataDirectory { get; set; }
    public bool NoAutostart { get; set; } = true;
    public string[]? ExtraArguments { get; set; }
}
