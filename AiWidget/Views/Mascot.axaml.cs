using System.ComponentModel;
using AiWidget.Animation;
using AiWidget.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;

namespace AiWidget.Views;

/// <summary>
/// A small creature in place of the agent glyph. Base state: sleeps when idle, types while working,
/// waves while waiting for permission, jumps when a task is done. On top of that, in layers:
/// the tool in use (hammer / magnifier / pencil / globe / little helpers for sub-agents), a coffee mug on long runs,
/// tired eyes and sweat when limits run low, a grumble when a tool call fails, eyes that follow the cursor,
/// seasonal and night-time decorations, and short scenes (cheer, stretch, yawn, startle, clap, high five, petting).
/// Animations run only while the control is visible, at low frame rates (see <see cref="Tween"/>).
/// </summary>
public partial class Mascot : UserControl
{
    public static readonly StyledProperty<IBrush> BodyBrushProperty =
        AvaloniaProperty.Register<Mascot, IBrush>(nameof(BodyBrush), Brushes.Gray);

    public static readonly StyledProperty<IBrush> PawBrushProperty =
        AvaloniaProperty.Register<Mascot, IBrush>(nameof(PawBrush), Brushes.DimGray);

    public IBrush BodyBrush
    {
        get => GetValue(BodyBrushProperty);
        set => SetValue(BodyBrushProperty, value);
    }

    public IBrush PawBrush
    {
        get => GetValue(PawBrushProperty);
        set => SetValue(PawBrushProperty, value);
    }

    private static readonly TimeSpan GrumbleFor = TimeSpan.FromSeconds(2.5);

    private static readonly AvaloniaProperty<double> X = TranslateTransform.XProperty;
    private static readonly AvaloniaProperty<double> Y = TranslateTransform.YProperty;
    private static readonly AvaloniaProperty<double> Angle = RotateTransform.AngleProperty;
    private static readonly AvaloniaProperty<double> ScaleX = ScaleTransform.ScaleXProperty;
    private static readonly AvaloniaProperty<double> ScaleY = ScaleTransform.ScaleYProperty;
    private static readonly AvaloniaProperty<double> Alpha = OpacityProperty;

    private PetViewModel? _pet;
    private TopLevel? _window;
    private bool _mouseInside;

    private Indicator? _shown;          // base state on screen (null: nothing running)
    private ToolKind? _toolShown;       // tool layer on screen (null: off)
    private int _helpersShown;
    private bool _coffeeShown;
    private bool _sweating;
    private bool _overlay;              // a short scene is playing instead of the base state
    private bool _petting;
    private bool _decorOn;
    private DateOnly _stretchedOn;

    private readonly AnimSet _state = new();
    private readonly AnimSet _tool = new();
    private readonly AnimSet _coffee = new();
    private readonly AnimSet _sweat = new();
    private readonly AnimSet _grumble = new();
    private readonly AnimSet _decor = new();
    private readonly DispatcherTimer _grumbleTimer;
    private readonly DispatcherTimer _overlayTimer;
    private readonly DispatcherTimer _clock;
    private readonly List<(TranslateTransform Move, RotateTransform Spin)> _confetti = new();
    private readonly List<(Control Bit, TranslateTransform Move)> _bits = new();
    private readonly List<(Control Flake, TranslateTransform Move)> _snow = new();
    private readonly List<(Control Heart, TranslateTransform Move)> _hearts = new();
    private readonly Canvas _snowLayer;
    private readonly Canvas _heartLayer;

    // Transforms the animations drive (Avalonia's XAML only generates fields for controls, so they live here).
    private readonly ScaleTransform ShadowScale = new();
    private readonly ScaleTransform RigScale = new();
    private readonly RotateTransform RigTilt = new();
    private readonly TranslateTransform RigMove = new();
    private readonly RotateTransform HatSpin = new();
    private readonly RotateTransform WaveSpin = new();
    private readonly ScaleTransform EyesBlink = new();
    private readonly TranslateTransform EyesShift = new();
    private readonly TranslateTransform EyesGaze = new();
    private readonly TranslateTransform PeekGaze = new();
    private readonly TranslateTransform MugMove = new();
    private readonly TranslateTransform Steam1Move = new();
    private readonly TranslateTransform Steam2Move = new();
    private readonly RotateTransform ToolSwing = new();
    private readonly ScaleTransform GlobeTurn = new();
    private readonly TranslateTransform SweatMove = new();
    private readonly TranslateTransform PawLMove = new();
    private readonly TranslateTransform PawRMove = new();
    private readonly ScaleTransform ExclaimPop = new();
    private readonly ScaleTransform SparkLPop = new();
    private readonly ScaleTransform SparkRPop = new();
    private readonly TranslateTransform Z1Move = new();
    private readonly TranslateTransform Z2Move = new();

