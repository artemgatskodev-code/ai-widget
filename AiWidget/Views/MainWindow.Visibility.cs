using AiWidget.Platform;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AiWidget.Views;

// When the window shows: the user's own show / hide, hiding under full-screen apps, and the native traits
// (out of Alt+Tab, out of screen capture, on every Space).
public partial class MainWindow
{
    private readonly DispatcherTimer _fullscreenTimer;
    private bool _userHidden;
    private bool _autoHidden;

    private DispatcherTimer InitAutoHide()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => UpdateAutoHide();
        // macOS handles this through the window's Spaces behaviour instead (see ApplyNativeTraits).
        if (OperatingSystem.IsWindows()) timer.Start();
        return timer;
    }

    /// <summary>Tray / menu bar "show / hide": the user's choice, independent of the automatic full-screen hiding.</summary>
    public void ToggleUserVisibility()
    {
        _userHidden = !_userHidden;
        ApplyVisibility();
    }

    private void UpdateAutoHide()
    {
        var hide = _settings.HideInFullscreen && NativeWindow.IsFullscreenAppInFront();
        if (hide == _autoHidden) return;
        _autoHidden = hide;
        ApplyVisibility();
    }

    private void ApplyVisibility()
    {
        var visible = !_userHidden && !_autoHidden;
        if (visible && !IsVisible)
        {
            Show();
            ApplyNativeTraits();
        }
        else if (!visible && IsVisible)
        {
            Card.IsOpen = false;
            Hide();
        }
    }

    /// <summary>Out of Alt+Tab, out of screen capture (if wanted), and on every Space on macOS.</summary>
    private void ApplyNativeTraits()
    {
        var overFullscreen = !_settings.HideInFullscreen;
        NativeWindow.Apply(this, _settings.ExcludeFromCapture, overFullscreen, toolWindow: true);
        // The hover card is a popup window of its own.
        if (Card.IsOpen && TopLevel.GetTopLevel(CardBody) is { } popup && popup != this)
            NativeWindow.Apply(popup, _settings.ExcludeFromCapture, overFullscreen, toolWindow: false);
    }
}
