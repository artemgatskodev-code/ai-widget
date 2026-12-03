namespace AiWidget;

/// <summary>Where the widget and aiw-hook keep their files. Shared by both projects so they always agree.</summary>
public static class AppPaths
{
    public static string Home { get; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>
    /// Windows: %LOCALAPPDATA%\AiWidget. macOS: ~/Library/Application Support/AiWidget.
    /// Other systems: $XDG_DATA_HOME (or ~/.local/share)/AiWidget.
    /// </summary>
    public static string DataDir { get; } =
        OperatingSystem.IsMacOS()
            ? Path.Combine(Home, "Library", "Application Support", "AiWidget")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AiWidget");

    /// <summary>Per-agent folder for the session status files the hook writes ("claude", "codex").</summary>
    public static string AgentDir(string agent) => Path.Combine(DataDir, agent);
}
