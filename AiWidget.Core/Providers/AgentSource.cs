namespace AiWidget.Core.Providers;

/// <summary>
/// Everything the widget learns about one agent. Events are raised on background threads;
/// subscribers marshal to the UI thread themselves.
/// </summary>
public abstract class AgentSource
{
    public abstract AgentKind Kind { get; }

    /// <summary>All known sessions (active and finished), newest first.</summary>
    public event Action<IReadOnlyList<SessionInfo>>? SessionsChanged;

    /// <summary>A session finished a turn. Arguments: the session, how long the turn took.</summary>
    public event Action<SessionInfo, TimeSpan?>? Completed;

    /// <summary>A session started waiting for the user (permission prompt etc).</summary>
    public event Action<SessionInfo>? WaitingStarted;

    /// <summary>A tool call failed in this session (session id). Only for new activity, not history.</summary>
    public event Action<string>? ToolFailed;

    /// <summary>
    /// Current tool and context size per session id, for agents whose sessions don't carry them
    /// (<see cref="SessionInfo.Tool"/>, <see cref="SessionInfo.ContextTokens"/>).
    /// </summary>
    public event Action<IReadOnlyDictionary<string, SessionActivity>>? ActivityChanged;

    /// <summary>A session just started a command worth a scene (commit, push). Only for new activity, not history.</summary>
    public event Action<string, CommandKind>? CommandStarted;

    /// <summary>Model per session id, for agents whose sessions don't carry it (<see cref="SessionInfo.Model"/>).</summary>
    public event Action<IReadOnlyDictionary<string, string>>? ModelsChanged;

    public event Action<LimitsSnapshot>? LimitsUpdated;

    /// <summary>Today's token totals.</summary>
    public event Action<TokenUsage>? TokensUpdated;

    /// <summary>Asks for fresh limits now, where the agent's limits come from a request (default: nothing to do).</summary>
    public virtual void RequestLimitsRefresh() { }

    /// <summary>Watches the agent until cancelled.</summary>
    public abstract Task RunAsync(CancellationToken ct);

    protected void OnSessionsChanged(IReadOnlyList<SessionInfo> sessions) => SessionsChanged?.Invoke(sessions);
    protected void OnCompleted(SessionInfo session, TimeSpan? duration) => Completed?.Invoke(session, duration);
    protected void OnWaitingStarted(SessionInfo session) => WaitingStarted?.Invoke(session);
    protected void OnToolFailed(string sessionId) => ToolFailed?.Invoke(sessionId);
    protected void OnActivityChanged(IReadOnlyDictionary<string, SessionActivity> activity) => ActivityChanged?.Invoke(activity);
    protected void OnCommandStarted(string sessionId, CommandKind kind) => CommandStarted?.Invoke(sessionId, kind);
    protected void OnModelsChanged(IReadOnlyDictionary<string, string> models) => ModelsChanged?.Invoke(models);
    protected void OnLimitsUpdated(LimitsSnapshot limits) => LimitsUpdated?.Invoke(limits);
    protected void OnTokensUpdated(TokenUsage tokens) => TokensUpdated?.Invoke(tokens);

    /// <summary>Runs several loops side by side, each on its own thread-pool task, until all end.</summary>
    protected static Task RunAll(CancellationToken ct, params Func<CancellationToken, Task>[] loops) =>
        Task.WhenAll(loops.Select(loop => Task.Run(() => loop(ct), ct)));
}
