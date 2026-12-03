using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace AiWidget;

public partial class MainWindow : Window
{
    private const double IdleOpacity = 0.4;

    private readonly Settings _settings;
    private readonly IReadOnlyList<AgentViewModel> _agents;
    private readonly Action _refreshLimits;
    private readonly Action _exit;
    private readonly DispatcherTimer _hoverTimer;

    public MainWindow(Settings settings, IReadOnlyList<AgentViewModel> agents, Action refreshLimits, Action exit)
    {
        _settings = settings;
        _agents = agents;
        _refreshLimits = refreshLimits;
        _exit = exit;

        InitializeComponent();
        Tiles.ItemsSource = agents;
        CardItems.ItemsSource = agents;

        // Close the hover card shortly after the pointer leaves both the plate and the card.
        _hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _hoverTimer.Tick += (_, _) =>
        {
            if (Plate.IsMouseOver || CardBody.IsMouseOver) return;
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

        SourceInitialized += (_, _) =>
        {
            HideFromAltTab();
            ApplyCaptureExclusion();
        };

        _fullscreenTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _fullscreenTimer.Tick += (_, _) => UpdateAutoHide();
        _fullscreenTimer.Start();
        Loaded += (_, _) => { RestorePosition(); UpdateDim(); };
        SizeChanged += Window_SizeChanged;
        Plate.ContextMenuOpening += (_, _) =>
        {
            ToastItem.IsChecked = _settings.ToastEnabled;
            QuietItem.IsChecked = _settings.QuietWhenFocused;
            LimitWarnItem.IsChecked = _settings.LimitWarnings;
            DimItem.IsChecked = _settings.DimWhenIdle;
            MascotItem.IsChecked = _settings.Mascots;
            SeasonalItem.IsChecked = _settings.SeasonalDecor;
            FullscreenItem.IsChecked = _settings.HideInFullscreen;
            CaptureItem.IsChecked = _settings.ExcludeFromCapture;
            AutostartItem.IsChecked = Settings.AutostartEnabled;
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
        var dim = _settings.DimWhenIdle && !busy && !Plate.IsMouseOver && !Card.IsOpen;
        if (dim == _dimmed) return;
        _dimmed = dim;
        Plate.BeginAnimation(OpacityProperty,
            new DoubleAnimation(dim ? IdleOpacity : 1, TimeSpan.FromMilliseconds(dim ? 600 : 150)));
    }

    public bool IsCardOpen => Card.IsOpen;

    // ---- hover card ----

    private void Plate_MouseEnter(object sender, MouseEventArgs e)
    {
        Card.IsOpen = true;
        _hoverTimer.Start();
        UpdateDim();
    }

    private void Plate_MouseLeave(object sender, MouseEventArgs e) => UpdateDim();

    private void Tile_MouseLeave(object sender, MouseEventArgs e)
    {
        // The "done" badge stays until the user has looked at it.
        if (sender is FrameworkElement { DataContext: PetViewModel pet }
            && (pet.SessionId is null || pet.Indicator == Indicator.Done))
            pet.Agent.Acknowledge();
    }

    // ---- click to focus / drag to move ----

    private Point? _pressPoint;
    private PetViewModel? _pressedPet;

    // Holding the button on a mascot (without moving) pets it instead of clicking.
    private readonly DispatcherTimer _holdTimer;
    private PetViewModel? _pettedPet;

    private void Plate_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pressPoint = e.GetPosition(this);
        _pressedPet = (e.OriginalSource as FrameworkElement)?.DataContext as PetViewModel;
        if (_pressedPet is { UseMascot: true }) _holdTimer.Start();
    }

    private void StartPetting()
    {
        _holdTimer.Stop();
        if (_pressPoint is null || _pressedPet is null || Mouse.LeftButton != MouseButtonState.Pressed) return;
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

    private void Plate_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressPoint is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(this) - start;
        if (Math.Abs(d.X) < 4 && Math.Abs(d.Y) < 4) return;

        // Petting allows a bit of wobble but no dragging.
        if (_pettedPet is not null) return;
        _holdTimer.Stop();
        _pressPoint = null;
        _pressedPet = null;
        Card.IsOpen = false;
        try { DragMove(); } catch (InvalidOperationException) { }
        UpdateAnchor();
        SavePosition();
    }

    private void Plate_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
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
        Dispatcher.BeginInvoke(() => OnPetDone(pet), DispatcherPriority.Loaded);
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

    public void SavePosition()
    {
        _settings.Left = Left;
        _settings.Top = Top;
        _settings.Right = _anchorRight ? Left + ActualWidth : null;
        _settings.Save();
    }

    private void RestorePosition()
    {
        var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);

        if (_settings.Left is { } l && _settings.Top is { } t
            && vs.Contains(new Point(l + 20, t + 20)))
        {
            Left = l;
            Top = t;
            UpdateAnchor();
            // The plate may be wider or narrower than when it was saved: keep the edge it grows away from.
            if (_anchorRight && _settings.Right is { } r && vs.Contains(new Point(r - 20, t + 20)))
                Left = r - ActualWidth;
            return;
        }

        // Bottom-right, but left of the area where Windows shows toasts.
        var wa = SystemParameters.WorkArea;
        Left = wa.Right - ActualWidth - 400;
        Top = wa.Bottom - ActualHeight - 16;
        UpdateAnchor();
    }

