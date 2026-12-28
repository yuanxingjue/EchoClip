using System.Runtime.InteropServices;
using System.Text;
using EchoClip.Native;

namespace EchoClip.Services;

/// <summary>
/// Remembers the last usable external foreground window, restores it, verifies focus,
/// then sends Ctrl+V. Failures are returned so the caller can fall back to the clipboard.
/// </summary>
internal sealed class FocusPasteService : IDisposable
{
    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow",
        "Progman",
        "WorkerW",
        "Windows.UI.Core.CoreWindow",
        "MultitaskingViewFrame",
        "ForegroundStaging",
        "XamlExplorerHostIslandWindow",
        "TaskListThumbnailWnd",
    };

    private readonly uint _currentProcessId;
    private readonly NativeMethods.WinEventProc _foregroundCallback;
    private readonly IntPtr _hook;
    private IntPtr _lastExternalForeground;
    private bool _disposed;

    public FocusPasteService()
    {
        _currentProcessId = NativeMethods.GetCurrentProcessId();
        _foregroundCallback = OnForegroundChanged;
        var current = NativeMethods.GetForegroundWindow();
        if (IsUsableTarget(current))
        {
            _lastExternalForeground = current;
        }

        _hook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _foregroundCallback,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
    }

    public IntPtr LastExternalForeground => _lastExternalForeground;

    /// <summary>Captures the best paste target before our palette becomes foreground.</summary>
    public IntPtr CaptureTarget()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (IsUsableTarget(foreground))
        {
            _lastExternalForeground = foreground;
            return foreground;
        }

        return IsUsableTarget(_lastExternalForeground) ? _lastExternalForeground : IntPtr.Zero;
    }

    public bool IsUsableTarget(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return false;
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out var processId);
        if (processId == 0 || processId == _currentProcessId)
        {
            return false;
        }

        var className = new StringBuilder(256);
        NativeMethods.GetClassNameW(hwnd, className, className.Capacity);
        return !ShellClasses.Contains(className.ToString());
    }

    public bool TryRestoreFocus(IntPtr target)
    {
        if (target == IntPtr.Zero || !NativeMethods.IsWindow(target))
        {
            return false;
        }

        NativeMethods.SetForegroundWindow(target);
        return true;
    }

    /// <summary>Restores the target, confirms it owns foreground focus, then sends Ctrl+V.</summary>
    public async Task<bool> RestoreAndPasteAsync(IntPtr target)
    {
        if (!IsUsableTarget(target))
        {
            return false;
        }

        NativeMethods.SetForegroundWindow(target);
        var deadline = Environment.TickCount64 + 280;
        while (NativeMethods.GetForegroundWindow() != target && Environment.TickCount64 < deadline)
        {
            await Task.Delay(12);
        }

        if (NativeMethods.GetForegroundWindow() != target)
        {
            // One bounded retry handles slow activation animations without pasting blindly.
            NativeMethods.SetForegroundWindow(target);
            await Task.Delay(70);
            if (NativeMethods.GetForegroundWindow() != target)
            {
                return false;
            }
        }

        await Task.Delay(32);
        if (NativeMethods.GetForegroundWindow() != target)
        {
            return false;
        }

        return SendCtrlV();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_hook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_hook);
        }
    }

    private void OnForegroundChanged(
        IntPtr hook,
        uint eventType,
        IntPtr hWnd,
        int idObject,
        int idChild,
        uint eventThread,
        uint eventTime)
    {
        if (hWnd != IntPtr.Zero && IsUsableTarget(hWnd))
        {
            _lastExternalForeground = hWnd;
        }
    }

    private static bool SendCtrlV()
    {
        var inputs = new NativeMethods.INPUT[4];
        inputs[0] = CreateKeyInput(NativeMethods.VK_CONTROL, keyUp: false);
        inputs[1] = CreateKeyInput((ushort)'V', keyUp: false);
        inputs[2] = CreateKeyInput((ushort)'V', keyUp: true);
        inputs[3] = CreateKeyInput(NativeMethods.VK_CONTROL, keyUp: true);
        var sent = NativeMethods.SendInput(
            (uint)inputs.Length,
            inputs,
            Marshal.SizeOf<NativeMethods.INPUT>());
        return sent == inputs.Length;
    }

    private static NativeMethods.INPUT CreateKeyInput(ushort virtualKey, bool keyUp)
    {
        return new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            U = new NativeMethods.INPUTUNION
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = virtualKey,
                    wScan = 0,
                    dwFlags = keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0,
                    time = 0,
                    dwExtraInfo = IntPtr.Zero,
                },
            },
        };
    }
}
