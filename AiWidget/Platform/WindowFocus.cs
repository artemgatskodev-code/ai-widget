using AiWidget.Platform.MacOS;
using AiWidget.Platform.Windows;

namespace AiWidget.Platform;

/// <summary>The platform half of <see cref="WindowFocus"/>.</summary>
internal interface IWindowFocus
{
    /// <summary>Brings the session's window forward. Returns a short line for the log.</summary>
    string Focus(AgentKind kind, SessionInfo? target);

    /// <summary>Is the session's window the active one right now (the user is already looking at it)?</summary>
    bool IsForeground(AgentKind kind, SessionInfo? session);
}

/// <summary>Jumps to the window that hosts an agent session (terminal, VS Code, Codex app).</summary>
public static class WindowFocus
{
    private static readonly IWindowFocus? Impl =
        OperatingSystem.IsWindows() ? new WinFocus()
        : OperatingSystem.IsMacOS() ? new MacFocus()
        : null;

    /// <summary>Brings the session's window forward. Returns a short line for the log.</summary>
    public static string Focus(AgentKind kind, SessionInfo? target)
    {
        if (Impl is null) return "unsupported";
        try
        {
            return Impl.Focus(kind, target);
        }
        catch (Exception ex)
        {
            return "failed: " + ex.Message;
        }
    }

    /// <summary>Is the session's window the active one right now (the user is already looking at it)?</summary>
    public static bool IsForeground(AgentKind kind, SessionInfo? session)
    {
        try
        {
            return Impl?.IsForeground(kind, session) == true;
        }
        catch (Exception ex)
        {
            Log.Error("foreground check", ex);
            return false;
        }
    }
}
