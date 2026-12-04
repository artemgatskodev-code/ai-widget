using AiWidget.Animation;
using AiWidget.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace AiWidget.Views;

// Layers on top of the base state: the tool in the paw, coffee, the backpack, the paper stack, the accessory,
// tired eyes and sweat, decorations, the grumble after a failed tool call, and eyes that follow the cursor.
public partial class Mascot
{
    private void ApplyTool()
    {
        ToolKind? want = Live && !_overlay && _shown == Indicator.Working && _pose == Pose.Type ? _pet?.Tool ?? ToolKind.None : null;
        var helpers = want == ToolKind.Agent ? _pet?.Helpers ?? 1 : 0;
        var flask = want == ToolKind.Shell && _pet?.Command == CommandKind.Test;
        if (want == _toolShown && helpers == _helpersShown && flask == _flaskShown) return;
        _toolShown = want;
        _helpersShown = helpers;
        _flaskShown = flask;

        _tool.Stop();
        ToolArm.IsVisible = false;
        ToolSwing.Angle = 0;
        Hammer.IsVisible = false;
        Magnifier.IsVisible = false;
        Pencil.IsVisible = false;
        Globe.IsVisible = false;
        Flask.IsVisible = false;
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
                    _tool.Run(bit, Alpha, Anim.LoopCurve(period, begin, (0, 0), (period * 0.2, 1), (period, 0)));
                }
                break;

            case ToolKind.Shell when flask:
                // Running the tests: swirling a bubbling flask.
                ToolArm.IsVisible = Flask.IsVisible = true;
                _tool.Run(ToolSwing, Angle, Anim.Loop(-9, 9, 0.5, fps: 24, ease: Ease.SineInOut));
                Bubble(Bubble1, Bubble1Move, begin: 0);
                Bubble(Bubble2, Bubble2Move, begin: 0.5);
                break;

            case ToolKind.Shell:
                // Hammering away.
                ToolArm.IsVisible = Hammer.IsVisible = true;
                _tool.Run(ToolSwing, Angle, new Anim(-12, 28, 0.22) { AutoReverse = true, Repeat = Anim.Forever, Ease = Ease.QuadIn });
                break;

            case ToolKind.Search:
                // Scanning with the magnifier.
                ToolArm.IsVisible = Magnifier.IsVisible = true;
                _tool.Run(ToolSwing, Angle, Anim.Loop(-10, 8, 0.7, fps: 24, ease: Ease.SineOut));
                break;

            case ToolKind.Edit:
                // Scribbling with the pencil.
                ToolArm.IsVisible = Pencil.IsVisible = true;
                _tool.Run(ToolSwing, Angle, Anim.Loop(-4, 6, 0.11, fps: 30));
                break;

            case ToolKind.Web:
                // Turning the globe.
                ToolArm.IsVisible = Globe.IsVisible = true;
                _tool.Run(GlobeTurn, ScaleX, Anim.Loop(1, -1, 0.9, fps: 24, ease: Ease.SineOut));
                _tool.Run(ToolSwing, Angle, Anim.Loop(-3, 3, 0.9, fps: 24, ease: Ease.SineOut));
                break;

