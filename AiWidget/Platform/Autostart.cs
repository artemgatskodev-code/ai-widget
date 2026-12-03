using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

namespace AiWidget.Platform;

/// <summary>Start the widget at login. Windows: HKCU\…\Run. macOS: a LaunchAgent in ~/Library/LaunchAgents.</summary>
public static class Autostart
{
    private const string Name = "AiWidget";

    public static bool IsSupported => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    /// <summary>Menu text in the platform's own words.</summary>
    public static string MenuText => OperatingSystem.IsMacOS() ? "Open at login" : "Start with Windows";

    public static bool Enabled
    {
        get
        {
            try
            {
                if (OperatingSystem.IsWindows()) return Win.Enabled;
                if (OperatingSystem.IsMacOS()) return File.Exists(Mac.PlistPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                Log.Error("autostart", ex);
            }
            return false;
        }
        set
        {
            if (OperatingSystem.IsWindows()) Win.Enabled = value;
            else if (OperatingSystem.IsMacOS()) Mac.Set(value);
        }
    }

    [SupportedOSPlatform("windows")]
    private static class Win
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool Enabled
        {
            get
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(Name) is string;
            }
            set
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                if (value)
                    key.SetValue(Name, $"\"{Environment.ProcessPath}\"");
                else
                    key.DeleteValue(Name, throwOnMissingValue: false);
            }
        }
    }

    [SupportedOSPlatform("macos")]
    private static class Mac
    {
        public const string Label = "com.aiwidget.widget";

        public static string PlistPath { get; } = Path.Combine(AppPaths.Home, "Library", "LaunchAgents", Label + ".plist");

        public static void Set(bool on)
        {
            if (!on)
            {
                File.Delete(PlistPath);
                return;
            }
            // Inside AiWidget.app, start the bundle with `open` so macOS treats it as the app (not a bare process).
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("no process path");
            var bundle = exe.Contains(".app/Contents/MacOS/", StringComparison.Ordinal)
                ? exe[..(exe.IndexOf(".app/Contents/MacOS/", StringComparison.Ordinal) + 4)]
                : null;
            var args = bundle is null
                ? $"<string>{SecurityElement.Escape(exe)}</string>"
                : $"<string>/usr/bin/open</string><string>-a</string><string>{SecurityElement.Escape(bundle)}</string>";

            Directory.CreateDirectory(Path.GetDirectoryName(PlistPath)!);
            File.WriteAllText(PlistPath, $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0">
                <dict>
                    <key>Label</key><string>{Label}</string>
                    <key>ProgramArguments</key><array>{args}</array>
                    <key>RunAtLoad</key><true/>
                    <key>ProcessType</key><string>Interactive</string>
                </dict>
                </plist>
                """);
        }
    }
}
