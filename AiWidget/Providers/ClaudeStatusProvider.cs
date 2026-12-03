using System.Text.Json;

namespace AiWidget.Providers;

/// <summary>
/// Reads per-session status files written by aiw-hook (Claude Code hooks)
/// from %LOCALAPPDATA%\AiWidget\claude.
/// </summary>
public sealed class ClaudeStatusProvider
{
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan DeleteAfter = TimeSpan.FromDays(2);

    public static string StatusDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AiWidget", "claude");

    private Dictionary<string, string> _lastStates = new();
    private bool _initialized;

    /// <summary>All known sessions (active and finished), newest first.</summary>
    public event Action<IReadOnlyList<SessionInfo>>? SessionsChanged;

    /// <summary>A session finished a turn. Arguments: session, how long the turn took.</summary>
    public event Action<SessionInfo, TimeSpan?>? Completed;

    /// <summary>A session started waiting for the user (permission prompt etc).</summary>
    public event Action<SessionInfo>? WaitingStarted;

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
        Directory.CreateDirectory(StatusDir);
        var now = DateTimeOffset.UtcNow;
        var current = new Dictionary<string, string>();
        var sessions = new List<SessionInfo>();

        foreach (var file in Directory.EnumerateFiles(StatusDir, "*.json"))
        {
            if (!TryRead(file, out var f)) continue;

            if (now - f.Ts > DeleteAfter)
            {
                try { File.Delete(file); } catch { }
                continue;
            }

            var state = f.State;
            if (state is "working" or "waiting" && now - f.Ts > StaleAfter) state = "idle";

            var id = Path.GetFileNameWithoutExtension(file);
            current[id] = state;

            var status = state switch
            {
                "working" => AgentStatus.Working,
                "waiting" => AgentStatus.Waiting,
                _ => AgentStatus.Idle,
            };
            var session = new SessionInfo(id, Fmt.ProjectName(f.Cwd), status, f.Started, f.Ts, f.Pids,
                string.IsNullOrEmpty(f.Message) ? null : f.Message);
            sessions.Add(session);

            if (!_initialized) continue;
            _lastStates.TryGetValue(id, out var prev);

            if (state == "done" && prev is "working" or "waiting")
                Completed?.Invoke(session, f.Started is { } s ? f.Ts - s : null);
            else if (state == "waiting" && prev != "waiting")
                WaitingStarted?.Invoke(session);
        }

        _lastStates = current;
        _initialized = true;
        SessionsChanged?.Invoke(sessions.OrderByDescending(s => s.Updated).ToList());
    }

    private readonly record struct StatusFile(string State, string Cwd, string Message, DateTimeOffset Ts, DateTimeOffset? Started, int[] Pids);

    private static bool TryRead(string file, out StatusFile result)
    {
        result = default;
        try
        {
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(fs);
            var r = doc.RootElement;
            var state = r.GetProperty("state").GetString() ?? "";
            if (state.Length == 0) return false;

            DateTimeOffset? started = r.TryGetProperty("started", out var st) && st.ValueKind == JsonValueKind.Number && st.GetInt64() > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(st.GetInt64())
                : null;
            var pids = r.TryGetProperty("pids", out var a) && a.ValueKind == JsonValueKind.Array
                ? a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetInt32()).ToArray()
                : [];

            result = new StatusFile(
                state,
                r.TryGetProperty("cwd", out var c) ? c.GetString() ?? "" : "",
                r.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "",
                DateTimeOffset.FromUnixTimeMilliseconds(r.GetProperty("ts").GetInt64()),
                started,
                pids);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
