using System.Text;

namespace EchoClip.Services;

/// <summary>Small file logger that deliberately never accepts clipboard content.</summary>
internal sealed class AppLogger
{
    private const long MaxBytes = 1_000_000;
    private readonly object _gate = new();
    private readonly string _path;
    private readonly string _oldPath;

    public AppLogger(string path)
    {
        _path = Path.GetFullPath(path);
        _oldPath = _path + ".old";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging is best-effort and must never prevent the app from running.
        }
    }

    public void Info(string message) => Write("INFO", message, null);

    public void Warn(string message) => Write("WARN", message, null);

    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        try
        {
            lock (_gate)
            {
                var directory = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var info = new FileInfo(_path);
                if (info.Exists && info.Length > MaxBytes)
                {
                    File.Move(_path, _oldPath, overwrite: true);
                }

                var builder = new StringBuilder();
                builder.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"))
                    .Append(" [")
                    .Append(level)
                    .Append("] ")
                    .Append(message);
                if (exception is not null)
                {
                    builder.AppendLine();
                    builder.Append(exception);
                }

                builder.AppendLine();
                File.AppendAllText(_path, builder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Never log to the clipboard or the UI; losing a log entry is preferable to crashing.
        }
    }
}
