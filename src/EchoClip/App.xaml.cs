using System.Diagnostics;
using System.Text;
using EchoClip.Core.Configuration;
using EchoClip.Core.Models;
using EchoClip.Core.Search;
using EchoClip.Core.Storage;
using EchoClip.Native;
using EchoClip.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace EchoClip;

public partial class App : Application
{
    private LaunchOptions _options = null!;
    private DispatcherQueue _dispatcher = null!;
    private AppLogger _log = null!;
    private SettingsStore _settingsStore = null!;
    private AppSettings _settings = new();
    private EncryptedHistoryStore _store = null!;
    private PaletteWindow _palette = null!;
    private TrayWindow _tray = null!;
    private ClipboardService _clipboard = null!;
    private FocusPasteService _focus = null!;
    private FileSystemWatcher? _settingsWatcher;
    private Timer? _settingsReloadTimer;
    private readonly SemaphoreSlim _captureGate = new(1, 1);
    private IntPtr _targetWindow;
    private bool _paused;
    private bool _exiting;
    private bool _autostartDisabled;
    private bool _initialized;
    private long _lastTooLongNoticeTicks;
#if DEV_AUTOMATION
    private DevAutomationServer? _devAutomation;
#endif

    public App()
    {
        // Dark is the product default. A valid config file can opt into light mode
        // before XAML resources and the acrylic backdrop are initialized.
        var startupTheme = ApplicationTheme.Dark;
        try
        {
            var configPath = Path.Combine(Program.Options.DataRoot, "config.json");
            if (File.Exists(configPath))
            {
                var startupSettings = new SettingsStore(configPath).Load();
                startupTheme = startupSettings.Theme == "light"
                    ? ApplicationTheme.Light
                    : ApplicationTheme.Dark;
            }
        }
        catch (Exception)
        {
            // Invalid or unreadable configuration falls back to dark; OnLaunched reports it.
        }

        try
        {
            RequestedTheme = startupTheme;
        }
        catch (Exception)
        {
            // Dark resources remain the safe fallback.
        }

        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        try
        {
            InitializeApplication();
        }
        catch (Exception ex)
        {
            try
            {
                _log?.Error("启动失败", ex);
            }
            catch
            {
                // Ignore logging failures during startup failure.
            }

            try
            {
                NativeMethods.MessageBoxW(
                    IntPtr.Zero,
                    "EchoClip 启动失败：\n" + ex.Message + "\n\n详细信息已写入日志。",
                    "EchoClip",
                    NativeMethods.MB_OK | NativeMethods.MB_ICONERROR | NativeMethods.MB_SETFOREGROUND);
            }
            catch
            {
                // Best effort only.
            }

            Shutdown(force: true);
        }
    }

