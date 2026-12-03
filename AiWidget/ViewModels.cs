using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace AiWidget;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
}

/// <summary>What the tile shows.</summary>
public enum Indicator
{
    Idle,
    Working,
    Waiting,
    Done,
}

public enum LimitLevel
{
    Normal,
    Low,
    Critical,
}

public sealed class AgentViewModel : ObservableObject
{
    public const double LowThreshold = 20;
    public const double CriticalThreshold = 5;

    public AgentViewModel(AgentKind kind, string name, Geometry glyph, Color accent, bool filledGlyph)
    {
        Kind = kind;
        Name = name;
        Glyph = glyph;
        AccentColor = accent;
        Accent = new ImmutableSolidColorBrush(accent);
        GlyphFill = filledGlyph ? Accent : Brushes.Transparent;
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

    private IReadOnlyList<SessionInfo> _sessions = [];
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

    public IReadOnlyList<SessionInfo> Sessions => _sessions;

    public AgentStatus Status
    {
        get => _status;
        private set
        {
            if (!Set(ref _status, value)) return;
            if (value == AgentStatus.Working) HasUnseenDone = false;
            RaiseDerived();
        }
    }

    public string? Project
    {
        get => _project;
        private set { if (Set(ref _project, value)) RaiseDerived(); }
    }

    public bool HasUnseenDone
    {
        get => _hasUnseenDone;
        set
        {
            if (!Set(ref _hasUnseenDone, value)) return;
            if (!value) _doneSessions.Clear();
            RaiseDerived();
            UpdatePets();
        }
    }

    private bool _useMascot;

    /// <summary>Show the animated mascot instead of the plain glyph (a view setting shared by all tiles).</summary>
    public bool UseMascot
    {
        get => _useMascot;
        set { if (Set(ref _useMascot, value)) UpdatePets(); }
    }

    public int ActiveCount => ActiveSessions.Count;
    public bool ShowCount => ActiveSessions.Count > 1;

    public string? Plan
    {
        get => _plan;
        private set { if (Set(ref _plan, value)) { Raise(nameof(Title)); Raise(nameof(HasPlan)); } }
    }

    public string Title => string.IsNullOrEmpty(Plan) ? Name : $"{Name} · {Plan}";

    public bool LimitsStale
    {
        get => _limitsStale;
        private set => Set(ref _limitsStale, value);
    }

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
            if (_limitsUpdatedAt is { } t) parts.Add($"updated {Ago(t)}");
            if (!string.IsNullOrEmpty(_limitsNote)) parts.Add(_limitsNote);
            return string.Join(" · ", parts);
        }
    }

    public bool HasTokens => _tokens is { Total: > 0 };

    public bool HasPlan => !string.IsNullOrEmpty(Plan);

    public bool HasLimits => Limits.Count > 0;

    /// <summary>The single status line is only for when nothing runs; running sessions have their own rows.</summary>
    public bool ShowStatusLine => ActiveSessions.Count == 0;

    public string TokensShort => _tokens is { Total: > 0 } t ? Fmt.Tokens(t.Total) : "";

    /// <summary>"2m ago": when the limits were last read (details in the tooltip).</summary>
    public string LimitsAge => _limitsUpdatedAt is { } t ? Ago(t) : "";

    public string? LimitsNote => string.IsNullOrEmpty(_limitsNote) ? null : _limitsNote;

    public string TokensText => _tokens is not { Total: > 0 } t
        ? ""
        : $"Today: {Fmt.Tokens(t.Total)} tokens";

    public string TokensDetail => _tokens is not { Total: > 0 } t
        ? ""
        : $"input {Fmt.Tokens(t.Input + t.CacheWrite)} · cache {Fmt.Tokens(t.CacheRead)} · output {Fmt.Tokens(t.Output)}";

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
                                  + (_doneAt is { } at ? $" ({Ago(at)})" : ""),
                _ => "idle",
            };
        }
    }

    public string Tooltip => $"{Name}: {StatusText}";

    public void ApplySessions(IReadOnlyList<SessionInfo> sessions)
    {
        _sessions = sessions;

        var active = sessions
            .Where(s => s.Status != AgentStatus.Idle)
            .OrderBy(s => s.Status == AgentStatus.Waiting ? 0 : 1)
            .ThenByDescending(s => s.Updated)
            .ToList();

        // Update rows in place so the card doesn't flicker.
        for (var i = 0; i < active.Count; i++)
        {
            var model = active[i].Model ?? (_models.TryGetValue(active[i].Id, out var m) ? m : null);
            if (i < ActiveSessions.Count) ActiveSessions[i].Update(active[i], model);
            else ActiveSessions.Add(new SessionRowViewModel(active[i], model));
        }
        while (ActiveSessions.Count > active.Count) ActiveSessions.RemoveAt(ActiveSessions.Count - 1);
        Raise(nameof(ActiveCount));
        Raise(nameof(ShowCount));
        Raise(nameof(ShowStatusLine));

        var top = active.FirstOrDefault();
        Status = top?.Status ?? AgentStatus.Idle;
        Project = string.IsNullOrEmpty(top?.Project) ? null : top.Project;
        UpdatePets();
    }

    // ---- mascots: one per session on the plate ----

    public const int MaxPets = 3;

    /// <summary>A turn running this long gets a coffee mug.</summary>
    public static readonly TimeSpan CoffeeAfter = TimeSpan.FromMinutes(10);

    /// <summary>Tiles on the plate: one per active session (mascot mode, 2+ sessions), otherwise one for the whole agent.</summary>
    public ObservableCollection<PetViewModel> Pets { get; } = new();

    private IReadOnlyDictionary<string, ToolState> _tools = new Dictionary<string, ToolState>();
    private readonly List<SessionInfo> _doneSessions = new(); // finished and not yet seen, oldest first
    private bool _seasonal = true;

    /// <summary>Seasonal decorations on the mascots (hats, garland, snow).</summary>
    public bool Seasonal
    {
        get => _seasonal;
        set { if (Set(ref _seasonal, value)) UpdatePets(); }
    }

    /// <summary>Current tool per session id, for agents whose session status doesn't carry it (Claude).</summary>
    public void ApplyTools(IReadOnlyDictionary<string, ToolState> tools)
    {
        _tools = tools;
        UpdatePets();
    }

    /// <summary>A tool call failed in that session: the mascot showing it grumbles.</summary>
    public void NotifyToolFailed(string sessionId)
    {
        var pet = Pets.FirstOrDefault(p => string.Equals(p.SessionId, sessionId, StringComparison.OrdinalIgnoreCase))
                  ?? (Pets.Count == 1 && Pets[0].SessionId is null ? Pets[0] : null);
        pet?.RaiseToolFailed();
    }

    private ToolState ToolOf(SessionInfo? s) =>
        s is null || s.Status != AgentStatus.Working ? ToolState.None
        : s.Tool != ToolKind.None ? new ToolState(s.Tool, s.Tool == ToolKind.Agent ? 1 : 0)
        : _tools.TryGetValue(s.Id, out var t) ? t
        : ToolState.None;

    private static bool IsLong(SessionInfo? s) =>
        s is { Status: AgentStatus.Working, Started: { } st } && DateTimeOffset.Now - st >= CoffeeAfter;

    private void UpdatePets()
    {
        var entries = new List<(string Key, SessionInfo? Session, Indicator Indicator)>();
        if (UseMascot)
        {
            foreach (var s in _sessions.Where(s => s.Status != AgentStatus.Idle)
                         .OrderBy(s => s.Started ?? s.Updated).ThenBy(s => s.Id, StringComparer.Ordinal))
                entries.Add((s.Id, s, s.Status == AgentStatus.Waiting ? Indicator.Waiting : Indicator.Working));

            // Sessions that just finished keep their own (celebrating) mascots until seen.
            if (HasUnseenDone)
                foreach (var done in _doneSessions)
                    if (entries.All(e => e.Key != done.Id))
                        entries.Add((done.Id, done, Indicator.Done));
        }

        var extra = 0;
        if (entries.Count < 2)
        {
            // One tile for the whole agent: shows the most urgent session.
            var top = FocusTarget();
            entries = [("*", null, Indicator)];
            Sync(entries, extra, aggregateTop: top);
            return;
        }

        if (entries.Count > MaxPets)
        {
            // Too many: keep the ones that need attention, in their usual order.
            var keep = entries
                .Select((e, i) => (e, i))
                .OrderBy(x => x.e.Indicator switch { Indicator.Waiting => 0, Indicator.Done => 1, _ => 2 })
                .ThenBy(x => x.i)
                .Take(MaxPets)
                .OrderBy(x => x.i)
                .Select(x => x.e)
                .ToList();
            extra = entries.Count - MaxPets;
            entries = keep;
        }
        Sync(entries, extra, aggregateTop: null);
    }

    private void Sync(List<(string Key, SessionInfo? Session, Indicator Indicator)> entries, int extra, SessionInfo? aggregateTop)
    {
        // Keep existing pet objects (and their running animations) by key; only move, add or remove.
        for (var i = Pets.Count - 1; i >= 0; i--)
            if (entries.All(e => e.Key != Pets[i].Key)) Pets.RemoveAt(i);

        for (var i = 0; i < entries.Count; i++)
        {
            var (key, session, indicator) = entries[i];
            var j = -1;
            for (var k = 0; k < Pets.Count; k++) if (Pets[k].Key == key) { j = k; break; }
            PetViewModel pet;
            if (j < 0) { pet = new PetViewModel(this, key); Pets.Insert(i, pet); }
            else { pet = Pets[j]; if (j != i) Pets.Move(j, i); }

            var aggregate = key == "*";
            var source = aggregate ? aggregateTop : session;
            var count = aggregate
                ? (!UseMascot && ActiveSessions.Count > 1 ? ActiveSessions.Count.ToString() : null)
                : (i == entries.Count - 1 && extra > 0 ? $"+{extra}" : null);
            pet.Update(
                aggregate ? null : session,
                indicator,
                indicator == Indicator.Working ? ToolOf(source) : ToolState.None,
                indicator == Indicator.Working && IsLong(source),
                LimitLevel,
                UseMascot,
                Seasonal,
                count);
        }
    }

    private IReadOnlyDictionary<string, string> _models = new Dictionary<string, string>();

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
        RaiseDerived();
    }

    public void Acknowledge() => HasUnseenDone = false;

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
        Raise(nameof(LimitsFooter));
        Raise(nameof(LimitsAge));
        Raise(nameof(LimitsNote));
        Raise(nameof(HasLimits));
    }

    public void ApplyTokens(TokenUsage tokens)
    {
        _tokens = tokens;
        Raise(nameof(HasTokens));
        Raise(nameof(TokensText));
        Raise(nameof(TokensDetail));
        Raise(nameof(TokensShort));
    }

    /// <summary>Re-evaluate relative times ("in 1h 12m", "working 4m 12s").</summary>
    public void Tick(bool full)
    {
        foreach (var s in ActiveSessions) s.Tick();
        if (!full) return;
        UpdatePets(); // coffee after a long run
        foreach (var row in Limits) row.Tick();
        UpdateLimitLevel();
        Raise(nameof(LimitsFooter));
        Raise(nameof(LimitsAge));
        Raise(nameof(StatusText));
        Raise(nameof(Tooltip));
    }

    private void UpdateLimitLevel()
    {
        var min = Limits.Count == 0 ? 100 : Limits.Min(l => l.Window.Remaining);
        LimitLevel = min <= CriticalThreshold ? LimitLevel.Critical
            : min <= LowThreshold ? LimitLevel.Low
            : LimitLevel.Normal;
    }

    private void RaiseDerived()
    {
        Raise(nameof(Indicator));
        Raise(nameof(StatusText));
        Raise(nameof(Tooltip));
    }

    internal static string Ago(DateTimeOffset t)
    {
        var d = DateTimeOffset.Now - t;
        if (d < TimeSpan.FromMinutes(1)) return "just now";
        return Fmt.Duration(d) + " ago";
    }
}

