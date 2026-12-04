using System.Collections.ObjectModel;

namespace AiWidget.ViewModels;

// The tiles on the plate: one for the whole agent, or (mascot mode, 2+ sessions) one per session.
public sealed partial class AgentViewModel
{
    public const int MaxPets = 3;

    /// <summary>A turn running this long gets a coffee mug.</summary>
    public static readonly TimeSpan CoffeeAfter = TimeSpan.FromMinutes(10);

    /// <summary>Context sizes (tokens) for the backpack: small, big, huge.</summary>
    private static readonly long[] ContextLevels = [60_000, 110_000, 160_000];

    /// <summary>Tokens used today for each sheet on the paper stack.</summary>
    private static readonly long[] PaperLevels = [1_000_000, 5_000_000, 15_000_000, 40_000_000, 80_000_000, 150_000_000];

    private IReadOnlyDictionary<string, SessionActivity> _activity = new Dictionary<string, SessionActivity>();
    private readonly Dictionary<string, long> _lastContext = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<SessionInfo> _doneSessions = new(); // finished and not yet seen, oldest first
    private bool _useMascot;
    private bool _seasonal = true;

    /// <summary>Tiles on the plate: one per active session (mascot mode, 2+ sessions), otherwise one for the whole agent.</summary>
    public ObservableCollection<PetViewModel> Pets { get; } = new();

    /// <summary>Show the animated mascot instead of the plain glyph (a view setting shared by all tiles).</summary>
    public bool UseMascot
    {
        get => _useMascot;
        set { if (Set(ref _useMascot, value)) UpdatePets(); }
    }

    /// <summary>Seasonal decorations on the mascots (hats, garland, snow).</summary>
    public bool Seasonal
    {
        get => _seasonal;
        set { if (Set(ref _seasonal, value)) UpdatePets(); }
    }

    /// <summary>Current tool and context per session id, for agents whose session status doesn't carry them (Claude).</summary>
    public void ApplyActivity(IReadOnlyDictionary<string, SessionActivity> activity)
    {
        _activity = activity;
        CheckCompaction();
        UpdatePets();
    }

    /// <summary>A tool call failed in that session: the mascot showing it grumbles.</summary>
    public void NotifyToolFailed(string sessionId) => PetFor(sessionId)?.RaiseToolFailed();

    /// <summary>A commit or push started in that session: its mascot plants a flag or launches a rocket.</summary>
    public void NotifyCommand(string sessionId, CommandKind kind) => PetFor(sessionId)?.RaiseCommandStarted(kind);

    /// <summary>The tile showing that session: its own, or the only one there is.</summary>
    private PetViewModel? PetFor(string sessionId) =>
        Pets.FirstOrDefault(p => string.Equals(p.SessionId, sessionId, StringComparison.OrdinalIgnoreCase))
        ?? (Pets is [{ IsAggregate: true } only] ? only : null);

    private ToolState ToolOf(SessionInfo? s) =>
        s is not { Status: AgentStatus.Working } ? ToolState.None
        : s.Tool != ToolKind.None ? new ToolState(s.Tool, s.Tool == ToolKind.Agent ? 1 : 0, s.Command)
        : _activity.GetValueOrDefault(s.Id, SessionActivity.None).Tool;

    /// <summary>What the command running or awaiting approval is about.</summary>
    private CommandKind CommandOf(SessionInfo? s) =>
        s is not { Status: AgentStatus.Working or AgentStatus.Waiting } ? CommandKind.Other
        : s.Command != CommandKind.Other ? s.Command
        : _activity.GetValueOrDefault(s.Id, SessionActivity.None).Tool.Command;

    private long ContextOf(SessionInfo? s) =>
        s is null ? 0
        : s.ContextTokens > 0 ? s.ContextTokens
        : _lastContext.GetValueOrDefault(s.Id);

    private static int Level(long value, long[] steps) => steps.Count(step => value >= step);