    private void InitializeApplication()
    {
        _options = Program.Options;
        _autostartDisabled = _options.DisableAutostart;
        var root = _options.DataRoot;
        Directory.CreateDirectory(root);
        _log = new AppLogger(Path.Combine(root, "logs", "app.log"));

        var instance = Program.Instance;
        if (instance is not null)
        {
            instance.OpenRequested += OnExternalOpenRequested;
        }

        _settingsStore = new SettingsStore(Path.Combine(root, "config.json"));
        string? configWarning = null;
        AppSettings loadedSettings;
        try
        {
            loadedSettings = _settingsStore.LoadOrCreate();
        }
        catch (SettingsException ex)
        {
            loadedSettings = new AppSettings();
            configWarning = "配置文件无效，已使用默认配置：" + ex.Message;
            _log.Warn(configWarning);
        }

        _store = new EncryptedHistoryStore(
            Path.Combine(root, "data", "history.db"),
            Path.Combine(root, "data", "db.key"),
            ToHistoryOptions(loadedSettings));

        _focus = new FocusPasteService();
        _palette = new PaletteWindow(
            _store,
            _options.DevCapture,
            loadedSettings.Theme,
            loadedSettings.Opacity);
        _palette.PasteRequested += OnPasteRequested;
        _palette.DismissRequested += OnDismissRequested;

        _tray = new TrayWindow(Path.Combine(AppContext.BaseDirectory, "Assets", "App.ico"))
        {
            ErrorSink = ex => _log.Error("原生消息回调失败", ex),
        };
        _tray.HotkeyPressed += OnHotkeyPressed;
        _tray.ClipboardChanged += OnClipboardChanged;
        _tray.OpenRequested += OnTrayOpenRequested;
        _tray.PauseToggleRequested += OnPauseToggleRequested;
        _tray.ClearRequested += OnClearRequested;
        _tray.OpenConfigRequested += OnOpenConfigRequested;
        _tray.ExitRequested += OnExitRequested;
        _clipboard = new ClipboardService(_tray.Handle);
        if (_tray.TrayWarning is not null)
        {
            _log.Warn(_tray.TrayWarning);
        }

        _settings = loadedSettings.Validate();
        var warnings = ApplySettings(_settings);
        if (configWarning is not null)
        {
            warnings.Insert(0, configWarning);
        }

        StartSettingsWatcher(root);
        _initialized = true;
#if DEV_AUTOMATION
        if (_options.DevCapture)
        {
            _devAutomation = new DevAutomationServer(
                DevAutomationServer.PipeNameFor(root),
                HandleDevAutomation,
                _log);
            _devAutomation.Start();
        }
#endif
        _log.Info(
            $"Started. DataRoot={root}; Hotkey={_tray.ActiveHotkey?.CanonicalText ?? "unregistered"}; " +
            $"Paused=False; Entries={_store.Count}");
        if (warnings.Count > 0)
        {
            var message = string.Join(" ", warnings);
            _log.Warn("启动提示：" + message);
            _tray.ShowBalloon("EchoClip 启动提示", message, warning: true);
        }
    }

    private List<string> ApplySettings(AppSettings candidate)
    {
        var warnings = new List<string>();
        var desiredGesture = candidate.HotkeyGesture;
        if (_tray.ActiveHotkey != desiredGesture)
        {
            if (!_tray.ReplaceHotkey(desiredGesture, out var hotkeyError))
            {
                warnings.Add(hotkeyError ?? "无法注册全局快捷键。");
            }
        }

        if (!_autostartDisabled &&
            !AutoStartService.Apply(candidate.StartWithWindows, _options.ExplicitDataDirectory, out var autoStartError))
        {
            warnings.Add(autoStartError ?? "无法更新开机启动设置。");
        }

        _store.UpdateOptions(ToHistoryOptions(candidate));
        _palette.ApplyAppearance(candidate.Theme, candidate.Opacity);
        var effective = candidate;
        if (_tray.ActiveHotkey is { } active && active.CanonicalText != candidate.Hotkey)
        {
            effective = effective with { Hotkey = active.CanonicalText };
        }

        _settings = effective;
        _tray.UpdateState(_tray.ActiveHotkey, _paused);
        return warnings;
    }

    private void StartSettingsWatcher(string root)
    {
        _settingsWatcher = new FileSystemWatcher(root)
        {
            Filter = "config.json",
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
            IncludeSubdirectories = false,
            EnableRaisingEvents = true,
        };
        _settingsWatcher.Changed += OnSettingsFileEvent;
        _settingsWatcher.Created += OnSettingsFileEvent;
        _settingsWatcher.Renamed += OnSettingsFileRenamed;
        _settingsReloadTimer = new Timer(
            _ =>
            {
                try
                {
                    _dispatcher.TryEnqueue(ReloadSettings);
                }
                catch (Exception)
                {
                    // Shutdown raced with a configuration event.
                }
            },
            null,
            Timeout.Infinite,
            Timeout.Infinite);
    }

    private void OnSettingsFileEvent(object sender, FileSystemEventArgs e) => ScheduleSettingsReload();

