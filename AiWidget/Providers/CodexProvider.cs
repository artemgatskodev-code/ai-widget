using System.Globalization;
using System.Text.Json;

namespace AiWidget.Providers;

/// <summary>
/// Tails Codex rollout logs (~/.codex/sessions/YYYY/MM/DD/rollout-*.jsonl):
/// task_started / task_complete drive the status, token_count gives limits and today's tokens.
/// </summary>
public sealed class CodexProvider
{
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan TrackWindow = TimeSpan.FromDays(2);

    private static readonly string SessionsRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "sessions");

    private sealed class FileState
    {
        public bool Working;
        public DateTimeOffset? Started;
        public DateTime LastWriteUtc;
        public string? Cwd;
        public TokenUsage? LastTotal;
        public bool StartedMidFile;
        public string? Origin;
        public string? Model;
        public ToolKind Tool;
    }

    private const long MaxInitialRead = 4 * 1024 * 1024;
    private readonly JsonlTailer _tailer = new(MaxInitialRead);
    private readonly Dictionary<string, FileState> _files = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _limitsTs = DateTimeOffset.MinValue;
    private LimitsSnapshot? _limits;
    private bool _limitsDirty;
    private DateOnly _day = DateOnly.FromDateTime(DateTime.Now);
    private TokenUsage _today = TokenUsage.Zero;
    private TokenUsage? _publishedTokens;

    public event Action<IReadOnlyList<SessionInfo>>? SessionsChanged;
    public event Action<SessionInfo, TimeSpan?>? Completed;
    public event Action<LimitsSnapshot>? LimitsUpdated;
    public event Action<TokenUsage>? TokensUpdated;

    public async Task RunAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1.5));
        do
        {
            try { Poll(); } catch { /* keep polling */ }
        }
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
    }

    private void Poll()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (today != _day)
        {
            _day = today;
            _today = TokenUsage.Zero;
        }

        var nowUtc = DateTime.UtcNow;
        var files = new List<FileInfo>();
        foreach (var path in CandidateFiles())
        {
            try { files.Add(new FileInfo(path)); } catch { }
        }
        files.Sort((a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < files.Count; i++)
        {
            var info = files[i];
            // Recent files are tracked for status; the newest one is always read so limits show
            // even if Codex hasn't been used for a while.
            if (i > 0 && nowUtc - info.LastWriteTimeUtc > TrackWindow) continue;
            seen.Add(info.FullName);

            if (!_files.TryGetValue(info.FullName, out var st))
            {
                st = new FileState();
                _files[info.FullName] = st;
            }
            st.LastWriteUtc = info.LastWriteTimeUtc;

            var path = info.FullName;
            if (!_tailer.IsTracked(path)) st.StartedMidFile = info.Length > MaxInitialRead;
            try
            {
                _tailer.Read(path, info.Length, (_, line, initial) => ProcessLine(path, line, st, initial));
            }
            catch { }
        }

        foreach (var key in _files.Keys.Where(k => !seen.Contains(k)).ToList())
            _files.Remove(key);
        _tailer.Forget(seen);

        var hookStates = ReadHookStates();
        var sessions = _files
            .Select(kv => ToSession(kv.Key, kv.Value, nowUtc, hookStates))
            .OrderByDescending(s => s.Updated)
            .ToList();

        // New approval prompts → notification.
        var waitingNow = sessions.Where(s => s.Status == AgentStatus.Waiting).Select(s => s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (_initialized)
            foreach (var s in sessions.Where(s => s.Status == AgentStatus.Waiting && !_waiting.Contains(s.Id)))
                WaitingStarted?.Invoke(s);
        _waiting = waitingNow;
        _initialized = true;

        SessionsChanged?.Invoke(sessions);

        if (_limitsDirty && _limits is not null)
        {
            _limitsDirty = false;
            LimitsUpdated?.Invoke(_limits);
        }
        if (_today != _publishedTokens)
        {
            _publishedTokens = _today;
            TokensUpdated?.Invoke(_today);
        }
    }

    private static SessionInfo ToSession(string path, FileState st, DateTime nowUtc, Dictionary<string, HookState> hooks)
    {
        // Waiting for approval: written by aiw-hook from Codex's PermissionRequest hook, cleared by PostToolUse/Stop.
        // The rollout stays silent while Codex waits, so the usual staleness check doesn't apply here.
        var waiting = st.Working
                      && ThreadId(path) is { } id
                      && hooks.TryGetValue(id, out var h)
                      && h.State == "waiting"
                      && DateTimeOffset.UtcNow - h.Ts < WaitingStaleAfter;
        var working = st.Working && nowUtc - st.LastWriteUtc <= StaleAfter;
        var status = waiting ? AgentStatus.Waiting : working ? AgentStatus.Working : AgentStatus.Idle;
        var message = waiting && hooks.TryGetValue(ThreadId(path)!, out var hw) ? hw.Message : null;
        return new SessionInfo(path, Fmt.ProjectName(st.Cwd), status,
            st.Started, new DateTimeOffset(st.LastWriteUtc, TimeSpan.Zero), [], message, st.Origin, st.Model,
            status == AgentStatus.Working ? st.Tool : ToolKind.None);
    }

    // ---- statuses from Codex hooks (aiw-hook codex …) ----

    private static readonly TimeSpan WaitingStaleAfter = TimeSpan.FromHours(12);

    private static readonly string HookDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AiWidget", "codex");

    private static readonly System.Text.RegularExpressions.Regex ThreadIdRegex =
        new(@"([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\.jsonl$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Thread id = the UUID at the end of the rollout file name (= hook session_id).</summary>
    private static string? ThreadId(string path) => ThreadIdRegex.Match(path) is { Success: true } m ? m.Groups[1].Value : null;

    private readonly record struct HookState(string State, DateTimeOffset Ts, string? Message);

    private HashSet<string> _waiting = new(StringComparer.OrdinalIgnoreCase);
    private bool _initialized;

    public event Action<SessionInfo>? WaitingStarted;

    private static Dictionary<string, HookState> ReadHookStates()
    {
        var result = new Dictionary<string, HookState>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(HookDir)) return result;
        foreach (var file in Directory.EnumerateFiles(HookDir, "*.json"))
        {
            try
            {
                using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var doc = JsonDocument.Parse(fs);
                var r = doc.RootElement;
                var ts = DateTimeOffset.FromUnixTimeMilliseconds(r.GetProperty("ts").GetInt64());
                if (DateTimeOffset.UtcNow - ts > TimeSpan.FromDays(2))
                {
                    try { File.Delete(file); } catch { }
                    continue;
                }
                result[Path.GetFileNameWithoutExtension(file)] = new HookState(
                    Str(r, "state") ?? "", ts, Str(r, "message") is { Length: > 0 } m ? m : null);
            }
            catch { }
        }
        return result;
    }

    private int _pollCount;
    private List<string> _recentAnywhere = [];

    /// <summary>
    /// Files to look at: the newest day folders, files already tracked, and — via a full scan every ~30s —
    /// recently written files in older folders (a resumed chat keeps writing to its original day folder).
    /// </summary>
    private IEnumerable<string> CandidateFiles()
    {
        if (!Directory.Exists(SessionsRoot)) return [];

        if (_pollCount++ % 20 == 0)
        {
            var cutoff = DateTime.UtcNow - TrackWindow;
            _recentAnywhere = Directory.EnumerateFiles(SessionsRoot, "*.jsonl", SearchOption.AllDirectories)
                .Where(f => { try { return File.GetLastWriteTimeUtc(f) >= cutoff; } catch { return false; } })
                .ToList();
        }

        return NewestDayFiles()
            .Concat(_recentAnywhere)
            .Concat(_files.Keys)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(File.Exists)
            .ToList();
    }

    private static IEnumerable<string> NewestDayFiles()
    {
        // Only the newest few day folders: YYYY/MM/DD sorted descending.
        var days = new List<string>();
        foreach (var y in Directory.EnumerateDirectories(SessionsRoot).OrderByDescending(d => d, StringComparer.Ordinal))
        {
            foreach (var m in Directory.EnumerateDirectories(y).OrderByDescending(d => d, StringComparer.Ordinal))
            {
                foreach (var d in Directory.EnumerateDirectories(m).OrderByDescending(d => d, StringComparer.Ordinal))
                {
                    days.Add(d);
                    if (days.Count >= 3) goto done;
                }
            }
        }
    done:
        return days.SelectMany(d => Directory.EnumerateFiles(d, "*.jsonl"));
    }

    private static readonly byte[] KTaskStarted = "\"task_started\""u8.ToArray();
    private static readonly byte[] KTaskComplete = "\"task_complete\""u8.ToArray();
    private static readonly byte[] KTurnAborted = "\"turn_aborted\""u8.ToArray();
    private static readonly byte[] KTokenCount = "\"token_count\""u8.ToArray();
    private static readonly byte[] KCwd = "\"cwd\""u8.ToArray();
    private static readonly byte[] KOriginator = "\"originator\""u8.ToArray();
    private static readonly byte[] KTurnContext = "\"turn_context\""u8.ToArray();
    private static readonly byte[] KToolCall = "_call\""u8.ToArray();          // function_call, custom_tool_call, web_search_call
    private static readonly byte[] KToolOutput = "_call_output\""u8.ToArray();
    private static readonly byte[] KAssistantRole = "\"role\":\"assistant\""u8.ToArray();

    /// <summary>A tool call failed in this session (id = rollout path). Only for new lines, not history.</summary>
    public event Action<string>? ToolFailed;

    /// <summary>Tool calls and their results: what the session is doing now, and whether a command just failed.</summary>
    private bool ProcessToolLine(string path, ReadOnlySpan<byte> line, FileState st, bool initial)
    {
        if (line.IndexOf(KToolOutput) >= 0)
        {
            if (!initial && Tools.IsFailedOutput(System.Text.Encoding.UTF8.GetString(line))) ToolFailed?.Invoke(path);
            return true;
        }
        var isCall = line.IndexOf(KToolCall) >= 0;
        var isReply = !isCall && line.IndexOf(KAssistantRole) >= 0;
        if (!isCall && !isReply) return false;

        try
        {
            var reader = new Utf8JsonReader(line);
            using var doc = JsonDocument.ParseValue(ref reader);
            if (Str(doc.RootElement, "type") != "response_item"
                || !doc.RootElement.TryGetProperty("payload", out var p) || p.ValueKind != JsonValueKind.Object) return false;

            switch (Str(p, "type"))
            {
                // Polling a long-running exec cell: still doing the same thing.
                case "function_call" or "custom_tool_call" when Str(p, "name") is "wait" or "write_stdin":
                    return true;
                case "function_call":
                    st.Tool = Tools.FromCodex(Str(p, "name"), Str(p, "arguments"));
                    return true;
                case "custom_tool_call":
                    st.Tool = Tools.FromCodex(Str(p, "name"), Str(p, "input"));
                    return true;
                case "web_search_call":
                    st.Tool = ToolKind.Web;
                    return true;
                case "message" when Str(p, "role") == "assistant":
                    st.Tool = ToolKind.None;
                    return true;
            }
        }
        catch
        {
            // malformed line
        }
        return false;
    }

    private void ProcessLine(string path, ReadOnlySpan<byte> line, FileState st, bool initial)
    {
        if (ProcessToolLine(path, line, st, initial)) return;

        var interesting = line.IndexOf(KTaskStarted) >= 0 || line.IndexOf(KTaskComplete) >= 0
            || line.IndexOf(KTurnAborted) >= 0 || line.IndexOf(KTokenCount) >= 0
            || (st.Cwd is null && line.IndexOf(KCwd) >= 0)
            || (st.Origin is null && line.IndexOf(KOriginator) >= 0)
            || line.IndexOf(KTurnContext) >= 0;
        if (!interesting) return;

        try
        {
            var reader = new Utf8JsonReader(line);
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            var type = Str(root, "type");
            if (!root.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object) return;

            if (st.Cwd is null && Str(payload, "cwd") is { Length: > 0 } cwd) st.Cwd = cwd;
            if (st.Origin is null && Str(payload, "originator") is { Length: > 0 } origin) st.Origin = origin;
            if (type is "turn_context" or "session_meta" && Str(payload, "model") is { Length: > 0 } model) st.Model = model;
            if (type != "event_msg") return;

            var ts = TimeStamp(root);
            switch (Str(payload, "type"))
            {
                case "task_started":
                    if (!st.Working) st.Started = ts;
                    st.Working = true;
                    break;

                case "task_complete":
                    var wasWorking = st.Working;
                    st.Working = false;
                    st.Tool = ToolKind.None;
                    // Sub-agent turns carry a different root turn: don't notify for those.
                    var rootTurn = Str(payload, "root_turn_id");
                    var turn = Str(payload, "turn_id");
                    var isRoot = rootTurn is null || turn is null || rootTurn == turn;
                    if (!initial && wasWorking && isRoot)
                    {
                        var session = new SessionInfo(path, Fmt.ProjectName(st.Cwd), AgentStatus.Idle, st.Started, ts, [], null, st.Origin, st.Model);
                        Completed?.Invoke(session, st.Started is { } s ? ts - s : null);
                    }
                    break;

                case "turn_aborted":
                    st.Working = false;
                    st.Tool = ToolKind.None;
                    break;

                case "token_count":
                    if (payload.TryGetProperty("rate_limits", out var rl) && rl.ValueKind == JsonValueKind.Object)
                        UpdateLimits(rl, ts);
                    if (payload.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object
                        && info.TryGetProperty("total_token_usage", out var tu) && tu.ValueKind == JsonValueKind.Object)
                        UpdateTokens(st, tu, ts, initial);
                    break;
            }
        }
        catch
        {
            // malformed line: ignore
        }
    }

    /// <summary>total_token_usage is cumulative per session: today's usage is the sum of deltas logged today.</summary>
    private void UpdateTokens(FileState st, JsonElement tu, DateTimeOffset ts, bool initial)
    {
        var input = Num(tu, "input_tokens");
        var cached = Num(tu, "cached_input_tokens");
        var total = new TokenUsage(Math.Max(0, input - cached), cached, 0, Num(tu, "output_tokens"));

        var prev = st.LastTotal;
        st.LastTotal = total;
        if (DateOnly.FromDateTime(ts.LocalDateTime) != _day) return;

        // First value seen mid-file (initial read started past the beginning): use it as the baseline only.
        if (prev is null && initial && st.StartedMidFile) return;
        prev ??= TokenUsage.Zero;

        var delta = new TokenUsage(total.Input - prev.Input, total.CacheRead - prev.CacheRead, 0, total.Output - prev.Output);
        if (delta.Input < 0 || delta.CacheRead < 0 || delta.Output < 0) return; // counter reset
        _today = _today.Add(delta);
    }

    private void UpdateLimits(JsonElement rl, DateTimeOffset ts)
    {
        if (ts < _limitsTs) return;

        var windows = new List<LimitWindow>();
        foreach (var key in new[] { "primary", "secondary" })
        {
            if (!rl.TryGetProperty(key, out var w) || w.ValueKind != JsonValueKind.Object) continue;
            if (!w.TryGetProperty("used_percent", out var used) || used.ValueKind != JsonValueKind.Number) continue;

            var minutes = w.TryGetProperty("window_minutes", out var wm) && wm.ValueKind == JsonValueKind.Number ? wm.GetInt32() : 0;
            DateTimeOffset? resets = w.TryGetProperty("resets_at", out var ra) && ra.ValueKind == JsonValueKind.Number
                ? DateTimeOffset.FromUnixTimeSeconds(ra.GetInt64())
                : null;
            windows.Add(new LimitWindow(minutes > 0 ? Fmt.WindowLabel(minutes) : key, used.GetDouble(), resets));
        }
        if (windows.Count == 0) return;

        var plan = Str(rl, "plan_type");
        if (!string.IsNullOrEmpty(plan)) plan = char.ToUpperInvariant(plan[0]) + plan[1..];

        _limitsTs = ts;
        _limits = new LimitsSnapshot(windows, ts.ToLocalTime(), plan, "as of the last request", false);
        _limitsDirty = true;
    }

    private static DateTimeOffset TimeStamp(JsonElement root) =>
        Str(root, "timestamp") is { } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)
            ? t
            : DateTimeOffset.UtcNow;

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
}
