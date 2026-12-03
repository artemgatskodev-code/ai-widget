using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using static AiWidget.Platform.Windows.User32;

namespace AiWidget.Platform.Windows;

/// <summary>Windows: finds and activates the window that hosts an agent session (terminal, VS Code, Codex app).</summary>
[SupportedOSPlatform("windows")]
internal sealed class WinFocus : IWindowFocus
{
    /// <summary>The Codex desktop app ships as ChatGPT.exe inside the OpenAI.Codex package.</summary>
    private static readonly string[] CodexProcessNames = ["ChatGPT", "Codex"];

    private readonly record struct TopWindow(IntPtr Handle, string Title);

    /// <summary>Brings the session's window forward; for VS Code sessions also reveals the agent's chat.</summary>
    public string Focus(AgentKind kind, SessionInfo? target)
    {
        var hwnd = FindWindow(kind, target);
        bool ok;
        var via = "window";
        if (kind == AgentKind.Codex && VsCode.IsCodexSession(target))
        {
            // Bring the project's VS Code window forward first: VS Code hands the URI to the last active window.
            Activate(hwnd);
            via = "codex-uri";
            ok = VsCode.OpenCodexChat(target);
        }
        else if (kind == AgentKind.Claude && IsClaudeVsCodeExtensionSession(target))
        {
            // Same for the Claude Code extension: window first, then reveal the session's tab.
            Activate(hwnd);
            via = "claude-uri";
            ok = VsCode.OpenClaudeSession(target!);
        }
        else
        {
            ok = hwnd != IntPtr.Zero ? Activate(hwnd) : kind == AgentKind.Codex && ReopenCodex();
        }
        return $"hwnd={hwnd} via={via} ok={ok}";
    }

    public bool IsForeground(AgentKind kind, SessionInfo? session)
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        GetWindowThreadProcessId(fg, out var fgPid);

        if (kind == AgentKind.Codex)
        {
            if (VsCode.IsCodexSession(session)) return fg == FindVsCodeWindow(session!.Project);
            try
            {
                using var p = Process.GetProcessById((int)fgPid);
                return IsCodex(p);
            }
            catch (ArgumentException) { return false; }
        }

        if (session is null || !session.Pids.Contains((int)fgPid)) return false;
        // The same editor process can own several windows: also require the project in the title when we know it.
        if (string.IsNullOrEmpty(session.Project)) return true;
        return TopLevelWindows((int)fgPid).Count <= 1 || Title(fg).Contains(session.Project, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Best window for the session, or IntPtr.Zero.</summary>
    private static IntPtr FindWindow(AgentKind kind, SessionInfo? session)
    {
        if (kind == AgentKind.Codex)
        {
            // Codex inside VS Code: the editor window titled with the project.
            if (VsCode.IsCodexSession(session) && FindVsCodeWindow(session!.Project) is var code && code != IntPtr.Zero) return code;
            return FindCodexWindow();
        }
        if (session is null) return IntPtr.Zero;

        // Walk the hook's process chain from the nearest ancestor outwards; the first process
        // that owns a visible top-level window is the host (terminal / editor).
        foreach (var pid in session.Pids)
        {
            var windows = TopLevelWindows(pid);
            if (windows.Count == 0) continue;
            // Several windows (e.g. multiple VS Code windows share one process): prefer the one titled with the project.
            return BestMatch(windows, session.Project) ?? windows[0].Handle;
        }
        return IntPtr.Zero;
    }

    private static IntPtr? BestMatch(List<TopWindow> windows, string? project)
    {
        if (string.IsNullOrEmpty(project)) return null;
        var match = windows.FirstOrDefault(w => w.Title.Contains(project, StringComparison.OrdinalIgnoreCase));
        return match.Handle != IntPtr.Zero ? match.Handle : null;
    }

    private static bool Activate(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);

        if (SetForegroundWindow(hwnd) && GetForegroundWindow() == hwnd) return true;

        // Foreground lock: briefly attach to the current foreground thread's input.
        var fg = GetForegroundWindow();
        Log.Write($"SetForegroundWindow refused, fg={fg}");
        var fgThread = GetWindowThreadProcessId(fg, out _);
        var ourThread = GetCurrentThreadId();
        if (fgThread == ourThread || !AttachThreadInput(ourThread, fgThread, true)) return false;
        try
        {
            BringWindowToTop(hwnd);
            return SetForegroundWindow(hwnd);
        }
        finally
        {
            AttachThreadInput(ourThread, fgThread, false);
        }
    }

    /// <summary>
    /// Claude session started by the VS Code extension (not a terminal): in the hook's process chain
    /// claude.exe's parent is Code.exe itself. Terminal sessions have a shell in between.
    /// </summary>
    private static bool IsClaudeVsCodeExtensionSession(SessionInfo? s) =>
        s is not null
        && Processes.ParentNameOf(s.Pids, n => n.Equals("claude", StringComparison.OrdinalIgnoreCase)) is { } parent
        && parent.Equals("Code", StringComparison.OrdinalIgnoreCase);

    /// <summary>VS Code window whose title mentions the project folder ("file - project - Visual Studio Code").</summary>
    private static IntPtr FindVsCodeWindow(string project)
    {
        foreach (var p in Process.GetProcessesByName("Code"))
        {
            using (p)
            {
                if (BestMatch(TopLevelWindows(p.Id), project) is { } match) return match;
            }
        }
        return IntPtr.Zero;
    }

    private static IntPtr FindCodexWindow()
    {
        foreach (var p in CodexProcesses())
        {
            using (p)
            {
                if (p.MainWindowHandle != IntPtr.Zero) return p.MainWindowHandle;
                if (TopLevelWindows(p.Id) is [var first, ..]) return first.Handle;
            }
        }
        return IntPtr.Zero;
    }

    /// <summary>Codex window hidden to tray: launching the app again makes the running (single-instance) app show itself.</summary>
    private static bool ReopenCodex()
    {
        string? exe = null;
        foreach (var p in CodexProcesses())
        {
            using (p) exe ??= ExePath(p);
        }
        if (exe is null) return false;
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            return true;
        }
        catch (Win32Exception ex)
        {
            Log.Error("reopen Codex", ex);
            return false;
        }
    }

    private static IEnumerable<Process> CodexProcesses()
    {
        foreach (var name in CodexProcessNames)
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                if (IsCodex(p)) yield return p;
                else p.Dispose();
            }
        }
    }

    private static bool IsCodex(Process p) =>
        p.ProcessName.Equals("Codex", StringComparison.OrdinalIgnoreCase)
        || ExePath(p)?.Contains("OpenAI.Codex", StringComparison.OrdinalIgnoreCase) == true;

    private static string? ExePath(Process p)
    {
        try { return p.MainModule?.FileName; }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { return null; }
    }

    /// <summary>Visible, titled, unowned top-level windows of a process, in z-order.</summary>
    private static List<TopWindow> TopLevelWindows(int pid)
    {
        var result = new List<TopWindow>();
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var wp);
            if (wp != pid || !IsWindowVisible(h) || GetWindow(h, GW_OWNER) != IntPtr.Zero) return true;
            if ((ExStyle(h) & WS_EX_TOOLWINDOW) != 0) return true;
            var title = Title(h);
            if (title.Length > 0) result.Add(new TopWindow(h, title));
            return true;
        }, IntPtr.Zero);
        return result;
    }
}
