using System.ComponentModel;
using AiWidget.Platform;
using AiWidget.Services;
using AiWidget.ViewModels;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace AiWidget.Views;

/// <summary>
/// The widget: a small always-on-top plate with one tile per agent (or per session), a hover card with the
/// details, and a context menu with the settings. The other parts of this class: gestures on the plate
/// (MainWindow.Gestures.cs), where the window sits (MainWindow.Placement.cs) and when it shows (MainWindow.Visibility.cs).
/// </summary>
public partial class MainWindow : Window
{
    private const double IdleOpacity = 0.4;

    private readonly Settings _settings;
    private readonly IReadOnlyList<AgentViewModel> _agents;
    private readonly Action _refreshLimits;
    private readonly Action _exit;
    private readonly DispatcherTimer _hoverTimer;
    private readonly DispatcherTimer _anticTimer;
    private readonly (MenuItem Item, Func<Settings, bool> Get, Action<Settings, bool> Set)[] _options;
    private bool _dimmed;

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

        foreach (var a in agents)
        {
            a.PropertyChanged += Agent_PropertyChanged;
            a.Pets.CollectionChanged += Pets_CollectionChanged;
            foreach (var p in a.Pets) p.PropertyChanged += Pet_PropertyChanged;
        }
        ApplyViewSettings();

        // Close the hover card shortly after the pointer leaves both the plate and the card.
        _hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _hoverTimer.Tick += (_, _) =>
        {
            if (Plate.IsPointerOver || CardBody.IsPointerOver) return;
            Card.IsOpen = false;
            _hoverTimer.Stop();
            UpdateDim();
        };

        Plate.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(150) }];
        Plate.PointerEntered += Plate_PointerEntered;
        Plate.PointerExited += (_, _) => UpdateDim();
        _holdTimer = InitGestures();
        _anticTimer = InitAntics();
        _fullscreenTimer = InitAutoHide();

        _options =
        [
            (ToastItem, s => s.ToastEnabled, (s, v) => s.ToastEnabled = v),
            (QuietItem, s => s.QuietWhenFocused, (s, v) => s.QuietWhenFocused = v),
            (LimitWarnItem, s => s.LimitWarnings, (s, v) => s.LimitWarnings = v),
            (DimItem, s => s.DimWhenIdle, (s, v) => s.DimWhenIdle = v),
            (MascotItem, s => s.Mascots, (s, v) => s.Mascots = v),
            (SeasonalItem, s => s.SeasonalDecor, (s, v) => s.SeasonalDecor = v),
            (FullscreenItem, s => s.HideInFullscreen, (s, v) => s.HideInFullscreen = v),
            (CaptureItem, s => s.ExcludeFromCapture, (s, v) => s.ExcludeFromCapture = v),
            (AutoUpdateItem, s => s.AutoUpdate, (s, v) => s.AutoUpdate = v),
        ];
        AutostartItem.Header = Autostart.MenuText;
        AutostartItem.IsVisible = Autostart.IsSupported;
        HideItem.Header = OperatingSystem.IsMacOS() ? "Hide (restore from the menu bar)" : "Hide (restore from tray)";
        Menu.Opening += (_, _) =>
        {
            foreach (var (item, get, _) in _options) item.IsChecked = get(_settings);
            AutostartItem.IsChecked = Autostart.Enabled;
        };

        Opened += (_, _) =>
        {
            ApplyNativeTraits();
            UpdateDim();
            // SizeToContent lands after Opened: place the window once it has its real size.
            Dispatcher.UIThread.Post(() =>
            {
                RestorePosition();
                _positioned = true;
            }, DispatcherPriority.Background);
        };
        SizeChanged += Window_SizeChanged;
    }

    public bool IsCardOpen => Card.IsOpen;

    private void Agent_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AgentViewModel.Indicator) or nameof(AgentViewModel.LimitLevel)) UpdateDim();
    }

    /// <summary>Settings that change how the tiles look.</summary>
    private void ApplyViewSettings()
    {
        foreach (var a in _agents)
        {
            a.UseMascot = _settings.Mascots;
            a.Seasonal = _settings.SeasonalDecor;
        }
    }

    // ---- dim when idle ----

    private void UpdateDim()
    {
        var busy = _agents.Any(a => a.Indicator != Indicator.Idle || a.LimitLevel == LimitLevel.Critical);
        var dim = _settings.DimWhenIdle && !busy && !Plate.IsPointerOver && !Card.IsOpen;
        if (dim == _dimmed) return;
        _dimmed = dim;
        // Fade out slowly, come back quickly.
        if (Plate.Transitions is [DoubleTransition fade]) fade.Duration = TimeSpan.FromMilliseconds(dim ? 600 : 150);
        Plate.Opacity = dim ? IdleOpacity : 1;
    }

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
        if (sender is Control { DataContext: PetViewModel pet } && (pet.IsAggregate || pet.Indicator == Indicator.Done))
            pet.Agent.Acknowledge();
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
        NightHint.IsVisible = now.Hour is >= 1 and < 6 && busy;
        NightHintText.Text = $"It's {now:h:mm tt}. The agents can keep going, but maybe call it a night?";
    }

    // ---- context menu ----

    private void Option_Click(object? sender, RoutedEventArgs e)
    {
        // Flip the clicked setting (the menu re-reads all of them each time it opens).
        foreach (var (item, get, set) in _options)
            if (ReferenceEquals(item, sender)) set(_settings, !get(_settings));

        _settings.Save();
        ApplyViewSettings();
        UpdateDim();
        UpdateAutoHide();
        ApplyNativeTraits();
    }

    private void AutostartItem_Click(object? sender, RoutedEventArgs e)
    {
        try { Autostart.Enabled = !Autostart.Enabled; }
        catch (Exception ex) { Log.Error("autostart", ex); }
    }

    private Action? _restartToUpdate;

    /// <summary>A downloaded update: show "Restart to update" at the top of the menu.</summary>
    public void OfferUpdate(string version, Action restart)
    {
        _restartToUpdate = restart;
        RestartUpdateItem.Header = $"Restart to update to {version}";
        RestartUpdateItem.IsVisible = RestartUpdateSeparator.IsVisible = true;
    }

    private void RestartUpdate_Click(object? sender, RoutedEventArgs e) => _restartToUpdate?.Invoke();

    private void Refresh_Click(object? sender, RoutedEventArgs e) => _refreshLimits();

    private void Hide_Click(object? sender, RoutedEventArgs e) => ToggleUserVisibility();

    private void Exit_Click(object? sender, RoutedEventArgs e) => _exit();
}
