#if DEV_AUTOMATION
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace EchoClip.Services;

/// <summary>
/// Debug-build-only command pipe used by local UI tests. Release builds do not compile
/// this class and never open a command pipe. The app only starts it with --dev-capture.
/// </summary>
internal sealed class DevAutomationServer : IDisposable
{
    private readonly string _pipeName;
    private readonly Func<string, string> _handler;
    private readonly AppLogger _log;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Thread _thread;
    private bool _disposed;

    public DevAutomationServer(string pipeName, Func<string, string> handler, AppLogger log)
    {
        _pipeName = pipeName;
        _handler = handler;
        _log = log;
        _thread = new Thread(Listen)
        {
            IsBackground = true,
            Name = "EchoClip dev automation",
        };
    }

    public static string PipeNameFor(string dataRoot)
    {
        var normalized = Path.GetFullPath(dataRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return "EchoClip.Dev." + Convert.ToHexString(hash, 0, 8);
    }

    public void Start() => _thread.Start();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cancellation.Cancel();
        _thread.Join(500);
        _cancellation.Dispose();
    }

    private void Listen()
    {
        while (!_cancellation.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.InOut,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                pipe.WaitForConnectionAsync(_cancellation.Token).GetAwaiter().GetResult();
                using var reader = new StreamReader(pipe, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), false, 4096, leaveOpen: true);
                using var writer = new StreamWriter(pipe, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), 4096, leaveOpen: true)
                {
                    AutoFlush = true,
                };
                var command = reader.ReadLine() ?? string.Empty;
                string response;
                try
                {
                    response = _handler(command);
                }
                catch (Exception ex)
                {
                    response = "ERR " + ex.GetType().Name + ": " + ex.Message;
                }

                if (writer is not null)
                {
                    writer.WriteLine(response.Replace("\r", " ").Replace("\n", " "));
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                if (_cancellation.IsCancellationRequested)
                {
                    break;
                }

                _log.Warn("Dev automation pipe connection ended: " + ex.Message);
            }
        }
    }
}
#endif