/// <summary>One tile on the plate: the whole agent, or one of its sessions when several run at once.</summary>
public sealed class PetViewModel : ObservableObject
{
    private SessionInfo? _session;
    private Indicator _indicator;
    private ToolKind _tool;
    private int _helpers;
    private bool _seasonal;
    private bool _longRunning;
    private LimitLevel _limitLevel;
    private bool _useMascot;
    private string? _countText;

    public PetViewModel(AgentViewModel agent, string key)
    {
        Agent = agent;
        Key = key;
    }

    public AgentViewModel Agent { get; }

    /// <summary>Session id, or "*" for the tile that stands for the whole agent.</summary>
    public string Key { get; }

    public string? SessionId => Key == "*" ? null : Key;

    /// <summary>The session a click on this tile jumps to (null: let the agent decide).</summary>
    public SessionInfo? Session => _session;

    public AgentKind Kind => Agent.Kind;
    public Geometry Glyph => Agent.Glyph;
    public IBrush Accent => Agent.Accent;
    public IBrush GlyphFill => Agent.GlyphFill;
    public Color AccentColor => Agent.AccentColor;

    public Indicator Indicator { get => _indicator; private set => Set(ref _indicator, value); }
    public ToolKind Tool { get => _tool; private set => Set(ref _tool, value); }

