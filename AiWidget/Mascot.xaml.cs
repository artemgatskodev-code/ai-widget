using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace AiWidget;

/// <summary>
/// A small creature in place of the agent glyph. Base state: sleeps when idle, types while working,
/// waves while waiting for permission, jumps when a task is done. On top of that, in layers:
/// the tool in use (hammer / magnifier / pencil / globe / little helpers for sub-agents), a coffee mug on long runs,
/// tired eyes and sweat when limits run low, a grumble when a tool call fails, eyes that follow the cursor,
/// seasonal and night-time decorations, and short scenes (cheer, stretch, yawn, startle, clap, high five, petting).
/// Animations run only while the control is visible, at low frame rates.
/// </summary>
public partial class Mascot : UserControl
{
    public static readonly DependencyProperty BodyBrushProperty =
        DependencyProperty.Register(nameof(BodyBrush), typeof(Brush), typeof(Mascot), new PropertyMetadata(Brushes.Gray));

    public static readonly DependencyProperty PawBrushProperty =
        DependencyProperty.Register(nameof(PawBrush), typeof(Brush), typeof(Mascot), new PropertyMetadata(Brushes.DimGray));

    public Brush BodyBrush
    {
        get => (Brush)GetValue(BodyBrushProperty);
        set => SetValue(BodyBrushProperty, value);
    }

    public Brush PawBrush
    {
        get => (Brush)GetValue(PawBrushProperty);
        set => SetValue(PawBrushProperty, value);
    }

    private static readonly TimeSpan GrumbleFor = TimeSpan.FromSeconds(2.5);
    private static readonly Brush Ink = Frozen(Color.FromRgb(0x1E, 0x1E, 0x25));

    private PetViewModel? _pet;
    private Window? _window;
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
    private readonly List<(UIElement Bit, TranslateTransform Move)> _bits = new();
    private readonly List<(UIElement Flake, TranslateTransform Move)> _snow = new();
    private readonly List<(UIElement Heart, TranslateTransform Move)> _hearts = new();
    private readonly Canvas _snowLayer;
    private readonly Canvas _heartLayer;

    public Mascot()
    {
        InitializeComponent();

        foreach (UIElement piece in Confetti.Children)
        {
            var move = new TranslateTransform();
            var spin = new RotateTransform(0, 1, 1.5);
            piece.RenderTransform = new TransformGroup { Children = { spin, move } };
            _confetti.Add((move, spin));
        }
        foreach (UIElement bit in Bits.Children)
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

        DataContextChanged += (_, e) => Attach(e.NewValue as PetViewModel);
        Loaded += (_, _) =>
        {
            Attach(DataContext as PetViewModel);
            HookWindow(Window.GetWindow(this));
            _clock.Start();
        };
        Unloaded += (_, _) =>
        {
            Attach(null);
            HookWindow(null);
            _clock.Stop();
        };
        IsVisibleChanged += (_, _) => Refresh(force: true);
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

        var color = pet.Accent is SolidColorBrush b ? b.Color : Colors.Gray;
        BodyBrush = Frozen(color);
        PawBrush = Frozen(Color.FromRgb((byte)(color.R * 0.78), (byte)(color.G * 0.78), (byte)(color.B * 0.78)));

        var claude = pet.Kind == AgentKind.Claude;
        BodyRound.Visibility = Show(claude);
        BodySquare.Visibility = Show(!claude);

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
        if (!IsVisible || _overlay || _shown != Indicator.Working) return;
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
        if (!IsVisible) return;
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
        if (!IsVisible)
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
        EyesOpen.Visibility = Visibility.Collapsed;
        EyesClosed.Visibility = Visibility.Visible;
        if (_mouseInside) SetPeek(true);

        _state.Run(RigScale, ScaleTransform.ScaleYProperty, Loop(1, 0.95, 2.2, fps: 10));
        _state.Run(RigScale, ScaleTransform.ScaleXProperty, Loop(1, 1.02, 2.2, fps: 10));
        Floating(Z1, Z1Move, begin: 0);
        Floating(Z2, Z2Move, begin: 1.4);
    }

