using System.Text.Json;

namespace AiWidget.Core.Providers.Claude;

/// <summary>
/// Follows the transcripts of Claude Code sessions that are mid-turn (~/.claude/projects/&lt;project&gt;/&lt;session&gt;.jsonl)
/// to tell which tool each one is using and when a tool call fails. Only active sessions are read, once a second.
/// </summary>
internal sealed class ClaudeActivityTracker : PollingLoop
{
    private static readonly byte[] KToolResult = "\"tool_result\""u8.ToArray();
    private static readonly byte[] KIsErrorTrue = "\"is_error\":true"u8.ToArray();
    private static readonly byte[] KAssistant = "\"type\":\"assistant\""u8.ToArray();
    private static readonly byte[] KSidechain = "\"isSidechain\":true"u8.ToArray();

    // A refused permission or a user interrupt is reported as an error too, but it isn't one.
    private static readonly byte[][] NotRealErrors =
    [
        "doesn't want to proceed"u8.ToArray(),
        "doesn't want to take this action"u8.ToArray(),
        "was rejected"u8.ToArray(),
        "interrupted by user"u8.ToArray(),
    ];

    private readonly JsonlTailer _tailer = new(maxInitialRead: 256 * 1024);
    private readonly Dictionary<string, string> _paths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ToolState> _tools = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _context = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _lastMessage = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, SessionActivity> _published = new();
    private volatile string[] _active = [];

    /// <summary>Current tool and context size per active session id.</summary>
    public event Action<IReadOnlyDictionary<string, SessionActivity>>? Changed;

    /// <summary>A tool call failed in this session (only for new lines, not history).</summary>
    public event Action<string>? ToolFailed;

    /// <summary>A commit or push started in this session (only for new lines, not history).</summary>
    public event Action<string, CommandKind>? CommandStarted;

    protected override TimeSpan Interval => TimeSpan.FromSeconds(1);

    /// <summary>Sessions that are working or waiting right now; others are not read. Called from any thread.</summary>
    public void SetActive(IEnumerable<string> sessionIds) => _active = sessionIds.ToArray();

    protected override void Poll()
    {
        var active = _active;
        var paths = new List<string>();
        foreach (var id in active)
        {
            if (FindTranscript(id) is not { } path) continue;
            paths.Add(path);
            try
            {
                _tailer.Read(path, new FileInfo(path).Length, (_, line, initial) => OnLine(id, line, initial));
            }
            catch (IOException) { } // being written or rotated: next time
        }

        var keep = new HashSet<string>(active, StringComparer.OrdinalIgnoreCase);
        RemoveExcept(_tools, keep);
        RemoveExcept(_context, keep);
        RemoveExcept(_paths, keep);
        RemoveExcept(_lastMessage, keep);
        // Forgetting the offset means a session that becomes active again is re-read from its recent tail.
        _tailer.Forget(paths);

        var now = new Dictionary<string, SessionActivity>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in _tools.Keys.Union(_context.Keys, StringComparer.OrdinalIgnoreCase))
            now[id] = new SessionActivity(_tools.GetValueOrDefault(id, ToolState.None), _context.GetValueOrDefault(id));
        if (now.Count != _published.Count || now.Any(kv => !_published.TryGetValue(kv.Key, out var v) || v != kv.Value))
        {
            _published = now;
            Changed?.Invoke(_published);
        }
    }

    private static void RemoveExcept<T>(Dictionary<string, T> map, HashSet<string> keep)
    {
        foreach (var id in map.Keys.Where(k => !keep.Contains(k)).ToList()) map.Remove(id);
    }

    private string? FindTranscript(string sessionId)
    {
        if (_paths.TryGetValue(sessionId, out var known) && File.Exists(known)) return known;
        if (!Directory.Exists(AppPaths.ClaudeProjects)) return null;
        foreach (var dir in Directory.EnumerateDirectories(AppPaths.ClaudeProjects))
        {
            var path = Path.Combine(dir, sessionId + ".jsonl");
            if (!File.Exists(path)) continue;
            _paths[sessionId] = path;
            return path;
        }
        return null;
    }

    private void OnLine(string sessionId, ReadOnlySpan<byte> line, bool initial)
    {
        if (line.IndexOf(KSidechain) >= 0) return; // a sub-agent's own steps (older transcripts keep them inline)

        if (line.IndexOf(KToolResult) >= 0)
        {
            if (!initial && line.IndexOf(KIsErrorTrue) >= 0 && !IsNotRealError(line))
                ToolFailed?.Invoke(sessionId);
            return;
        }

        if (line.IndexOf(KAssistant) < 0) return;
        try
        {
            var reader = new Utf8JsonReader(line);
            using var doc = JsonDocument.ParseValue(ref reader);
            if (!doc.RootElement.TryGetObject("message", out var msg)) return;

            // How full the context is: everything the request sent in.
            if (msg.TryGetObject("usage", out var u))
            {
                var context = u.Long("input_tokens") + u.Long("cache_read_input_tokens") + u.Long("cache_creation_input_tokens");
                if (context > 0) _context[sessionId] = context;
            }
            if (!msg.TryGetArray("content", out var content)) return;

            // The latest step wins: a tool call shows its prop, plain text or thinking puts the paws back on the keyboard.
            var tool = ToolKind.None;
            var command = CommandKind.Other;
            var agents = 0;
            foreach (var block in content.EnumerateArray())
            {
                if (block.Str("type") != "tool_use") continue;
                tool = ToolClassifier.FromClaude(block.Str("name"));
                command = tool == ToolKind.Shell && block.TryGetObject("input", out var input)
                    ? ToolClassifier.CommandOf(input.Str("command"))
                    : CommandKind.Other;
                if (tool == ToolKind.Agent) agents++;
                if (!initial && command is CommandKind.Commit or CommandKind.Push) CommandStarted?.Invoke(sessionId, command);
            }

            // Each content block of one response is logged as its own line with the same message id:
            // parallel sub-agents arrive as several lines, so keep counting while the id stays the same.
            var messageId = msg.Str("id");
            var sameMessage = messageId is not null && _lastMessage.TryGetValue(sessionId, out var last) && last == messageId;
            if (messageId is not null) _lastMessage[sessionId] = messageId;
            if (tool == ToolKind.Agent && sameMessage && _tools.TryGetValue(sessionId, out var prev) && prev.Kind == ToolKind.Agent)
                agents += prev.Helpers;

            _tools[sessionId] = new ToolState(tool, tool == ToolKind.Agent ? agents : 0, command);
        }
        catch (JsonException)
        {
            // malformed or partial line
        }
    }

    private static bool IsNotRealError(ReadOnlySpan<byte> line)
    {
        foreach (var marker in NotRealErrors)
            if (line.IndexOf(marker) >= 0) return true;
        return false;
    }
}
