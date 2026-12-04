using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace AiWidget.ViewModels;

/// <summary>
/// One agent (Claude or Codex): its sessions, limits and tokens for the hover card, and the tiles on the plate
/// (see AgentViewModel.Pets.cs).
/// </summary>
public sealed partial class AgentViewModel : ObservableObject
{
    private IReadOnlyList<SessionInfo> _sessions = [];
    private IReadOnlyDictionary<string, string> _models = new Dictionary<string, string>();
    private AgentStatus _status;
    private string? _project;

    private bool _hasUnseenDone;
    private string? _doneProject;
    private DateTimeOffset? _doneAt;
    private TimeSpan? _doneDuration;
    private string? _lastDoneSessionId;

    private string? _plan;
    private string _limitsNote = "loading…";
    private bool _limitsStale;
    private DateTimeOffset? _limitsUpdatedAt;
    private LimitLevel _limitLevel;
    private TokenUsage? _tokens;

    public AgentViewModel(AgentKind kind, AgentLook look)
    {
        Kind = kind;
        Name = look.Name;
        Glyph = look.Glyph;
        AccentColor = look.Accent;
        Accent = new ImmutableSolidColorBrush(look.Accent);
        GlyphFill = look.FilledGlyph ? Accent : Brushes.Transparent;
        UpdatePets();
    }

    public AgentKind Kind { get; }
    public string Name { get; }
    public Geometry Glyph { get; }
    public Color AccentColor { get; }
    public IBrush Accent { get; }
    public IBrush GlyphFill { get; }

    /// <summary>A divider above this agent's section in the hover card (all but the first).</summary>
    public bool ShowDivider { get; set; }

    public ObservableCollection<LimitRowViewModel> Limits { get; } = new();
    public ObservableCollection<SessionRowViewModel> ActiveSessions { get; } = new();

    public IReadOnlyList<SessionInfo> Sessions => _sessions;

    // ---- status ----

    public AgentStatus Status
    {
        get => _status;
        private set
        {
            if (!Set(ref _status, value)) return;
            if (value == AgentStatus.Working) HasUnseenDone = false;
            RaiseStatus();
        }
    }

    public string? Project
    {
        get => _project;
        private set { if (Set(ref _project, value)) RaiseStatus(); }
    }

    /// <summary>A turn finished and the user hasn't looked at the widget since.</summary>
    public bool HasUnseenDone
    {
        get => _hasUnseenDone;
        set
        {
            if (!Set(ref _hasUnseenDone, value)) return;
            if (!value) _doneSessions.Clear();
            RaiseStatus();
            UpdatePets();
        }
    }

    public Indicator Indicator => Status switch
    {
        AgentStatus.Working => Indicator.Working,
        AgentStatus.Waiting => Indicator.Waiting,
        _ when HasUnseenDone => Indicator.Done,
        _ => Indicator.Idle,
    };

    public string StatusText
    {
        get
        {
            var where = string.IsNullOrEmpty(Project) ? "" : $" · {Project}";
            return Indicator switch
            {
                Indicator.Working => $"working{where}",
                Indicator.Waiting => $"needs permission{where}",
                Indicator.Done => "done"
                                  + (string.IsNullOrEmpty(_doneProject) ? "" : $" · {_doneProject}")
                                  + (_doneDuration is { } d ? $" in {Fmt.Elapsed(d)}" : "")
                                  + (_doneAt is { } at ? $" ({Fmt.Ago(at)})" : ""),
                _ => "idle",
            };
        }
    }

    public string Tooltip => $"{Name}: {StatusText}";

    public int ActiveCount => ActiveSessions.Count;
    public bool ShowCount => ActiveSessions.Count > 1;

    /// <summary>The single status line is only for when nothing runs; running sessions have their own rows.</summary>
    public bool ShowStatusLine => ActiveSessions.Count == 0;

    public void ApplySessions(IReadOnlyList<SessionInfo> sessions)
    {
        _sessions = sessions;

        var active = sessions
            .Where(s => s.IsActive)
            .OrderBy(s => s.Status == AgentStatus.Waiting ? 0 : 1)
            .ThenByDescending(s => s.Updated)
            .ToList();

        // Update rows in place so the card doesn't flicker.
        for (var i = 0; i < active.Count; i++)
        {
            var model = active[i].Model ?? _models.GetValueOrDefault(active[i].Id);
            if (i < ActiveSessions.Count) ActiveSessions[i].Update(active[i], model);
            else ActiveSessions.Add(new SessionRowViewModel(active[i], model));
        }
        while (ActiveSessions.Count > active.Count) ActiveSessions.RemoveAt(ActiveSessions.Count - 1);
        Raise(nameof(ActiveCount), nameof(ShowCount), nameof(ShowStatusLine));

        var top = active.FirstOrDefault();
        Status = top?.Status ?? AgentStatus.Idle;
        Project = string.IsNullOrEmpty(top?.Project) ? null : top.Project;
        CheckCompaction();
        UpdatePets();
    }

    /// <summary>Models by session id, for agents whose session status doesn't carry the model (Claude).</summary>
    public void ApplyModels(IReadOnlyDictionary<string, string> models)
    {
        _models = models;
        ApplySessions(_sessions);
    }

