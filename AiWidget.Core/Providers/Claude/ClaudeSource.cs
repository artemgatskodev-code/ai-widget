namespace AiWidget.Core.Providers.Claude;

/// <summary>
/// Claude Code, pieced together from four sources: the hook's status files (sessions and transitions),
/// the transcripts of active sessions (current tool, failures), all of today's transcripts (tokens, models)
/// and the OAuth usage endpoint (limits).
/// </summary>
public sealed class ClaudeSource : AgentSource, IDisposable
{
    private readonly ClaudeStatusReader _status = new();
    private readonly ClaudeActivityTracker _activity = new();
    private readonly ClaudeTranscriptStats _stats = new();
    private readonly ClaudeUsageClient _usage = new();

    public ClaudeSource()
    {
        _status.SessionsChanged += sessions =>
        {
            // Only sessions mid-turn have a tool worth following.
            _activity.SetActive(sessions.Where(s => s.IsActive).Select(s => s.Id));
            OnSessionsChanged(sessions);
        };
        _status.Completed += OnCompleted;
        _status.WaitingStarted += OnWaitingStarted;
        _activity.Changed += OnActivityChanged;
        _activity.CommandStarted += OnCommandStarted;
        _activity.ToolFailed += OnToolFailed;
        _stats.TokensUpdated += OnTokensUpdated;
        _stats.ModelsUpdated += OnModelsChanged;
        _usage.Updated += OnLimitsUpdated;
    }

    public override AgentKind Kind => AgentKind.Claude;

    public override void RequestLimitsRefresh() => _usage.RequestRefresh();

    public override Task RunAsync(CancellationToken ct) =>
        RunAll(ct, _status.RunAsync, _usage.RunAsync, _stats.RunAsync, _activity.RunAsync);

    public void Dispose() => _usage.Dispose();
}