    /// <summary>At the laptop: bobbing and swaying, eyes down and blinking, the hat busy.</summary>
    private void Type()
    {
        Laptop.Visibility = Visibility.Visible;
        EyesShift.Y = 1.2;
        Blink();

        _state.Run(PawLMove, TranslateTransform.YProperty, Loop(0, -2.2, 0.15, fps: 30));
        _state.Run(PawRMove, TranslateTransform.YProperty, Loop(0, -2.2, 0.15, fps: 30, begin: 0.15));
        _state.Run(RigMove, TranslateTransform.YProperty, Loop(0, -1.3, 0.15, fps: 30));
        _state.Run(RigTilt, RotateTransform.AngleProperty, Loop(-5, 5, 0.6, fps: 30, ease: new SineEase()));

        if (_pet?.Kind == AgentKind.Claude)
            _state.Run(HatSpin, RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, Sec(3)) { RepeatBehavior = RepeatBehavior.Forever }.Fps(20));
        else
            _state.Run(AntennaBall, OpacityProperty, Loop(1, 0.25, 0.4, fps: 20));
    }

    /// <summary>Waving one arm with an open mouth: "over here!"</summary>
    private void Wave()
    {
        PawL.Visibility = Visibility.Collapsed;
        WaveArm.Visibility = Visibility.Visible;
        MouthO.Visibility = Visibility.Visible;
        Blink();

        _state.Run(WaveSpin, RotateTransform.AngleProperty, Loop(-28, 14, 0.3, fps: 30, ease: new SineEase()));
        _state.Run(RigMove, TranslateTransform.YProperty, Loop(0, -1.2, 0.3, fps: 30, ease: new SineEase()));
    }

    /// <summary>Arms up, happy eyes, three jumps and confetti, then a contented smile.</summary>
    private void Celebrate()
    {
        PawL.Visibility = Visibility.Collapsed;
        PawR.Visibility = Visibility.Collapsed;
        ArmsUp.Visibility = Visibility.Visible;
        HappyFace();

        Jump(times: 3);

        Confetti.Visibility = Visibility.Visible;
        for (var i = 0; i < _confetti.Count; i++)
        {
            var (move, spin) = _confetti[i];
            var begin = Sec(0.08 * i);
            var drift = (i % 2 == 0 ? -1 : 1) * (1.5 + i % 3);
            _state.Run(move, TranslateTransform.YProperty, new DoubleAnimation(-4, 30, Sec(1.5)) { BeginTime = begin }.Fps(30));
            _state.Run(move, TranslateTransform.XProperty, new DoubleAnimation(0, drift, Sec(1.5)) { BeginTime = begin }.Fps(30));
            _state.Run(spin, RotateTransform.AngleProperty, new DoubleAnimation(0, 540, Sec(1.5)) { BeginTime = begin }.Fps(30));
        }
        _state.Run(Confetti, OpacityProperty, Fade(1.9, (0, 1), (1.2, 1), (1.9, 0)));
    }

    // ---- short scenes ----

    /// <summary>Plays a scene in place of the base state; ends after <paramref name="seconds"/> (null: when told to).</summary>
    private void StartOverlay(Action draw, double? seconds)
    {
        if (!IsVisible || _pet is null) return;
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
        _state.Run(RigScale, ScaleTransform.ScaleYProperty, Loop(1, 0.93, 0.45, fps: 20, ease: new SineEase()));
        _state.Run(RigScale, ScaleTransform.ScaleXProperty, Loop(1, 1.04, 0.45, fps: 20, ease: new SineEase()));
        _state.Run(RigTilt, RotateTransform.AngleProperty, Loop(-4, 4, 0.9, fps: 20, ease: new SineEase()));

        _heartLayer.Visibility = Visibility.Visible;
        const double period = 1.5;
        for (var i = 0; i < _hearts.Count; i++)
        {
            var (heart, move) = _hearts[i];
            var begin = Sec(period / _hearts.Count * i);
            _state.Run(move, TranslateTransform.YProperty,
                new DoubleAnimation(2, -7, Sec(period)) { BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever }.Fps(20));
            var fade = Fade(period, (0, 0), (0.25, 1), (period, 0));
            fade.BeginTime = begin;
            fade.RepeatBehavior = RepeatBehavior.Forever;
            _state.Run(heart, OpacityProperty, fade);
        }
    }

    /// <summary>Poked while asleep: eyes wide, a jump and a "!".</summary>
    private void Startle()
    {
        MouthO.Visibility = Visibility.Visible;
        Exclaim.Visibility = Visibility.Visible;
        _state.Run(EyesBlink, ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 1.3, Sec(0.08)).Fps(30));
        _state.Run(EyesBlink, ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 1.15, Sec(0.08)).Fps(30));
        _state.Run(RigMove, TranslateTransform.YProperty,
            new DoubleAnimation(0, -4, Sec(0.12)) { AutoReverse = true, EasingFunction = new QuadraticEase() }.Fps(30));
        _state.Run(ExclaimPop, ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0, 1, Sec(0.2)) { EasingFunction = new BackEase { Amplitude = 0.6 } }.Fps(30));
        _state.Run(ExclaimPop, ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0, 1, Sec(0.2)) { EasingFunction = new BackEase { Amplitude = 0.6 } }.Fps(30));
    }

    /// <summary>Morning: arms up, a big yawn, a long stretch.</summary>
    private void Stretch()
    {
        PawL.Visibility = Visibility.Collapsed;
        PawR.Visibility = Visibility.Collapsed;
        ArmsUp.Visibility = Visibility.Visible;
        EyesOpen.Visibility = Visibility.Collapsed;
        EyesClosed.Visibility = Visibility.Visible;
        YawnMouth.Visibility = Visibility.Visible;
        _state.Run(RigScale, ScaleTransform.ScaleYProperty,
            new DoubleAnimation(1, 1.09, Sec(0.7)) { AutoReverse = true, EasingFunction = new SineEase() }.Fps(24));
        _state.Run(RigScale, ScaleTransform.ScaleXProperty,
            new DoubleAnimation(1, 0.95, Sec(0.7)) { AutoReverse = true, EasingFunction = new SineEase() }.Fps(24));
    }

    /// <summary>Late at night at the laptop: a yawn.</summary>
    private void Yawn()
    {
        Laptop.Visibility = Visibility.Visible;
        EyesOpen.Visibility = Visibility.Collapsed;
        EyesClosed.Visibility = Visibility.Visible;
        YawnMouth.Visibility = Visibility.Visible;
        _state.Run(RigScale, ScaleTransform.ScaleYProperty,
            new DoubleAnimation(1, 1.05, Sec(0.6)) { AutoReverse = true, EasingFunction = new SineEase() }.Fps(20));
        _state.Run(RigTilt, RotateTransform.AngleProperty,
            new DoubleAnimation(0, -6, Sec(0.6)) { AutoReverse = true, EasingFunction = new SineEase() }.Fps(20));
    }

    /// <summary>A neighbour finished: turn towards it and clap.</summary>
    private void Clap(int direction)
    {
        HappyFace();
        RigTilt.Angle = 6 * direction;
        _state.Run(PawLMove, TranslateTransform.YProperty, new DoubleAnimation(0, -4.5, Sec(0.12)).Fps(30));
        _state.Run(PawRMove, TranslateTransform.YProperty, new DoubleAnimation(0, -4.5, Sec(0.12)).Fps(30));
        var claps = new RepeatBehavior(6);
        _state.Run(PawLMove, TranslateTransform.XProperty,
            new DoubleAnimation(0, 4.6, Sec(0.11)) { AutoReverse = true, RepeatBehavior = claps, BeginTime = Sec(0.12) }.Fps(30));
        _state.Run(PawRMove, TranslateTransform.XProperty,
            new DoubleAnimation(0, -4.6, Sec(0.11)) { AutoReverse = true, RepeatBehavior = claps, BeginTime = Sec(0.12) }.Fps(30));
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
            PawR.Visibility = Visibility.Collapsed;
            ToolArm.Visibility = Visibility.Visible;
            _state.Run(ToolSwing, RotateTransform.AngleProperty,
                new DoubleAnimation(10, -22, Sec(0.18)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(2) }.Fps(30));
            spark = SparkR;
            pop = SparkRPop;
        }
        else
        {
            PawL.Visibility = Visibility.Collapsed;
            WaveArm.Visibility = Visibility.Visible;
            _state.Run(WaveSpin, RotateTransform.AngleProperty,
                new DoubleAnimation(-10, 22, Sec(0.18)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(2) }.Fps(30));
            spark = SparkL;
            pop = SparkLPop;
        }
        spark.Visibility = Visibility.Visible;
        var burst = new DoubleAnimationUsingKeyFrames { BeginTime = Sec(0.16), Duration = Sec(0.9) };
        burst.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(Sec(0))));
        burst.KeyFrames.Add(new LinearDoubleKeyFrame(1.5, KeyTime.FromTimeSpan(Sec(0.15))));
        burst.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(Sec(0.3))));
        burst.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(Sec(0.9))));
        _state.Run(pop, ScaleTransform.ScaleXProperty, burst.Fps(30));
        _state.Run(pop, ScaleTransform.ScaleYProperty, burst.Fps(30));
        Jump(times: 1);
    }

    private void HappyFace()
    {
        EyesOpen.Visibility = Visibility.Collapsed;
        EyesHappy.Visibility = Visibility.Visible;
        Smile.Visibility = Visibility.Visible;
        Cheeks.Visibility = Visibility.Visible;
    }

    private void Jump(int times)
    {
        var jumps = new RepeatBehavior(times);
        _state.Run(RigMove, TranslateTransform.YProperty,
            new DoubleAnimation(0, -4.5, Sec(0.26))
            {
                AutoReverse = true, RepeatBehavior = jumps, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            }.Fps(30));
        _state.Run(ShadowScale, ScaleTransform.ScaleXProperty,
            new DoubleAnimation(1, 0.65, Sec(0.26)) { AutoReverse = true, RepeatBehavior = jumps }.Fps(30));
    }

    // ---- layer: tool in the right paw ----

    private void ApplyTool()
    {
        ToolKind? want = IsVisible && !_overlay && _shown == Indicator.Working ? _pet?.Tool ?? ToolKind.None : null;
        var helpers = want == ToolKind.Agent ? _pet?.Helpers ?? 1 : 0;
        if (want == _toolShown && helpers == _helpersShown) return;
        _toolShown = want;
        _helpersShown = helpers;

        _tool.Stop();
        ToolArm.Visibility = Visibility.Collapsed;
        ToolSwing.Angle = 0;
        Hammer.Visibility = Visibility.Collapsed;
        Magnifier.Visibility = Visibility.Collapsed;
        Pencil.Visibility = Visibility.Collapsed;
        Globe.Visibility = Visibility.Collapsed;
        Bits.Visibility = Visibility.Collapsed;
        if (want is null) return;

        PawR.Visibility = Show(want == ToolKind.None);
        switch (want)
        {
            case ToolKind.None:
                // Just typing: code symbols popping out on both sides, one after another.
                Bits.Visibility = Visibility.Visible;
                const double period = 1.2;
                for (var i = 0; i < _bits.Count; i++)
                {
                    var (bit, move) = _bits[i];
                    var begin = period / _bits.Count * i;
                    var side = i % 2 == 0 ? -1 : 1;
                    _tool.Run(move, TranslateTransform.YProperty,
                        new DoubleAnimation(4, -12, Sec(period)) { BeginTime = Sec(begin), RepeatBehavior = RepeatBehavior.Forever }.Fps(24));
                    _tool.Run(move, TranslateTransform.XProperty,
                        new DoubleAnimation(0, side * 3, Sec(period)) { BeginTime = Sec(begin), RepeatBehavior = RepeatBehavior.Forever }.Fps(24));
                    var fade = Fade(period, (0, 0), (period * 0.2, 1), (period, 0));
                    fade.BeginTime = Sec(begin);
                    fade.RepeatBehavior = RepeatBehavior.Forever;
                    _tool.Run(bit, OpacityProperty, fade);
                }
                break;

            case ToolKind.Shell:
                // Hammering away.
                ToolArm.Visibility = Hammer.Visibility = Visibility.Visible;
                _tool.Run(ToolSwing, RotateTransform.AngleProperty,
                    new DoubleAnimation(-12, 28, Sec(0.22))
                    {
                        AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                        EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
                    }.Fps(30));
                break;

            case ToolKind.Search:
                // Scanning with the magnifier.
                ToolArm.Visibility = Magnifier.Visibility = Visibility.Visible;
                _tool.Run(ToolSwing, RotateTransform.AngleProperty, Loop(-10, 8, 0.7, fps: 24, ease: new SineEase()));
                break;

            case ToolKind.Edit:
                // Scribbling with the pencil.
                ToolArm.Visibility = Pencil.Visibility = Visibility.Visible;
                _tool.Run(ToolSwing, RotateTransform.AngleProperty, Loop(-4, 6, 0.11, fps: 30));
                break;

            case ToolKind.Web:
                // Turning the globe.
                ToolArm.Visibility = Globe.Visibility = Visibility.Visible;
                _tool.Run(GlobeTurn, ScaleTransform.ScaleXProperty, Loop(1, -1, 0.9, fps: 24, ease: new SineEase()));
                _tool.Run(ToolSwing, RotateTransform.AngleProperty, Loop(-3, 3, 0.9, fps: 24, ease: new SineEase()));
                break;

            case ToolKind.Agent:
                // Sub-agents: helper tiles pop up next to the tile; the mascot points at them.
                ToolArm.Visibility = Visibility.Visible;
                _tool.Run(ToolSwing, RotateTransform.AngleProperty, Loop(48, 58, 0.5, fps: 20, ease: new SineEase()));
                break;
        }
    }

    // ---- layer: coffee on long runs ----

    private void ApplyCoffee()
    {
        var want = IsVisible && !_overlay && _shown == Indicator.Working && _pet?.LongRunning == true;
        if (want == _coffeeShown) return;
        _coffeeShown = want;

        _coffee.Stop();
        Mug.Visibility = Show(want);
        if (_shown == Indicator.Working) PawL.Visibility = Show(!want);
        if (!want) return;

        _coffee.Run(MugMove, TranslateTransform.YProperty, Loop(0, -1, 1.6, fps: 12, ease: new SineEase()));
        Steam(Steam1, Steam1Move, begin: 0);
        Steam(Steam2, Steam2Move, begin: 0.9);
    }

    private void Steam(UIElement puff, TranslateTransform move, double begin)
    {
        const double period = 1.8;
        _coffee.Run(move, TranslateTransform.YProperty,
            new DoubleAnimation(1, -3, Sec(period)) { BeginTime = Sec(begin), RepeatBehavior = RepeatBehavior.Forever }.Fps(12));
        var fade = Fade(period, (0, 0), (period * 0.3, 1), (period, 0));
        fade.BeginTime = Sec(begin);
        fade.RepeatBehavior = RepeatBehavior.Forever;
        _coffee.Run(puff, OpacityProperty, fade);
    }

    // ---- layer: limits ----

    /// <summary>Heavy eyelids and bags while a limit is running low (not during scenes or celebrating).</summary>
    private void UpdateTired()
    {
        var tired = _pet is { LimitLevel: not LimitLevel.Normal } && _shown != Indicator.Done && !_overlay;
        Lids.Visibility = Show(tired);
        Bags.Visibility = Show(tired);
    }

    private void UpdateSweat()
    {
        var sweat = IsVisible && _pet?.LimitLevel == LimitLevel.Critical;
        if (sweat == _sweating) return;
        _sweating = sweat;
        _sweat.Stop();
        Sweat.Visibility = Show(sweat);
        if (!sweat) return;

        _sweat.Run(SweatMove, TranslateTransform.YProperty,
            new DoubleAnimation(0, 3, Sec(1.4)) { RepeatBehavior = RepeatBehavior.Forever }.Fps(15));
        var fade = Fade(1.4, (0, 1), (0.9, 1), (1.4, 0));
        fade.RepeatBehavior = RepeatBehavior.Forever;
        _sweat.Run(Sweat, OpacityProperty, fade);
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

        NightCap.Visibility = Show(night);
        SantaHat.Visibility = Show(season && !night && claude);
        ClaudeHat.Visibility = Show(claude && !night && !season);
        CodexHat.Visibility = Show(!claude && !night);
        Garland.Visibility = Show(!claude && season);

        var on = season && IsVisible;
        if (on == _decorOn) return;
        _decorOn = on;
        _decor.Stop();
        _snowLayer.Visibility = Show(on);
        if (!on) return;

        for (var i = 0; i < _snow.Count; i++)
        {
            var (flake, move) = _snow[i];
            var period = 4.5 + i % 3 * 0.9;
            var begin = Sec(i * 0.75);
            _decor.Run(move, TranslateTransform.YProperty,
                new DoubleAnimation(-4, 42, Sec(period)) { BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever }.Fps(10));
            _decor.Run(move, TranslateTransform.XProperty,
                new DoubleAnimation(0, i % 2 == 0 ? 3 : -3, Sec(period / 2))
                {
                    BeginTime = begin, AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase(),
                }.Fps(10));
        }
        if (!claude)
        {
            _decor.Run(Bulb1, OpacityProperty, Loop(1, 0.3, 0.7, fps: 10));
            _decor.Run(Bulb2, OpacityProperty, Loop(0.3, 1, 0.7, fps: 10));
            _decor.Run(Bulb3, OpacityProperty, Loop(1, 0.3, 0.7, fps: 10));
            _decor.Run(Bulb4, OpacityProperty, Loop(0.3, 1, 0.7, fps: 10));
        }
    }

    private Canvas BuildSnow()
    {
        var layer = new Canvas { Width = 40, Height = 40, Visibility = Visibility.Collapsed, Clip = new EllipseGeometry(new Point(20, 20), 20, 20) };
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
        var layer = new Canvas { Width = 40, Height = 40, Visibility = Visibility.Collapsed };
        var shape = Geometry.Parse("M0,1.2 C0,-0.3 2,-0.3 2,1.1 C2,-0.3 4,-0.3 4,1.2 C4,2.4 2,3.4 2,4 C2,3.4 0,2.4 0,1.2 Z");
        shape.Freeze();
        var fill = Frozen(Color.FromRgb(0xFF, 0x6F, 0x91));
        foreach (var (x, y) in new[] { (7.0, 7.0), (18.0, 2.0), (29.0, 6.0) })
        {
            var heart = new System.Windows.Shapes.Path { Data = shape, Fill = fill, Opacity = 0 };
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
        Grumble.Visibility = Visibility.Visible;
        _grumble.Stop();
        var shake = new DoubleAnimation(-1.2, 1.2, Sec(0.07)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(4) }.Fps(30);
        _grumble.Run(EyesShift, TranslateTransform.XProperty, shake);
        var pop = Fade(GrumbleFor.TotalSeconds, (0, 0), (0.15, 1), (GrumbleFor.TotalSeconds - 0.4, 1), (GrumbleFor.TotalSeconds, 0));
        _grumble.Run(Grumble, OpacityProperty, pop);
        _grumbleTimer.Stop();
        _grumbleTimer.Start();
    }

    private void EndGrumble()
    {
        _grumbleTimer.Stop();
        _grumble.Stop();
        Grumble.Visibility = Visibility.Collapsed;
    }

    // ---- eyes follow the cursor ----

    private void HookWindow(Window? window)
    {
        if (_window is not null)
        {
            _window.MouseMove -= Window_MouseMove;
            _window.MouseLeave -= Window_MouseLeave;
        }
        _window = window;
        if (window is null) return;
        window.MouseMove += Window_MouseMove;
        window.MouseLeave += Window_MouseLeave;
    }

    private void Window_MouseMove(object sender, MouseEventArgs e)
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

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        _mouseInside = false;
        EyesGaze.X = EyesGaze.Y = PeekGaze.X = PeekGaze.Y = 0;
        if (_shown == Indicator.Idle && !_overlay) SetPeek(false);
    }

    private void SetPeek(bool on)
    {
        PeekEyes.Visibility = Show(on);
        EyesClosed.Visibility = Show(!on);
    }

    // ---- helpers ----

    private void Blink()
    {
        var blink = new DoubleAnimationUsingKeyFrames { Duration = Sec(3.8), RepeatBehavior = RepeatBehavior.Forever };
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(Sec(0))));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(Sec(3.6))));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(0.1, KeyTime.FromTimeSpan(Sec(3.7))));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(Sec(3.8))));
        _state.Run(EyesBlink, ScaleTransform.ScaleYProperty, blink.Fps(20));
    }

    private void Floating(UIElement z, TranslateTransform move, double begin)
    {
        const double period = 2.8;
        _state.Run(move, TranslateTransform.YProperty,
            new DoubleAnimation(2, -5, Sec(period)) { BeginTime = Sec(begin), RepeatBehavior = RepeatBehavior.Forever }.Fps(10));
        _state.Run(move, TranslateTransform.XProperty,
            new DoubleAnimation(0, 2.5, Sec(period)) { BeginTime = Sec(begin), RepeatBehavior = RepeatBehavior.Forever }.Fps(10));
        var fade = Fade(period, (0, 0), (period * 0.3, 0.9), (period, 0));
        fade.BeginTime = Sec(begin);
        fade.RepeatBehavior = RepeatBehavior.Forever;
        _state.Run(z, OpacityProperty, fade);
    }

    private static DoubleAnimationUsingKeyFrames Fade(double seconds, params (double At, double Value)[] points)
    {
        var a = new DoubleAnimationUsingKeyFrames { Duration = Sec(seconds) };
        foreach (var (at, value) in points)
            a.KeyFrames.Add(new LinearDoubleKeyFrame(value, KeyTime.FromTimeSpan(Sec(at))));
        return a.Fps(20);
    }

    private static DoubleAnimation Loop(double from, double to, double seconds, int fps, double begin = 0, IEasingFunction? ease = null) =>
        new DoubleAnimation(from, to, Sec(seconds))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            BeginTime = Sec(begin),
            EasingFunction = ease,
        }.Fps(fps);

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
        Sweat.Visibility = Visibility.Collapsed;
        _decor.Stop();
        _decorOn = false;
        _snowLayer.Visibility = Visibility.Collapsed;
        _overlayTimer.Stop();
        _overlay = false;
        _petting = false;
        _shown = null;
    }

    /// <summary>Back to the neutral pose: open eyes, paws down, no props.</summary>
    private void ResetPose()
    {
        EyesOpen.Visibility = Visibility.Visible;
        EyesClosed.Visibility = Visibility.Collapsed;
        PeekEyes.Visibility = Visibility.Collapsed;
        EyesHappy.Visibility = Visibility.Collapsed;
        Smile.Visibility = Visibility.Collapsed;
        MouthO.Visibility = Visibility.Collapsed;
        YawnMouth.Visibility = Visibility.Collapsed;
        Cheeks.Visibility = Visibility.Collapsed;
        WaveArm.Visibility = Visibility.Collapsed;
        ArmsUp.Visibility = Visibility.Collapsed;
        Laptop.Visibility = Visibility.Collapsed;
        Bits.Visibility = Visibility.Collapsed;
        ToolArm.Visibility = Visibility.Collapsed;
        Mug.Visibility = Visibility.Collapsed;
        Confetti.Visibility = Visibility.Collapsed;
        Exclaim.Visibility = Visibility.Collapsed;
        SparkL.Visibility = Visibility.Collapsed;
        SparkR.Visibility = Visibility.Collapsed;
        _heartLayer.Visibility = Visibility.Collapsed;
        PawL.Visibility = Visibility.Visible;
        PawR.Visibility = Visibility.Visible;
        EyesShift.X = EyesShift.Y = 0;
        RigTilt.Angle = 0;
        ToolSwing.Angle = 0;
        WaveSpin.Angle = 0;
        Z1.Opacity = 0;
        Z2.Opacity = 0;
    }

    private static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    private static TimeSpan Sec(double s) => TimeSpan.FromSeconds(s);

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>A group of running animations that start and stop together.</summary>
    private sealed class AnimSet
    {
        private readonly List<(IAnimatable Target, DependencyProperty Prop)> _running = new();

        public void Run(IAnimatable target, DependencyProperty prop, AnimationTimeline animation)
        {
            target.BeginAnimation(prop, animation);
            _running.Add((target, prop));
        }

        public void Stop()
        {
            foreach (var (target, prop) in _running) target.BeginAnimation(prop, null);
            _running.Clear();
        }
    }
}

internal static class TimelineExtensions
{
    public static T Fps<T>(this T timeline, int fps) where T : Timeline
    {
        Timeline.SetDesiredFrameRate(timeline, fps);
        return timeline;
    }
}
