using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace EchoClip.Services;

/// <summary>
/// An always-active acrylic substrate with no built-in paint of its own. The window's
/// XAML surface supplies the theme color and configured opacity, while this controller
/// contributes the blurred desktop backdrop behind it, including while pre-rendered
/// off-screen. When effects are unavailable, FallbackColor matches the theme surface.
/// </summary>
internal sealed class ClearAcrylicBackdrop : SystemBackdrop
{
    private DesktopAcrylicController? _controller;
    private SystemBackdropConfiguration? _configuration;

    public static bool IsSupported => DesktopAcrylicController.IsSupported();

    protected override void OnTargetConnected(
        ICompositionSupportsSystemBackdrop target,
        XamlRoot xamlRoot)
    {
        base.OnTargetConnected(target, xamlRoot);
        if (!IsSupported)
        {
            return;
        }

        // Keep the acrylic substrate in its active form even while the palette is
        // parked off-screen. The default configuration switches to an inactive
        // fallback until the window is activated, which otherwise lets the user
        // see a white/gray fallback frame and an animated material transition.
        _configuration = new SystemBackdropConfiguration
        {
            IsInputActive = true,
            Theme = SystemBackdropTheme.Dark,
        };
        _controller = new DesktopAcrylicController
        {
            TintOpacity = 0f,
            LuminosityOpacity = 0f,
            FallbackColor = Windows.UI.Color.FromArgb(255, 26, 28, 34),
        };
        _controller.SetSystemBackdropConfiguration(_configuration);
        _controller.AddSystemBackdropTarget(target);
    }

    public void SetTheme(ElementTheme theme)
    {
        if (_configuration is not null)
        {
            _configuration.Theme = theme == ElementTheme.Light
                ? SystemBackdropTheme.Light
                : SystemBackdropTheme.Dark;
        }

        if (_controller is not null)
        {
            _controller.FallbackColor = theme == ElementTheme.Light
                ? Windows.UI.Color.FromArgb(255, 250, 251, 253)
                : Windows.UI.Color.FromArgb(255, 26, 28, 34);
        }
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        _controller?.Dispose();
        _controller = null;
        _configuration = null;
        base.OnTargetDisconnected(target);
    }
}
