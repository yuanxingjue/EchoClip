using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using EchoClip.Core.Models;
using EchoClip.Core.Search;
using EchoClip.Core.Storage;
using EchoClip.Models;
using EchoClip.Native;
using EchoClip.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using WinRT.Interop;

namespace EchoClip;

public sealed partial class PaletteWindow : Window
{
    private const double PaletteWidthDip = 740;
    private const double PaletteHeightDip = 580;

    private readonly EncryptedHistoryStore _store;
    private readonly IntPtr _hwnd;
    private readonly bool _devCapture;
    private bool _useDarkTheme = true;
    private double _opacity = 0.94;
    private bool _backdropAvailable;
    private ClearAcrylicBackdrop? _acrylicBackdrop;
    private List<ClipboardItem> _items = new();
    private List<HistoryRow> _rows = new();
    private List<ActionRow> _actionRows = new();
    private ClipboardItem? _selectedItem;
    private ClipboardItem? _actionTarget;
    private int _selectedIndex = -1;
    private int _actionIndex = -1;
    private string _query = string.Empty;
    private bool _isOpen;
    private bool _allowClose;
    private bool _suppressTextChanged;
    private bool _suppressSelection;
    private bool _paused;
    private bool _previewVisible;
    private bool _inActions;
    private bool _closing;
    private bool _isRevealed;
    private int _showGeneration;

