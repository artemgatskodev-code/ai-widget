using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;

namespace AiWidget;

/// <summary>
/// The few window traits Avalonia doesn't cover: staying out of Alt+Tab / the window cycle, staying out of
/// screen capture, following the user across Spaces (macOS) and knowing when a full-screen app is in front (Windows).
/// </summary>
public static class NativeWindow
{
    /// <summary>
    /// Applies the widget's window traits. <paramref name="overFullscreen"/>: on macOS, also show on full-screen Spaces
    /// (on Windows the widget hides itself instead, see <see cref="IsFullscreenAppInFront"/>).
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
            Log.Write("native window: " + ex.Message);
        }
    }

    /// <summary>Windows' own notion of "don't disturb": a full-screen app, D3D game or presentation mode.</summary>
    public static bool IsFullscreenAppInFront() => OperatingSystem.IsWindows() && Win.IsFullscreenAppInFront();

    [SupportedOSPlatform("windows")]
    private static class Win
    {
        private const int GWL_EXSTYLE = -20;
        private const long WS_EX_TOOLWINDOW = 0x00000080;
        private const long WS_EX_APPWINDOW = 0x00040000;
        private const uint WDA_NONE = 0x0;
        private const uint WDA_EXCLUDEFROMCAPTURE = 0x11;
        private const int QUNS_BUSY = 2;
        private const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;
        private const int QUNS_PRESENTATION_MODE = 4;

        public static void Apply(IntPtr hwnd, bool excludeFromCapture, bool toolWindow)
        {
            if (toolWindow)
            {
                // Keep out of Alt+Tab.
                var style = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
                style = (style | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
                SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(style));
            }
            // WDA_EXCLUDEFROMCAPTURE: visible on the monitor, absent from screen sharing, recordings and screenshots.
            SetWindowDisplayAffinity(hwnd, excludeFromCapture ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
        }

        public static bool IsFullscreenAppInFront() =>
            SHQueryUserNotificationState(out var state) == 0
            && state is QUNS_BUSY or QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE;

        [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
        [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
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
