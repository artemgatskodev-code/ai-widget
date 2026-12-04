namespace AiWidget.Core.Providers.Claude;

/// <summary>
/// Reads the per-session status files aiw-hook writes from Claude Code's hooks (&lt;data dir&gt;/claude/*.json)
/// and reports the sessions and their transitions (finished a turn, started waiting).
/// </summary>
internal sealed class ClaudeStatusReader : PollingLoop
{
    /// <summary>A hook that hasn't fired for this long while "working" means the session died mid-turn.</summary>
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(30);

    /// <summary>Status files older than this are removed.</summary>
    private static readonly TimeSpan DeleteAfter = TimeSpan.FromDays(2);

    private static readonly string StatusDir = AppPaths.AgentDir("claude");

    private Dictionary<string, string> _lastStates = new();
    private bool _initialized;

    public event Action<IReadOnlyList<SessionInfo>>? SessionsChanged;
    public event Action<SessionInfo, TimeSpan?>? Completed;
    public event Action<SessionInfo>? WaitingStarted;

    protected override TimeSpan Interval => TimeSpan.FromSeconds(1);

    protected override void Poll()
    {
        Directory.CreateDirectory(StatusDir);
        var now = DateTimeOffset.UtcNow;
        var states = new Dictionary<string, string>();
        var sessions = new List<SessionInfo>();

        foreach (var path in Directory.EnumerateFiles(StatusDir, "*.json"))
        {
            if (SessionStatusFile.TryRead(path) is not { } file) continue;

            if (now - file.Updated > DeleteAfter)
            {
                TryDelete(path);
                continue;
            }

            var state = HookState.IsActive(file.State) && now - file.Updated > StaleAfter ? "idle" : file.State;
            var id = SessionStatusFile.SessionIdOf(path);
            states[id] = state;

            var session = new SessionInfo(id, Fmt.ProjectName(file.Cwd), StatusOf(state), file.StartedAt, file.Updated,
                file.Pids, string.IsNullOrEmpty(file.Message) ? null : file.Message);
            sessions.Add(session);

            // The first pass only learns the current states: nothing "just happened" yet.
            if (_initialized) ReportTransition(session, _lastStates.GetValueOrDefault(id), state, file);
        }

        _lastStates = states;
        _initialized = true;
        SessionsChanged?.Invoke(sessions.OrderByDescending(s => s.Updated).ToList());
    }

    private void ReportTransition(SessionInfo session, string? previous, string state, SessionStatusFile file)
    {
        if (state == HookState.Done && HookState.IsActive(previous))
            Completed?.Invoke(session, file.StartedAt is { } started ? file.Updated - started : null);
        else if (state == HookState.Waiting && previous != HookState.Waiting)
            WaitingStarted?.Invoke(session);
    }

    private static AgentStatus StatusOf(string state) => state switch
    {
        HookState.Working => AgentStatus.Working,
        HookState.Waiting => AgentStatus.Waiting,
        _ => AgentStatus.Idle,
    };

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
