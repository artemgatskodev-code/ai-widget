using System.Diagnostics;

namespace AiWidget;

/// <summary>
/// Jumps to the window that hosts an agent session (terminal, VS Code, Codex app).
/// The platform parts live in <see cref="WinFocus"/> and <see cref="MacFocus"/>; this class holds what they share.
/// </summary>
public static class WindowFocus
{
    /// <summary>Brings the session's window forward. Returns a short line for the log.</summary>
    public static string Focus(AgentKind kind, SessionInfo? target)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return WinFocus.Focus(kind, target);
            if (OperatingSystem.IsMacOS()) return MacFocus.Focus(kind, target);
        }
        catch (Exception ex)
        {
            return "failed: " + ex.Message;
        }
        return "unsupported";
    }

    /// <summary>Is the session's window the active one right now (the user is already looking at it)?</summary>
    public static bool IsForeground(AgentKind kind, SessionInfo? session)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return WinFocus.IsForeground(kind, session);
            if (OperatingSystem.IsMacOS()) return MacFocus.IsForeground(kind, session);
        }
        catch { }
        return false;
    }

    public static bool IsVsCodeSession(SessionInfo? s) =>
        s?.Origin?.Contains("vscode", StringComparison.OrdinalIgnoreCase) == true && !string.IsNullOrEmpty(s.Project);

    /// <summary>Reveals this session's Claude Code tab (or sidebar) in the active VS Code window.</summary>
    public static bool OpenClaudeSessionInVsCode(SessionInfo session) =>
        OpenUri($"vscode://anthropic.claude-code/open?session={Uri.EscapeDataString(session.Id)}");

    private static readonly System.Text.RegularExpressions.Regex ThreadIdInFileName =
        new(@"([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\.jsonl$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Opens the Codex panel in the active VS Code window on this session's chat.
    /// The extension's URI handler (vscode://openai.chatgpt/…) opens the sidebar and navigates to /local/&lt;thread id&gt;;
    /// the thread id is the UUID at the end of the rollout file name.
    /// </summary>
    public static bool OpenCodexChatInVsCode(SessionInfo? session)
    {
        var id = session is null ? null : ThreadIdInFileName.Match(session.Id) is { Success: true } m ? m.Groups[1].Value : null;
        return OpenUri(id is null ? "vscode://openai.chatgpt/" : $"vscode://openai.chatgpt/local/{id}");
    }

    /// <summary>Opens a URI with its registered handler (ShellExecute on Windows, `open` on macOS).</summary>
    public static bool OpenUri(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    internal static string ProcessName(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName;
        }
        catch { return ""; }
    }
}
