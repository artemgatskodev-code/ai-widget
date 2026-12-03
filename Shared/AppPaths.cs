namespace AiWidget.Core;

/// <summary>Where the widget, aiw-hook and the agents keep their files. Shared by both projects so they always agree.</summary>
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

    /// <summary>Claude Code's home: ~/.claude (settings.json, projects/ with the transcripts, credentials).</summary>
    public static string ClaudeHome { get; } = Path.Combine(Home, ".claude");

    /// <summary>Claude Code transcripts: ~/.claude/projects/&lt;project&gt;/&lt;session id&gt;.jsonl.</summary>
    public static string ClaudeProjects { get; } = Path.Combine(ClaudeHome, "projects");

    /// <summary>Codex's home: $CODEX_HOME, or ~/.codex (hooks.json, sessions/ with the rollout logs).</summary>
    public static string CodexHome { get; } =
        Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } dir ? dir : Path.Combine(Home, ".codex");

    /// <summary>Codex rollout logs: &lt;codex home&gt;/sessions/YYYY/MM/DD/rollout-*.jsonl.</summary>
    public static string CodexSessions { get; } = Path.Combine(CodexHome, "sessions");
}
