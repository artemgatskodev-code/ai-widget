using System.Collections.ObjectModel;

namespace AiWidget.ViewModels;

// The tiles on the plate: one for the whole agent, or (mascot mode, 2+ sessions) one per session.
public sealed partial class AgentViewModel
{
    public const int MaxPets = 3;

    /// <summary>A turn running this long gets a coffee mug.</summary>
    public static readonly TimeSpan CoffeeAfter = TimeSpan.FromMinutes(10);

    private IReadOnlyDictionary<string, ToolState> _tools = new Dictionary<string, ToolState>();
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
                  ?? (Pets is [{ IsAggregate: true } only] ? only : null);
        pet?.RaiseToolFailed();
    }

    private ToolState ToolOf(SessionInfo? s) =>
        s is not { Status: AgentStatus.Working } ? ToolState.None
        : s.Tool != ToolKind.None ? new ToolState(s.Tool, s.Tool == ToolKind.Agent ? 1 : 0)
        : _tools.GetValueOrDefault(s.Id, ToolState.None);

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
            pet.Update(new PetState(
                Session: pet.IsAggregate ? null : session,
                Indicator: indicator,
                Tool: working ? ToolOf(source) : ToolState.None,
                LongRunning: working && IsLong(source),
                LimitLevel: LimitLevel,
                UseMascot: UseMascot,
                Seasonal: Seasonal,
                CountText: count));
        }
    }

    private int IndexOfPet(string key)
    {
        for (var k = 0; k < Pets.Count; k++)
            if (Pets[k].Key == key) return k;
        return -1;
    }
}
