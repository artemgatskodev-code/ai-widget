using AiWidget.ViewModels;
using Avalonia;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AiWidget.Views;

// The mascots as a group: carried along when the widget is dragged (and dizzy if it was shaken), and, when
// they're all idle, the odd antic between neighbours: a loud snore answered by a pillow, a game of catch.
public partial class MainWindow
{
    /// <summary>How often the mascots consider an antic; each check rolls the dice.</summary>
    private static readonly TimeSpan AnticEvery = TimeSpan.FromSeconds(30);

    /// <summary>Chance per check, when all mascots are asleep, that one snores loudly enough to earn a pillow.</summary>
    private const double SnoreChance = 0.12;

    /// <summary>Chance per check, when all mascots are idle in the daytime, of a game of catch.</summary>
    private const double BallChance = 0.08;

    /// <summary>A shake: this many changes of direction within <see cref="ShakeWindow"/>, each after a real swing.</summary>
    private const int ShakeTurns = 4;
    private const double ShakeSwing = 15;
    private static readonly TimeSpan ShakeWindow = TimeSpan.FromSeconds(1.5);

    private readonly Queue<DateTime> _turns = new();
    private int _shakeDirection;
    private double _shakeRun;
    private bool _shaken;

    private DispatcherTimer InitAntics()
    {
        var timer = new DispatcherTimer { Interval = AnticEvery };
        timer.Tick += (_, _) => MaybeAntic();
        timer.Start();
        return timer;
    }

    /// <summary>Every mascot on the plate, sub-agent helpers included.</summary>
    private List<PetViewModel> AllMascots() =>
        _agents.SelectMany(a => a.Pets).SelectMany(p => p.HelperPets.Prepend(p)).Where(p => p.UseMascot).ToList();

    // ---- carried along ----

    private void StartCarry()
    {
        _turns.Clear();
        _shakeDirection = 0;
        _shakeRun = 0;
        _shaken = false;
        foreach (var pet in AllMascots()) pet.SetCarried(true);
    }

    /// <summary>The widget moved <paramref name="dx"/> DIPs sideways: swing the mascots, and watch for a shake.</summary>
    private void CarryMove(double dx)
    {
        if (Math.Abs(dx) < 0.01) return;
        foreach (var pet in AllMascots()) pet.Swing(dx);

        var direction = Math.Sign(dx);
        if (direction == _shakeDirection)
        {
            _shakeRun += Math.Abs(dx);
            return;
        }
        if (_shakeDirection != 0 && _shakeRun >= ShakeSwing)
        {
            var now = DateTime.Now;
            _turns.Enqueue(now);
            while (_turns.Count > 0 && now - _turns.Peek() > ShakeWindow) _turns.Dequeue();
            if (_turns.Count >= ShakeTurns) _shaken = true;
        }
        _shakeDirection = direction;
        _shakeRun = Math.Abs(dx);
    }

    private void EndCarry()
    {
        var pets = AllMascots();
        foreach (var pet in pets) pet.SetCarried(false);
        if (_shaken)
            foreach (var pet in pets) pet.RaiseDizzy();
        _shaken = false;
    }

    // ---- antics between neighbours ----

    private void MaybeAntic()
    {
        if (!IsVisible || _dragging || _pettedPet is not null || !_settings.Mascots) return;
        var pets = _agents.SelectMany(a => a.Pets).Where(p => p.UseMascot).ToList();
        if (pets.Count < 2 || pets.Any(p => p.Indicator != Indicator.Idle)) return;

        var roll = Random.Shared.NextDouble();
        var asleep = pets.All(p => Mascot.IdleMoodOf(p) == IdleMood.Sleep);
        if (asleep && roll < SnoreChance) Snore(pets);
        else if (Mascot.IsDaytime && roll > 1 - BallChance) PlayBall(pets);
    }

    /// <summary>One snores loudly; the neighbour throws a pillow at it.</summary>
    private void Snore(List<PetViewModel> pets)
    {
        if (PickNeighbours(pets) is not var (a, b, aToB)) return;
        var (snorer, thrower, toThrower) = Random.Shared.Next(2) == 0 ? (a, b, aToB) : (b, a, -aToB);
        snorer.RaiseSnore(toThrower);
        thrower.RaiseThrowPillow(-toThrower);
    }

    private void PlayBall(List<PetViewModel> pets)
    {
        if (PickNeighbours(pets) is not var (a, b, aToB)) return;
        var aFirst = Random.Shared.Next(2) == 0;
        a.RaisePlayBall(aToB, aFirst);
        b.RaisePlayBall(-aToB, !aFirst);
    }

    /// <summary>Two neighbouring mascots, and where the second sits as seen from the first (DIPs).</summary>
    private (PetViewModel A, PetViewModel B, Vector AToB)? PickNeighbours(List<PetViewModel> pets)
    {
        var i = Random.Shared.Next(pets.Count - 1);
        var (a, b) = (pets[i], pets[i + 1]);
        var mascots = Tiles.GetVisualDescendants().OfType<Mascot>().Where(m => m.IsEffectivelyVisible).ToList();
        var ma = mascots.FirstOrDefault(m => ReferenceEquals(m.DataContext, a));
        var mb = mascots.FirstOrDefault(m => ReferenceEquals(m.DataContext, b));
        if (ma is null || mb is null || mb.TranslatePoint(default, ma) is not { } at) return null;
        return (a, b, new Vector(at.X, at.Y));
    }
}