    private void OnSettingsFileRenamed(object sender, RenamedEventArgs e) => ScheduleSettingsReload();

    private void ScheduleSettingsReload()
    {
        if (_exiting)
        {
            return;
        }

        try
        {
            _settingsReloadTimer?.Change(350, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
            // Shutdown is in progress.
        }
    }

    private void ReloadSettings()
    {
        if (_exiting || !_initialized) return;

        AppSettings candidate;
        try
        {
            candidate = _settingsStore.Load();
        }
        catch (SettingsException ex)
        {
            _log.Warn("热加载配置失败，保留上一次有效配置：" + ex.Message);
            _tray.ShowBalloon("配置文件无效", ex.Message + " 已继续使用上一次有效配置。", warning: true);
            return;
        }

        try
        {
            var warnings = ApplySettings(candidate);
            _palette.OnHistoryChanged();
            _log.Info($"Configuration reloaded. Hotkey={_tray.ActiveHotkey?.CanonicalText ?? "unregistered"}; Entries={_store.Count}");
            if (warnings.Count > 0)
            {
                var message = string.Join(" ", warnings);
                _log.Warn("配置已重新加载，但存在提示：" + message);
                _tray.ShowBalloon("EchoClip 配置提示", message, warning: true);
            }
        }
        catch (Exception ex)
        {
            _log.Error("应用新配置失败，保留当前状态", ex);
            _tray.ShowBalloon("EchoClip 配置提示", "无法应用新配置，详细信息已写入日志。", warning: true);
        }
    }

    private void OnExternalOpenRequested()
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_exiting) return;
            if (_palette.IsOpen)
            {
                _palette.ShowPalette(_targetWindow, _paused);
                return;
            }