    public Mascot()
    {
        InitializeComponent();

        Shadow.RenderTransform = ShadowScale;
        Rig.RenderTransform = new TransformGroup { Children = { RigScale, RigTilt, RigMove } };
        ClaudeHat.RenderTransform = HatSpin;
        WaveArm.RenderTransform = WaveSpin;
        EyesOpen.RenderTransform = new TransformGroup { Children = { EyesBlink, EyesShift, EyesGaze } };
        PeekEye.RenderTransform = PeekGaze;
        Mug.RenderTransform = MugMove;
        Steam1.RenderTransform = Steam1Move;
        Steam2.RenderTransform = Steam2Move;
        ToolArm.RenderTransform = ToolSwing;
        GlobeMeridian.RenderTransform = GlobeTurn;
        Sweat.RenderTransform = SweatMove;
        PawL.RenderTransform = PawLMove;
        PawR.RenderTransform = PawRMove;
        Exclaim.RenderTransform = ExclaimPop;
        SparkL.RenderTransform = SparkLPop;
        SparkR.RenderTransform = SparkRPop;
        Z1.RenderTransform = Z1Move;
        Z2.RenderTransform = Z2Move;

        foreach (var piece in Confetti.Children)
        {
            var move = new TranslateTransform();
            var spin = new RotateTransform { CenterX = 1, CenterY = 1.5 };
            piece.RenderTransformOrigin = RelativePoint.TopLeft;
            piece.RenderTransform = new TransformGroup { Children = { spin, move } };
            _confetti.Add((move, spin));
        }
        foreach (var bit in Bits.Children)
        {
            var move = new TranslateTransform();
            bit.RenderTransform = move;
            _bits.Add((bit, move));
        }

        _snowLayer = BuildSnow();
        Stage.Children.Add(_snowLayer); // in front, light enough not to hide the face
        _heartLayer = BuildHearts();
        Stage.Children.Add(_heartLayer);

        _grumbleTimer = new DispatcherTimer { Interval = GrumbleFor };
        _grumbleTimer.Tick += (_, _) => EndGrumble();
        _overlayTimer = new DispatcherTimer();
        _overlayTimer.Tick += (_, _) => EndOverlay();
        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _clock.Tick += (_, _) => Clock_Tick();

        DataContextChanged += (_, _) => { if (IsAttached) Attach(DataContext as PetViewModel); };
        AttachedToVisualTree += (_, _) =>
        {
            Attach(DataContext as PetViewModel);
            HookWindow(TopLevel.GetTopLevel(this));
            _clock.Start();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            Attach(null);
            HookWindow(null);
            _clock.Stop();
        };
    }

    private bool IsAttached => TopLevel.GetTopLevel(this) is not null;

