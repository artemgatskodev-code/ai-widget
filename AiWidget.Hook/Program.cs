// aiw-hook: tiny helper invoked by Claude Code and Codex hooks.
// Usage: aiw-hook <claude|codex> <working|waiting|done|end>   (hook JSON on stdin)
// Writes <data dir>/<agent>/<session_id>.json for the widget to pick up (see SessionStatusFile)
// (%LOCALAPPDATA%\AiWidget on Windows, ~/Library/Application Support/AiWidget on macOS).
// Must never break or slow down the agent: every error is swallowed, the exit code is always 0.
//
// Setup:  aiw-hook install    adds this exe's hooks to ~/.claude/settings.json and ~/.codex/hooks.json (keeps all others)
//         aiw-hook uninstall  removes them again

using AiWidget.Core;
using AiWidget.Hook;

if (args is ["install" or "uninstall", ..])
    return Installer.Run(install: args[0] == "install");

try
{
    if (args.Length >= 2) Record(args[0].ToLowerInvariant(), args[1].ToLowerInvariant());
}
catch (Exception ex)
{
    // Never fail the hook; set AIW_DEBUG=1 to see what went wrong.
    HookInput.Debug(ex.ToString());
}
return 0;

static void Record(string agent, string state)
{
    if (agent is not ("claude" or "codex") || !HookState.IsKnown(state)) return;

    var input = HookInput.ReadStdin();
    var dir = AppPaths.AgentDir(agent);
    Directory.CreateDirectory(dir);
    var path = Path.Combine(dir, SessionStatusFile.FileNameFor(input.SessionId));

    if (state == HookState.End)
    {
        File.Delete(path);
        return;
    }

    var prev = SessionStatusFile.TryRead(path);
    var prevActive = HookState.IsActive(prev?.State);

    // Claude's "Notification" also fires as an idle reminder long after a turn finished.
    // Only treat it as "waiting" while the session is actually mid-turn.
    // (Codex only sends PermissionRequest when it is really about to ask.)
    if (agent == "claude" && state == HookState.Waiting && !prevActive) return;

    var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    // Turn start: kept while the turn runs, so the widget can show "working for 4m" / "done in 7m".
    var started = prevActive || (state == HookState.Done && prev?.State == HookState.Done) ? prev!.Started : 0;
    if (started == 0) started = now;

    // Process chain up to the window that hosts this session (terminal / VS Code), for click-to-focus.
    var pids = prevActive && prev!.Pids.Length > 0 ? prev.Pids : ProcessTree.Ancestors();

    new SessionStatusFile(
        State: state,
        // Keep the folder the session started in: cwd follows `cd` inside the session, but the project
        // (and the VS Code window title the widget matches against) doesn't change.
        Cwd: string.IsNullOrEmpty(prev?.Cwd) ? input.Cwd : prev.Cwd,
        Message: state == HookState.Waiting ? input.Message : "",
        Ts: now,
        Started: started,
        Pids: pids).Write(path);
}
