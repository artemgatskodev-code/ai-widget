using System.Diagnostics;
using System.Runtime.Versioning;

namespace AiWidget;

/// <summary>
/// macOS: activates the app that hosts an agent session (Terminal, iTerm, VS Code, the Codex app).
/// Activating an app needs no permission. Raising one particular window among several (e.g. the VS Code window
/// of this project) goes through System Events and needs the Accessibility permission; without it the app
/// still comes forward with its last active window.
/// </summary>
[SupportedOSPlatform("macos")]
internal static class MacFocus
{
    private const string VsCodeBundleId = "com.microsoft.VSCode";
    private static readonly string[] CodexProcessNames = ["Codex", "ChatGPT"];

    public static string Focus(AgentKind kind, SessionInfo? target)
    {
        if (kind == AgentKind.Codex && WindowFocus.IsVsCodeSession(target))
        {
            // Bring the project's VS Code window forward first: VS Code hands the URI to the last active window.
            var code = ObjC.AppForBundleId(VsCodeBundleId);
            ActivateAndRaise(code, target!.Project);
            return $"via=codex-uri ok={WindowFocus.OpenCodexChatInVsCode(target)}";
        }

        var app = FindApp(kind, target);
        if (kind == AgentKind.Claude && target is not null && IsClaudeVsCodeExtensionSession(target))
        {
            ActivateAndRaise(app != IntPtr.Zero ? app : ObjC.AppForBundleId(VsCodeBundleId), target.Project);
            return $"via=claude-uri ok={WindowFocus.OpenClaudeSessionInVsCode(target)}";
        }

        if (app != IntPtr.Zero)
            return $"app={ObjC.BundleId(app)} via=app ok={ActivateAndRaise(app, target?.Project)}";
        if (kind == AgentKind.Codex)
            return $"via=reopen ok={ReopenCodex()}";
        return "via=none ok=False";
    }

    public static bool IsForeground(AgentKind kind, SessionInfo? session)
    {
        var fg = ObjC.FrontmostPid();
        if (fg <= 0) return false;

        if (kind == AgentKind.Codex)
        {
            var app = ObjC.AppForPid(fg);
            // Window titles would need the Accessibility permission: the app being in front is close enough.
            return WindowFocus.IsVsCodeSession(session) ? ObjC.BundleId(app) == VsCodeBundleId : IsCodexPid(fg);
        }
        return session is not null && session.Pids.Contains(fg);
    }

    /// <summary>The nearest app in the hook's process chain (shells and helpers are skipped), or the Codex app.</summary>
    private static IntPtr FindApp(AgentKind kind, SessionInfo? session)
    {
        if (kind == AgentKind.Codex)
        {
            foreach (var name in CodexProcessNames)
                foreach (var p in Process.GetProcessesByName(name))
                    using (p)
                    {
                        var app = ObjC.AppForPid(p.Id);
                        if (ObjC.IsRegularApp(app)) return app;
                    }
            return IntPtr.Zero;
        }

        if (session is null) return IntPtr.Zero;
        foreach (var pid in session.Pids)
        {
            var app = ObjC.AppForPid(pid);
            if (ObjC.IsRegularApp(app)) return app;
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// Claude session started by the VS Code extension (not a terminal): claude's parent is a VS Code helper
    /// ("Code Helper (Plugin)"). Terminal sessions have a shell in between. Installed via npm, claude runs as "node".
    /// </summary>
    private static bool IsClaudeVsCodeExtensionSession(SessionInfo s)
    {
        var names = s.Pids.Select(WindowFocus.ProcessName).ToList();
        var i = names.FindIndex(n => n.Equals("claude", StringComparison.OrdinalIgnoreCase) || n.Equals("node", StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < names.Count
               && (names[i + 1].StartsWith("Code Helper", StringComparison.OrdinalIgnoreCase)
                   || names[i + 1].Equals("Code", StringComparison.OrdinalIgnoreCase)
                   || names[i + 1].Equals("Electron", StringComparison.OrdinalIgnoreCase));
    }

    private static bool ActivateAndRaise(IntPtr app, string? project)
    {
        if (app == IntPtr.Zero) return false;
        var ok = ObjC.Activate(app);
        // Several windows (VS Code with one per project): try to raise the one titled with the project.
        if (!string.IsNullOrEmpty(project)) RaiseWindow(ObjC.Pid(app), project);
        return ok;
    }

    /// <summary>Raises the app's window whose title contains <paramref name="title"/> (needs Accessibility; fails quietly).</summary>
    private static void RaiseWindow(int pid, string title)
    {
        var escaped = title.Replace("\\", "\\\\").Replace("\"", "\\\"");
        var script =
            $"tell application \"System Events\" to tell (first process whose unix id is {pid})\n" +
            $"  perform action \"AXRaise\" of (first window whose name contains \"{escaped}\")\n" +
            "end tell";
        _ = Task.Run(() =>
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo("/usr/bin/osascript")
                {
                    ArgumentList = { "-e", script },
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                if (p is null) return;
                if (!p.WaitForExit(3000)) { p.Kill(); return; }
                if (p.ExitCode != 0) Log.Write($"raise window: {p.StandardError.ReadToEnd().Trim()}");
            }
            catch (Exception ex) { Log.Write("raise window: " + ex.Message); }
        });
    }

    private static bool IsCodexPid(int pid)
    {
        var name = WindowFocus.ProcessName(pid);
        if (name.Equals("Codex", StringComparison.OrdinalIgnoreCase)) return true;
        return ObjC.BundlePath(ObjC.AppForPid(pid))?.Contains("Codex", StringComparison.OrdinalIgnoreCase) == true;
    }

    /// <summary>The Codex app is closed to the menu bar: opening it again shows its window.</summary>
    private static bool ReopenCodex()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("/usr/bin/open") { ArgumentList = { "-a", "Codex" }, UseShellExecute = false });
            return p is not null;
        }
        catch { return false; }
    }
}