    /// <summary>Shown on screen: this control and its window (hidden windows don't animate).</summary>
    private bool Live => IsVisible && _window is { IsVisible: true };

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty) Refresh(force: true);
    }

    // ---- binding to the pet ----

    private void Attach(PetViewModel? pet)
    {
        if (ReferenceEquals(pet, _pet)) return;
        if (_pet is not null)
        {
            _pet.PropertyChanged -= Pet_PropertyChanged;
            _pet.ToolFailed -= Pet_ToolFailed;
            _pet.LimitsRestored -= Pet_LimitsRestored;
            _pet.PettingChanged -= Pet_PettingChanged;
            _pet.Poked -= Pet_Poked;
            _pet.Applaud -= Pet_Applaud;
            _pet.HighFive -= Pet_HighFive;
        }
        _pet = pet;
        if (pet is null)
        {
            StopEverything();
            return;
        }

        pet.PropertyChanged += Pet_PropertyChanged;
        pet.ToolFailed += Pet_ToolFailed;
        pet.LimitsRestored += Pet_LimitsRestored;
        pet.PettingChanged += Pet_PettingChanged;
        pet.Poked += Pet_Poked;
        pet.Applaud += Pet_Applaud;
        pet.HighFive += Pet_HighFive;

        var color = pet.AccentColor;
        BodyBrush = new ImmutableSolidColorBrush(color);
        PawBrush = new ImmutableSolidColorBrush(Color.FromRgb((byte)(color.R * 0.78), (byte)(color.G * 0.78), (byte)(color.B * 0.78)));

        var claude = pet.Kind == AgentKind.Claude;
        BodyRound.IsVisible = claude;
        BodySquare.IsVisible = !claude;

        _shown = null;
        _decorOn = false;
        Refresh(force: true);
    }

    private void Pet_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PetViewModel.Indicator):
                Refresh(force: false);
                break;
            case nameof(PetViewModel.Tool) or nameof(PetViewModel.Helpers):
                ApplyTool();
                break;
            case nameof(PetViewModel.LongRunning):
                ApplyCoffee();
                break;
            case nameof(PetViewModel.LimitLevel):
                UpdateSweat();
                UpdateTired();
                break;
            case nameof(PetViewModel.Seasonal):
                UpdateDecor();
                break;
        }
    }

    private void Pet_ToolFailed()
    {
        if (!Live || _overlay || _shown != Indicator.Working) return;
        StartGrumble();
    }

    private void Pet_LimitsRestored() => StartOverlay(Celebrate, 3);

    private void Pet_PettingChanged(bool on)
    {
        if (on)
        {
            _petting = true;
            StartOverlay(Petting, seconds: null);
        }
        else if (_petting)
        {
            _petting = false;
            EndOverlay();
        }
    }

    private void Pet_Poked()
    {
        if (_overlay || _shown != Indicator.Idle) return;
        StartOverlay(Startle, 1.1);
    }

    private void Pet_Applaud(int direction)
    {
        // Someone else is waiting or celebrating already: leave them be.
        if (_overlay || _shown is not (Indicator.Idle or Indicator.Working)) return;
        StartOverlay(() => Clap(direction), 1.7);
    }

    private void Pet_HighFive(int direction)
    {
        if (_petting) return;
        StartOverlay(() => SlapHands(direction), 1.9);
    }

    private void Clock_Tick()
    {
        if (!Live) return;
        UpdateDecor();
        // Working in the small hours: the occasional yawn.
        if (IsNight && _shown == Indicator.Working && !_overlay && Random.Shared.NextDouble() < 0.4)
            StartOverlay(Yawn, 1.6);
    }

    /// <summary>The clock the mascots go by (replaceable for previews).</summary>
    public static Func<DateTime> Clock { get; set; } = () => DateTime.Now;

    private static bool IsNight => Clock().Hour < 6;
    private static bool IsMorning => Clock().Hour is >= 6 and < 11;

    // ---- base state (the other parts: Mascot.Scenes.cs, Mascot.Layers.cs) ----

    private void Refresh(bool force)
    {
        if (_pet is null) return;
        if (!Live)
        {
            StopEverything();
            return;
        }

        UpdateSweat();
        UpdateDecor();
        if (_overlay) return;

        var indicator = _pet.Indicator;
        if (force || indicator != _shown)
        {
            // First job of the morning: stretch before getting to work.
            var today = DateOnly.FromDateTime(Clock());
            if (_shown == Indicator.Idle && indicator == Indicator.Working && IsMorning && _stretchedOn != today)
            {
                _stretchedOn = today;
                StartOverlay(Stretch, 1.8);
                return;
            }

            if (indicator != Indicator.Working) EndGrumble();
            StopLayers();
            ResetPose();
            _shown = indicator;
            switch (indicator)
            {
                case Indicator.Idle: Sleep(); break;
                case Indicator.Working: Type(); break;
                case Indicator.Waiting: Wave(); break;
                case Indicator.Done: Celebrate(); break;
            }
        }
        ApplyTool();
        ApplyCoffee();
        UpdateTired();
    }

    /// <summary>Eyes closed, slow breathing, floating "z". Opens one eye when the cursor comes by.</summary>
    private void Sleep()
    {
        EyesOpen.IsVisible = false;
        EyesClosed.IsVisible = true;
        if (_mouseInside) SetPeek(true);

        _state.Run(RigScale, ScaleY, Anim.Loop(1, 0.95, 2.2, fps: 10));
        _state.Run(RigScale, ScaleX, Anim.Loop(1, 1.02, 2.2, fps: 10));
        Floating(Z1, Z1Move, begin: 0);
        Floating(Z2, Z2Move, begin: 1.4);
    }

    /// <summary>At the laptop: bobbing and swaying, eyes down and blinking, the hat busy.</summary>
    private void Type()
    {
        Laptop.IsVisible = true;
        EyesShift.Y = 1.2;
        Blink();

        _state.Run(PawLMove, Y, Anim.Loop(0, -2.2, 0.15, fps: 30));
        _state.Run(PawRMove, Y, Anim.Loop(0, -2.2, 0.15, fps: 30, begin: 0.15));
        _state.Run(RigMove, Y, Anim.Loop(0, -1.3, 0.15, fps: 30));
        _state.Run(RigTilt, Angle, Anim.Loop(-5, 5, 0.6, fps: 30, ease: Ease.SineOut));

        if (_pet?.Kind == AgentKind.Claude)
            _state.Run(HatSpin, Angle, new Anim(0, 360, 3) { Repeat = Anim.Forever, Fps = 20 });
        else
            _state.Run(AntennaBall, Alpha, Anim.Loop(1, 0.25, 0.4, fps: 20));
    }

    /// <summary>Waving one arm with an open mouth: "over here!"</summary>
    private void Wave()
    {
        PawL.IsVisible = false;
        WaveArm.IsVisible = true;
        MouthO.IsVisible = true;
        Blink();

        _state.Run(WaveSpin, Angle, Anim.Loop(-28, 14, 0.3, fps: 30, ease: Ease.SineOut));
        _state.Run(RigMove, Y, Anim.Loop(0, -1.2, 0.3, fps: 30, ease: Ease.SineOut));
    }

    /// <summary>Arms up, happy eyes, three jumps and confetti, then a contented smile.</summary>
    private void Celebrate()
    {
        PawL.IsVisible = false;
        PawR.IsVisible = false;
        ArmsUp.IsVisible = true;
        HappyFace();

        Jump(times: 3);

        Confetti.IsVisible = true;
        for (var i = 0; i < _confetti.Count; i++)
        {
            var (move, spin) = _confetti[i];
            var begin = 0.08 * i;
            var drift = (i % 2 == 0 ? -1 : 1) * (1.5 + i % 3);
            _state.Run(move, Y, new Anim(-4, 30, 1.5) { Begin = begin });
            _state.Run(move, X, new Anim(0, drift, 1.5) { Begin = begin });
            _state.Run(spin, Angle, new Anim(0, 540, 1.5) { Begin = begin });
        }
        _state.Run(Confetti, Alpha, Anim.Curve(1.9, (0, 1), (1.2, 1), (1.9, 0)));
    }

    // ---- helpers ----

    private void Blink() =>
        _state.Run(EyesBlink, ScaleY,
            Anim.Keys(3.8, (0, 1), (3.6, 1), (3.7, 0.1), (3.8, 1)).Copy(repeat: Anim.Forever, fps: 20));

    private void Floating(Control z, TranslateTransform move, double begin)
    {
        const double period = 2.8;
        _state.Run(move, Y, new Anim(2, -5, period) { Begin = begin, Repeat = Anim.Forever, Fps = 10 });
        _state.Run(move, X, new Anim(0, 2.5, period) { Begin = begin, Repeat = Anim.Forever, Fps = 10 });
        _state.Run(z, Alpha, Anim.LoopCurve(period, begin, (0, 0), (period * 0.3, 0.9), (period, 0)));
    }

    private void StopLayers()
    {
        _state.Stop();
        _tool.Stop();
        _coffee.Stop();
        _toolShown = null;
        _helpersShown = 0;
        _coffeeShown = false;
    }

    private void StopEverything()
    {
        StopLayers();
        EndGrumble();
        _sweat.Stop();
        _sweating = false;
        Sweat.IsVisible = false;
        _decor.Stop();
        _decorOn = false;
        _snowLayer.IsVisible = false;
        _overlayTimer.Stop();
        _overlay = false;
        _petting = false;
        _shown = null;
    }

    /// <summary>Back to the neutral pose: open eyes, paws down, no props.</summary>
    private void ResetPose()
    {
        EyesOpen.IsVisible = true;
        EyesClosed.IsVisible = false;
        PeekEyes.IsVisible = false;
        EyesHappy.IsVisible = false;
        Smile.IsVisible = false;
        MouthO.IsVisible = false;
        YawnMouth.IsVisible = false;
        Cheeks.IsVisible = false;
        WaveArm.IsVisible = false;
        ArmsUp.IsVisible = false;
        Laptop.IsVisible = false;
        Bits.IsVisible = false;
        ToolArm.IsVisible = false;
        Mug.IsVisible = false;
        Confetti.IsVisible = false;
        Exclaim.IsVisible = false;
        SparkL.IsVisible = false;
        SparkR.IsVisible = false;
        _heartLayer.IsVisible = false;
        PawL.IsVisible = true;
        PawR.IsVisible = true;
        EyesShift.X = EyesShift.Y = 0;
        RigTilt.Angle = 0;
        ToolSwing.Angle = 0;
        WaveSpin.Angle = 0;
        Z1.Opacity = 0;
        Z2.Opacity = 0;
    }

    private static TimeSpan Sec(double s) => TimeSpan.FromSeconds(s);
}
