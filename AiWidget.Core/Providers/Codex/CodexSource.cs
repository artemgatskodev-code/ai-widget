namespace AiWidget.Core.Providers.Codex;

/// <summary>
/// Codex: tails its rollout logs (&lt;codex home&gt;/sessions/YYYY/MM/DD/rollout-*.jsonl) for status, tools, limits and
/// tokens, and reads aiw-hook's status files for "waiting for approval", which the logs don't record.
/// </summary>
public sealed class CodexSource : AgentSource
{
    private const long MaxInitialRead = 4 * 1024 * 1024;

    /// <summary>Logs written within this window are followed; older ones are done.</summary>
    internal static readonly TimeSpan TrackWindow = TimeSpan.FromDays(2);

    private readonly Loop _loop;

    public CodexSource() => _loop = new Loop(this);

    public override AgentKind Kind => AgentKind.Codex;

    public override Task RunAsync(CancellationToken ct) => RunAll(ct, _loop.RunAsync);

    private sealed class Loop(CodexSource source) : PollingLoop, ICodexRolloutEvents
    {
        private static readonly string HookDir = AppPaths.AgentDir("codex");

        private readonly JsonlTailer _tailer = new(MaxInitialRead);
        private readonly CodexRolloutFiles _files = new();
        private readonly Dictionary<string, CodexRollout> _rollouts = new(StringComparer.OrdinalIgnoreCase);
        private HashSet<string> _waiting = new(StringComparer.OrdinalIgnoreCase);
        private bool _initialized;

        private DateTimeOffset _limitsTs = DateTimeOffset.MinValue;
        private LimitsSnapshot? _limits;
        private bool _limitsDirty;

        private DateOnly _day = DateOnly.FromDateTime(DateTime.Now);
        private TokenUsage _today = TokenUsage.Zero;
        private TokenUsage? _publishedTokens;

        protected override TimeSpan Interval => TimeSpan.FromSeconds(1.5);

        protected override void Poll()
        {
            var today = DateOnly.FromDateTime(DateTime.Now);
            if (today != _day)
            {
                _day = today;
                _today = TokenUsage.Zero;
            }

            ReadRollouts();

            var hooks = ReadHookStates();
            var nowUtc = DateTime.UtcNow;
            var sessions = _rollouts.Values
                .Select(r => r.ToSession(nowUtc, r.ThreadId is { } id ? hooks.GetValueOrDefault(id) : null))
                .OrderByDescending(s => s.Updated)
                .ToList();

            ReportNewApprovalPrompts(sessions);
            source.OnSessionsChanged(sessions);

            if (_limitsDirty && _limits is not null)
            {
                _limitsDirty = false;
                source.OnLimitsUpdated(_limits);
            }
            if (_today != _publishedTokens)
            {
                _publishedTokens = _today;
                source.OnTokensUpdated(_today);
            }
        }

        private void ReadRollouts()
        {
            var nowUtc = DateTime.UtcNow;
            var files = _files.Candidates(_rollouts.Keys)
                .Select(path => new FileInfo(path))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToList();

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < files.Count; i++)
            {
                var info = files[i];
                // Recent files are followed for status; the newest one is always read so limits show
                // even if Codex hasn't been used for a while.
                if (i > 0 && nowUtc - info.LastWriteTimeUtc > TrackWindow) continue;

                var path = info.FullName;
                seen.Add(path);
                if (!_rollouts.TryGetValue(path, out var rollout)) _rollouts[path] = rollout = new CodexRollout(path);
                rollout.LastWriteUtc = info.LastWriteTimeUtc;

                try
                {
                    if (!_tailer.IsTracked(path)) rollout.StartedMidFile = info.Length > MaxInitialRead;
                    _tailer.Read(path, info.Length, (_, line, initial) => rollout.ProcessLine(line, initial, this));
                }
                catch (IOException) { } // being written or rotated: next time
            }

            foreach (var key in _rollouts.Keys.Where(k => !seen.Contains(k)).ToList()) _rollouts.Remove(key);
            _tailer.Forget(seen);
        }

        /// <summary>New approval prompts → notification (not for the ones already there at start).</summary>
        private void ReportNewApprovalPrompts(List<SessionInfo> sessions)
        {
            var waiting = sessions.Where(s => s.Status == AgentStatus.Waiting).ToList();
            if (_initialized)
                foreach (var s in waiting.Where(s => !_waiting.Contains(s.Id)))
                    source.OnWaitingStarted(s);
            _waiting = waiting.Select(s => s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _initialized = true;
        }

        /// <summary>The hook's status files by thread id; files older than <see cref="TrackWindow"/> are removed.</summary>
        private static Dictionary<string, SessionStatusFile> ReadHookStates()
        {
            var result = new Dictionary<string, SessionStatusFile>(StringComparer.OrdinalIgnoreCase);
            if (!Directory.Exists(HookDir)) return result;
            foreach (var path in Directory.EnumerateFiles(HookDir, "*.json"))
            {
                if (SessionStatusFile.TryRead(path) is not { } file) continue;
                if (DateTimeOffset.UtcNow - file.Updated > TrackWindow)
                {
                    try { File.Delete(path); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                    continue;
                }
                result[SessionStatusFile.SessionIdOf(path)] = file;
            }
            return result;
        }

        // ---- ICodexRolloutEvents: called while reading, on this loop's thread ----

        public void TurnCompleted(SessionInfo session, TimeSpan? duration) => source.OnCompleted(session, duration);

        public void ToolFailed(string rolloutPath) => source.OnToolFailed(rolloutPath);

        public void CommandStarted(string rolloutPath, CommandKind kind) => source.OnCommandStarted(rolloutPath, kind);

        public void RateLimits(LimitsSnapshot limits, DateTimeOffset ts)
        {
            // Lines from several logs arrive out of order: keep the newest.
            if (ts < _limitsTs) return;
            _limitsTs = ts;
            _limits = limits;
            _limitsDirty = true;
        }

        public void TokensUsed(TokenUsage delta, DateTimeOffset ts)
        {
            if (DateOnly.FromDateTime(ts.LocalDateTime) == _day) _today += delta;
        }
    }
}