    /// <summary>The session a click should jump to: waiting → working → the one that just finished → latest.</summary>
    public SessionInfo? FocusTarget() =>
        _sessions.FirstOrDefault(s => s.Status == AgentStatus.Waiting)
        ?? _sessions.FirstOrDefault(s => s.Status == AgentStatus.Working)
        ?? (HasUnseenDone && _lastDoneSessionId is not null ? _sessions.FirstOrDefault(s => s.Id == _lastDoneSessionId) : null)
        ?? _sessions.FirstOrDefault();

    public void MarkDone(SessionInfo session, TimeSpan? duration)
    {
        _doneProject = string.IsNullOrEmpty(session.Project) ? null : session.Project;
        _doneAt = DateTimeOffset.Now;
        _doneDuration = duration;
        _lastDoneSessionId = session.Id;
        _doneSessions.RemoveAll(s => s.Id == session.Id);
        _doneSessions.Add(session with { Status = AgentStatus.Idle });
        HasUnseenDone = true;
        UpdatePets();
        RaiseStatus();
    }

    public void Acknowledge() => HasUnseenDone = false;

    private void RaiseStatus() => Raise(nameof(Indicator), nameof(StatusText), nameof(Tooltip));

    // ---- limits ----

    public string? Plan
    {
        get => _plan;
        private set { if (Set(ref _plan, value)) Raise(nameof(Title), nameof(HasPlan)); }
    }

    public bool HasPlan => !string.IsNullOrEmpty(Plan);

    public string Title => string.IsNullOrEmpty(Plan) ? Name : $"{Name} · {Plan}";

    public bool HasLimits => Limits.Count > 0;

    public bool LimitsStale
    {
        get => _limitsStale;
        private set => Set(ref _limitsStale, value);
    }

    /// <summary>How close the tightest limit window is to running out.</summary>
    public LimitLevel LimitLevel
    {
        get => _limitLevel;
        private set
        {
            var was = _limitLevel;
            if (!Set(ref _limitLevel, value)) return;
            UpdatePets();
            // A limit window rolled over after running low: let the mascots cheer.
            if (was != LimitLevel.Normal && value == LimitLevel.Normal)
                foreach (var p in Pets) p.RaiseLimitsRestored();
        }
    }

    public string LimitsFooter
    {
        get
        {
            var parts = new List<string>();
            if (_limitsUpdatedAt is { } t) parts.Add($"updated {Fmt.Ago(t)}");
            if (!string.IsNullOrEmpty(_limitsNote)) parts.Add(_limitsNote);
            return string.Join(" · ", parts);
        }
    }

    /// <summary>"2m ago": when the limits were last read (details in the tooltip).</summary>
    public string LimitsAge => _limitsUpdatedAt is { } t ? Fmt.Ago(t) : "";

    public string? LimitsNote => string.IsNullOrEmpty(_limitsNote) ? null : _limitsNote;

    public void ApplyLimits(LimitsSnapshot snap)
    {
        Plan = snap.Plan;
        _limitsNote = snap.Note ?? "";
        _limitsUpdatedAt = snap.UpdatedAt;
        LimitsStale = snap.Stale;

        for (var i = 0; i < snap.Windows.Count; i++)
        {
            var w = snap.Windows[i];
            if (i < Limits.Count) Limits[i].Update(w);
            else Limits.Add(new LimitRowViewModel(w));
        }
        while (Limits.Count > snap.Windows.Count) Limits.RemoveAt(Limits.Count - 1);

        UpdateLimitLevel();
        Raise(nameof(LimitsFooter), nameof(LimitsAge), nameof(LimitsNote), nameof(HasLimits));
    }

    private void UpdateLimitLevel() => LimitLevel = LimitThresholds.LevelOf(Limits.Select(l => l.Window));

    // ---- tokens ----

    public bool HasTokens => _tokens is { Total: > 0 };

    public string TokensShort => _tokens is { Total: > 0 } t ? Fmt.Tokens(t.Total) : "";

    public string TokensText => _tokens is { Total: > 0 } t ? $"Today: {Fmt.Tokens(t.Total)} tokens" : "";

    public string TokensDetail => _tokens is { Total: > 0 } t
        ? $"input {Fmt.Tokens(t.Input + t.CacheWrite)} · cache {Fmt.Tokens(t.CacheRead)} · output {Fmt.Tokens(t.Output)}"
        : "";

    public void ApplyTokens(TokenUsage tokens)
    {
        _tokens = tokens;
        Raise(nameof(HasTokens), nameof(TokensText), nameof(TokensDetail), nameof(TokensShort));
        UpdatePets(); // the paper stack
    }

    // ---- clock ----

    /// <summary>Re-evaluates relative times: running timers every call, "in 1h 12m" / "2m ago" only when <paramref name="full"/>.</summary>
    public void Tick(bool full)
    {
        foreach (var s in ActiveSessions) s.Tick();
        if (!full) return;
        UpdatePets(); // coffee after a long run
        foreach (var row in Limits) row.Tick();
        UpdateLimitLevel();
        Raise(nameof(LimitsFooter), nameof(LimitsAge), nameof(StatusText), nameof(Tooltip));
    }
}