    /// <summary>Sub-agents running (with <see cref="ToolKind.Agent"/>), capped for drawing.</summary>
    public int Helpers { get => _helpers; private set => Set(ref _helpers, value); }

    /// <summary>Little helper mascots drawn next to the tile, one per running sub-agent.</summary>
    public ObservableCollection<PetViewModel> HelperPets { get; } = new();

    private void SyncHelpers(bool seasonal)
    {
        while (HelperPets.Count > Helpers)
            HelperPets.RemoveAt(HelperPets.Count - 1);
        while (HelperPets.Count < Helpers)
            HelperPets.Add(new PetViewModel(Agent, Key + "#h" + HelperPets.Count));
        foreach (var h in HelperPets)
            h.Update(null, Indicator.Working, ToolState.None, false, LimitLevel.Normal, true, seasonal, null);
    }

    public bool LongRunning { get => _longRunning; private set => Set(ref _longRunning, value); }
    public LimitLevel LimitLevel { get => _limitLevel; private set => Set(ref _limitLevel, value); }
    public bool UseMascot { get => _useMascot; private set => Set(ref _useMascot, value); }
    public bool Seasonal { get => _seasonal; private set => Set(ref _seasonal, value); }

    /// <summary>Small number in the corner: parallel sessions (plain mode) or "+N" hidden ones.</summary>
    public string? CountText
    {
        get => _countText;
        private set { if (Set(ref _countText, value)) Raise(nameof(ShowCount)); }
    }

