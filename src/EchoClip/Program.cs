using System.Security.Cryptography;
using System.Text;
using EchoClip.Native;
using EchoClip.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace EchoClip;

public static class Program
{
    internal static LaunchOptions Options { get; private set; } = LaunchOptions.Parse([]);

    internal static SingleInstanceCoordinator? Instance { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        Options = LaunchOptions.Parse(args);
        var instanceKey = ComputeInstanceKey(Options.DataRoot);
        SingleInstanceCoordinator? coordinator;
        try
        {
            coordinator = SingleInstanceCoordinator.TryAcquire(instanceKey);
        }
        catch (Exception ex)
        {
            ShowFatalError("无法建立单实例运行环境：\n" + ex.Message);
            return;
        }

        if (coordinator is null)
        {
            // An existing resident instance was asked to open its palette.
            return;
        }

        Instance = coordinator;
        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(initialization =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                _ = initialization;
                new App();
            });
        }
        catch (Exception ex)
        {
            WriteStartupCrash(Options.DataRoot, ex);
            ShowFatalError("EchoClip 无法启动：\n" + ex.Message);
        }
        finally
        {
            Instance?.Dispose();
            Instance = null;
        }
    }

    private static string ComputeInstanceKey(string dataRoot)
    {
        var normalized = Path.GetFullPath(dataRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash, 0, 8);
    }

    private static void ShowFatalError(string message)
    {
        try
        {
            NativeMethods.MessageBoxW(
                IntPtr.Zero,
                message,
                "EchoClip",
                NativeMethods.MB_OK | NativeMethods.MB_ICONERROR | NativeMethods.MB_SETFOREGROUND);
        }
        catch
        {
            // If user32 is unavailable there is nothing else to report through.
        }
    }

    private static void WriteStartupCrash(string dataRoot, Exception exception)
    {
        try
        {
            var path = Path.Combine(dataRoot, "logs", "startup-crash.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"{DateTimeOffset.Now:O}{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Best effort only.
        }
    }
}
