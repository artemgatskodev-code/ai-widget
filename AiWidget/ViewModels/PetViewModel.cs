using System.Collections.ObjectModel;
using Avalonia.Media;

namespace AiWidget.ViewModels;

/// <summary>Everything a tile shows at one moment.</summary>
/// <param name="Session">The session the tile stands for (null: the whole agent).</param>
/// <param name="LongRunning">The turn has run long enough for a coffee.</param>
/// <param name="CountText">Small number in the corner: parallel sessions (plain mode) or "+N" hidden ones.</param>
public readonly record struct PetState(
    SessionInfo? Session,
    Indicator Indicator,
    ToolState Tool,
    bool LongRunning,
    LimitLevel LimitLevel,
    bool UseMascot,
    bool Seasonal,
    string? CountText);

/// <summary>One tile on the plate: the whole agent, or one of its sessions when several run at once.</summary>
public sealed class PetViewModel : ObservableObject
{
    /// <summary>Key of the tile that stands for the whole agent.</summary>
    public const string AggregateKey = "*";

    /// <summary>At most this many little helpers are drawn next to a tile.</summary>
    private const int MaxHelpers = 2;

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
        Indicator = state.Indicator;
        // Helpers before Tool: the mascot redraws its prop on either, and should see both new values at once.
        var showHelpers = state.UseMascot && state.Indicator == Indicator.Working && state.Tool.Kind == ToolKind.Agent;
        Helpers = showHelpers ? Math.Clamp(state.Tool.Helpers, 1, MaxHelpers) : 0;
        Tool = state.Tool.Kind;
        LongRunning = state.LongRunning;
        CountText = state.CountText;
        SyncHelpers(state.Seasonal);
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

    public void RaiseToolFailed() => ToolFailed?.Invoke();
    public void RaiseLimitsRestored() => LimitsRestored?.Invoke();
    public void SetPetting(bool on) => PettingChanged?.Invoke(on);
    public void Poke() => Poked?.Invoke();
    public void RaiseApplaud(int direction) => Applaud?.Invoke(direction);
    public void RaiseHighFive(int direction) => HighFive?.Invoke(direction);
}