    public bool ShowCount => !string.IsNullOrEmpty(_countText);

    /// <summary>A tool call just failed.</summary>
    public event Action? ToolFailed;

    /// <summary>Limits are back after running low.</summary>
    public event Action? LimitsRestored;

    public void RaiseToolFailed() => ToolFailed?.Invoke();
    public void RaiseLimitsRestored() => LimitsRestored?.Invoke();

    // ---- play with the mascots ----

    /// <summary>The user holds the mouse button on the mascot (true) or lets go (false).</summary>
    public event Action<bool>? PettingChanged;

    /// <summary>A click on a sleeping mascot.</summary>
    public event Action? Poked;

    /// <summary>Another mascot finished a task: clap, looking towards it (-1 left, +1 right).</summary>
    public event Action<int>? Applaud;

    /// <summary>This one and a neighbour finished together: high five towards it (-1 left, +1 right).</summary>
    public event Action<int>? HighFive;

    public void SetPetting(bool on) => PettingChanged?.Invoke(on);
    public void Poke() => Poked?.Invoke();
    public void RaiseApplaud(int direction) => Applaud?.Invoke(direction);
    public void RaiseHighFive(int direction) => HighFive?.Invoke(direction);

    public void Update(SessionInfo? session, Indicator indicator, ToolState tool, bool longRunning,
        LimitLevel limitLevel, bool useMascot, bool seasonal, string? countText)
    {
        _session = session;
        UseMascot = useMascot;
        Seasonal = seasonal;
        LimitLevel = limitLevel;
        Indicator = indicator;
        Helpers = tool.Kind == ToolKind.Agent ? Math.Clamp(tool.Helpers, 1, 2) : 0;
        Tool = tool.Kind;
        LongRunning = longRunning;
        CountText = countText;
        if (useMascot && indicator == Indicator.Working) SyncHelpers(seasonal);
        else { Helpers = 0; HelperPets.Clear(); }
    }
}

