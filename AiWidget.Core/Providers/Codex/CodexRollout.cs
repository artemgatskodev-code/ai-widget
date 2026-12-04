using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AiWidget.Core.Providers.Codex;

/// <summary>What reading a rollout can report beyond the rollout's own state.</summary>
internal interface ICodexRolloutEvents
{
    /// <summary>A top-level turn finished (not replayed history).</summary>
    void TurnCompleted(SessionInfo session, TimeSpan? duration);

    /// <summary>A tool call failed (not replayed history).</summary>
    void ToolFailed(string rolloutPath);

    /// <summary>Rate limits as of <paramref name="ts"/>.</summary>
    void RateLimits(LimitsSnapshot limits, DateTimeOffset ts);

    /// <summary>A commit or push started (not replayed history).</summary>
    void CommandStarted(string rolloutPath, CommandKind kind);

    /// <summary>Tokens used by the request logged at <paramref name="ts"/>.</summary>
    void TokensUsed(TokenUsage delta, DateTimeOffset ts);
}

/// <summary>
/// One Codex rollout log (one chat) and what its lines tell: task_started / task_complete drive the status,
/// tool calls the current tool, token_count the limits and tokens.
/// </summary>
internal sealed class CodexRollout(string path)
{
    /// <summary>A turn whose log stayed silent this long counts as dead (Codex was closed mid-turn).</summary>
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(20);

    /// <summary>A "waiting for approval" hook state older than this is ignored.</summary>
    private static readonly TimeSpan WaitingStaleAfter = TimeSpan.FromHours(12);

    private static readonly byte[] KTaskStarted = "\"task_started\""u8.ToArray();
    private static readonly byte[] KTaskComplete = "\"task_complete\""u8.ToArray();
    private static readonly byte[] KTurnAborted = "\"turn_aborted\""u8.ToArray();
    private static readonly byte[] KTokenCount = "\"token_count\""u8.ToArray();
    private static readonly byte[] KCwd = "\"cwd\""u8.ToArray();
    private static readonly byte[] KOriginator = "\"originator\""u8.ToArray();
    private static readonly byte[] KTurnContext = "\"turn_context\""u8.ToArray();
    private static readonly byte[] KToolCall = "_call\""u8.ToArray(); // function_call, custom_tool_call, web_search_call
    private static readonly byte[] KToolOutput = "_call_output\""u8.ToArray();
    private static readonly byte[] KAssistantRole = "\"role\":\"assistant\""u8.ToArray();

    public string Path { get; } = path;
    public string? ThreadId { get; } = CodexThread.IdFromPath(path);

    public DateTime LastWriteUtc { get; set; }

    /// <summary>The first read started past the beginning of the file, so earlier token totals are unknown.</summary>
    public bool StartedMidFile { get; set; }

    private bool _working;
    private DateTimeOffset? _started;
    private string? _cwd;
    private string? _origin;
    private string? _model;
    private ToolKind _tool;
    private CommandKind _command;
    private long _context;
    private TokenUsage? _lastTotal;

    public SessionInfo ToSession(DateTime nowUtc, SessionStatusFile? hook)
    {
        // Waiting for approval: written by aiw-hook from Codex's PermissionRequest hook, cleared by PostToolUse/Stop.
        // The rollout stays silent while Codex waits, so the usual staleness check doesn't apply here.
        var waiting = _working
                      && hook is { State: HookState.Waiting }
                      && DateTimeOffset.UtcNow - hook.Updated < WaitingStaleAfter;
        var working = _working && nowUtc - LastWriteUtc <= StaleAfter;
        var status = waiting ? AgentStatus.Waiting : working ? AgentStatus.Working : AgentStatus.Idle;
        var message = waiting && hook!.Message.Length > 0 ? hook.Message : null;
        // The command waiting for approval may not be in the log yet: the hook's message names it.
        var command = !working && !waiting ? CommandKind.Other
            : _command != CommandKind.Other ? _command
            : waiting ? ToolClassifier.CommandOf(message)
            : CommandKind.Other;
        return new SessionInfo(Path, Fmt.ProjectName(_cwd), status, _started, new DateTimeOffset(LastWriteUtc, TimeSpan.Zero),
            [], message, _origin, _model, status == AgentStatus.Working ? _tool : ToolKind.None, command, _context);
    }

    /// <param name="initial">The line comes from the first read of the file (history), not from new activity.</param>
    public void ProcessLine(ReadOnlySpan<byte> line, bool initial, ICodexRolloutEvents events)
    {
        if (ProcessToolLine(line, initial, events)) return;

        var interesting = line.IndexOf(KTaskStarted) >= 0 || line.IndexOf(KTaskComplete) >= 0
            || line.IndexOf(KTurnAborted) >= 0 || line.IndexOf(KTokenCount) >= 0
            || (_cwd is null && line.IndexOf(KCwd) >= 0)
            || (_origin is null && line.IndexOf(KOriginator) >= 0)
            || line.IndexOf(KTurnContext) >= 0;
        if (!interesting) return;

        try
        {
            var reader = new Utf8JsonReader(line);
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            var type = root.Str("type");
            if (!root.TryGetObject("payload", out var payload)) return;

            if (_cwd is null && payload.Str("cwd") is { Length: > 0 } cwd) _cwd = cwd;
            if (_origin is null && payload.Str("originator") is { Length: > 0 } origin) _origin = origin;
            if (type is "turn_context" or "session_meta" && payload.Str("model") is { Length: > 0 } model) _model = model;
            if (type == "event_msg") ProcessEvent(payload, TimeStamp(root), initial, events);
        }
        catch (JsonException)
        {
            // malformed line
        }
    }

