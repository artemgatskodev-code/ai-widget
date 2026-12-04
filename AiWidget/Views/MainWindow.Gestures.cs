using System.Collections.Specialized;
using System.ComponentModel;
using AiWidget.Services;
using AiWidget.ViewModels;
using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace AiWidget.Views;

// Gestures on the plate: click a tile to jump to its session, drag to move the widget, hold to pet a mascot.
// And the mascots noticing each other finish.
public partial class MainWindow
{
    /// <summary>The pointer may wobble this far (DIPs) before a press becomes a drag.</summary>
    private const double DragThreshold = 4;

    /// <summary>Holding the button this long on a mascot (without moving) pets it instead of clicking.</summary>
    private static readonly TimeSpan HoldToPet = TimeSpan.FromMilliseconds(400);

    /// <summary>Two mascots finishing within this time of each other give each other a high five.</summary>
    private static readonly TimeSpan TogetherWithin = TimeSpan.FromSeconds(5);

    private readonly DispatcherTimer _holdTimer;
    private readonly Dictionary<PetViewModel, DateTime> _doneAt = new();

    private Point? _pressPoint;          // set while a press can still become a click
    private PetViewModel? _pressedPet;
    private PetViewModel? _pettedPet;
    private bool _leftDown;
    private bool _dragging;
    private PixelPoint _dragStartPointer;
    private PixelPoint _dragStartWindow;

    private DispatcherTimer InitGestures()
    {
        // Tunnel: see the press before the tiles do (like WPF's Preview events).
        Plate.AddHandler(PointerPressedEvent, Plate_PointerPressed, RoutingStrategies.Tunnel);
        Plate.AddHandler(PointerMovedEvent, Plate_PointerMoved, RoutingStrategies.Tunnel);
        Plate.AddHandler(PointerReleasedEvent, Plate_PointerReleased, RoutingStrategies.Tunnel);
        Plate.AddHandler(PointerCaptureLostEvent, (_, _) => EndDrag(), RoutingStrategies.Tunnel);

        var timer = new DispatcherTimer { Interval = HoldToPet };
        timer.Tick += (_, _) => StartPetting();
        return timer;
    }

    private void Plate_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _leftDown = true;
        _pressPoint = e.GetPosition(this);
        _dragStartPointer = this.PointToScreen(_pressPoint.Value);
        _dragStartWindow = Position;
        _pressedPet = (e.Source as StyledElement)?.DataContext as PetViewModel;
        if (_pressedPet is { UseMascot: true }) _holdTimer.Start();
    }

    private void Plate_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_leftDown) return;

        if (_dragging)
        {
            // Window-relative positions move with the window: work in screen coordinates instead.
            var pointer = this.PointToScreen(e.GetPosition(this));
            var to = new PixelPoint(_dragStartWindow.X + pointer.X - _dragStartPointer.X,
                                    _dragStartWindow.Y + pointer.Y - _dragStartPointer.Y);
            var dx = (to.X - Position.X) / RenderScaling;
            Position = to;
            CarryMove(dx);
            return;
        }

        if (_pressPoint is not { } start) return;
        var d = e.GetPosition(this) - start;
        if (Math.Abs(d.X) < DragThreshold && Math.Abs(d.Y) < DragThreshold) return;

        // Petting allows a bit of wobble but no dragging.
        if (_pettedPet is not null) return;
        _holdTimer.Stop();
        _pressPoint = null;
        _pressedPet = null;
        Card.IsOpen = false;
        _dragging = true;
        e.Pointer.Capture(Plate);
        StartCarry();
    }

    private void Plate_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        _leftDown = false;
        if (_dragging)
        {
            EndDrag();
            e.Pointer.Capture(null);
            return;
        }

        var pet = _pressedPet;
        var wasClick = _pressPoint is not null;
        var wasPetting = _pettedPet is not null;
        _pressPoint = null;
        _pressedPet = null;
        StopPetting();
        if (wasClick && !wasPetting) OnClick(pet);
    }

    /// <summary>A click on a tile jumps to its session; a click elsewhere on the plate just clears the "done" badges.</summary>
    private void OnClick(PetViewModel? pet)
    {
        if (pet is null)
        {
            foreach (var a in _agents) a.Acknowledge();
            return;
        }

        // A click wakes a sleeping mascot (and still jumps to the agent's window).
        if (pet.Indicator == Indicator.Idle) pet.Poke();

        var agent = pet.Agent;
        var target = pet.Session ?? agent.FocusTarget();
        agent.Acknowledge();
        Card.IsOpen = false;
        SessionFocus.Focus(agent, target);
    }

    private void EndDrag()
    {
        if (!_dragging) return;
        _dragging = false;
        _leftDown = false;
        UpdateAnchor();
        SavePosition();
        EndCarry();
    }

    private void StartPetting()
    {
        _holdTimer.Stop();
        if (_pressPoint is null || _pressedPet is null || !_leftDown) return;
        _pettedPet = _pressedPet;
        Card.IsOpen = false;
        _pettedPet.SetPetting(true);
    }

    private void StopPetting()
    {
        _holdTimer.Stop();
        _pettedPet?.SetPetting(false);
        _pettedPet = null;
    }

    // ---- mascots notice each other ----

    private void Pets_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var p in e.OldItems?.OfType<PetViewModel>() ?? [])
        {
            p.PropertyChanged -= Pet_PropertyChanged;
            _doneAt.Remove(p);
        }
        foreach (var p in e.NewItems?.OfType<PetViewModel>() ?? [])
            p.PropertyChanged += Pet_PropertyChanged;
    }

    private void Pet_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PetViewModel.Indicator) || sender is not PetViewModel pet) return;
        if (pet.Indicator != Indicator.Done)
        {
            _doneAt.Remove(pet);
            return;
        }
        // Let new tiles get their mascot first, then react.
        Dispatcher.UIThread.Post(() => OnPetDone(pet), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// One mascot finished: the others turn towards it and clap. Two that finish within a few seconds
    /// of each other give each other a high five instead.
    /// </summary>
    private void OnPetDone(PetViewModel pet)
    {
        if (!pet.UseMascot || pet.Indicator != Indicator.Done) return;
        var all = _agents.SelectMany(a => a.Pets).ToList();
        var me = all.IndexOf(pet);
        if (me < 0) return;

        var now = DateTime.Now;
        var partner = all.FirstOrDefault(p => p != pet && p.Indicator == Indicator.Done
                                              && _doneAt.TryGetValue(p, out var t) && now - t < TogetherWithin);
        _doneAt[pet] = now;

        if (partner is not null)
        {
            var dir = all.IndexOf(partner) > me ? 1 : -1;
            pet.RaiseHighFive(dir);
            partner.RaiseHighFive(-dir);
            return;
        }
        for (var i = 0; i < all.Count; i++)
            if (i != me) all[i].RaiseApplaud(me > i ? 1 : -1);
    }
}