public sealed class SessionRowViewModel : ObservableObject
{
    private SessionInfo _s;
    private string? _model;

    public SessionRowViewModel(SessionInfo s, string? model)
    {
        _s = s;
        _model = model;
    }

    public string Project => string.IsNullOrEmpty(_s.Project) ? "no project" : _s.Project;

    public string Model => Fmt.ModelName(_model);
    public bool HasModel => !string.IsNullOrEmpty(_model);
    public bool IsWaiting => _s.Status == AgentStatus.Waiting;

    public string Text
    {
        get
        {
            var what = IsWaiting ? "needs permission" : "working";
            return _s.Started is { } st ? $"{what} {Fmt.Elapsed(DateTimeOffset.Now - st)}" : what;
        }
    }

    public string? Message => IsWaiting ? _s.Message : null;

    /// <summary>Just the running time ("4m 12s"); the status is shown by the dot colour.</summary>
    public string Time => _s.Started is { } st ? Fmt.Elapsed(DateTimeOffset.Now - st) : "";

    public void Update(SessionInfo s, string? model)
    {
        _s = s;
        _model = model;
        Raise(nameof(Project));
        Raise(nameof(Model));
        Raise(nameof(HasModel));
        Raise(nameof(IsWaiting));
        Raise(nameof(Text));
        Raise(nameof(Time));
        Raise(nameof(Message));
    }

    public void Tick()
    {
        Raise(nameof(Text));
        Raise(nameof(Time));
    }
}

public sealed class LimitRowViewModel : ObservableObject
{
    public LimitRowViewModel(LimitWindow w) => Window = w;

    public LimitWindow Window { get; private set; }

    public string Label => Window.Label;
    public double Remaining => Window.Remaining;

    public string Text
    {
        get
        {
            if (Window.IsReset) return "window reset · 100%";
            var s = $"{Remaining:0}% left";
            if (Window.ResetsAt is { } r) s += $" · resets in {Fmt.Duration(r - DateTimeOffset.Now)}";
            return s;
        }
    }

    public string Percent => $"{Remaining:0}%";

    /// <summary>Time until the window resets ("1h 11m"), or "reset".</summary>
    public string ResetText =>
        Window.IsReset ? "reset"
        : Window.ResetsAt is { } r ? Fmt.Duration(r - DateTimeOffset.Now)
        : "";

    public IBrush BarBrush => Remaining switch
    {
        > 50 => Brushes.MediumSeaGreen,
        > AgentViewModel.LowThreshold => Brushes.Goldenrod,
        _ => Brushes.IndianRed,
    };

    public void Update(LimitWindow w)
    {
        Window = w;
        Tick();
        Raise(nameof(Label));
    }

    public void Tick()
    {
        Raise(nameof(Remaining));
        Raise(nameof(Text));
        Raise(nameof(Percent));
        Raise(nameof(ResetText));
        Raise(nameof(BarBrush));
    }
}
