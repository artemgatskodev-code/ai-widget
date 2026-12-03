using System.ComponentModel;
using System.Diagnostics;
using AiWidget.Core.Providers.Codex;

namespace AiWidget.Platform;

/// <summary>Agent sessions that live inside VS Code, and the extension URIs that open them.</summary>
internal static class VsCode
{
    /// <summary>A Codex session run by the VS Code extension (originator "codex_vscode") in a known project.</summary>
    public static bool IsCodexSession(SessionInfo? s) =>
        s?.Origin?.Contains("vscode", StringComparison.OrdinalIgnoreCase) == true && !string.IsNullOrEmpty(s.Project);

    /// <summary>Reveals this session's Claude Code tab (or sidebar) in the active VS Code window.</summary>
    public static bool OpenClaudeSession(SessionInfo session) =>
        OpenUri($"vscode://anthropic.claude-code/open?session={Uri.EscapeDataString(session.Id)}");

    /// <summary>
    /// Opens the Codex panel in the active VS Code window on this session's chat.
    /// The extension's URI handler (vscode://openai.chatgpt/…) opens the sidebar and navigates to /local/&lt;thread id&gt;.
    /// </summary>
    public static bool OpenCodexChat(SessionInfo? session) =>
        OpenUri(CodexThread.IdFromPath(session?.Id) is { } id ? $"vscode://openai.chatgpt/local/{id}" : "vscode://openai.chatgpt/");

    /// <summary>Opens a URI with its registered handler (ShellExecute on Windows, `open` on macOS).</summary>
    private static bool OpenUri(string uri)
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Log.Error("open " + uri, ex);
            return false;
        }
    }
}

internal static class Processes
{
    /// <summary>The process's name, or "" when it is gone or not accessible.</summary>
    public static string NameOf(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return "";
        }
    }

    /// <summary>
    /// Index of the agent process in a session's process chain (nearest first), and the name of its parent,
    /// e.g. to tell whether the VS Code extension (not a terminal) started it.
    /// </summary>
    public static string? ParentNameOf(IReadOnlyList<int> chain, Func<string, bool> isAgent)
    {
        var names = chain.Select(NameOf).ToList();
        var i = names.FindIndex(n => isAgent(n));
        return i >= 0 && i + 1 < names.Count ? names[i + 1] : null;
    }
}