    private void ProcessEvent(JsonElement payload, DateTimeOffset ts, bool initial, ICodexRolloutEvents events)
    {
        switch (payload.Str("type"))
        {
            case "task_started":
                if (!_working) _started = ts;
                _working = true;
                break;

            case "task_complete":
                var wasWorking = _working;
                _working = false;
                _tool = ToolKind.None;
                _command = CommandKind.Other;
                // Sub-agent turns carry a different root turn: don't notify for those.
                var rootTurn = payload.Str("root_turn_id");
                var turn = payload.Str("turn_id");
                var isRoot = rootTurn is null || turn is null || rootTurn == turn;
                if (!initial && wasWorking && isRoot)
                {
                    var session = new SessionInfo(Path, Fmt.ProjectName(_cwd), AgentStatus.Idle, _started, ts, [], null, _origin, _model);
                    events.TurnCompleted(session, _started is { } s ? ts - s : null);
                }
                break;

            case "turn_aborted":
                _working = false;
                _tool = ToolKind.None;
                _command = CommandKind.Other;
                break;

            case "token_count":
                if (payload.TryGetObject("rate_limits", out var rl) && ParseLimits(rl, ts) is { } limits)
                    events.RateLimits(limits, ts);
                // How full the context is: what the latest request sent in.
                if (payload.TryGetObject("info", out var last) && last.TryGetObject("last_token_usage", out var lu)
                    && lu.Long("input_tokens") is > 0 and var context)
                    _context = context;
                if (payload.TryGetObject("info", out var info) && info.TryGetObject("total_token_usage", out var tu))
                    UpdateTokens(tu, ts, initial, events);
                break;
        }
    }

    /// <summary>Tool calls and their results: what the session is doing now, and whether a command just failed.</summary>
    private bool ProcessToolLine(ReadOnlySpan<byte> line, bool initial, ICodexRolloutEvents events)
    {
        if (line.IndexOf(KToolOutput) >= 0)
        {
            if (!initial && ToolClassifier.IsFailedCodexOutput(Encoding.UTF8.GetString(line))) events.ToolFailed(Path);
            return true;
        }
        var isCall = line.IndexOf(KToolCall) >= 0;
        if (!isCall && line.IndexOf(KAssistantRole) < 0) return false;

        try
        {
            var reader = new Utf8JsonReader(line);
            using var doc = JsonDocument.ParseValue(ref reader);
            if (doc.RootElement.Str("type") != "response_item" || !doc.RootElement.TryGetObject("payload", out var p)) return false;

            switch (p.Str("type"))
            {
                // Polling a long-running exec cell: still doing the same thing.
                case "function_call" or "custom_tool_call" when p.Str("name") is "wait" or "write_stdin":
                    return true;
                case "function_call":
                    SetTool(p.Str("name"), p.Str("arguments"), initial, events);
                    return true;
                case "custom_tool_call":
                    SetTool(p.Str("name"), p.Str("input"), initial, events);
                    return true;
                case "web_search_call":
                    _tool = ToolKind.Web;
                    _command = CommandKind.Other;
                    return true;
                case "message" when p.Str("role") == "assistant":
                    _tool = ToolKind.None;
                    _command = CommandKind.Other;
                    return true;
            }
        }
        catch (JsonException)
        {
            // malformed line
        }
        return false;
    }

    private void SetTool(string? name, string? input, bool initial, ICodexRolloutEvents events)
    {
        _tool = ToolClassifier.FromCodex(name, input);
        _command = ToolClassifier.CommandOfCodex(name, input);
        if (!initial && _command is CommandKind.Commit or CommandKind.Push) events.CommandStarted(Path, _command);
    }

    /// <summary>total_token_usage is cumulative per session: report the growth since the previous value.</summary>
    private void UpdateTokens(JsonElement tu, DateTimeOffset ts, bool initial, ICodexRolloutEvents events)
    {
        var input = tu.Long("input_tokens");
        var cached = tu.Long("cached_input_tokens");
        var total = new TokenUsage(Math.Max(0, input - cached), cached, 0, tu.Long("output_tokens"));

        var prev = _lastTotal;
        _lastTotal = total;

        // First value seen mid-file (the initial read started past the beginning): only a baseline.
        if (prev is null && initial && StartedMidFile) return;

        var delta = total - (prev ?? TokenUsage.Zero);
        if (delta.AnyNegative) return; // counter reset
        events.TokensUsed(delta, ts);
    }

    internal static LimitsSnapshot? ParseLimits(JsonElement rl, DateTimeOffset ts)
    {
        var windows = new List<LimitWindow>();
        foreach (var key in (ReadOnlySpan<string>)["primary", "secondary"])
        {
            if (!rl.TryGetObject(key, out var w) || w.Double("used_percent") is not { } used) continue;
            var minutes = (int)w.Long("window_minutes");
            var resetsAt = w.Long("resets_at");
            windows.Add(new LimitWindow(minutes > 0 ? Fmt.WindowLabel(minutes) : key, used,
                resetsAt > 0 ? DateTimeOffset.FromUnixTimeSeconds(resetsAt) : null));
        }
        return windows.Count == 0
            ? null
            : new LimitsSnapshot(windows, ts.ToLocalTime(), Fmt.Capitalize(rl.Str("plan_type")), "as of the last request", false);
    }

    private static DateTimeOffset TimeStamp(JsonElement root) =>
        DateTimeOffset.TryParse(root.Str("timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)
            ? t
            : DateTimeOffset.UtcNow;
}
