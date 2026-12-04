using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media;

namespace AiWidget.ViewModels;

/// <summary>Everything a tile shows at one moment.</summary>
/// <param name="Session">The session the tile stands for (null: the whole agent).</param>
/// <param name="LongRunning">The turn has run long enough for a coffee.</param>
/// <param name="CountText">Small number in the corner: parallel sessions (plain mode) or "+N" hidden ones.</param>
/// <param name="Command">What the current (or awaiting approval) shell command is about.</param>
/// <param name="ContextLevel">How heavy the context is, 0-3: the size of the backpack.</param>
/// <param name="PaperLevel">Tokens used today, 0-<see cref="PetViewModel.MaxPapers"/>: the height of the paper stack.</param>
/// <param name="Model">The model the session runs on, for the accessory.</param>
public readonly record struct PetState(
    SessionInfo? Session,
    Indicator Indicator,
    ToolState Tool,
    bool LongRunning,
    LimitLevel LimitLevel,
    bool UseMascot,
    bool Seasonal,
    string? CountText,
    CommandKind Command = CommandKind.Other,
    int ContextLevel = 0,
    int PaperLevel = 0,
    string? Model = null);

/// <summary>What the mascot wears for its model.</summary>
public enum Accessory
{
    None,
    /// <summary>The big ones (Opus, Codex max / pro).</summary>
    Monocle,
    /// <summary>Fable: round reading glasses.</summary>
    Glasses,
    /// <summary>The fast ones (Haiku, mini): a sports headband.</summary>
    Headband,
}

/// <summary>One tile on the plate: the whole agent, or one of its sessions when several run at once.</summary>
public sealed class PetViewModel : ObservableObject
{
    /// <summary>Key of the tile that stands for the whole agent.</summary>
    public const string AggregateKey = "*";

    /// <summary>At most this many little helpers are drawn next to a tile.</summary>
    private const int MaxHelpers = 2;

    /// <summary>The paper stack is at most this many sheets high.</summary>
    public const int MaxPapers = 6;

    /// <summary>This many failed tool calls within <see cref="StreakWindow"/>: the table goes flying.</summary>
    private const int StreakLength = 3;
    private static readonly TimeSpan StreakWindow = TimeSpan.FromSeconds(90);

    private readonly Queue<DateTime> _failures = new();
    private CommandKind _command;
    private int _contextLevel;
    private int _paperLevel;
    private Accessory _accessory;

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

    /// <summary>Session id, or <see cref="AggregateKey"/> for the tile that stands for the whole agent.</summary>
    public string Key { get; }

    public bool IsAggregate => Key == AggregateKey;

    public string? SessionId => IsAggregate ? null : Key;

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

    /// <summary>What the current shell command is about (tests, danger…).</summary>
    public CommandKind Command { get => _command; private set => Set(ref _command, value); }

    /// <summary>How heavy the context is, 0-3: the size of the backpack.</summary>
    public int ContextLevel { get => _contextLevel; private set => Set(ref _contextLevel, value); }

    /// <summary>Tokens used today, 0-<see cref="MaxPapers"/>: the height of the paper stack.</summary>
    public int PaperLevel { get => _paperLevel; private set => Set(ref _paperLevel, value); }

    public Accessory Accessory { get => _accessory; private set => Set(ref _accessory, value); }

    /// <summary>When the tile last became idle (or was created): idle mascots read, then play, then fall asleep.</summary>
    public DateTime IdleSince { get; private set; } = DateTime.Now;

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

    public void Update(PetState state)
    {
        _session = state.Session;
        UseMascot = state.UseMascot;
        Seasonal = state.Seasonal;
        LimitLevel = state.LimitLevel;
        Accessory = AccessoryFor(state.Model);
        PaperLevel = state.UseMascot ? Math.Clamp(state.PaperLevel, 0, MaxPapers) : 0;
        ContextLevel = state.UseMascot ? Math.Clamp(state.ContextLevel, 0, 3) : 0;
        Command = state.Command;
        if (state.Indicator == Indicator.Idle && Indicator != Indicator.Idle) IdleSince = DateTime.Now;
        Indicator = state.Indicator;
        // Helpers before Tool: the mascot redraws its prop on either, and should see both new values at once.
        var showHelpers = state.UseMascot && state.Indicator == Indicator.Working && state.Tool.Kind == ToolKind.Agent;
        Helpers = showHelpers ? Math.Clamp(state.Tool.Helpers, 1, MaxHelpers) : 0;
        Tool = state.Tool.Kind;
        LongRunning = state.LongRunning;
        CountText = state.CountText;
        SyncHelpers(state.Seasonal);
    }

