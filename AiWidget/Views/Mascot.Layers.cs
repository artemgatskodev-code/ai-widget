using AiWidget.Animation;
using AiWidget.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace AiWidget.Views;

// Layers on top of the base state: the tool in the paw, coffee, tired eyes and sweat, decorations,
// the grumble after a failed tool call, and eyes that follow the cursor.
public partial class Mascot
{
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
                    _tool.Run(bit, Alpha, Anim.LoopCurve(period, begin, (0, 0), (period * 0.2, 1), (period, 0)));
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
            _decor.Run(Bulb1, Alpha, Anim.Loop(1, 0.3, 0.7, fps: 10));
            _decor.Run(Bulb2, Alpha, Anim.Loop(0.3, 1, 0.7, fps: 10));
            _decor.Run(Bulb3, Alpha, Anim.Loop(1, 0.3, 0.7, fps: 10));
            _decor.Run(Bulb4, Alpha, Anim.Loop(0.3, 1, 0.7, fps: 10));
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
}