    /// <summary>
    /// A session's context dropped to under half from a heavy one: it was compacted. Its mascot drops the backpack.
    /// The last size seen is kept, so a momentary gap in the data isn't taken for a compaction.
    /// </summary>
    private void CheckCompaction()
    {
        var active = _sessions.Where(s => s.IsActive).ToList();
        foreach (var s in active)
        {
            var now = s.ContextTokens > 0 ? s.ContextTokens : _activity.GetValueOrDefault(s.Id, SessionActivity.None).ContextTokens;
            if (now <= 0) continue;
            if (_lastContext.TryGetValue(s.Id, out var before) && before >= ContextLevels[0] && now < before / 2)
                PetFor(s.Id)?.RaiseCompacted();
            _lastContext[s.Id] = now;
        }
        foreach (var id in _lastContext.Keys.Where(id => active.All(s => !string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase))).ToList())
            _lastContext.Remove(id);
    }

    private static bool IsLong(SessionInfo? s) =>
        s is { Status: AgentStatus.Working, Started: { } st } && DateTimeOffset.Now - st >= CoffeeAfter;

    private readonly record struct Slot(string Key, SessionInfo? Session, Indicator Indicator);

    private void UpdatePets()
    {
        var slots = UseMascot ? SessionSlots() : [];

        if (slots.Count < 2)
        {
            // One tile for the whole agent: shows the most urgent session.
            Sync([new Slot(PetViewModel.AggregateKey, null, Indicator)], hidden: 0);
            return;
        }

        var hidden = 0;
        if (slots.Count > MaxPets)
        {
            // Too many: keep the ones that need attention, in their usual order.
            hidden = slots.Count - MaxPets;
            slots = slots
                .Select((slot, i) => (slot, i))
                .OrderBy(x => x.slot.Indicator switch { Indicator.Waiting => 0, Indicator.Done => 1, _ => 2 })
                .ThenBy(x => x.i)
                .Take(MaxPets)
                .OrderBy(x => x.i)
                .Select(x => x.slot)
                .ToList();
        }
        Sync(slots, hidden);
    }

    /// <summary>One slot per running session, oldest first, then the finished ones not yet seen.</summary>
    private List<Slot> SessionSlots()
    {
        var slots = _sessions
            .Where(s => s.IsActive)
            .OrderBy(s => s.Started ?? s.Updated).ThenBy(s => s.Id, StringComparer.Ordinal)
            .Select(s => new Slot(s.Id, s, s.Status == AgentStatus.Waiting ? Indicator.Waiting : Indicator.Working))
            .ToList();

        // Sessions that just finished keep their own (celebrating) mascots until seen.
        if (HasUnseenDone)
            foreach (var done in _doneSessions)
                if (slots.All(e => e.Key != done.Id))
                    slots.Add(new Slot(done.Id, done, Indicator.Done));
        return slots;
    }

    private void Sync(List<Slot> slots, int hidden)
    {
        // Keep existing pet objects (and their running animations) by key; only move, add or remove.
        for (var i = Pets.Count - 1; i >= 0; i--)
            if (slots.All(e => e.Key != Pets[i].Key)) Pets.RemoveAt(i);

        for (var i = 0; i < slots.Count; i++)
        {
            var (key, session, indicator) = slots[i];
            var j = IndexOfPet(key);
            PetViewModel pet;
            if (j < 0)
            {
                pet = new PetViewModel(this, key);
                Pets.Insert(i, pet);
            }
            else
            {
                pet = Pets[j];
                if (j != i) Pets.Move(j, i);
            }

            var source = pet.IsAggregate ? FocusTarget() : session;
            var count = pet.IsAggregate
                ? (!UseMascot && ActiveSessions.Count > 1 ? ActiveSessions.Count.ToString() : null)
                : (i == slots.Count - 1 && hidden > 0 ? $"+{hidden}" : null);
            var working = indicator == Indicator.Working;
            var busy = indicator is Indicator.Working or Indicator.Waiting;
            pet.Update(new PetState(
                Session: pet.IsAggregate ? null : session,
                Indicator: indicator,
                Tool: working ? ToolOf(source) : ToolState.None,
                LongRunning: working && IsLong(source),
                LimitLevel: LimitLevel,
                UseMascot: UseMascot,
                Seasonal: Seasonal,
                CountText: count,
                Command: busy ? CommandOf(source) : CommandKind.Other,
                ContextLevel: busy ? Level(ContextOf(source), ContextLevels) : 0,
                PaperLevel: Level(_tokens?.Total ?? 0, PaperLevels),
                Model: source is null ? null : source.Model ?? _models.GetValueOrDefault(source.Id)));
        }
    }

    private int IndexOfPet(string key)
    {
        for (var k = 0; k < Pets.Count; k++)
            if (Pets[k].Key == key) return k;
        return -1;
    }
}