    /// <summary>Big models get a monocle, fast ones a headband; the rest go as they are.</summary>
    public static Accessory AccessoryFor(string? model)
    {
        if (string.IsNullOrEmpty(model)) return Accessory.None;
        var m = model.ToLowerInvariant();
        if (m.Contains("opus")) return Accessory.Monocle;
        if (m.Contains("fable")) return Accessory.Glasses;
        if (m.Contains("haiku") || m.Contains("mini") || m.Contains("spark")) return Accessory.Headband;
        if (m.Contains("max") || m.Contains("-pro")) return Accessory.Monocle;
        return Accessory.None;
    }

    private void SyncHelpers(bool seasonal)
    {
        while (HelperPets.Count > Helpers) HelperPets.RemoveAt(HelperPets.Count - 1);
        while (HelperPets.Count < Helpers) HelperPets.Add(new PetViewModel(Agent, $"{Key}#h{HelperPets.Count}"));

        var helperState = new PetState(null, Indicator.Working, ToolState.None, LongRunning: false, LimitLevel.Normal,
            UseMascot: true, seasonal, CountText: null);
        foreach (var h in HelperPets) h.Update(helperState);
    }

    // ---- one-off moments the mascot acts out ----

    /// <summary>A tool call just failed.</summary>
    public event Action? ToolFailed;

    /// <summary>Limits are back after running low.</summary>
    public event Action? LimitsRestored;

    /// <summary>The user holds the mouse button on the mascot (true) or lets go (false).</summary>
    public event Action<bool>? PettingChanged;

    /// <summary>A click on a sleeping mascot.</summary>
    public event Action? Poked;

    /// <summary>Another mascot finished a task: clap, looking towards it (-1 left, +1 right).</summary>
    public event Action<int>? Applaud;

    /// <summary>This one and a neighbour finished together: high five towards it (-1 left, +1 right).</summary>
    public event Action<int>? HighFive;

    /// <summary>Several tool calls failed in a row: flip the table.</summary>
    public event Action? TableFlip;

    /// <summary>A commit (flag) or a push (rocket) just started.</summary>
    public event Action<CommandKind>? CommandStarted;

    /// <summary>The context was compacted: the backpack goes "poof".</summary>
    public event Action? Compacted;

    /// <summary>The widget is being dragged (true) or let go (false).</summary>
    public event Action<bool>? CarriedChanged;

    /// <summary>The widget moved this far sideways while carried (DIPs): the mascot swings.</summary>
    public event Action<double>? Swung;

    /// <summary>The widget was shaken: dizzy.</summary>
    public event Action? Dizzy;

    /// <summary>Snore loudly; a pillow comes flying from the neighbour at this offset (DIPs, from this mascot).</summary>
    public event Action<Vector>? Snore;

    /// <summary>Throw a pillow at the snoring neighbour at this offset.</summary>
    public event Action<Vector>? ThrowPillow;

    /// <summary>Play catch with the neighbour at this offset; true: this one starts with the ball.</summary>
    public event Action<Vector, bool>? PlayBall;

    /// <summary>Fails within <see cref="StreakWindow"/> of each other count as a streak; the third one flips the table.</summary>
    public void RaiseToolFailed()
    {
        var now = DateTime.Now;
        _failures.Enqueue(now);
        while (_failures.Count > 0 && now - _failures.Peek() > StreakWindow) _failures.Dequeue();
        if (_failures.Count >= StreakLength)
        {
            _failures.Clear();
            TableFlip?.Invoke();
        }
        else ToolFailed?.Invoke();
    }

    public void RaiseCommandStarted(CommandKind kind) => CommandStarted?.Invoke(kind);
    public void RaiseCompacted() => Compacted?.Invoke();
    public void SetCarried(bool on) => CarriedChanged?.Invoke(on);
    public void Swing(double dx) => Swung?.Invoke(dx);
    public void RaiseDizzy() => Dizzy?.Invoke();
    public void RaiseSnore(Vector fromThrower) => Snore?.Invoke(fromThrower);
    public void RaiseThrowPillow(Vector toSnorer) => ThrowPillow?.Invoke(toSnorer);
    public void RaisePlayBall(Vector toPartner, bool first) => PlayBall?.Invoke(toPartner, first);

    public void RaiseLimitsRestored() => LimitsRestored?.Invoke();
    public void SetPetting(bool on) => PettingChanged?.Invoke(on);
    public void Poke() => Poked?.Invoke();
    public void RaiseApplaud(int direction) => Applaud?.Invoke(direction);
    public void RaiseHighFive(int direction) => HighFive?.Invoke(direction);
}