            case ToolKind.Agent:
                // Sub-agents: helper tiles pop up next to the tile; the mascot points at them.
                ToolArm.IsVisible = true;
                _tool.Run(ToolSwing, Angle, Anim.Loop(48, 58, 0.5, fps: 20, ease: Ease.SineOut));
                break;
        }
    }

    private void Bubble(Control bubble, TranslateTransform move, double begin)
    {
        const double period = 1;
        _tool.Run(move, Y, new Anim(0, -7, period) { Begin = begin, Repeat = Anim.Forever, Fps = 20 });
        _tool.Run(bubble, Alpha, Anim.LoopCurve(period, begin, (0, 0), (0.2, 1), (0.7, 0.8), (period, 0)));
    }

    // ---- layer: coffee on long runs ----

    private void ApplyCoffee()
    {
        var want = Live && !_overlay && _shown == Indicator.Working && _pose == Pose.Type && _pet?.LongRunning == true;
        if (want == _coffeeShown) return;
        _coffeeShown = want;

        _coffee.Stop();
        Mug.IsVisible = want;
        if (_shown == Indicator.Working && _pose == Pose.Type) PawL.IsVisible = !want;
        if (!want) return;

        _coffee.Run(MugMove, Y, Anim.Loop(0, -1, 1.6, fps: 12, ease: Ease.SineOut));
        Steam(Steam1, Steam1Move, begin: 0);
        Steam(Steam2, Steam2Move, begin: 0.9);
    }

    private void Steam(Control puff, TranslateTransform move, double begin)
    {
        const double period = 1.8;
        _coffee.Run(move, Y, new Anim(1, -3, period) { Begin = begin, Repeat = Anim.Forever, Fps = 12 });
        _coffee.Run(puff, Alpha, Anim.LoopCurve(period, begin, (0, 0), (period * 0.3, 1), (period, 0)));
    }

    // ---- layer: a heavy context, today's tokens, the model ----

    /// <summary>The fuller the context of a running session, the bigger the backpack.</summary>
    private void UpdateBackpack()
    {
        var level = _pet is { Indicator: Indicator.Working or Indicator.Waiting } ? _pet.ContextLevel : 0;
        Backpack.IsVisible = Strap.IsVisible = level > 0;
        Pack1.IsVisible = level == 1;
        Pack2.IsVisible = level == 2;
        Pack3.IsVisible = level >= 3;
    }

    /// <summary>One more sheet on the stack for each step of today's tokens.</summary>
    private void UpdatePapers()
    {
        var level = _pet?.PaperLevel ?? 0;
        for (var i = 0; i < _sheets.Count; i++) _sheets[i].IsVisible = i < level;
    }

    private void UpdateAccessory()
    {
        var accessory = _pet?.Accessory ?? Accessory.None;
        Monocle.IsVisible = accessory == Accessory.Monocle;
        Glasses.IsVisible = accessory == Accessory.Glasses;
        Headband.IsVisible = accessory == Accessory.Headband;
    }

    private void BuildPapers()
    {
        var fill = new ImmutableSolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF6));
        var edge = new ImmutableSolidColorBrush(Color.FromRgb(0xB0, 0xB0, 0xC0));
        for (var i = 0; i < PetViewModel.MaxPapers; i++)
        {
            var sheet = new Rectangle
            {
                Width = 7.4, Height = 1.5, Fill = fill, Stroke = edge, StrokeThickness = 0.3, IsVisible = false,
                RenderTransform = new RotateTransform(i % 3 == 1 ? -4 : i % 3 == 2 ? 3 : 0),
            };
            Canvas.SetLeft(sheet, 29.6 + (i % 2 == 0 ? 0 : 0.7));
            Canvas.SetTop(sheet, 32.6 - i * 1.35);
            Papers.Children.Add(sheet);
            _sheets.Add(sheet);
        }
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
        _sweat.Run(Sweat, Alpha, Anim.LoopCurve(1.4, 0, (0, 1), (0.9, 1), (1.4, 0)));
    }

    // ---- layer: decorations (holidays, night) ----

    private enum Particles { None, Snow, Hearts }

    private Particles _particlesShown;
    private bool _lightsShown;
    private AgentKind _look;

    private static bool IsChristmas(DateTime d) => d.Month == 12 || (d.Month == 1 && d.Day <= 14);
    private static bool IsHalloween(DateTime d) => d.Month == 10 && d.Day >= 24;
    private static bool IsValentines(DateTime d) => d is { Month: 2, Day: 14 };
    private static bool IsAprilFools(DateTime d) => d is { Month: 4, Day: 1 };

    /// <summary>On April Fools' Day Claude and Codex swap looks.</summary>
    private static AgentKind LookFor(PetViewModel pet) =>
        pet.Seasonal && IsAprilFools(Clock())
            ? pet.Kind == AgentKind.Claude ? AgentKind.Codex : AgentKind.Claude
            : pet.Kind;

    /// <summary>Switches the look if the day calls for another one (and redraws); false if it stays.</summary>
    private bool CheckLook()
    {
        if (_pet is null || LookFor(_pet) == _look) return false;
        ApplyLook(LookFor(_pet));
        Refresh(force: true);
        return true;
    }

    private void ApplyLook(AgentKind look)
    {
        _look = look;
        var color = AgentLook.For(look).Accent;
        BodyBrush = new ImmutableSolidColorBrush(color);
        PawBrush = new ImmutableSolidColorBrush(Color.FromRgb((byte)(color.R * 0.78), (byte)(color.G * 0.78), (byte)(color.B * 0.78)));
        BodyRound.IsVisible = look == AgentKind.Claude;
        BodySquare.IsVisible = look != AgentKind.Claude;
    }

    /// <summary>
    /// Night (00:00-06:00): a sleeping cap. Holiday season (December to mid-January): a Santa hat for Claude,
    /// lights on the antenna for Codex, and gentle snow. Halloween week: a pumpkin for Claude, a ghost costume for Codex.
    /// Valentine's Day: hearts falling instead of snow.
    /// </summary>
    private void UpdateDecor()
    {
        if (_pet is null) return;
        var now = Clock();
        var night = IsNight;
        var seasonal = _pet.Seasonal;
        var christmas = seasonal && IsChristmas(now);
        var halloween = seasonal && IsHalloween(now);
        var claude = _look == AgentKind.Claude;

        NightCap.IsVisible = night;
        SantaHat.IsVisible = christmas && !night && claude;
        Pumpkin.IsVisible = halloween && !night && claude;
        ClaudeHat.IsVisible = claude && !night && !christmas && !halloween;
        CodexHat.IsVisible = !claude && !night;
        Garland.IsVisible = !claude && christmas;
        GhostSheet.IsVisible = !claude && halloween;

        var particles = !Live ? Particles.None
            : christmas ? Particles.Snow
            : seasonal && IsValentines(now) ? Particles.Hearts
            : Particles.None;
        var lights = Live && christmas && !claude;
        if (particles == _particlesShown && lights == _lightsShown) return;
        _particlesShown = particles;
        _lightsShown = lights;
        _decor.Stop();
        _snow.Layer.IsVisible = particles == Particles.Snow;
        _heartFall.Layer.IsVisible = particles == Particles.Hearts;

        if (particles != Particles.None) LetFall(particles == Particles.Snow ? _snow : _heartFall);
        if (lights)
        {
            _decor.Run(Bulb1, Alpha, Anim.Loop(1, 0.3, 0.7, fps: 10));
            _decor.Run(Bulb2, Alpha, Anim.Loop(0.3, 1, 0.7, fps: 10));
            _decor.Run(Bulb3, Alpha, Anim.Loop(1, 0.3, 0.7, fps: 10));
            _decor.Run(Bulb4, Alpha, Anim.Loop(0.3, 1, 0.7, fps: 10));
        }
    }

    private void LetFall(Fall fall)
    {
        for (var i = 0; i < fall.Pieces.Count; i++)
        {
            var move = fall.Pieces[i];
            var period = 4.5 + i % 3 * 0.9;
            var begin = i * 0.75;
            _decor.Run(move, Y, new Anim(-4, 42, period) { Begin = begin, Repeat = Anim.Forever, Fps = 10 });
            _decor.Run(move, X, new Anim(0, i % 2 == 0 ? 3 : -3, period / 2)
            {
                Begin = begin, AutoReverse = true, Repeat = Anim.Forever, Ease = Ease.SineOut, Fps = 10,
            });
        }
    }

    /// <summary>Things falling past the mascot, clipped to the tile.</summary>
    private sealed record Fall(Canvas Layer, List<TranslateTransform> Pieces);

    private static Fall BuildFall(IEnumerable<(double X, Control Piece)> pieces)
    {
        var layer = new Canvas { Width = 40, Height = 40, IsVisible = false, Clip = new EllipseGeometry(new Rect(0, 0, 40, 40)) };
        var moves = new List<TranslateTransform>();
        foreach (var (x, piece) in pieces)
        {
            var move = new TranslateTransform(0, -10);
            piece.RenderTransform = move;
            Canvas.SetLeft(piece, x);
            Canvas.SetTop(piece, 0);
            layer.Children.Add(piece);
            moves.Add(move);
        }
        return new Fall(layer, moves);
    }

    private static Fall BuildSnow() =>
        BuildFall(new double[] { 6, 13, 19, 25, 31, 9, 28 }.Select(x =>
        {
            var size = x % 2 == 0 ? 1.7 : 1.3;
            return (x, (Control)new Ellipse { Width = size, Height = size, Fill = Brushes.White, Opacity = 0.55 });
        }));

    private static readonly Geometry HeartShape =
        Geometry.Parse("M0,1.2 C0,-0.3 2,-0.3 2,1.1 C2,-0.3 4,-0.3 4,1.2 C4,2.4 2,3.4 2,4 C2,3.4 0,2.4 0,1.2 Z");

    private static Fall BuildHeartFall()
    {
        var fill = new ImmutableSolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0x6F, 0x91));
        return BuildFall(new double[] { 5, 14, 22, 30, 10, 26 }.Select(x =>
            (x, (Control)new Avalonia.Controls.Shapes.Path { Data = HeartShape, Fill = fill, RenderTransformOrigin = RelativePoint.TopLeft })));
    }

    private Canvas BuildHearts()
    {
        var layer = new Canvas { Width = 40, Height = 40, IsVisible = false };
        var fill = new ImmutableSolidColorBrush(Color.FromRgb(0xFF, 0x6F, 0x91));
        foreach (var (x, y) in new[] { (7.0, 7.0), (18.0, 2.0), (29.0, 6.0) })
        {
            var heart = new Avalonia.Controls.Shapes.Path { Data = HeartShape, Fill = fill, Opacity = 0 };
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
        _grumble.Run(Grumble, Alpha, Anim.Curve(total, (0, 0), (0.15, 1), (total - 0.4, 1), (total, 0)));
        _grumbleTimer.Stop();
        _grumbleTimer.Start();
    }

    private void EndGrumble()
    {
        _grumbleTimer.Stop();
        _grumble.Stop();
        Grumble.IsVisible = false;
    }

    // ---- eyes follow the cursor; a cursor flying at the mascot makes it flinch ----

    /// <summary>A cursor coming at the mascot faster than this (DIPs a second) makes it flinch.</summary>
    private const double FlinchSpeed = 1100;
    private static readonly TimeSpan FlinchCooldown = TimeSpan.FromSeconds(8);

    private Point? _lastPointer;
    private ulong _lastPointerAt;
    private DateTime _lastFlinch;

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
        CheckFlinch(p, len, e);
        if (len < 0.01) dx = dy = 0;
        else
        {
            var k = Math.Min(1, len / 25) * 1.3 / len; // up to 1.3px towards the cursor
            dx *= k;
            dy *= k;
        }
        EyesGaze.X = PeekGaze.X = dx;
        EyesGaze.Y = PeekGaze.Y = dy;
        if (IsAsleep) SetPeek(true);
    }

    private void Window_PointerExited(object? sender, PointerEventArgs e)
    {
        _mouseInside = false;
        _lastPointer = null;
        EyesGaze.X = EyesGaze.Y = PeekGaze.X = PeekGaze.Y = 0;
        if (IsAsleep) SetPeek(false);
    }

    private bool IsAsleep => _shown == Indicator.Idle && _pose == Pose.Sleep && !_overlay;

    /// <summary>The cursor rushing at the mascot (and close already): it leans away with wide eyes.</summary>
    private void CheckFlinch(Point p, double distance, PointerEventArgs e)
    {
        var last = _lastPointer;
        var lastAt = _lastPointerAt;
        _lastPointer = p;
        _lastPointerAt = e.Timestamp;
        if (last is not { } before || e.Timestamp <= lastAt || e.Timestamp - lastAt > 80) return;
        if (distance > 24 || e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

        var dt = (e.Timestamp - lastAt) / 1000.0;
        var speed = Point.Distance(p, before) / dt;
        var was = Point.Distance(before, new Point(20, 19.7));
        if (speed < FlinchSpeed || distance >= was) return;
        if (!CanAct || _overlay || _shown is not (Indicator.Idle or Indicator.Working)) return;
        if (DateTime.Now - _lastFlinch < FlinchCooldown) return;

        _lastFlinch = DateTime.Now;
        var away = p.X < 20 ? 1 : -1;
        StartOverlay(() => Flinch(away), 0.9);
    }

    private void SetPeek(bool on)
    {
        PeekEyes.IsVisible = on;
        EyesClosed.IsVisible = !on;
    }
}