    public PaletteWindow(
        EncryptedHistoryStore store,
        bool devCapture = false,
        string theme = "dark",
        double opacity = 0.94)
    {
        _store = store;
        _devCapture = devCapture;
        _useDarkTheme = !string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase);
        _opacity = Math.Clamp(opacity, 0.30, 1.0);
        InitializeComponent();
        Title = "EchoClip";
        // Result rows must appear in the same frame as the reveal; default
        // ListView insertion transitions would fade newly captured text in
        // after the palette is already visible.
        ResultsList.ItemContainerTransitions = new Microsoft.UI.Xaml.Media.Animation.TransitionCollection();
        ActionsList.ItemContainerTransitions = new Microsoft.UI.Xaml.Media.Animation.TransitionCollection();
        // Do not set ExtendsContentIntoTitleBar here: on this borderless popup it
        // adds a one-pixel opaque strip along the top of an otherwise alpha surface.
        _hwnd = WindowNative.GetWindowHandle(this);
        ConfigureWindow();
        ApplyAppearance(_useDarkTheme ? "dark" : "light", _opacity);
        // Keep the composed window alive just outside the virtual desktop. The
        // first visible frame is then already rendered; opening only moves it
        // on-screen in one topmost call instead of showing a blank window first.
        ParkOffscreen();
        Activated += PaletteWindow_Activated;
        AppWindow.Closing += PaletteWindow_Closing;
        RootGrid.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(RootGrid_KeyDown), handledEventsToo: true);
    }

    /// <summary>Raised when an item should be placed on the clipboard; bool means copy only.</summary>
    public event Action<ClipboardItem, bool>? PasteRequested;

    /// <summary>Raised on Esc, Alt+F4 or deactivation. Bool asks to restore the previous target.</summary>
    public event Action<bool>? DismissRequested;

    public bool IsOpen => _isOpen;

    public IntPtr Handle => _hwnd;

    /// <summary>
    /// Applies the JSON appearance settings to the live window. Opacity affects the
    /// panel background layers only; text, icons, and the selection accent stay opaque.
    /// </summary>
    public void ApplyAppearance(string theme, double opacity)
    {
        _useDarkTheme = !string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase);
        _opacity = Math.Clamp(opacity, 0.30, 1.0);
        RootGrid.RequestedTheme = _useDarkTheme ? ElementTheme.Dark : ElementTheme.Light;
        _acrylicBackdrop?.SetTheme(_useDarkTheme ? ElementTheme.Dark : ElementTheme.Light);

        if (_hwnd != IntPtr.Zero)
        {
            var darkMode = _useDarkTheme ? 1 : 0;
            NativeMethods.DwmSetWindowAttribute(
                _hwnd,
                NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE,
                ref darkMode,
                sizeof(int));

            // No opaque DWM frame. A fixed dark/light border cannot match the
            // translucent XAML surface over changing wallpaper/window colors.
            var noBorder = NativeMethods.DWMWA_COLOR_NONE;
            NativeMethods.DwmSetWindowAttribute(
                _hwnd,
                NativeMethods.DWMWA_BORDER_COLOR,
                ref noBorder,
                sizeof(int));
        }

        ApplySurfaceBrushes();
    }

    public void SetPaused(bool paused)
    {
        _paused = paused;
        UpdatePausedState();
    }

    public async void ShowPalette(IntPtr targetWindow, bool paused)
    {
        if (_allowClose || _closing)
        {
            return;
        }

        var alreadyRevealed = _isOpen && _isRevealed;
        _paused = paused;
        _inActions = false;
        _actionTarget = null;
        _previewVisible = false;
        _query = string.Empty;
        _suppressTextChanged = true;
        SearchBox.Text = string.Empty;
        _suppressTextChanged = false;

        ActionsPanel.Visibility = Visibility.Collapsed;
        PreviewPanel.Visibility = Visibility.Collapsed;
        SearchHints.Visibility = Visibility.Visible;
        ActionHints.Visibility = Visibility.Collapsed;
        ResultsList.Visibility = Visibility.Visible;
        EmptyState.Visibility = Visibility.Collapsed;
        UpdatePausedState();

        _isOpen = true;
        var generation = ++_showGeneration;
        if (!alreadyRevealed)
        {
            ParkOffscreen();
        }

        RefreshResults(preferredId: null, selectFirst: true);
        if (alreadyRevealed)
        {
            NativeMethods.SetForegroundWindow(_hwnd);
            FocusSearchBox();
            return;
        }

        // The window is already visible off-screen and has a live compositor.
        // Allow the freshly populated list and search state to commit while it
        // is still outside the desktop, then reveal the fully painted frame.
        await Task.Delay(20);
        if (_allowClose || _closing || !_isOpen || generation != _showGeneration)
        {
            return;
        }

        PositionWindow(targetWindow);
        _isRevealed = true;
        NativeMethods.SetForegroundWindow(_hwnd);
        FocusSearchBox();
    }

    private void FocusSearchBox()
    {
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.High, () =>
        {
            if (_isOpen && _isRevealed)
            {
                SearchBox.Focus(FocusState.Programmatic);
            }
        });
    }

    public void HidePalette()
    {
        if (!_isOpen && !_isRevealed)
        {
            return;
        }

        _isOpen = false;
        _isRevealed = false;
        _showGeneration++;
        ParkOffscreen();
    }

    public void ForceClose()
    {
        _closing = true;
        _isOpen = false;
        _isRevealed = false;
        _allowClose = true;
        try
        {
            Close();
        }
        catch (COMException)
        {
            // The window may already have been destroyed during shutdown.
        }
    }

    public void OnHistoryChanged()
    {
        if (!_isOpen || _inActions)
        {
            return;
        }

        // A newly captured item should become the visible top choice in the recent list.
        // Active searches keep their selected row while still re-ranking the results.
        var preferredId = string.IsNullOrWhiteSpace(_query) ? null : _selectedItem?.Id;
        RefreshResults(preferredId, selectFirst: preferredId is null);
    }

    private void ConfigureWindow()
    {
        try
        {
            AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "App.ico"));
        }
        catch (Exception)
        {
            // Window still works with the default icon if the asset is unavailable.
        }

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
        }

        // A borderless overlapped window still reserves a three-pixel non-client
        // inset, which shows as a light rim around dark content. A popup window has
        // no non-client inset, so the rounded surface reaches every window edge.
        var windowStyle = NativeMethods.GetWindowLongPtrW(_hwnd, NativeMethods.GWL_STYLE).ToInt64();
        windowStyle = (windowStyle | NativeMethods.WS_POPUP) & ~NativeMethods.WS_CAPTION;
        NativeMethods.SetWindowLongPtrW(_hwnd, NativeMethods.GWL_STYLE, new IntPtr(windowStyle));

        AppWindow.IsShownInSwitchers = _devCapture;
        var extendedStyle = NativeMethods.GetWindowLongPtrW(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        if (!_devCapture)
        {
            extendedStyle |= NativeMethods.WS_EX_TOOLWINDOW;
            extendedStyle &= ~NativeMethods.WS_EX_APPWINDOW;
        }

        NativeMethods.SetWindowLongPtrW(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(extendedStyle));
        NativeMethods.SetWindowPos(
            _hwnd,
            IntPtr.Zero,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER |
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);

        // DWM rounding paints an opaque outline. Let the XAML rounded layers carry
        // the corners themselves so their alpha edge is continuous with the body.
        var cornerPreference = NativeMethods.DWMWCP_DONOTROUND;
        NativeMethods.DwmSetWindowAttribute(
            _hwnd,
            NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE,
            ref cornerPreference,
            sizeof(int));

        try
        {
            if (ClearAcrylicBackdrop.IsSupported)
            {
                _acrylicBackdrop = new ClearAcrylicBackdrop();
                SystemBackdrop = _acrylicBackdrop;
                _backdropAvailable = true;
            }
            else
            {
                _backdropAvailable = false;
            }
        }
        catch (Exception)
        {
            // Without an acrylic substrate, use opaque surfaces rather than showing
            // unreadable text over whatever happens to be behind a transparent window.
            _backdropAvailable = false;
        }
    }

    private void ApplySurfaceBrushes()
    {
        var effectiveOpacity = _backdropAvailable ? _opacity : 1.0;
        var surfaceAlpha = (byte)Math.Round(255 * effectiveOpacity);

        var bodyBase = _useDarkTheme
            ? Windows.UI.Color.FromArgb(255, 26, 28, 34)
            : Windows.UI.Color.FromArgb(255, 250, 251, 253);
        var previewBase = _useDarkTheme
            ? Windows.UI.Color.FromArgb(255, 96, 165, 250)
            : Windows.UI.Color.FromArgb(255, 37, 99, 235);

        BodyBackground.Background = new SolidColorBrush(WithAlpha(bodyBase, surfaceAlpha));
        // Keep the footer on the exact same surface tone as the body so the DWM
        // edge color at the bottom cannot disagree with a darker footer strip.
        FooterBorder.Background = new SolidColorBrush(WithAlpha(bodyBase, surfaceAlpha));

        var previewFactor = _useDarkTheme ? 0.12 : 0.045;
        var previewAlpha = (byte)Math.Round(255 * effectiveOpacity * previewFactor);
        PreviewPanel.Background = new SolidColorBrush(WithAlpha(previewBase, previewAlpha));
    }

    private void ParkOffscreen()
    {
        var dpi = NativeMethods.GetDpiForWindow(_hwnd);
        var scale = dpi == 0 ? 1.0 : dpi / 96.0;
        var width = (int)Math.Round(PaletteWidthDip * scale);
        var height = (int)Math.Round(PaletteHeightDip * scale);
        NativeMethods.SetWindowPos(
            _hwnd,
            NativeMethods.HWND_NOTOPMOST,
            -32000,
            -32000,
            width,
            height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    private static Windows.UI.Color WithAlpha(Windows.UI.Color color, byte alpha) =>
        Windows.UI.Color.FromArgb(alpha, color.R, color.G, color.B);

    private void PositionWindow(IntPtr targetWindow)
    {
        var anchor = targetWindow != IntPtr.Zero && NativeMethods.IsWindow(targetWindow)
            ? targetWindow
            : NativeMethods.GetForegroundWindow();
        var monitor = NativeMethods.MonitorFromWindow(
            anchor != IntPtr.Zero ? anchor : _hwnd,
            NativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new NativeMethods.MONITORINFO
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.MONITORINFO>(),
        };
        if (monitor == IntPtr.Zero || !NativeMethods.GetMonitorInfoW(monitor, ref info))
        {
            NativeMethods.GetWindowRect(anchor, out var fallbackRect);
            info.rcWork = new NativeMethods.RECT
            {
                Left = 0,
                Top = 0,
                Right = Math.Max(1024, fallbackRect.Right),
                Bottom = Math.Max(768, fallbackRect.Bottom),
            };
        }

        var dpi = 96u;
        if (NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MDT_EFFECTIVE_DPI, out var dpiX, out _) != 0 ||
            dpiX == 0)
        {
            dpiX = 96;
        }

        dpi = dpiX;
        var scale = Math.Clamp(dpi / 96.0, 0.75, 4.0);
        var width = (int)Math.Round(PaletteWidthDip * scale);
        var height = (int)Math.Round(PaletteHeightDip * scale);
        var workWidth = info.rcWork.Right - info.rcWork.Left;
        var workHeight = info.rcWork.Bottom - info.rcWork.Top;
        var x = info.rcWork.Left + Math.Max(0, (workWidth - width) / 2);
        var y = info.rcWork.Top + (int)Math.Round(workHeight * 0.115);
        var bottomLimit = info.rcWork.Bottom - (int)Math.Round(14 * scale);
        if (y + height > bottomLimit)
        {
            y = Math.Max(info.rcWork.Top + (int)Math.Round(8 * scale), bottomLimit - height);
        }

        NativeMethods.SetWindowPos(
            _hwnd,
            NativeMethods.HWND_TOPMOST,
            x,
            y,
            width,
            height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    private void RefreshResults(long? preferredId, bool selectFirst)
    {
        var now = DateTimeOffset.Now;
        var result = _store.Search(_query);
        _items = result.ToList();
        _rows = _items.Select(item => HistoryRow.FromItem(item, now)).ToList();
        _suppressSelection = true;
        ResultsList.ItemsSource = _rows;
        _suppressSelection = false;
        UpdateCount();

        if (_items.Count == 0)
        {
            _selectedItem = null;
            _selectedIndex = -1;
            ResultsList.Visibility = Visibility.Collapsed;
            if (!_inActions)
            {
                EmptyState.Visibility = Visibility.Visible;
            }

            UpdateEmptyStateCopy();
            UpdatePreview();
            return;
        }

        if (!_inActions)
        {
            EmptyState.Visibility = Visibility.Collapsed;
            ResultsList.Visibility = Visibility.Visible;
        }

        var index = preferredId.HasValue && !selectFirst
            ? _items.FindIndex(item => item.Id == preferredId.Value)
            : -1;
        if (index < 0)
        {
            index = 0;
        }

        _selectedIndex = index;
        _selectedItem = _items[index];
        _suppressSelection = true;
        ResultsList.SelectedIndex = index;
        _suppressSelection = false;
        if (!_inActions)
        {
            ResultsList.ScrollIntoView(_rows[index]);
        }

        UpdatePreview();
    }

    private void UpdateCount()
    {
        CountText.Text = string.IsNullOrWhiteSpace(_query)
            ? $"{_items.Count} 条"
            : $"{_items.Count} 条匹配";
    }

    private void UpdateEmptyStateCopy()
    {
        if (!string.IsNullOrWhiteSpace(_query))
        {
            EmptyIcon.Glyph = "\uE721";
            EmptyTitle.Text = "没有匹配的文本";
            EmptySubtitle.Text = "换个关键词试试，或按 Esc 关闭。";
            return;
        }

        if (_paused)
        {
            EmptyIcon.Glyph = "\uE769";
            EmptyTitle.Text = "记录已暂停";
            EmptySubtitle.Text = "从托盘菜单恢复记录后，新复制的文本会出现在这里。";
            return;
        }

        EmptyIcon.Glyph = "\uE81C";
        EmptyTitle.Text = "还没有剪贴板历史";
        EmptySubtitle.Text = "复制一段文本后，它会自动出现在这里。";
    }

    private void UpdatePausedState()
    {
        PausedBadge.Visibility = _paused ? Visibility.Visible : Visibility.Collapsed;
        if (_isOpen && !_inActions && _items.Count == 0)
        {
            UpdateEmptyStateCopy();
        }
    }

    private void SetSelectedIndex(int index, bool scrollIntoView)
    {
        if (_items.Count == 0)
        {
            return;
        }

        index = Math.Clamp(index, 0, _items.Count - 1);
        _selectedIndex = index;
        _selectedItem = _items[index];
        if (ResultsList.SelectedIndex != index)
        {
            _suppressSelection = true;
            ResultsList.SelectedIndex = index;
            _suppressSelection = false;
        }

        if (scrollIntoView)
        {
            ResultsList.ScrollIntoView(_rows[index]);
        }

        UpdatePreview();
    }

    private void MoveSelection(int delta)
    {
        if (_items.Count == 0)
        {
            return;
        }

        var next = (_selectedIndex + delta) % _items.Count;
        if (next < 0)
        {
            next += _items.Count;
        }

        SetSelectedIndex(next, scrollIntoView: true);
    }

    private void UpdatePreview()
    {
        if (!_previewVisible || _selectedItem is null)
        {
            PreviewPanel.Visibility = Visibility.Collapsed;
            return;
        }

        PreviewPanel.Visibility = Visibility.Visible;
        PreviewText.Text = _selectedItem.Content;
        PreviewCountText.Text = $"{_selectedItem.CharacterCount:N0} 字符";
        PreviewScrollViewer.ChangeView(null, 0, null, disableAnimation: true);
    }

    private void TogglePreview()
    {
        if (_selectedItem is null)
        {
            return;
        }

        _previewVisible = !_previewVisible;
        UpdatePreview();
    }

    private void EnterActionMode()
    {
        if (_inActions || _selectedItem is null)
        {
            return;
        }

        _inActions = true;
        _actionTarget = _selectedItem;
        ActionContextText.Text = "“" + TextNormalizer.CreateSnippet(_actionTarget.Content, 52) + "”";
        RebuildActions(0);
        ResultsList.Visibility = Visibility.Collapsed;
        EmptyState.Visibility = Visibility.Collapsed;
        ActionsPanel.Visibility = Visibility.Visible;
        SearchHints.Visibility = Visibility.Collapsed;
        ActionHints.Visibility = Visibility.Visible;
        ActionsList.SelectedIndex = 0;
        ActionsList.Focus(FocusState.Programmatic);
    }

    private void RebuildActions(int selectIndex)
    {
        if (_actionTarget is null)
        {
            return;
        }

        var target = _actionTarget;
        _actionRows = new List<ActionRow>
        {
            new()
            {
                Kind = PaletteActionKind.Paste,
                Glyph = "\uE77F",
                Title = "粘贴到前台应用",
                Subtitle = "恢复原窗口并发送 Ctrl+V",
            },
            new()
            {
                Kind = PaletteActionKind.CopyOnly,
                Glyph = "\uE8C8",
                Title = "仅复制到剪贴板",
                Subtitle = "关闭面板，不自动粘贴",
            },
            new()
            {
                Kind = PaletteActionKind.TogglePin,
                Glyph = target.IsPinned ? "\uE77A" : "\uE718",
                Title = target.IsPinned ? "取消置顶" : "置顶这条文本",
                Subtitle = target.IsPinned ? "恢复按最近使用排序" : "保持在结果顶部，不受自动清理影响",
            },
            new()
            {
                Kind = PaletteActionKind.TogglePreview,
                Glyph = "\uE890",
                Title = _previewVisible ? "收起全文预览" : "查看完整文本",
                Subtitle = "使用 F4 也可以在列表中切换",
            },
            new()
            {
                Kind = PaletteActionKind.Delete,
                Glyph = "\uE74D",
                Title = "删除这条记录",
                Subtitle = "从加密历史中永久删除",
            },
        };

        _suppressSelection = true;
        ActionsList.ItemsSource = _actionRows;
        _suppressSelection = false;
        _actionIndex = Math.Clamp(selectIndex, 0, _actionRows.Count - 1);
        ActionsList.SelectedIndex = _actionIndex;
    }

    private void ExitActionMode(long? preferredId = null, int? fallbackIndex = null, bool focusSearch = true)
    {
        if (!_inActions)
        {
            return;
        }

        _inActions = false;
        _actionTarget = null;
        _actionIndex = -1;
        ActionsList.ItemsSource = null;
        _actionRows = new List<ActionRow>();
        ActionsPanel.Visibility = Visibility.Collapsed;
        SearchHints.Visibility = Visibility.Visible;
        ActionHints.Visibility = Visibility.Collapsed;
        RefreshResults(preferredId, selectFirst: false);
        if (fallbackIndex.HasValue && _items.Count > 0)
        {
            SetSelectedIndex(Math.Min(fallbackIndex.Value, _items.Count - 1), scrollIntoView: true);
        }

        if (focusSearch)
        {
            SearchBox.Focus(FocusState.Programmatic);
        }
    }

    private void ExecuteSelectedAction()
    {
        if (_actionTarget is null)
        {
            return;
        }

        var index = ActionsList.SelectedIndex >= 0
            ? ActionsList.SelectedIndex
            : _actionIndex;
        if (index < 0 || index >= _actionRows.Count)
        {
            return;
        }

        ExecuteAction(_actionRows[index]);
    }

    private void ExecuteAction(ActionRow action)
    {
        if (_actionTarget is null)
        {
            return;
        }

        var target = _actionTarget;
        switch (action.Kind)
        {
            case PaletteActionKind.Paste:
                PasteRequested?.Invoke(target, false);
                break;
            case PaletteActionKind.CopyOnly:
                PasteRequested?.Invoke(target, true);
                break;
            case PaletteActionKind.TogglePin:
            {
                var updated = _store.SetPinned(target.Id, !target.IsPinned);
                if (updated is not null)
                {
                    ExitActionMode(preferredId: target.Id);
                }
                else
                {
                    ExitActionMode();
                }

                break;
            }
            case PaletteActionKind.TogglePreview:
            {
                _previewVisible = !_previewVisible;
                UpdatePreview();
                RebuildActions(_actionIndex);
                ActionsList.Focus(FocusState.Programmatic);
                break;
            }
            case PaletteActionKind.Delete:
            {
                var index = _items.FindIndex(item => item.Id == target.Id);
                _store.Delete(target.Id);
                ExitActionMode(preferredId: null, fallbackIndex: Math.Max(0, index));
                break;
            }
        }
    }

    private bool HandleMainKey(KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            DismissRequested?.Invoke(true);
            return true;
        }

        if (e.Key == VirtualKey.Down)
        {
            MoveSelection(1);
            return true;
        }

        if (e.Key == VirtualKey.Up)
        {
            MoveSelection(-1);
            return true;
        }

        if (e.Key == VirtualKey.Enter)
        {
            if (_selectedItem is not null)
            {
                var copyOnly = (NativeMethods.GetKeyState(NativeMethods.VK_CONTROL) & 0x8000) != 0;
                PasteRequested?.Invoke(_selectedItem, copyOnly);
            }

            return true;
        }

        if (e.Key == VirtualKey.Tab)
        {
            EnterActionMode();
            return true;
        }

        if (e.Key == VirtualKey.F4)
        {
            TogglePreview();
            return true;
        }

        return false;
    }

    private static bool IsImeKey(KeyRoutedEventArgs e) => (uint)e.Key == 229;

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressTextChanged || _inActions)
        {
            return;
        }

        _query = SearchBox.Text ?? string.Empty;
        RefreshResults(preferredId: null, selectFirst: true);
    }

    private void SearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (IsImeKey(e))
        {
            return;
        }

        if (HandleMainKey(e))
        {
            e.Handled = true;
        }
    }

    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_inActions || IsImeKey(e))
        {
            return;
        }

        if (ReferenceEquals(FocusManager.GetFocusedElement(RootGrid.XamlRoot), SearchBox))
        {
            return;
        }

        if (HandleMainKey(e))
        {
            e.Handled = true;
        }
    }

    private void ResultsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || _inActions)
        {
            return;
        }

        var index = ResultsList.SelectedIndex;
        if (index >= 0 && index < _items.Count)
        {
            SetSelectedIndex(index, scrollIntoView: false);
        }
    }

    private void ResultsList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is HistoryRow row)
        {
            var index = _items.FindIndex(item => item.Id == row.Id);
            if (index >= 0)
            {
                SetSelectedIndex(index, scrollIntoView: false);
            }
        }

        // Keep the command line ready for typing after using the mouse.
        SearchBox.Focus(FocusState.Programmatic);
    }

    private void ResultsList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (_selectedItem is not null)
        {
            e.Handled = true;
            PasteRequested?.Invoke(_selectedItem, false);
        }
    }

    private void ActionsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection)
        {
            return;
        }

        if (ActionsList.SelectedIndex >= 0)
        {
            _actionIndex = ActionsList.SelectedIndex;
        }
    }

    private void ActionsList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ActionRow row)
        {
            ExecuteAction(row);
        }
    }

    private void ActionsList_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Escape or VirtualKey.Tab)
        {
            ExitActionMode(preferredId: _selectedItem?.Id);
            e.Handled = true;
            return;
        }

        if (e.Key == VirtualKey.Enter)
        {
            ExecuteSelectedAction();
            e.Handled = true;
        }
    }

    private void PaletteWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated && _isOpen && !_devCapture)
        {
            DismissRequested?.Invoke(false);
        }
    }

    private void PaletteWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowClose)
        {
            return;
        }

        args.Cancel = true;
        if (_isOpen)
        {
            DismissRequested?.Invoke(true);
        }
    }

