using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace AiWidget;

/// <summary>Finds and activates the window that hosts an agent session (terminal, VS Code, Codex app).</summary>
public static class WindowFocus
{
    private static readonly string[] CodexProcessNames = ["ChatGPT", "Codex"];

    /// <summary>Best window for the session, or IntPtr.Zero.</summary>
    public static IntPtr FindWindow(AgentKind kind, SessionInfo? session)
    {
        if (kind == AgentKind.Codex)
        {
            // Codex inside VS Code (originator "codex_vscode"): the editor window titled with the project.
            if (IsVsCodeSession(session) && FindVsCodeWindow(session!.Project) is var code && code != IntPtr.Zero) return code;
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
            if (!string.IsNullOrEmpty(session.Project))
            {
                var match = windows.FirstOrDefault(w => w.Title.Contains(session.Project, StringComparison.OrdinalIgnoreCase));
                if (match.Handle != IntPtr.Zero) return match.Handle;
            }
            return windows[0].Handle;
        }
        return IntPtr.Zero;
    }

    public static bool Activate(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);

        if (SetForegroundWindow(hwnd) && GetForegroundWindow() == hwnd) return true;

        // Foreground lock: briefly attach to the current foreground thread's input.
        var fg = GetForegroundWindow();
        Log.Write($"SetForegroundWindow refused, fg={fg}");
        var fgThread = GetWindowThreadProcessId(fg, out _);
        var ourThread = GetCurrentThreadId();
        if (fgThread != ourThread && AttachThreadInput(ourThread, fgThread, true))
        {
            BringWindowToTop(hwnd);
            var ok = SetForegroundWindow(hwnd);
            AttachThreadInput(ourThread, fgThread, false);
            return ok;
        }
        return false;
    }

    /// <summary>Is the session's window the active one right now (the user is already looking at it)?</summary>
    public static bool IsForeground(AgentKind kind, SessionInfo? session)
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        GetWindowThreadProcessId(fg, out var fgPid);

        if (kind == AgentKind.Codex)
        {
            if (IsVsCodeSession(session))
                return !string.IsNullOrEmpty(session!.Project) && fg == FindVsCodeWindow(session.Project);
            try
            {
                using var p = Process.GetProcessById((int)fgPid);
                return IsCodex(p);
            }
            catch { return false; }
        }

        if (session is null || !session.Pids.Contains((int)fgPid)) return false;
        // Same editor process can own several windows: also require the project in the title when we know it.
        if (string.IsNullOrEmpty(session.Project)) return true;
        var windows = TopLevelWindows((int)fgPid);
        return windows.Count <= 1 || Title(fg).Contains(session.Project, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Claude session started by the VS Code extension (not a terminal): in the hook's process chain
    /// claude.exe's parent is Code.exe itself. Terminal sessions have a shell in between.
    /// </summary>
    public static bool IsClaudeVsCodeExtensionSession(SessionInfo? s)
    {
        if (s is null) return false;
        var names = s.Pids.Select(ProcessName).ToList();
        var i = names.FindIndex(n => n.Equals("claude", StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < names.Count && names[i + 1].Equals("Code", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Reveals this session's Claude Code tab (or sidebar) in the active VS Code window.</summary>
    public static bool OpenClaudeSessionInVsCode(SessionInfo session) =>
        OpenUri($"vscode://anthropic.claude-code/open?session={Uri.EscapeDataString(session.Id)}");

    private static string ProcessName(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName;
        }
        catch { return ""; }
    }

    private static bool OpenUri(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    public static bool IsVsCodeSession(SessionInfo? s) =>
        s?.Origin?.Contains("vscode", StringComparison.OrdinalIgnoreCase) == true && !string.IsNullOrEmpty(s.Project);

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

    /// <summary>VS Code window whose title mentions the project folder ("file - project - Visual Studio Code").</summary>
    private static IntPtr FindVsCodeWindow(string project)
    {
        foreach (var p in Process.GetProcessesByName("Code"))
        {
            using (p)
            {
                var match = TopLevelWindows(p.Id).FirstOrDefault(w => w.Title.Contains(project, StringComparison.OrdinalIgnoreCase));
                if (match.Handle != IntPtr.Zero) return match.Handle;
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
                var w = TopLevelWindows(p.Id);
                if (w.Count > 0) return w[0].Handle;
            }
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// Codex window hidden to tray: launching the app again makes the running (single-instance) app show itself.
    /// </summary>
    public static bool ReopenCodex()
    {
        string? exe = null;
        foreach (var p in CodexProcesses())
        {
            using (p) exe ??= ExePath(p);
        }
        if (exe is null) return false;
        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    /// <summary>The Codex desktop app ships as ChatGPT.exe inside the OpenAI.Codex package.</summary>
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
        try { return p.MainModule?.FileName; } catch { return null; }
    }

    private readonly record struct Win(IntPtr Handle, string Title);

    private static List<Win> TopLevelWindows(int pid)
    {
        var result = new List<Win>();
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var wp);
            if (wp != pid || !IsWindowVisible(h) || GetWindow(h, GW_OWNER) != IntPtr.Zero) return true;
            var ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            if ((ex & WS_EX_TOOLWINDOW) != 0) return true;
            var title = Title(h);
            if (title.Length == 0) return true;
            result.Add(new Win(h, title));
            return true;
        }, IntPtr.Zero);
        return result;
    }

    private static string Title(IntPtr h)
    {
        var len = GetWindowTextLength(h);
        if (len <= 0) return "";
        var sb = new StringBuilder(len + 1);
        GetWindowText(h, sb, sb.Capacity);
        return sb.ToString();
    }

    private const int SW_RESTORE = 9;
    private const uint GW_OWNER = 4;
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x00000080;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int idx);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
