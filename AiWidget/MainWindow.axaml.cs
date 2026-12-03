using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace AiWidget;

public partial class MainWindow : Window
{
    private const double IdleOpacity = 0.4;

    private readonly Settings _settings;
    private readonly IReadOnlyList<AgentViewModel> _agents;
    private readonly Action _refreshLimits;
    private readonly Action _exit;
    private readonly DispatcherTimer _hoverTimer;

    // Needed by the XAML loader; the app always uses the other constructor.
    public MainWindow() : this(new Settings(), [], () => { }, () => { }) { }

    public MainWindow(Settings settings, IReadOnlyList<AgentViewModel> agents, Action refreshLimits, Action exit)
    {
        _settings = settings;
        _agents = agents;
        _refreshLimits = refreshLimits;
        _exit = exit;

        InitializeComponent();
        for (var i = 0; i < agents.Count; i++) agents[i].ShowDivider = i > 0;
        Tiles.ItemsSource = agents;
        CardItems.ItemsSource = agents;

        AutostartItem.Header = Autostart.MenuText;
        AutostartItem.IsVisible = Autostart.IsSupported;
        HideItem.Header = OperatingSystem.IsMacOS() ? "Hide (restore from the menu bar)" : "Hide (restore from tray)";

        // Close the hover card shortly after the pointer leaves both the plate and the card.
        _hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _hoverTimer.Tick += (_, _) =>
        {
            if (Plate.IsPointerOver || CardBody.IsPointerOver) return;
            Card.IsOpen = false;
            _hoverTimer.Stop();
            UpdateDim();
        };

        foreach (var a in agents)
        {
            a.UseMascot = settings.Mascots;
            a.Seasonal = settings.SeasonalDecor;
            a.PropertyChanged += Agent_PropertyChanged;
            a.Pets.CollectionChanged += Pets_CollectionChanged;
            foreach (var p in a.Pets) p.PropertyChanged += Pet_PropertyChanged;
        }

        _holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _holdTimer.Tick += (_, _) => StartPetting();

        Plate.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(150) }];
        Plate.PointerEntered += Plate_PointerEntered;
        Plate.PointerExited += (_, _) => UpdateDim();
        // Tunnel: see the press before the tiles do (like WPF's Preview events).
        Plate.AddHandler(PointerPressedEvent, Plate_PointerPressed, RoutingStrategies.Tunnel);
        Plate.AddHandler(PointerMovedEvent, Plate_PointerMoved, RoutingStrategies.Tunnel);
        Plate.AddHandler(PointerReleasedEvent, Plate_PointerReleased, RoutingStrategies.Tunnel);
        Plate.AddHandler(PointerCaptureLostEvent, (_, _) => EndDrag(), RoutingStrategies.Tunnel);

        _fullscreenTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _fullscreenTimer.Tick += (_, _) => UpdateAutoHide();
        if (OperatingSystem.IsWindows()) _fullscreenTimer.Start();

        Opened += (_, _) =>
        {
            ApplyNativeTraits();
            UpdateDim();
            // SizeToContent lands after Opened: place the window once it has its real size.
            Dispatcher.UIThread.Post(() =>
            {
                RestorePosition();
                _positioned = true;            }, DispatcherPriority.Background);
        };
        SizeChanged += Window_SizeChanged;
        Menu.Opening += (_, _) =>
        {
            ToastItem.IsChecked = _settings.ToastEnabled;
            QuietItem.IsChecked = _settings.QuietWhenFocused;
            LimitWarnItem.IsChecked = _settings.LimitWarnings;
            DimItem.IsChecked = _settings.DimWhenIdle;
            MascotItem.IsChecked = _settings.Mascots;
            SeasonalItem.IsChecked = _settings.SeasonalDecor;
            FullscreenItem.IsChecked = _settings.HideInFullscreen;
            CaptureItem.IsChecked = _settings.ExcludeFromCapture;
            AutostartItem.IsChecked = Autostart.Enabled;
        };
    }

    private void Agent_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AgentViewModel.Indicator) or nameof(AgentViewModel.LimitLevel)) UpdateDim();
    }

    // ---- dim when idle ----

    private bool _dimmed;

    private void UpdateDim()
    {
        var busy = _agents.Any(a => a.Indicator != Indicator.Idle || a.LimitLevel == LimitLevel.Critical);
        var dim = _settings.DimWhenIdle && !busy && !Plate.IsPointerOver && !Card.IsOpen;
        if (dim == _dimmed) return;
        _dimmed = dim;
        if (Plate.Transitions is [DoubleTransition fade]) fade.Duration = TimeSpan.FromMilliseconds(dim ? 600 : 150);
        Plate.Opacity = dim ? IdleOpacity : 1;
    }

    public bool IsCardOpen => Card.IsOpen;

    // ---- hover card ----

    private void Plate_PointerEntered(object? sender, PointerEventArgs e)
    {
        if (_dragging || _pettedPet is not null) return;
        Card.IsOpen = true;
        _hoverTimer.Start();
        UpdateDim();
    }

    private void Tile_PointerExited(object? sender, PointerEventArgs e)
    {
        // The "done" badge stays until the user has looked at it.
        if (sender is Control { DataContext: PetViewModel pet }
            && (pet.SessionId is null || pet.Indicator == Indicator.Done))
            pet.Agent.Acknowledge();
    }

    // ---- click to focus / drag to move ----

    private Point? _pressPoint;
    private PetViewModel? _pressedPet;
    private bool _dragging;
    private PixelPoint _dragStartPointer;
    private PixelPoint _dragStartWindow;

    // Holding the button on a mascot (without moving) pets it instead of clicking.
    private readonly DispatcherTimer _holdTimer;
    private PetViewModel? _pettedPet;
    private bool _leftDown;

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

    private void Plate_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_leftDown) return;
        var pointer = this.PointToScreen(e.GetPosition(this));

        if (_dragging)
        {
            // Window-relative positions move with the window: work in screen coordinates instead.
            Position = new PixelPoint(_dragStartWindow.X + pointer.X - _dragStartPointer.X,
                                      _dragStartWindow.Y + pointer.Y - _dragStartPointer.Y);
            return;
        }

        if (_pressPoint is not { } start) return;
        var d = e.GetPosition(this) - start;
        if (Math.Abs(d.X) < 4 && Math.Abs(d.Y) < 4) return;

        // Petting allows a bit of wobble but no dragging.
        if (_pettedPet is not null) return;
        _holdTimer.Stop();
        _pressPoint = null;
        _pressedPet = null;
        Card.IsOpen = false;
        _dragging = true;
        e.Pointer.Capture(Plate);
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
        if (!wasClick || wasPetting) return;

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
        App.FocusSession(agent, target);
    }

    private void EndDrag()
    {
        if (!_dragging) return;
        _dragging = false;
        _leftDown = false;
        UpdateAnchor();
        SavePosition();
    }

    // ---- mascots notice each other ----

    private static readonly TimeSpan TogetherWithin = TimeSpan.FromSeconds(5);
    private readonly Dictionary<PetViewModel, DateTime> _doneAt = new();

    private void Pets_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (PetViewModel p in e.OldItems)
            {
                p.PropertyChanged -= Pet_PropertyChanged;
                _doneAt.Remove(p);
            }
        if (e.NewItems is not null)
            foreach (PetViewModel p in e.NewItems) p.PropertyChanged += Pet_PropertyChanged;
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

    // ---- position (screen units of the windowing system, as Avalonia's Position) ----

    /// <summary>Window width in the same units as <see cref="Window.Position"/>.</summary>
    private int PositionWidth => (int)Math.Round(Bounds.Width * DesktopScaling);

    private int PositionHeight => (int)Math.Round(Bounds.Height * DesktopScaling);

    public void SavePosition()
    {
        _settings.Left = Position.X;
        _settings.Top = Position.Y;
        _settings.Right = _anchorRight ? Position.X + PositionWidth : null;
        _settings.Save();
    }

    private void RestorePosition()
    {
        bool OnScreen(int x, int y) => Screens.All.Any(s => s.Bounds.Contains(new PixelPoint(x, y)));

        if (_settings.Left is { } l && _settings.Top is { } t && OnScreen((int)l + 20, (int)t + 20))
        {
            Position = new PixelPoint((int)l, (int)t);
            UpdateAnchor();
            // The plate may be wider or narrower than when it was saved: keep the edge it grows away from.
            if (_anchorRight && _settings.Right is { } r && OnScreen((int)r - 20, (int)t + 20))
                Position = new PixelPoint((int)r - PositionWidth, (int)t);
            return;
        }

        // Windows: bottom-right, left of the area where toasts appear. macOS: top-right, under the menu bar.
        var wa = (Screens.Primary ?? Screens.All.FirstOrDefault())?.WorkingArea ?? new PixelRect(0, 0, 1280, 800);
        var margin = (int)(16 * DesktopScaling);
        Position = OperatingSystem.IsMacOS()
            ? new PixelPoint(wa.Right - PositionWidth - (int)(380 * DesktopScaling), wa.Y + margin)
            : new PixelPoint(wa.Right - PositionWidth - (int)(400 * DesktopScaling), wa.Bottom - PositionHeight - margin);
        UpdateAnchor();
    }

    // ---- grow towards the middle of the screen ----

    private bool _anchorRight;
    private bool _positioned;

    /// <summary>On the right half of its monitor the widget keeps its right edge and grows to the left.</summary>
    private void UpdateAnchor()
    {
        var center = new PixelPoint(Position.X + PositionWidth / 2, Position.Y + PositionHeight / 2);
        var screen = Screens.ScreenFromPoint(center) ?? Screens.Primary;
        if (screen is null) return;
        var wa = screen.WorkingArea;
        _anchorRight = center.X > wa.X + wa.Width / 2;
        AlignCard();
    }

    private void Window_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (!_positioned || !_anchorRight || !e.WidthChanged || e.PreviousSize.Width <= 0) return;
        var grew = (int)Math.Round((e.NewSize.Width - e.PreviousSize.Width) * DesktopScaling);
        Position = new PixelPoint(Position.X - grew, Position.Y);
        AlignCard();
    }

    /// <summary>The hover card hangs from the plate's left edge, or from its right edge when anchored right.</summary>
    private void AlignCard()
    {
        Card.Placement = _anchorRight ? PlacementMode.BottomEdgeAlignedRight : PlacementMode.BottomEdgeAlignedLeft;
        // The card keeps a margin on the right for its shadow: shift it so the visible edges line up.
        Card.HorizontalOffset = _anchorRight ? CardBody.Margin.Right : 0;
    }

    // ---- context menu ----

    private void Option_Click(object? sender, RoutedEventArgs e)
    {
        // Flip the clicked setting (the menu re-reads all of them each time it opens).
        switch ((sender as MenuItem)?.Name)
        {
            case nameof(ToastItem): _settings.ToastEnabled = !_settings.ToastEnabled; break;
            case nameof(QuietItem): _settings.QuietWhenFocused = !_settings.QuietWhenFocused; break;
            case nameof(LimitWarnItem): _settings.LimitWarnings = !_settings.LimitWarnings; break;
            case nameof(DimItem): _settings.DimWhenIdle = !_settings.DimWhenIdle; break;
            case nameof(MascotItem): _settings.Mascots = !_settings.Mascots; break;
            case nameof(SeasonalItem): _settings.SeasonalDecor = !_settings.SeasonalDecor; break;
            case nameof(FullscreenItem): _settings.HideInFullscreen = !_settings.HideInFullscreen; break;
            case nameof(CaptureItem): _settings.ExcludeFromCapture = !_settings.ExcludeFromCapture; break;
        }
        foreach (var a in _agents)
        {
            a.UseMascot = _settings.Mascots;
            a.Seasonal = _settings.SeasonalDecor;
        }
        _settings.Save();
        UpdateDim();
        UpdateAutoHide();
        ApplyNativeTraits();
    }

    // ---- full-screen apps / screen sharing ----

    private readonly DispatcherTimer _fullscreenTimer;
    private bool _userHidden;
    private bool _autoHidden;

    /// <summary>Tray / menu bar "show / hide": the user's choice, independent of the automatic full-screen hiding.</summary>
    public void ToggleUserVisibility()
    {
        _userHidden = !_userHidden;
        ApplyVisibility();
    }

    private void UpdateAutoHide()
    {
        // macOS handles this through the window's Spaces behaviour instead (see ApplyNativeTraits).
        var hide = _settings.HideInFullscreen && NativeWindow.IsFullscreenAppInFront();
        if (hide == _autoHidden) return;
        _autoHidden = hide;
        ApplyVisibility();
    }

    private void ApplyVisibility()
    {
        var visible = !_userHidden && !_autoHidden;
        if (visible && !IsVisible)
        {
            Show();
            ApplyNativeTraits();
        }
        else if (!visible && IsVisible)
        {
            Card.IsOpen = false;
            Hide();
        }
    }

    /// <summary>Out of Alt+Tab, out of screen capture (if wanted), and on every Space on macOS.</summary>
    private void ApplyNativeTraits()
    {
        NativeWindow.Apply(this, _settings.ExcludeFromCapture, overFullscreen: !_settings.HideInFullscreen, toolWindow: true);
        if (Card.IsOpen && TopLevel.GetTopLevel(CardBody) is { } popup && popup != this)
            NativeWindow.Apply(popup, _settings.ExcludeFromCapture, overFullscreen: !_settings.HideInFullscreen, toolWindow: false);
    }

    // The hover card is a separate popup window: apply the same traits whenever it opens.
    private void Card_Opened(object? sender, EventArgs e)
    {
        ApplyNativeTraits();
        UpdateNightHint();
    }

    /// <summary>Between 1 and 6 AM, with agents still busy: a gentle hint at the bottom of the card.</summary>
    private void UpdateNightHint()
    {
        var now = DateTime.Now;
        var busy = _agents.Any(a => a.ActiveSessions.Count > 0);
        var late = now.Hour is >= 1 and < 6;
        NightHint.IsVisible = late && busy;
        NightHintText.Text = $"It's {now:h:mm tt}. The agents can keep going, but maybe call it a night?";
    }

    private void AutostartItem_Click(object? sender, RoutedEventArgs e)
    {
        try { Autostart.Enabled = !Autostart.Enabled; }
        catch (Exception ex) { Log.Write("autostart: " + ex.Message); }
    }

    private void Refresh_Click(object? sender, RoutedEventArgs e) => _refreshLimits();

    private void Hide_Click(object? sender, RoutedEventArgs e) => ToggleUserVisibility();

    private void Exit_Click(object? sender, RoutedEventArgs e) => _exit();
}
