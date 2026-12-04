using AiWidget.Platform;
using AiWidget.Services;
using Avalonia;
using Avalonia.Controls;

namespace AiWidget;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (!SingleInstance.TryAcquire()) return 0;
        try
        {
            // An update the previous run downloaded: its installer replaces the files and starts the widget again.
            if (Updater.TryApplyPendingAtStartup()) return 0;

            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
        }
        catch (Exception ex)
        {
            Log.Write("crash: " + ex);
            throw;
        }
        finally
        {
            SingleInstance.Release();
        }
    }

    // Also used by the XAML previewer.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            // A menu bar app on macOS: no Dock icon, no app menu (LSUIElement in the bundle's Info.plist does the same).
            .With(new MacOSPlatformOptions { ShowInDock = false })
            .LogToTrace();
}
