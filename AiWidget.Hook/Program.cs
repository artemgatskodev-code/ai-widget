// aiw-hook: tiny helper invoked by Claude Code hooks.
// Usage: aiw-hook claude <working|waiting|done|end>   (hook JSON on stdin)
// Writes <data dir>/claude/<session_id>.json for the widget to pick up
// (%LOCALAPPDATA%\AiWidget on Windows, ~/Library/Application Support/AiWidget on macOS).
// Must never break or slow down Claude Code: every error is swallowed, exit code is always 0.
//
// Setup:  aiw-hook install    adds this exe's hooks to ~/.claude/settings.json (keeps all others)
//         aiw-hook uninstall  removes them again

using System.Text.Json;
using AiWidget;

if (args.Length >= 1 && args[0] is "install" or "uninstall")
    return Installer.Run(args[0] == "install");

try
{
    Run(args);
}
catch (Exception ex)
{
    // Never fail the hook; set AIW_DEBUG=1 to see what went wrong.
    if (Environment.GetEnvironmentVariable("AIW_DEBUG") == "1") Console.Error.WriteLine(ex);
}
return 0;

static void Run(string[] args)
{
    if (args.Length < 2) return;
    var agent = args[0].ToLowerInvariant();
    var state = args[1].ToLowerInvariant();
    if (agent is not ("claude" or "codex")) return;
    if (state is not ("working" or "waiting" or "done" or "end")) return;

    string sessionId = "default", cwd = "", message = "";
    if (Console.IsInputRedirected)
    {
        var input = Console.In.ReadToEnd();
        if (!string.IsNullOrWhiteSpace(input))
        {
            try
            {
                using var doc = JsonDocument.Parse(input);
                var root = doc.RootElement;
                sessionId = Str(root, "session_id") ?? sessionId;
                cwd = Str(root, "cwd") ?? "";
                message = Str(root, "message") ?? "";

                // Codex PermissionRequest: describe what needs approval ("Bash: npm test").
                if (message.Length == 0 && root.TryGetProperty("tool_input", out var ti) && ti.ValueKind == JsonValueKind.Object)
                {
                    var what = Str(ti, "description") ?? Str(ti, "command");
                    var tool = Str(root, "tool_name");
                    message = (tool, what) switch
                    {
                        (not null, not null) => $"{tool}: {what}",
                        (null, not null) => what,
                        (not null, null) => tool,
                        _ => "",
                    };
                    if (message.Length > 200) message = message[..200] + "…";
                }
            }
            catch (JsonException ex) when (Dbg(ex))
            {
                // still record the state under the default session
            }
        }
    }

    var dir = AppPaths.AgentDir(agent);
    Directory.CreateDirectory(dir);
    var safeId = string.Concat(sessionId.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_'));
    var path = Path.Combine(dir, safeId + ".json");

    if (state == "end")
    {
        File.Delete(path);
        return;
    }

    var prev = Previous.Read(path);
    var prevActive = prev.State is "working" or "waiting";

    // Claude's "Notification" also fires as an idle reminder long after a turn finished.
    // Only treat it as "waiting" while the session is actually mid-turn.
    // (Codex only sends PermissionRequest when it is really about to ask.)
    if (agent == "claude" && state == "waiting" && !prevActive) return;

    var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    // Turn start: kept while the turn runs, so the widget can show "working for 4m" / "done in 7m".
    var started = prevActive || (state == "done" && prev.State == "done") ? prev.Started : now;
    if (started == 0) started = now;

    // Process chain up to the window that hosts this session (terminal / VS Code), for click-to-focus.
    var pids = prev.Pids is { Length: > 0 } p && prevActive ? p : ProcessTree.Ancestors();

    using var ms = new MemoryStream();
    using (var w = new Utf8JsonWriter(ms))
    {
        w.WriteStartObject();
        w.WriteString("state", state);
        // Keep the folder the session started in: cwd follows `cd` inside the session, but the project
        // (and the VS Code window title we match against) doesn't change.
        w.WriteString("cwd", string.IsNullOrEmpty(prev.Cwd) ? cwd : prev.Cwd);
        w.WriteString("message", state == "waiting" ? message : "");
        w.WriteNumber("ts", now);
        w.WriteNumber("started", started);
        w.WriteStartArray("pids");
        foreach (var pid in pids) w.WriteNumberValue(pid);
        w.WriteEndArray();
        w.WriteEndObject();
    }

    var tmp = path + "." + Environment.ProcessId + ".tmp";
    File.WriteAllBytes(tmp, ms.ToArray());
    File.Move(tmp, path, overwrite: true);
}

static string? Str(JsonElement e, string name) =>
    e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
        ? v.GetString()
        : null;

static bool Dbg(Exception ex)
{
    if (Environment.GetEnvironmentVariable("AIW_DEBUG") == "1") Console.Error.WriteLine("stdin parse: " + ex.Message);
    return true;
}

readonly record struct Previous(string? State, string Cwd, long Started, int[]? Pids)
{
    public static Previous Read(string path)
    {
        try
        {
            if (!File.Exists(path)) return default;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            var r = doc.RootElement;
            int[]? pids = null;
            if (r.TryGetProperty("pids", out var a) && a.ValueKind == JsonValueKind.Array)
                pids = a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetInt32()).ToArray();
            return new Previous(
                r.TryGetProperty("state", out var s) ? s.GetString() : null,
                r.TryGetProperty("cwd", out var c) ? c.GetString() ?? "" : "",
                r.TryGetProperty("started", out var st) && st.ValueKind == JsonValueKind.Number ? st.GetInt64() : 0,
                pids);
        }
        catch
        {
            return default;
        }
    }
}