    // ---- grow towards the middle of the screen ----

    private bool _anchorRight;

    /// <summary>On the right half of its monitor the widget keeps its right edge and grows to the left.</summary>
    private void UpdateAnchor()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var rect)) return;
        var screen = System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea; // both in physical pixels
        var center = (rect.Left + rect.Right) / 2;
        _anchorRight = center > screen.Left + screen.Width / 2;
        AlignCard();
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_anchorRight || !e.WidthChanged || e.PreviousSize.Width <= 0) return;
        Left -= e.NewSize.Width - e.PreviousSize.Width;
        AlignCard();
    }

    /// <summary>The hover card hangs from the plate's left edge, or from its right edge when anchored right.</summary>
    private void AlignCard()
    {
        var cardWidth = CardBody.Width + CardBody.Margin.Left + CardBody.Margin.Right;
        Card.HorizontalOffset = _anchorRight ? Plate.ActualWidth - cardWidth + CardBody.Margin.Right : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    // ---- context menu ----

    private void Option_Click(object sender, RoutedEventArgs e)
    {
        _settings.ToastEnabled = ToastItem.IsChecked;
        _settings.QuietWhenFocused = QuietItem.IsChecked;
        _settings.LimitWarnings = LimitWarnItem.IsChecked;
        _settings.DimWhenIdle = DimItem.IsChecked;
        _settings.Mascots = MascotItem.IsChecked;
        _settings.SeasonalDecor = SeasonalItem.IsChecked;
        foreach (var a in _agents)
        {
            a.UseMascot = _settings.Mascots;
            a.Seasonal = _settings.SeasonalDecor;
        }
        _settings.HideInFullscreen = FullscreenItem.IsChecked;
        _settings.ExcludeFromCapture = CaptureItem.IsChecked;
        _settings.Save();
        UpdateDim();
        UpdateAutoHide();
        ApplyCaptureExclusion();
    }

    // ---- full-screen apps / screen sharing ----

    private readonly DispatcherTimer _fullscreenTimer;
    private bool _userHidden;
    private bool _autoHidden;

    /// <summary>Tray "show / hide": the user's choice, independent of the automatic full-screen hiding.</summary>
    public void ToggleUserVisibility()
    {
        _userHidden = !_userHidden;
        ApplyVisibility();
    }

    private void UpdateAutoHide()
    {
        var hide = _settings.HideInFullscreen && IsFullscreenAppInFront();
        if (hide == _autoHidden) return;
        _autoHidden = hide;
        ApplyVisibility();
    }

    private void ApplyVisibility()
    {
        var visible = !_userHidden && !_autoHidden;
        if (visible && !IsVisible) Show();
        else if (!visible && IsVisible)
        {
            Card.IsOpen = false;
            Hide();
        }
    }

    private static bool IsFullscreenAppInFront()
    {
        // Windows' own notion of "don't disturb": full-screen app, D3D game or presentation mode.
        if (SHQueryUserNotificationState(out var state) != 0) return false;
        return state is QUNS_BUSY or QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE;
    }

    /// <summary>WDA_EXCLUDEFROMCAPTURE: visible on the monitor, absent from screen sharing, recordings and screenshots.</summary>
    private void ApplyCaptureExclusion()
    {
        var affinity = _settings.ExcludeFromCapture ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero) SetWindowDisplayAffinity(hwnd, affinity);
        if (Card.IsOpen && PresentationSource.FromVisual(CardBody) is HwndSource popup)
            SetWindowDisplayAffinity(popup.Handle, affinity);
    }

    // The hover card is a separate popup window: apply the same affinity whenever it opens.
    private void Card_Opened(object? sender, EventArgs e)
    {
        ApplyCaptureExclusion();
        UpdateNightHint();
    }

    /// <summary>Between 1 and 6 AM, with agents still busy: a gentle hint at the bottom of the card.</summary>
    private void UpdateNightHint()
    {
        var now = DateTime.Now;
        var busy = _agents.Any(a => a.ActiveSessions.Count > 0);
        var late = now.Hour is >= 1 and < 6;
        NightHint.Visibility = late && busy ? Visibility.Visible : Visibility.Collapsed;
        NightHintText.Text = $"It's {now:h:mm tt}. The agents can keep going, but maybe call it a night?";
    }

    private const int QUNS_BUSY = 2;
    private const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;
    private const int QUNS_PRESENTATION_MODE = 4;
    private const uint WDA_NONE = 0x0;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x11;

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);

    private void AutostartItem_Click(object sender, RoutedEventArgs e)
    {
        try { Settings.AutostartEnabled = AutostartItem.IsChecked; }
        catch { AutostartItem.IsChecked = Settings.AutostartEnabled; }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => _refreshLimits();

    private void Hide_Click(object sender, RoutedEventArgs e) => ToggleUserVisibility();

    private void Exit_Click(object sender, RoutedEventArgs e) => _exit();

    // ---- keep out of Alt+Tab ----

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x00000080;
    private const long WS_EX_APPWINDOW = 0x00040000;

    private void HideFromAltTab()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var style = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        style = (style | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(style));
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}
