using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using EchoClip.Core.Configuration;

namespace EchoClip.Native;

/// <summary>
/// Owns a hidden native window that receives global hotkeys, clipboard notifications
/// and tray-icon callbacks. It never installs a keyboard hook and never reads keys.
/// </summary>
internal sealed class TrayWindow : IDisposable
{
    private const uint TrayId = 1;
    private const int HotkeyId = 0xEC01;
    private const uint CommandOpen = 1001;
    private const uint CommandPause = 1002;
    private const uint CommandClear = 1003;
    private const uint CommandOpenConfig = 1004;
    private const uint CommandExit = 1005;

    private readonly NativeMethods.WindowProc _windowProc;
    private readonly IntPtr _hwnd;
    private readonly IntPtr _hInstance;
    private readonly string _className;
    private readonly IntPtr _hIcon;
    private readonly bool _ownsIcon;
    private readonly uint _taskbarCreatedMessage;
    private HotkeyGesture? _hotkey;
    private bool _paused;
    private string _tooltip;
    private bool _listenerAdded;
    private bool _trayAdded;
    private bool _version4Enabled;
    private bool _disposed;

    public TrayWindow(string iconPath)
    {
        _windowProc = WindowProc;
        _hInstance = NativeMethods.GetModuleHandleW(null);
        _className = "EchoClip.NativeWindow." + Guid.NewGuid().ToString("N");
        _taskbarCreatedMessage = NativeMethods.RegisterWindowMessageW("TaskbarCreated");

        if (File.Exists(iconPath))
        {
            _hIcon = NativeMethods.LoadImageW(
                IntPtr.Zero,
                iconPath,
                NativeMethods.IMAGE_ICON,
                0,
                0,
                NativeMethods.LR_LOADFROMFILE | NativeMethods.LR_DEFAULTSIZE);
            _ownsIcon = _hIcon != IntPtr.Zero;
        }

        if (_hIcon == IntPtr.Zero)
        {
            _hIcon = NativeMethods.LoadIconW(IntPtr.Zero, new IntPtr(NativeMethods.IDI_APPLICATION));
        }

        var windowClass = new NativeMethods.WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
            style = 0,
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_windowProc),
            hInstance = _hInstance,
            hIcon = _hIcon,
            hIconSm = _hIcon,
            lpszMenuName = null,
            lpszClassName = _className,
        };

        if (NativeMethods.RegisterClassExW(ref windowClass) == 0)
        {
            var error = Marshal.GetLastWin32Error();
            if (_ownsIcon)
            {
                NativeMethods.DestroyIcon(_hIcon);
            }

            throw new Win32Exception(error, "无法注册托盘消息窗口类。");
        }

        _hwnd = NativeMethods.CreateWindowExW(
            0,
            _className,
            "EchoClip Message Window",
            0,
            0,
            0,
            0,
            0,
            IntPtr.Zero,
            IntPtr.Zero,
            _hInstance,
            IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            NativeMethods.UnregisterClassW(_className, _hInstance);
            if (_ownsIcon)
            {
                NativeMethods.DestroyIcon(_hIcon);
            }

            throw new Win32Exception(error, "无法创建托盘消息窗口。");
        }

        _tooltip = "EchoClip";
        _listenerAdded = NativeMethods.AddClipboardFormatListener(_hwnd);
        if (!_listenerAdded)
        {
            var error = Marshal.GetLastWin32Error();
            Dispose();
            throw new Win32Exception(error, "无法监听剪贴板变化。");
        }

        if (!TryAddInitialTrayIcon(out var trayDiagnostics))
        {
            // A locked-down or low-integrity desktop can reject Shell_NotifyIcon even
            // though Explorer is running. Keep hotkeys and clipboard capture alive and
            // retry when TaskbarCreated announces a fresh shell.
            TrayWarning = "系统托盘图标不可用：" + trayDiagnostics;
        }
    }

    public event Action? HotkeyPressed;
    public event Action? ClipboardChanged;
    public event Action? OpenRequested;
    public event Action? PauseToggleRequested;
    public event Action? ClearRequested;
    public event Action? OpenConfigRequested;
    public event Action? ExitRequested;

    public Action<Exception>? ErrorSink { get; set; }

    public HotkeyGesture? ActiveHotkey => _hotkey;

    public IntPtr Handle => _hwnd;

    public string? TrayWarning { get; private set; }

    public bool ReplaceHotkey(HotkeyGesture? gesture, out string? error)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var previous = _hotkey;
        if (previous is not null)
        {
            NativeMethods.UnregisterHotKey(_hwnd, HotkeyId);
            _hotkey = null;
        }

        if (gesture is null)
        {
            error = null;
            return true;
        }

        if (RegisterCore(gesture))
        {
            _hotkey = gesture;
            error = null;
            return true;
        }

        var code = Marshal.GetLastWin32Error();
        if (previous is not null && RegisterCore(previous))
        {
            _hotkey = previous;
        }

        error = code == 1409
            ? $"无法注册全局快捷键 {gesture.CanonicalText}：该组合键已被其他程序占用。"
            : $"无法注册全局快捷键 {gesture.CanonicalText}：{new Win32Exception(code).Message}（错误 {code}）。";
        return false;
    }

    public void UpdateState(HotkeyGesture? hotkey, bool paused)
    {
        if (_disposed)
        {
            return;
        }

        if (hotkey is not null)
        {
            _hotkey = hotkey;
        }

        _paused = paused;
        _tooltip = hotkey is null
            ? "EchoClip · 全局快捷键未注册"
            : $"EchoClip · {hotkey.CanonicalText} 唤起" + (paused ? " · 记录已暂停" : string.Empty);
        if (_trayAdded)
        {
            AddOrUpdateTrayIcon(includeTips: true);
        }
    }

    public void ShowBalloon(string title, string message, bool warning = false)
    {
        if (_disposed)
        {
            return;
        }

        if (!_trayAdded)
        {
            return;
        }

        var data = CreateIconData();
        data.uFlags = NativeMethods.NIF_INFO;
        data.szInfoTitle = Truncate(title, 63);
        data.szInfo = Truncate(message, 255);
        data.uVersion = 5000;
        data.dwInfoFlags = warning ? NativeMethods.NIIF_WARNING : NativeMethods.NIIF_INFO;
        if (!NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_MODIFY, ref data))
        {
            // Explorer may have restarted; restore the icon and deliver the message again.
            AddOrUpdateTrayIcon(includeTips: true);
            NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_MODIFY, ref data);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_trayAdded)
        {
            var data = CreateIconData();
            NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_DELETE, ref data);
            _trayAdded = false;
        }

        if (_hotkey is not null && _hwnd != IntPtr.Zero)
        {
            NativeMethods.UnregisterHotKey(_hwnd, HotkeyId);
            _hotkey = null;
        }

        if (_listenerAdded && _hwnd != IntPtr.Zero)
        {
            NativeMethods.RemoveClipboardFormatListener(_hwnd);
            _listenerAdded = false;
        }

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_hwnd);
        }

        if (_hInstance != IntPtr.Zero)
        {
            NativeMethods.UnregisterClassW(_className, _hInstance);
        }

        if (_ownsIcon && _hIcon != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_hIcon);
        }
    }

    private bool RegisterCore(HotkeyGesture gesture)
    {
        var modifiers = NativeMethods.ToWin32Modifiers(gesture.Modifiers) | NativeMethods.MOD_NOREPEAT;
        return NativeMethods.RegisterHotKey(_hwnd, HotkeyId, modifiers, gesture.VirtualKey);
    }

    private IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt64() == HotkeyId)
            {
                SafeInvoke(HotkeyPressed);
                return IntPtr.Zero;
            }

            if (msg == NativeMethods.WM_CLIPBOARDUPDATE)
            {
                SafeInvoke(ClipboardChanged);
                return IntPtr.Zero;
            }

            if (msg == NativeMethods.WM_TRAYICON)
            {
                HandleTrayMessage(lParam);
                return IntPtr.Zero;
            }

            if (_taskbarCreatedMessage != 0 && msg == _taskbarCreatedMessage)
            {
                _trayAdded = false;
                if (TryAddInitialTrayIcon(out _))
                {
                    TrayWarning = null;
                }

                return IntPtr.Zero;
            }

            if (msg is NativeMethods.WM_CLOSE or NativeMethods.WM_DESTROY or NativeMethods.WM_COMMAND)
            {
                return IntPtr.Zero;
            }
        }
        catch (Exception ex)
        {
            ErrorSink?.Invoke(ex);
            return IntPtr.Zero;
        }

        return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void HandleTrayMessage(IntPtr lParam)
    {
        var notification = (int)(lParam.ToInt64() & 0xFFFF);
        switch (notification)
        {
            // NOTIFYICON_VERSION_4 delivers NIN_SELECT/NIN_KEYSELECT for activation
            // and WM_CONTEXTMENU for the context menu.
            case NativeMethods.NIN_SELECT:
            case NativeMethods.NIN_KEYSELECT:
            case NativeMethods.NIN_BALLOONUSERCLICK:
            case NativeMethods.WM_LBUTTONUP:
                SafeInvoke(OpenRequested);
                break;
            case NativeMethods.WM_RBUTTONUP:
            case NativeMethods.WM_CONTEXTMENU:
                ShowContextMenu();
                break;
        }
    }

    private void ShowContextMenu()
    {
        var menu = NativeMethods.CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var openText = _hotkey is null
                ? "打开面板"
                : $"打开面板\t{_hotkey.CanonicalText}";
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, new UIntPtr(CommandOpen), openText);
            var pauseFlags = NativeMethods.MF_STRING | (_paused ? NativeMethods.MF_CHECKED : 0);
            NativeMethods.AppendMenuW(menu, pauseFlags, new UIntPtr(CommandPause),
                _paused ? "恢复记录" : "暂停记录");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_SEPARATOR, UIntPtr.Zero, null);
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, new UIntPtr(CommandClear), "清空全部历史…");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, new UIntPtr(CommandOpenConfig), "打开配置文件");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_SEPARATOR, UIntPtr.Zero, null);
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, new UIntPtr(CommandExit), "退出 EchoClip");

            NativeMethods.GetCursorPos(out var cursor);
            NativeMethods.SetForegroundWindow(_hwnd);
            var command = NativeMethods.TrackPopupMenuEx(
                menu,
                NativeMethods.TPM_RIGHTBUTTON | NativeMethods.TPM_RETURNCMD | NativeMethods.TPM_NONOTIFY,
                cursor.X,
                cursor.Y,
                _hwnd,
                IntPtr.Zero);
            NativeMethods.PostMessageW(_hwnd, NativeMethods.WM_NULL, IntPtr.Zero, IntPtr.Zero);

            switch ((uint)command)
            {
                case CommandOpen:
                    SafeInvoke(OpenRequested);
                    break;
                case CommandPause:
                    SafeInvoke(PauseToggleRequested);
                    break;
                case CommandClear:
                    SafeInvoke(ClearRequested);
                    break;
                case CommandOpenConfig:
                    SafeInvoke(OpenConfigRequested);
                    break;
                case CommandExit:
                    SafeInvoke(ExitRequested);
                    break;
            }
        }
        finally
        {
            NativeMethods.DestroyMenu(menu);
        }
    }

    private void AddOrUpdateTrayIcon(bool includeTips)
    {
        if (!_trayAdded)
        {
            return;
        }

        var data = CreateIconData();
        data.uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP;
        data.szTip = Truncate(_tooltip, 127);
        if (_version4Enabled)
        {
            data.uFlags |= NativeMethods.NIF_SHOWTIP;
        }

        NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_MODIFY, ref data);
    }

    private bool TryAddInitialTrayIcon(out string diagnostics)
    {
        var log = new StringBuilder();
        // A full NIF_ICON add normally succeeds immediately. Retries tolerate a busy shell,
        // and the second pass adds the icon with NIM_MODIFY if NIM_ADD rejects the icon.
        for (var pass = 0; pass < 2; pass++)
        {
            var flags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_TIP |
                        (pass == 0 ? NativeMethods.NIF_ICON : 0u);
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var data = CreateIconData();
                data.uFlags = flags;
                data.szTip = Truncate(_tooltip, 127);
                Marshal.SetLastPInvokeError(0);
                var added = NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_ADD, ref data);
                var error = Marshal.GetLastWin32Error();
                log.Append($"pass={pass};attempt={attempt};flags=0x{flags:X};hwnd=0x{_hwnd.ToInt64():X};")
                    .Append($"icon=0x{_hIcon.ToInt64():X};result={added};error={error}; ");
                if (!added)
                {
                    Thread.Sleep(70);
                    continue;
                }

                _trayAdded = true;
                var version = CreateIconData();
                version.uVersion = NativeMethods.NOTIFYICON_VERSION_4;
                _version4Enabled = NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_SETVERSION, ref version);
                var showTip = CreateIconData();
                showTip.uFlags = NativeMethods.NIF_TIP | (_version4Enabled ? NativeMethods.NIF_SHOWTIP : 0u);
                if (pass == 1)
                {
                    showTip.uFlags |= NativeMethods.NIF_ICON | NativeMethods.NIF_MESSAGE;
                }

                showTip.szTip = Truncate(_tooltip, 127);
                if (_version4Enabled || pass == 1)
                {
                    NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_MODIFY, ref showTip);
                }

                diagnostics = log.ToString();
                return true;
            }
        }

        diagnostics = log.ToString();
        return false;
    }

    private NativeMethods.NOTIFYICONDATAW CreateIconData()
    {
        return new NativeMethods.NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = TrayId,
            uCallbackMessage = NativeMethods.WM_TRAYICON,
            hIcon = _hIcon,
            szTip = string.Empty,
            szInfo = string.Empty,
            szInfoTitle = string.Empty,
            guidItem = Guid.Empty,
        };
    }

    private void SafeInvoke(Action? action)
    {
        if (action is null)
        {
            return;
        }

        try
        {
            action();
        }
        catch (Exception ex)
        {
            ErrorSink?.Invoke(ex);
        }
    }

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