#if DEV_AUTOMATION
    /// <summary>Debug-only hook used by scripts/dev-cmd.ps1 for UI verification.</summary>
    internal string HandleDevAutomation(string command)
    {
        var parts = command.Split(' ', 2, StringSplitOptions.TrimEntries);
        var verb = parts.Length > 0 ? parts[0].ToLowerInvariant() : string.Empty;
        switch (verb)
        {
            case "state":
                break;
            case "query":
            {
                var decoded = parts.Length > 1
                    ? Encoding.UTF8.GetString(Convert.FromBase64String(parts[1]))
                    : string.Empty;
                _suppressTextChanged = true;
                SearchBox.Text = decoded;
                _suppressTextChanged = false;
                _query = decoded;
                _previewVisible = false;
                RefreshResults(preferredId: null, selectFirst: true);
                break;
            }
            case "preview":
                TogglePreview();
                break;
            case "actions":
                EnterActionMode();
                break;
            case "down":
                if (_inActions)
                {
                    if (_actionRows.Count > 0)
                    {
                        _actionIndex = Math.Min(_actionRows.Count - 1, _actionIndex + 1);
                        ActionsList.SelectedIndex = _actionIndex;
                    }
                }
                else
                {
                    MoveSelection(1);
                }

                break;
            case "up":
                if (_inActions)
                {
                    if (_actionRows.Count > 0)
                    {
                        _actionIndex = Math.Max(0, _actionIndex - 1);
                        ActionsList.SelectedIndex = _actionIndex;
                    }
                }
                else
                {
                    MoveSelection(-1);
                }

                break;
            case "select":
                if (parts.Length > 1 && int.TryParse(parts[1], out var selectedIndex))
                {
                    if (_inActions)
                    {
                        _actionIndex = Math.Clamp(selectedIndex, 0, Math.Max(0, _actionRows.Count - 1));
                        ActionsList.SelectedIndex = _actionIndex;
                    }
                    else
                    {
                        SetSelectedIndex(selectedIndex, scrollIntoView: true);
                    }
                }

                break;
            case "execute":
                if (_inActions)
                {
                    ExecuteSelectedAction();
                }
                else if (_selectedItem is not null)
                {
                    PasteRequested?.Invoke(_selectedItem, false);
                }

                break;
            case "copy":
                if (!_inActions && _selectedItem is not null)
                {
                    PasteRequested?.Invoke(_selectedItem, true);
                }

                break;
            case "escape":
                if (_inActions)
                {
                    ExitActionMode(preferredId: _selectedItem?.Id);
                }
                else
                {
                    DismissRequested?.Invoke(true);
                }

                break;
            default:
                return "ERR unknown dev command";
        }

        var state = new
        {
            open = _isOpen,
            count = _items.Count,
            query = _query,
            selectedIndex = _selectedIndex,
            selectedId = _selectedItem?.Id,
            selectedSnippet = _selectedItem is null ? null : TextNormalizer.CreateSnippet(_selectedItem.Content, 80),
            selectedContent = _selectedItem?.Content,
            inActions = _inActions,
            actionIndex = _actionIndex,
            action = _actionRows.ElementAtOrDefault(_actionIndex)?.Kind.ToString(),
            preview = _previewVisible,
            paused = _paused,
            theme = _useDarkTheme ? "dark" : "light",
            opacity = _opacity,
            backdrop = _backdropAvailable,
        };
        return JsonSerializer.Serialize(state);
    }
#endif
}