            _targetWindow = _focus.CaptureTarget();
            _palette.ShowPalette(_targetWindow, _paused);
        });
    }

    private void OnHotkeyPressed()
    {
        if (_exiting) return;
        if (_palette.IsOpen)
        {
            _palette.HidePalette();
            _focus.TryRestoreFocus(_targetWindow);
            return;
        }

        _targetWindow = _focus.CaptureTarget();
        _palette.ShowPalette(_targetWindow, _paused);
    }

    private void OnTrayOpenRequested()
    {
        if (_exiting) return;
        if (!_palette.IsOpen)
        {
            _targetWindow = _focus.CaptureTarget();
        }

        _palette.ShowPalette(_targetWindow, _paused);
    }

    private void OnDismissRequested(bool restoreFocus)
    {
        if (_exiting || !_palette.IsOpen) return;
        _palette.HidePalette();
        if (restoreFocus)
        {
            _focus.TryRestoreFocus(_targetWindow);
        }
    }

    private void OnPasteRequested(ClipboardItem item, bool copyOnly)
    {
        if (_exiting) return;
        _palette.HidePalette();
        var target = _targetWindow;

        if (!_clipboard.WriteText(item.Content, out var writeError))
        {
            _focus.TryRestoreFocus(target);
            _log.Warn("写入系统剪贴板失败：" + writeError);
            _tray.ShowBalloon("EchoClip", writeError ?? "无法写入系统剪贴板。", warning: true);
            return;
        }

        try
        {
            _store.MarkUsed(item.Id);
        }
        catch (Exception ex)
        {
            _log.Error("更新历史使用统计失败", ex);
        }

        _palette.OnHistoryChanged();
        if (copyOnly)
        {
            _focus.TryRestoreFocus(target);
            return;
        }

        _ = CompletePasteAsync(target);
    }

    private async Task CompletePasteAsync(IntPtr target)
    {
        try
        {
            if (await _focus.RestoreAndPasteAsync(target))
            {
                return;
            }

            _log.Warn("自动粘贴未完成：目标窗口失焦、已关闭，或拒绝模拟输入。内容保留在剪贴板。");
            _tray.ShowBalloon(
                "EchoClip",
                "内容已复制。当前窗口无法自动粘贴，请按 Ctrl+V 手动粘贴。",
                warning: true);
        }
        catch (Exception ex)
        {
            _log.Error("自动粘贴过程失败", ex);
            _tray.ShowBalloon(
                "EchoClip",
                "内容已复制，但自动粘贴失败，请按 Ctrl+V 手动粘贴。",
                warning: true);
        }
    }

    private void OnClipboardChanged()
    {
        if (_exiting || !_initialized) return;
        var sequence = NativeMethods.GetClipboardSequenceNumber();
        if (_clipboard.ConsumeOwnWrite(sequence))
        {
            return;
        }

        if (_paused)
        {
            return;
        }

        _ = CaptureClipboardAsync();
    }

    private async Task CaptureClipboardAsync()
    {
        try
        {
            var maxCharacters = _settings.MaxTextLength;
            var read = await Task.Run(() => _clipboard.ReadText(maxCharacters));
            if (read.Status == ClipboardReadStatus.TooLarge)
            {
                NotifyTooLong();
                return;
            }

            if (read.Status != ClipboardReadStatus.Text || string.IsNullOrWhiteSpace(read.Text))
            {
                return;
            }

            CaptureResult result;
            await _captureGate.WaitAsync();
            try
            {
                if (_exiting) return;
                result = _store.Capture(read.Text);
            }
            finally
            {
                _captureGate.Release();
            }

            if (result.Status == CaptureStatus.TooLong)
            {
                NotifyTooLong();
            }
            else if (result.WasStored)
            {
                _palette.OnHistoryChanged();
            }
        }
        catch (ObjectDisposedException) when (_exiting)
        {
            // Shutdown raced with a clipboard notification.
        }
        catch (Exception ex)
        {
            _log?.Error("采集剪贴板文本失败", ex);
        }
    }

    private void NotifyTooLong()
    {
        var now = Environment.TickCount64;
        if (now - _lastTooLongNoticeTicks < 15_000)
        {
            return;
        }

        _lastTooLongNoticeTicks = now;
        _tray.ShowBalloon(
            "未记录过长的文本",
            $"这次复制的文本超过当前上限 {_settings.MaxTextLength:N0} 字符。可在配置文件中调整 maxTextLength。",
            warning: true);
    }

    private void OnPauseToggleRequested()
    {
        if (_exiting) return;
        _paused = !_paused;
        _tray.UpdateState(_tray.ActiveHotkey, _paused);
        _palette.SetPaused(_paused);
        _log.Info($"Clipboard capture paused={_paused}");
    }

    private void OnClearRequested()
    {
        if (_exiting) return;
        var answer = NativeMethods.MessageBoxW(
            IntPtr.Zero,
            "确定要清空全部剪贴板历史吗？\n\n置顶内容也会被删除，此操作无法撤销。",
            "EchoClip · 清空历史",
            NativeMethods.MB_YESNO | NativeMethods.MB_ICONWARNING | NativeMethods.MB_SETFOREGROUND | NativeMethods.MB_TOPMOST);
        if (answer != NativeMethods.IDYES)
        {
            return;
        }

        try
        {
            _store.ClearAll();
            _palette.OnHistoryChanged();
            _log.Info("Clipboard history cleared.");
            _tray.ShowBalloon("EchoClip", "剪贴板历史已清空。");
        }
        catch (Exception ex)
        {
            _log.Error("清空历史失败", ex);
            _tray.ShowBalloon("EchoClip", "无法清空历史，详细信息已写入日志。", warning: true);
        }
    }

    private void OnOpenConfigRequested()
    {
        if (_exiting) return;
        try
        {
            Process.Start(new ProcessStartInfo(_settingsStore.FilePath)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            _log.Warn("无法用默认程序打开配置文件，尝试记事本：" + ex.Message);
            try
            {
                Process.Start(new ProcessStartInfo("notepad.exe", $"\"{_settingsStore.FilePath}\"")
                {
                    UseShellExecute = false,
                });
            }
            catch (Exception fallbackException)
            {
                _log.Error("打开配置文件失败", fallbackException);
                _tray.ShowBalloon("EchoClip", "无法打开配置文件：" + _settingsStore.FilePath, warning: true);
            }
        }
    }

    private void OnExitRequested() => Shutdown(force: false);

    private void Shutdown(bool force)
    {
        if (_exiting) return;
        _exiting = true;
        try
        {
            if (!force || _initialized)
            {
                _log?.Info("Shutdown requested.");
            }
        }
        catch
        {
            // Ignore logger failures during shutdown.
        }

        try
        {
#if DEV_AUTOMATION
            _devAutomation?.Dispose();
            _devAutomation = null;
#endif
            _settingsWatcher?.Dispose();
            _settingsWatcher = null;
            _settingsReloadTimer?.Dispose();
            _settingsReloadTimer = null;
        }
        catch (Exception)
        {
            // Best effort.
        }

        try
        {
            if (Program.Instance is { } instance)
            {
                instance.OpenRequested -= OnExternalOpenRequested;
            }

            if (_palette is not null)
            {
                _palette.PasteRequested -= OnPasteRequested;
                _palette.DismissRequested -= OnDismissRequested;
                _palette.ForceClose();
            }

            if (_tray is not null)
            {
                _tray.HotkeyPressed -= OnHotkeyPressed;
                _tray.ClipboardChanged -= OnClipboardChanged;
                _tray.OpenRequested -= OnTrayOpenRequested;
                _tray.PauseToggleRequested -= OnPauseToggleRequested;
                _tray.ClearRequested -= OnClearRequested;
                _tray.OpenConfigRequested -= OnOpenConfigRequested;
                _tray.ExitRequested -= OnExitRequested;
                _tray.Dispose();
            }

            _focus?.Dispose();
            _store?.Dispose();
        }
        catch (Exception ex)
        {
            try
            {
                _log?.Error("关闭过程中出现错误", ex);
            }
            catch
            {
                // Nothing further to do.
            }
        }

        Program.Instance?.Dispose();
        Exit();
    }

    private static HistoryOptions ToHistoryOptions(AppSettings settings) => new()
    {
        MaxHistoryItems = settings.MaxHistoryItems,
        RetentionDays = settings.RetentionDays,
        MaxTextLength = settings.MaxTextLength,
        SearchMode = settings.SearchMode == "strict" ? SearchMode.Strict : SearchMode.Fuzzy,
    };

#if DEV_AUTOMATION
    private string HandleDevAutomation(string command)
    {
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_dispatcher.TryEnqueue(() =>
            {
                try
                {
                    completion.TrySetResult(ExecuteDevAutomationOnUi(command));
                }
                catch (Exception ex)
                {
                    completion.TrySetResult("ERR " + ex.GetType().Name + ": " + ex.Message);
                }
            }))
        {
            return "ERR dispatcher unavailable";
        }

        return completion.Task.Wait(6000) ? completion.Task.Result : "ERR timeout";
    }

    private string ExecuteDevAutomationOnUi(string command)
    {
        var trimmed = command.Trim();
        switch (trimmed)
        {
            case "show":
                if (!_palette.IsOpen)
                {
                    _targetWindow = _focus.CaptureTarget();
                }

                _palette.ShowPalette(_targetWindow, _paused);
                return "OK";
            case "hide":
                _palette.HidePalette();
                return "OK";
            case "pause":
                OnPauseToggleRequested();
                return "OK";
            case "target":
                return "0x" + _targetWindow.ToInt64().ToString("X");
            case "shutdown":
                _ = Task.Run(async () =>
                {
                    await Task.Delay(120);
                    _dispatcher.TryEnqueue(() => Shutdown(force: false));
                });
                return "OK";
            default:
                return _palette.HandleDevAutomation(trimmed);
        }
    }
#endif
}
