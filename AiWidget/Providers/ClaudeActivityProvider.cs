using System.Text.Json;

namespace AiWidget.Providers;

/// <summary>
/// Follows the transcripts of Claude Code sessions that are mid-turn (~/.claude/projects/&lt;project&gt;/&lt;session&gt;.jsonl)
/// to tell which tool each one is using and when a tool call fails. Only active sessions are read, once a second.
/// </summary>
public sealed class ClaudeActivityProvider
{
    private static readonly string ProjectsRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");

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
    private Dictionary<string, ToolState> _published = new();
    private readonly Dictionary<string, string> _lastMessage = new(StringComparer.OrdinalIgnoreCase);
    private volatile string[] _active = [];

    /// <summary>Current tool per active session id.</summary>
    public event Action<IReadOnlyDictionary<string, ToolState>>? Changed;

    /// <summary>A tool call failed in this session (only for new lines, not history).</summary>
    public event Action<string>? ToolFailed;

    /// <summary>Sessions that are working or waiting right now; others are not read.</summary>
    public void SetActive(IEnumerable<string> sessionIds) => _active = sessionIds.ToArray();

    public async Task RunAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        do
        {
            try { Poll(); } catch { /* keep polling */ }
        }
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
    }

    private void Poll()
    {
        var active = _active;
        var paths = new List<string>();
        foreach (var id in active)
        {
            if (FindTranscript(id) is not { } path) continue;
            paths.Add(path);
            long length;
            try { length = new FileInfo(path).Length; } catch { continue; }
            try { _tailer.Read(path, length, (_, line, initial) => OnLine(id, line, initial)); } catch { }
        }

        var keep = new HashSet<string>(active, StringComparer.OrdinalIgnoreCase);
        foreach (var id in _tools.Keys.Where(k => !keep.Contains(k)).ToList()) _tools.Remove(id);
        foreach (var id in _paths.Keys.Where(k => !keep.Contains(k)).ToList()) _paths.Remove(id);
        foreach (var id in _lastMessage.Keys.Where(k => !keep.Contains(k)).ToList()) _lastMessage.Remove(id);
        // Forgetting the offset means a session that becomes active again is re-read from its recent tail.
        _tailer.Forget(paths);

        if (_tools.Count != _published.Count || _tools.Any(kv => !_published.TryGetValue(kv.Key, out var v) || v != kv.Value))
        {
            _published = new Dictionary<string, ToolState>(_tools, StringComparer.OrdinalIgnoreCase);
            Changed?.Invoke(_published);
        }
    }

    private string? FindTranscript(string sessionId)
    {
        if (_paths.TryGetValue(sessionId, out var known) && File.Exists(known)) return known;
        if (!Directory.Exists(ProjectsRoot)) return null;
        foreach (var dir in Directory.EnumerateDirectories(ProjectsRoot))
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
            if (!doc.RootElement.TryGetProperty("message", out var msg)
                || !msg.TryGetProperty("content", out var content)
                || content.ValueKind != JsonValueKind.Array) return;

            // The latest step wins: a tool call shows its prop, plain text or thinking puts the paws back on the keyboard.
            var tool = ToolKind.None;
            var agents = 0;
            foreach (var block in content.EnumerateArray())
            {
                if (block.ValueKind != JsonValueKind.Object) continue;
                if (!block.TryGetProperty("type", out var t) || t.GetString() != "tool_use") continue;
                tool = Tools.FromClaude(block.TryGetProperty("name", out var n) ? n.GetString() : null);
                if (tool == ToolKind.Agent) agents++;
            }

            // Each content block of one response is logged as its own line with the same message id:
            // parallel sub-agents arrive as several lines, so keep counting while the id stays the same.
            var messageId = msg.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
            var sameMessage = messageId is not null && _lastMessage.TryGetValue(sessionId, out var last) && last == messageId;
            if (messageId is not null) _lastMessage[sessionId] = messageId;
            if (tool == ToolKind.Agent && sameMessage && _tools.TryGetValue(sessionId, out var prev) && prev.Kind == ToolKind.Agent)
                agents += prev.Helpers;

            _tools[sessionId] = new ToolState(tool, tool == ToolKind.Agent ? agents : 0);
        }
        catch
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
