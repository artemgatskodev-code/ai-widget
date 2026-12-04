using System.Runtime.Versioning;
using AiWidget.Platform.MacOS;
using AiWidget.Platform.Windows;
using Avalonia.Controls;

namespace AiWidget.Platform;

/// <summary>
/// The few window traits Avalonia doesn't cover: staying out of Alt+Tab / the window cycle, staying out of
/// screen capture, following the user across Spaces (macOS) and knowing when a full-screen app is in front (Windows).
/// </summary>
public static class NativeWindow
{
    /// <summary>
    /// Applies the widget's window traits. <paramref name="overFullscreen"/>: on macOS, also show on full-screen Spaces
    /// (on Windows the widget hides itself instead, see <see cref="IsFullscreenAppInFront"/>).
    /// <paramref name="toolWindow"/>: keep it out of Alt+Tab (Windows).
    /// </summary>
    public static void Apply(TopLevel window, bool excludeFromCapture, bool overFullscreen, bool toolWindow)
    {
        var handle = window.TryGetPlatformHandle();
        if (handle is null || handle.Handle == IntPtr.Zero) return;
        try
        {
            if (OperatingSystem.IsWindows()) Win.Apply(handle.Handle, excludeFromCapture, toolWindow);
            else if (OperatingSystem.IsMacOS()) Mac.Apply(handle.Handle, handle.HandleDescriptor, excludeFromCapture, overFullscreen);
        }
        catch (Exception ex)
        {
            Log.Error("native window", ex);
        }
    }

    /// <summary>Windows' own notion of "don't disturb": a full-screen app, D3D game or presentation mode.</summary>
    public static bool IsFullscreenAppInFront() => OperatingSystem.IsWindows() && Win.IsFullscreenAppInFront();

    [SupportedOSPlatform("windows")]
    private static class Win
    {
        private const int QUNS_BUSY = 2;
        private const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;
        private const int QUNS_PRESENTATION_MODE = 4;

        public static void Apply(IntPtr hwnd, bool excludeFromCapture, bool toolWindow)
        {
            if (toolWindow)
                User32.SetExStyle(hwnd, (User32.ExStyle(hwnd) | User32.WS_EX_TOOLWINDOW) & ~User32.WS_EX_APPWINDOW);
            // WDA_EXCLUDEFROMCAPTURE: visible on the monitor, absent from screen sharing, recordings and screenshots.
            User32.SetWindowDisplayAffinity(hwnd, excludeFromCapture ? User32.WDA_EXCLUDEFROMCAPTURE : User32.WDA_NONE);
        }

        public static bool IsFullscreenAppInFront() =>
            User32.SHQueryUserNotificationState(out var state) == 0
            && state is QUNS_BUSY or QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE;
    }

    [SupportedOSPlatform("macos")]
    private static class Mac
    {
        public static void Apply(IntPtr handle, string? descriptor, bool excludeFromCapture, bool overFullscreen)
        {
            // Avalonia hands out the NSView of the top level (or the NSWindow itself).
            var nsWindow = descriptor == "NSWindow" ? handle : ObjC.Send(handle, "window");
            if (nsWindow == IntPtr.Zero) return;

            // On every Space, not moved by Mission Control, skipped by Cmd+` window cycling;
            // with FullScreenAuxiliary also next to full-screen apps.
            var behavior = ObjC.CollectionCanJoinAllSpaces | ObjC.CollectionStationary | ObjC.CollectionIgnoresCycle;
            if (overFullscreen) behavior |= ObjC.CollectionFullScreenAuxiliary;
            ObjC.SetCollectionBehavior(nsWindow, behavior);
            ObjC.SetSharingType(nsWindow, shared: !excludeFromCapture);
        }
    }
}
