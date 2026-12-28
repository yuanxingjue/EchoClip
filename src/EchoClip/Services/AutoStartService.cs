using Microsoft.Win32;

namespace EchoClip.Services;

internal static class AutoStartService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "EchoClip";

    public static bool Apply(bool enabled, string? dataDirectory, out string? error)
    {
        error = null;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
                ?? throw new InvalidOperationException("无法打开当前用户启动项。");
            if (!enabled)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                return true;
            }

            var executable = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(executable))
            {
                error = "无法确定程序路径，开机启动未设置。";
                return false;
            }

            var command = $"\"{executable}\"";
            if (!string.IsNullOrWhiteSpace(dataDirectory))
            {
                command += $" --data-dir \"{dataDirectory}\"";
            }

            key.SetValue(ValueName, command, RegistryValueKind.String);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException
                                       or System.Security.SecurityException)
        {
            error = $"无法更新开机启动项：{ex.Message}";
            return false;
        }
    }
}
