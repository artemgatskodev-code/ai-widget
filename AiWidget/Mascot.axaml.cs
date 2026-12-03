using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;

namespace AiWidget;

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
    private static readonly AvaloniaProperty<double> Fade_ = OpacityProperty;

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

    // ---- base state ----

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

        _state.Run(RigScale, ScaleY, Loop(1, 0.95, 2.2, fps: 10));
        _state.Run(RigScale, ScaleX, Loop(1, 1.02, 2.2, fps: 10));
        Floating(Z1, Z1Move, begin: 0);
        Floating(Z2, Z2Move, begin: 1.4);
    }

    /// <summary>At the laptop: bobbing and swaying, eyes down and blinking, the hat busy.</summary>
    private void Type()
    {
        Laptop.IsVisible = true;
        EyesShift.Y = 1.2;
        Blink();

        _state.Run(PawLMove, Y, Loop(0, -2.2, 0.15, fps: 30));
        _state.Run(PawRMove, Y, Loop(0, -2.2, 0.15, fps: 30, begin: 0.15));
        _state.Run(RigMove, Y, Loop(0, -1.3, 0.15, fps: 30));
        _state.Run(RigTilt, Angle, Loop(-5, 5, 0.6, fps: 30, ease: Ease.SineOut));

        if (_pet?.Kind == AgentKind.Claude)
            _state.Run(HatSpin, Angle, new Anim(0, 360, 3) { Repeat = Anim.Forever, Fps = 20 });
        else
            _state.Run(AntennaBall, Fade_, Loop(1, 0.25, 0.4, fps: 20));
    }

    /// <summary>Waving one arm with an open mouth: "over here!"</summary>
    private void Wave()
    {
        PawL.IsVisible = false;
        WaveArm.IsVisible = true;
        MouthO.IsVisible = true;
        Blink();

        _state.Run(WaveSpin, Angle, Loop(-28, 14, 0.3, fps: 30, ease: Ease.SineOut));
        _state.Run(RigMove, Y, Loop(0, -1.2, 0.3, fps: 30, ease: Ease.SineOut));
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
        _state.Run(Confetti, Fade_, Fade(1.9, (0, 1), (1.2, 1), (1.9, 0)));
    }

    // ---- short scenes ----

    /// <summary>Plays a scene in place of the base state; ends after <paramref name="seconds"/> (null: when told to).</summary>
    private void StartOverlay(Action draw, double? seconds)
    {
        if (!Live || _pet is null) return;
        EndGrumble();
        StopLayers();
        ResetPose();
        _overlay = true;
        _shown = null;
        draw();
        UpdateTired();
        _overlayTimer.Stop();
        if (seconds is { } s)
        {
            _overlayTimer.Interval = Sec(s);
            _overlayTimer.Start();
        }
    }

    private void EndOverlay()
    {
        _overlayTimer.Stop();
        if (!_overlay) return;
        _overlay = false;
        Refresh(force: true);
    }

    /// <summary>Held under the cursor: eyes shut with pleasure, blushing, hearts floating up.</summary>
    private void Petting()
    {
        HappyFace();
        _state.Run(RigScale, ScaleY, Loop(1, 0.93, 0.45, fps: 20, ease: Ease.SineOut));
        _state.Run(RigScale, ScaleX, Loop(1, 1.04, 0.45, fps: 20, ease: Ease.SineOut));
        _state.Run(RigTilt, Angle, Loop(-4, 4, 0.9, fps: 20, ease: Ease.SineOut));

        _heartLayer.IsVisible = true;
        const double period = 1.5;
        for (var i = 0; i < _hearts.Count; i++)
        {
            var (heart, move) = _hearts[i];
            var begin = period / _hearts.Count * i;
            _state.Run(move, Y, new Anim(2, -7, period) { Begin = begin, Repeat = Anim.Forever, Fps = 20 });
            _state.Run(heart, Fade_, Fade(period, begin, (0, 0), (0.25, 1), (period, 0)));
        }
    }

    /// <summary>Poked while asleep: eyes wide, a jump and a "!".</summary>
    private void Startle()
    {
        MouthO.IsVisible = true;
        Exclaim.IsVisible = true;
        _state.Run(EyesBlink, ScaleY, new Anim(1, 1.3, 0.08));
        _state.Run(EyesBlink, ScaleX, new Anim(1, 1.15, 0.08));
        _state.Run(RigMove, Y, new Anim(0, -4, 0.12) { AutoReverse = true, Ease = Ease.QuadOut });
        _state.Run(ExclaimPop, ScaleX, new Anim(0, 1, 0.2) { Ease = Ease.BackOut(0.6) });
        _state.Run(ExclaimPop, ScaleY, new Anim(0, 1, 0.2) { Ease = Ease.BackOut(0.6) });
    }

    /// <summary>Morning: arms up, a big yawn, a long stretch.</summary>
    private void Stretch()
    {
        PawL.IsVisible = false;
        PawR.IsVisible = false;
        ArmsUp.IsVisible = true;
        EyesOpen.IsVisible = false;
        EyesClosed.IsVisible = true;
        YawnMouth.IsVisible = true;
        _state.Run(RigScale, ScaleY, new Anim(1, 1.09, 0.7) { AutoReverse = true, Ease = Ease.SineOut, Fps = 24 });
        _state.Run(RigScale, ScaleX, new Anim(1, 0.95, 0.7) { AutoReverse = true, Ease = Ease.SineOut, Fps = 24 });
    }

    /// <summary>Late at night at the laptop: a yawn.</summary>
    private void Yawn()
    {
        Laptop.IsVisible = true;
        EyesOpen.IsVisible = false;
        EyesClosed.IsVisible = true;
        YawnMouth.IsVisible = true;
        _state.Run(RigScale, ScaleY, new Anim(1, 1.05, 0.6) { AutoReverse = true, Ease = Ease.SineOut, Fps = 20 });
        _state.Run(RigTilt, Angle, new Anim(0, -6, 0.6) { AutoReverse = true, Ease = Ease.SineOut, Fps = 20 });
    }

    /// <summary>A neighbour finished: turn towards it and clap.</summary>
    private void Clap(int direction)
    {
        HappyFace();
        RigTilt.Angle = 6 * direction;
        _state.Run(PawLMove, Y, new Anim(0, -4.5, 0.12));
        _state.Run(PawRMove, Y, new Anim(0, -4.5, 0.12));
        _state.Run(PawLMove, X, new Anim(0, 4.6, 0.11) { AutoReverse = true, Repeat = 6, Begin = 0.12 });
        _state.Run(PawRMove, X, new Anim(0, -4.6, 0.11) { AutoReverse = true, Repeat = 6, Begin = 0.12 });
        Jump(times: 1);
    }

    /// <summary>Finished together with a neighbour: raise the paw on its side and slap.</summary>
    private void SlapHands(int direction)
    {
        HappyFace();
        RigTilt.Angle = 5 * direction;
        TextBlock spark;
        ScaleTransform pop;
        if (direction > 0)
        {
            PawR.IsVisible = false;
            ToolArm.IsVisible = true;
            _state.Run(ToolSwing, Angle, new Anim(10, -22, 0.18) { AutoReverse = true, Repeat = 2 });
            spark = SparkR;
            pop = SparkRPop;
        }
        else
        {
            PawL.IsVisible = false;
            WaveArm.IsVisible = true;
            _state.Run(WaveSpin, Angle, new Anim(-10, 22, 0.18) { AutoReverse = true, Repeat = 2 });
            spark = SparkL;
            pop = SparkLPop;
        }
        spark.IsVisible = true;
        _state.Run(pop, ScaleX, WithBegin(Anim.Keys(0.9, (0, 0), (0.15, 1.5), (0.3, 1), (0.9, 0)), 0.16));
        _state.Run(pop, ScaleY, WithBegin(Anim.Keys(0.9, (0, 0), (0.15, 1.5), (0.3, 1), (0.9, 0)), 0.16));
        Jump(times: 1);
    }

    private void HappyFace()
    {
        EyesOpen.IsVisible = false;
        EyesHappy.IsVisible = true;
        Smile.IsVisible = true;
        Cheeks.IsVisible = true;
    }

    private void Jump(int times)
    {
        _state.Run(RigMove, Y, new Anim(0, -4.5, 0.26) { AutoReverse = true, Repeat = times, Ease = Ease.QuadOut });
        _state.Run(ShadowScale, ScaleX, new Anim(1, 0.65, 0.26) { AutoReverse = true, Repeat = times });
    }

    // ---- layer: tool in the right paw ----

    private void ApplyTool()
    {
        ToolKind? want = Live && !_overlay && _shown == Indicator.Working ? _pet?.Tool ?? ToolKind.None : null;
        var helpers = want == ToolKind.Agent ? _pet?.Helpers ?? 1 : 0;
        if (want == _toolShown && helpers == _helpersShown) return;
        _toolShown = want;
        _helpersShown = helpers;

        _tool.Stop();
        ToolArm.IsVisible = false;
        ToolSwing.Angle = 0;
        Hammer.IsVisible = false;
        Magnifier.IsVisible = false;
        Pencil.IsVisible = false;
        Globe.IsVisible = false;
        Bits.IsVisible = false;
        if (want is null) return;

        PawR.IsVisible = want == ToolKind.None;
        switch (want)
        {
            case ToolKind.None:
                // Just typing: code symbols popping out on both sides, one after another.
                Bits.IsVisible = true;
                const double period = 1.2;
                for (var i = 0; i < _bits.Count; i++)
                {
                    var (bit, move) = _bits[i];
                    var begin = period / _bits.Count * i;
                    var side = i % 2 == 0 ? -1 : 1;
                    _tool.Run(move, Y, new Anim(4, -12, period) { Begin = begin, Repeat = Anim.Forever, Fps = 24 });
                    _tool.Run(move, X, new Anim(0, side * 3, period) { Begin = begin, Repeat = Anim.Forever, Fps = 24 });
                    _tool.Run(bit, Fade_, Fade(period, begin, (0, 0), (period * 0.2, 1), (period, 0)));
                }
                break;

            case ToolKind.Shell:
                // Hammering away.
                ToolArm.IsVisible = Hammer.IsVisible = true;
                _tool.Run(ToolSwing, Angle, new Anim(-12, 28, 0.22) { AutoReverse = true, Repeat = Anim.Forever, Ease = Ease.QuadIn });
                break;

            case ToolKind.Search:
                // Scanning with the magnifier.
                ToolArm.IsVisible = Magnifier.IsVisible = true;
                _tool.Run(ToolSwing, Angle, Loop(-10, 8, 0.7, fps: 24, ease: Ease.SineOut));
                break;

            case ToolKind.Edit:
                // Scribbling with the pencil.
                ToolArm.IsVisible = Pencil.IsVisible = true;
                _tool.Run(ToolSwing, Angle, Loop(-4, 6, 0.11, fps: 30));
                break;

            case ToolKind.Web:
                // Turning the globe.
                ToolArm.IsVisible = Globe.IsVisible = true;
                _tool.Run(GlobeTurn, ScaleX, Loop(1, -1, 0.9, fps: 24, ease: Ease.SineOut));
                _tool.Run(ToolSwing, Angle, Loop(-3, 3, 0.9, fps: 24, ease: Ease.SineOut));
                break;

            case ToolKind.Agent:
                // Sub-agents: helper tiles pop up next to the tile; the mascot points at them.
                ToolArm.IsVisible = true;
                _tool.Run(ToolSwing, Angle, Loop(48, 58, 0.5, fps: 20, ease: Ease.SineOut));
                break;
        }
    }

    // ---- layer: coffee on long runs ----

    private void ApplyCoffee()
    {
        var want = Live && !_overlay && _shown == Indicator.Working && _pet?.LongRunning == true;
        if (want == _coffeeShown) return;
        _coffeeShown = want;

        _coffee.Stop();
        Mug.IsVisible = want;
        if (_shown == Indicator.Working) PawL.IsVisible = !want;
        if (!want) return;

        _coffee.Run(MugMove, Y, Loop(0, -1, 1.6, fps: 12, ease: Ease.SineOut));
        Steam(Steam1, Steam1Move, begin: 0);
        Steam(Steam2, Steam2Move, begin: 0.9);
    }

    private void Steam(Control puff, TranslateTransform move, double begin)
    {
        const double period = 1.8;
        _coffee.Run(move, Y, new Anim(1, -3, period) { Begin = begin, Repeat = Anim.Forever, Fps = 12 });
        _coffee.Run(puff, Fade_, Fade(period, begin, (0, 0), (period * 0.3, 1), (period, 0)));
    }

    // ---- layer: limits ----

    /// <summary>Heavy eyelids and bags while a limit is running low (not during scenes or celebrating).</summary>
    private void UpdateTired()
    {
        var tired = _pet is { LimitLevel: not LimitLevel.Normal } && _shown != Indicator.Done && !_overlay;
        Lids.IsVisible = tired;
        Bags.IsVisible = tired;
    }

    private void UpdateSweat()
    {
        var sweat = Live && _pet?.LimitLevel == LimitLevel.Critical;
        if (sweat == _sweating) return;
        _sweating = sweat;
        _sweat.Stop();
        Sweat.IsVisible = sweat;
        if (!sweat) return;

        _sweat.Run(SweatMove, Y, new Anim(0, 3, 1.4) { Repeat = Anim.Forever, Fps = 15 });
        _sweat.Run(Sweat, Fade_, Fade(1.4, 0, (0, 1), (0.9, 1), (1.4, 0)));
    }

    // ---- layer: decorations (season, night) ----

    /// <summary>
    /// Night (00:00-06:00): a sleeping cap. Holiday season (December to mid-January): a Santa hat for Claude,
    /// lights on the antenna for Codex, and gentle snow behind both.
    /// </summary>
    private void UpdateDecor()
    {
        if (_pet is null) return;
        var now = Clock();
        var night = IsNight;
        var season = _pet.Seasonal && (now.Month == 12 || (now.Month == 1 && now.Day <= 14));
        var claude = _pet.Kind == AgentKind.Claude;

        NightCap.IsVisible = night;
        SantaHat.IsVisible = season && !night && claude;
        ClaudeHat.IsVisible = claude && !night && !season;
        CodexHat.IsVisible = !claude && !night;
        Garland.IsVisible = !claude && season;

        var on = season && Live;
        if (on == _decorOn) return;
        _decorOn = on;
        _decor.Stop();
        _snowLayer.IsVisible = on;
        if (!on) return;

        for (var i = 0; i < _snow.Count; i++)
        {
            var (_, move) = _snow[i];
            var period = 4.5 + i % 3 * 0.9;
            var begin = i * 0.75;
            _decor.Run(move, Y, new Anim(-4, 42, period) { Begin = begin, Repeat = Anim.Forever, Fps = 10 });
            _decor.Run(move, X, new Anim(0, i % 2 == 0 ? 3 : -3, period / 2)
            {
                Begin = begin, AutoReverse = true, Repeat = Anim.Forever, Ease = Ease.SineOut, Fps = 10,
            });
        }
        if (!claude)
        {
            _decor.Run(Bulb1, Fade_, Loop(1, 0.3, 0.7, fps: 10));
            _decor.Run(Bulb2, Fade_, Loop(0.3, 1, 0.7, fps: 10));
            _decor.Run(Bulb3, Fade_, Loop(1, 0.3, 0.7, fps: 10));
            _decor.Run(Bulb4, Fade_, Loop(0.3, 1, 0.7, fps: 10));
        }
    }

    private Canvas BuildSnow()
    {
        var layer = new Canvas { Width = 40, Height = 40, IsVisible = false, Clip = new EllipseGeometry(new Rect(0, 0, 40, 40)) };
        double[] xs = [6, 13, 19, 25, 31, 9, 28];
        foreach (var x in xs)
        {
            var size = x % 2 == 0 ? 1.7 : 1.3;
            var flake = new Ellipse { Width = size, Height = size, Fill = Brushes.White, Opacity = 0.55 };
            var move = new TranslateTransform(0, -10);
            flake.RenderTransform = move;
            Canvas.SetLeft(flake, x);
            Canvas.SetTop(flake, 0);
            layer.Children.Add(flake);
            _snow.Add((flake, move));
        }
        return layer;
    }

    private Canvas BuildHearts()
    {
        var layer = new Canvas { Width = 40, Height = 40, IsVisible = false };
        var shape = Geometry.Parse("M0,1.2 C0,-0.3 2,-0.3 2,1.1 C2,-0.3 4,-0.3 4,1.2 C4,2.4 2,3.4 2,4 C2,3.4 0,2.4 0,1.2 Z");
        var fill = new ImmutableSolidColorBrush(Color.FromRgb(0xFF, 0x6F, 0x91));
        foreach (var (x, y) in new[] { (7.0, 7.0), (18.0, 2.0), (29.0, 6.0) })
        {
            var heart = new Avalonia.Controls.Shapes.Path { Data = shape, Fill = fill, Opacity = 0 };
            var move = new TranslateTransform();
            heart.RenderTransform = move;
            Canvas.SetLeft(heart, x);
            Canvas.SetTop(heart, y);
            layer.Children.Add(heart);
            _hearts.Add((heart, move));
        }
        return layer;
    }

    // ---- layer: a failed tool call ----

    private void StartGrumble()
    {
        Grumble.IsVisible = true;
        _grumble.Stop();
        _grumble.Run(EyesShift, X, new Anim(-1.2, 1.2, 0.07) { AutoReverse = true, Repeat = 4 });
        var total = GrumbleFor.TotalSeconds;
        _grumble.Run(Grumble, Fade_, Fade(total, (0, 0), (0.15, 1), (total - 0.4, 1), (total, 0)));
        _grumbleTimer.Stop();
        _grumbleTimer.Start();
    }

    private void EndGrumble()
    {
        _grumbleTimer.Stop();
        _grumble.Stop();
        Grumble.IsVisible = false;
    }

    // ---- eyes follow the cursor ----

    private void HookWindow(TopLevel? window)
    {
        if (_window is not null)
        {
            _window.PointerMoved -= Window_PointerMoved;
            _window.PointerExited -= Window_PointerExited;
            _window.PropertyChanged -= Window_PropertyChanged;
        }
        _window = window;
        if (window is null) return;
        window.PointerMoved += Window_PointerMoved;
        window.PointerExited += Window_PointerExited;
        window.PropertyChanged += Window_PropertyChanged;
        Refresh(force: true);
    }

    // Hiding the window (tray "hide", full-screen apps) stops the animations; showing it starts them again.
    private void Window_PropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty) Refresh(force: true);
    }

    private void Window_PointerMoved(object? sender, PointerEventArgs e)
    {
        _mouseInside = true;
        var p = e.GetPosition(this);
        var dx = p.X - 20;
        var dy = p.Y - 19.7;
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 0.01) dx = dy = 0;
        else
        {
            var k = Math.Min(1, len / 25) * 1.3 / len; // up to 1.3px towards the cursor
            dx *= k;
            dy *= k;
        }
        EyesGaze.X = PeekGaze.X = dx;
        EyesGaze.Y = PeekGaze.Y = dy;
        if (_shown == Indicator.Idle && !_overlay) SetPeek(true);
    }

    private void Window_PointerExited(object? sender, PointerEventArgs e)
    {
        _mouseInside = false;
        EyesGaze.X = EyesGaze.Y = PeekGaze.X = PeekGaze.Y = 0;
        if (_shown == Indicator.Idle && !_overlay) SetPeek(false);
    }

    private void SetPeek(bool on)
    {
        PeekEyes.IsVisible = on;
        EyesClosed.IsVisible = !on;
    }

    // ---- helpers ----

    private void Blink() =>
        _state.Run(EyesBlink, ScaleY,
            WithRepeat(Anim.Keys(3.8, (0, 1), (3.6, 1), (3.7, 0.1), (3.8, 1)), Anim.Forever, fps: 20));

    private void Floating(Control z, TranslateTransform move, double begin)
    {
        const double period = 2.8;
        _state.Run(move, Y, new Anim(2, -5, period) { Begin = begin, Repeat = Anim.Forever, Fps = 10 });
        _state.Run(move, X, new Anim(0, 2.5, period) { Begin = begin, Repeat = Anim.Forever, Fps = 10 });
        _state.Run(z, Fade_, Fade(period, begin, (0, 0), (period * 0.3, 0.9), (period, 0)));
    }

    /// <summary>A one-off opacity curve through the given points.</summary>
    private static Anim Fade(double seconds, params (double At, double Value)[] points) =>
        WithRepeat(Anim.Keys(seconds, points), 1, fps: 20);

    /// <summary>A looping opacity curve, starting after <paramref name="begin"/> seconds.</summary>
    private static Anim Fade(double seconds, double begin, params (double At, double Value)[] points) =>
        WithBegin(WithRepeat(Anim.Keys(seconds, points), Anim.Forever, fps: 20), begin);

    private static Anim Loop(double from, double to, double seconds, int fps, double begin = 0, Func<double, double>? ease = null) =>
        new(from, to, seconds) { AutoReverse = true, Repeat = Anim.Forever, Begin = begin, Ease = ease, Fps = fps };

    private static Anim WithRepeat(Anim a, double repeat, int fps) =>
        a.Copy(repeat: repeat, fps: fps);

    private static Anim WithBegin(Anim a, double begin) => a.Copy(begin: begin);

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
