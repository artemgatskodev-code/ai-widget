using AiWidget.Animation;
using AiWidget.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace AiWidget.Views;

// Short scenes played instead of the base state: petting, startle, morning stretch, yawn, clap, high five,
// a flipped table, a flag for a commit, a rocket for a push, a poof for a compacted context, being carried,
// dizziness after a shake, a flinch, New Year fireworks. The ones played with a neighbour: Mascot.Antics.cs.
public partial class Mascot
{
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
        Grumble.IsVisible = false; // a scene may have borrowed the frown
        Refresh(force: true);
    }

    // ---- what the pet tells the mascot ----

    private void Pet_ToolFailed()
    {
        if (!Live || _overlay || _shown != Indicator.Working) return;
        StartGrumble();
    }

    private void Pet_LimitsRestored()
    {
        if (CanAct) StartOverlay(Celebrate, 3);
    }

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
        if (_overlay || _shown != Indicator.Idle || _pose != Pose.Sleep) return;
        StartOverlay(Startle, 1.1);
    }

    private void Pet_Applaud(int direction)
    {
        // Someone else is waiting or celebrating already: leave them be.
        if (!CanAct || _overlay || _shown is not (Indicator.Idle or Indicator.Working)) return;
        StartOverlay(() => Clap(direction), 1.7);
    }

    private void Pet_HighFive(int direction)
    {
        if (!CanAct) return;
        StartOverlay(() => SlapHands(direction), 1.9);
    }

    private void Pet_TableFlip()
    {
        if (!CanAct) return;
        StartOverlay(TableFlip, 2.6);
    }

    private void Pet_CommandStarted(CommandKind kind)
    {
        if (!CanAct || _overlay) return;
        if (kind == CommandKind.Commit) StartOverlay(PlantFlag, 2.2);
        else if (kind == CommandKind.Push) StartOverlay(LaunchRocket, 2.5);
    }

    private void Pet_Compacted()
    {
        if (CanAct) StartOverlay(PoofScene, 1.9);
    }

    private void Pet_CarriedChanged(bool on)
    {
        if (on)
        {
            if (!Live || _petting) return;
            _swing = 0;
            StartOverlay(Carried, seconds: null);
            _carried = _overlay;
        }
        else if (_carried)
        {
            _carried = false;
            EndOverlay();
        }
    }

    private void Pet_Dizzy()
    {
        if (CanAct) StartOverlay(Dizzy, 2.8);
    }

    // ---- scenes ----

    /// <summary>Held under the cursor: eyes shut with pleasure, blushing, hearts floating up.</summary>
    private void Petting()
    {
        HappyFace();
        _state.Run(RigScale, ScaleY, Anim.Loop(1, 0.93, 0.45, fps: 20, ease: Ease.SineOut));
        _state.Run(RigScale, ScaleX, Anim.Loop(1, 1.04, 0.45, fps: 20, ease: Ease.SineOut));
        _state.Run(RigTilt, Angle, Anim.Loop(-4, 4, 0.9, fps: 20, ease: Ease.SineOut));

        _heartLayer.IsVisible = true;
        const double period = 1.5;
        for (var i = 0; i < _hearts.Count; i++)
        {
            var (heart, move) = _hearts[i];
            var begin = period / _hearts.Count * i;
            _state.Run(move, Y, new Anim(2, -7, period) { Begin = begin, Repeat = Anim.Forever, Fps = 20 });
            _state.Run(heart, Alpha, Anim.LoopCurve(period, begin, (0, 0), (0.25, 1), (period, 0)));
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

    /// <summary>The cursor came flying at it: leans away, eyes wide, mouth open.</summary>
    private void Flinch(int away)
    {
        MouthO.IsVisible = true;
        _state.Run(EyesBlink, ScaleY, new Anim(1, 1.3, 0.06));
        _state.Run(EyesBlink, ScaleX, new Anim(1, 1.15, 0.06));
        _state.Run(RigTilt, Angle, Anim.Keys(0.9, (0, 0), (0.1, 11 * away), (0.55, 9 * away), (0.9, 0)).Copy(fps: 30));
        _state.Run(RigMove, X, Anim.Keys(0.9, (0, 0), (0.1, 2 * away), (0.55, 1.5 * away), (0.9, 0)).Copy(fps: 30));
        _state.Run(RigMove, Y, Anim.Keys(0.9, (0, 0), (0.1, -2.5), (0.55, -1.5), (0.9, 0)).Copy(fps: 30));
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
        var sparkPop = Anim.Keys(0.9, (0, 0), (0.15, 1.5), (0.3, 1), (0.9, 0)).Copy(begin: 0.16);
        _state.Run(pop, ScaleX, sparkPop);
        _state.Run(pop, ScaleY, sparkPop);
        Jump(times: 1);
    }

    /// <summary>Third failure in a row: a frown, a swear and the table goes flying.</summary>
    private void TableFlip()
    {
        const double flip = 0.35;
        Table.IsVisible = true;
        ArmsUp.IsVisible = true;
        Grumble.IsVisible = true;

        // Paws on the table, then up they go with it.
        var before = Anim.Keys(2.6, (0, 1), (flip, 1), (flip + 0.01, 0), (2.6, 0)).Copy(fps: 30);
        var after = Anim.Keys(2.6, (0, 0), (flip, 0), (flip + 0.01, 1), (2.6, 1)).Copy(fps: 30);
        _state.Run(PawL, Alpha, before);
        _state.Run(PawR, Alpha, before);
        _state.Run(ArmsUp, Alpha, after);

        _state.Run(TableMove, X, Anim.Keys(1.2, (0, 0), (flip, 0), (1.2, 26)).Copy(fps: 30));
        _state.Run(TableMove, Y, Anim.Keys(1.2, (0, 0), (flip, -1.5), (0.7, -15), (1.2, -5)).Copy(fps: 30));
        _state.Run(TableSpin, Angle, Anim.Keys(1.2, (0, 0), (flip, -4), (1.2, 230)).Copy(fps: 30));
        _state.Run(Table, Alpha, Anim.Keys(1.3, (0, 1), (0.95, 1), (1.3, 0)).Copy(fps: 20));

        _state.Run(RigMove, Y, Anim.Keys(0.8, (0, 0), (flip, 0.6), (0.5, -3.5), (0.8, 0)).Copy(fps: 30));
        _state.Run(Grumble, Alpha, Anim.Keys(2.6, (0, 0), (0.45, 0), (0.6, 1), (2.3, 1), (2.6, 0)).Copy(fps: 20));
        _state.Run(EyesShift, X, new Anim(-1, 1, 0.07) { AutoReverse = true, Repeat = 5, Begin = 0.6 });
    }

    /// <summary>A commit: a flag hammered into the ground, waving.</summary>
    private void PlantFlag()
    {
        HappyFace();
        Flag.IsVisible = true;
        PawR.IsVisible = false;
        ToolArm.IsVisible = true;

        _state.Run(FlagGrow, ScaleY, Anim.Keys(0.6, (0, 0), (0.25, 0), (0.5, 1.08), (0.6, 1)).Copy(fps: 30));
        _state.Run(FlagWave, ScaleX, Anim.Loop(1, 0.72, 0.28, fps: 20, begin: 0.6, ease: Ease.SineInOut));
        _state.Run(ToolSwing, Angle, Anim.Keys(0.8, (0, -35), (0.25, -35), (0.4, 22), (0.55, 6), (0.8, 10)).Copy(fps: 30));
        _state.Run(RigTilt, Angle, new Anim(0, 6, 0.3) { Begin = 0.25 });
        _state.Run(RigMove, Y, new Anim(0, -3.5, 0.24) { AutoReverse = true, Ease = Ease.QuadOut, Begin = 0.8 });
    }

    /// <summary>A push: a rocket lifts off in a cloud of smoke; the mascot watches it go.</summary>
    private void LaunchRocket()
    {
        const double lift = 0.5;
        Rocket.IsVisible = true;
        Smoke.IsVisible = true;
        MouthO.IsVisible = true;
        EyesShift.X = 0.8;

        _state.Run(EyesShift, Y, Anim.Keys(1.6, (0, 0.6), (lift, 0.6), (1.2, -1.4), (1.6, -1.4)).Copy(fps: 20));
        _state.Run(RocketMove, X, Anim.Keys(lift, (0, 0), (0.1, -0.4), (0.2, 0.4), (0.3, -0.4), (0.4, 0.4), (lift, 0)).Copy(fps: 30));
        _state.Run(RocketMove, Y, new Anim(0, -50, 1.3) { Begin = lift, Ease = Ease.QuadIn });
        _state.Run(RocketFlameScale, ScaleY, Anim.Loop(0.6, 1.4, 0.07, fps: 30));

        ScaleTransform[] smoke = [Smoke1Scale, Smoke2Scale, Smoke3Scale];
        Control[] puffs = [Smoke1, Smoke2, Smoke3];
        for (var i = 0; i < smoke.Length; i++)
        {
            var begin = lift - 0.2 + i * 0.1;
            var grow = new Anim(0.2, 1.8, 1.1) { Begin = begin, Ease = Ease.QuadOut };
            _state.Run(smoke[i], ScaleX, grow);
            _state.Run(smoke[i], ScaleY, grow);
            _state.Run(puffs[i], Alpha, Anim.Keys(begin + 1.3, (0, 0), (begin, 0), (begin + 0.05, 1), (begin + 1.3, 0)).Copy(fps: 20));
        }

        // Once it's off: arms up.
        _state.Run(MouthO, Alpha, Anim.Keys(1.4, (0, 1), (1.3, 1), (1.31, 0), (1.4, 0)).Copy(fps: 20));
        Smile.IsVisible = true;
        _state.Run(Smile, Alpha, Anim.Keys(1.4, (0, 0), (1.3, 0), (1.31, 1), (1.4, 1)).Copy(fps: 20));
        ArmsUp.IsVisible = true;
        _state.Run(ArmsUp, Alpha, Anim.Keys(1.4, (0, 0), (1.3, 0), (1.31, 1), (1.4, 1)).Copy(fps: 20));
        _state.Run(RigMove, Y, new Anim(0, -3.5, 0.25) { AutoReverse = true, Ease = Ease.QuadOut, Begin = 1.35 });
    }

    /// <summary>The context was compacted: the backpack vanishes in a puff, and a sigh of relief.</summary>
    private void PoofScene()
    {
        Poof.IsVisible = true;
        ScaleTransform[] scales = [Poof1Scale, Poof2Scale, Poof3Scale, Poof4Scale];
        Control[] puffs = [Poof1, Poof2, Poof3, Poof4];
        for (var i = 0; i < scales.Length; i++)
        {
            var begin = i * 0.07;
            var grow = new Anim(0.3, 1.5, 0.8) { Begin = begin, Ease = Ease.QuadOut };
            _state.Run(scales[i], ScaleX, grow);
            _state.Run(scales[i], ScaleY, grow);
            _state.Run(puffs[i], Alpha, Anim.Keys(begin + 0.9, (0, 1), (begin + 0.3, 1), (begin + 0.9, 0)).Copy(fps: 20));
        }

        HappyFace();
        _state.Run(RigScale, ScaleY, new Anim(1, 1.07, 0.45) { Begin = 0.35, AutoReverse = true, Ease = Ease.SineOut, Fps = 24 });
        _state.Run(RigScale, ScaleX, new Anim(1, 0.96, 0.45) { Begin = 0.35, AutoReverse = true, Ease = Ease.SineOut, Fps = 24 });
    }

    private double _swing;

    /// <summary>Picked up by the scruff: lifted off the ground, arms and legs dangling, swinging as the widget moves.</summary>
    private void Carried()
    {
        PawL.IsVisible = false;
        PawR.IsVisible = false;
        Dangle.IsVisible = true;
        MouthO.IsVisible = true;
        RigTilt.CenterY = -20; // swing from the scruff, (20, 12)

        _state.Run(EyesBlink, ScaleY, new Anim(1, 1.2, 0.1));
        _state.Run(RigMove, Y, new Anim(0, -3, 0.15) { Ease = Ease.QuadOut });
        _state.Run(ShadowScale, ScaleX, new Anim(1, 0.6, 0.15));
        _state.Run(Shadow, Alpha, new Anim(1, 0.5, 0.15));
        _state.Run(RigTilt, Angle, Anim.Loop(-3, 3, 0.9, fps: 20, ease: Ease.SineInOut));
    }

    /// <summary>The widget moved sideways: the body lags behind and swings back like a pendulum.</summary>
    private void Pet_Swung(double dx)
    {
        if (!_carried || !_overlay) return;
        _swing = _swing * 0.6 + dx * 0.4;
        var a = Math.Clamp(_swing * 2.5, -28, 28);
        _state.Run(RigTilt, Angle,
            Anim.Keys(1.4, (0, a), (0.35, -0.5 * a), (0.7, 0.25 * a), (1.05, -0.1 * a), (1.4, 0)).Copy(fps: 30));
    }

    /// <summary>Shaken: spiral eyes, stars circling the head, wobbling about.</summary>
    private void Dizzy()
    {
        EyesOpen.IsVisible = false;
        DizzyL.IsVisible = true;
        DizzyR.IsVisible = true;
        Wobbly.IsVisible = true;
        DizzyStars.IsVisible = true;

        _state.Run(DizzyLSpin, Angle, new Anim(0, 360, 0.8) { Repeat = Anim.Forever, Fps = 24 });
        _state.Run(DizzyRSpin, Angle, new Anim(0, 360, 0.8) { Repeat = Anim.Forever, Fps = 24 });
        _state.Run(RigTilt, Angle, Anim.Loop(-9, 9, 0.55, fps: 24, ease: Ease.SineInOut));
        _state.Run(RigMove, X, Anim.Loop(-1.2, 1.2, 0.55, fps: 24, ease: Ease.SineInOut));

        // Round and round: X and Y a quarter turn apart make a flat circle.
        const double period = 1.2;
        TranslateTransform[] stars = [Star1Move, Star2Move, Star3Move];
        for (var i = 0; i < stars.Length; i++)
        {
            var phase = -period / stars.Length * i;
            _state.Run(stars[i], X, Anim.Loop(-7, 7, period / 2, fps: 24, begin: phase, ease: Ease.SineInOut));
            _state.Run(stars[i], Y, Anim.Loop(-1.8, 1.8, period / 2, fps: 24, begin: phase - period / 4, ease: Ease.SineInOut));
        }
    }

    /// <summary>New Year's first minutes: bursts of fireworks overhead, arms up.</summary>
    private void NewYear()
    {
        PawL.IsVisible = false;
        PawR.IsVisible = false;
        ArmsUp.IsVisible = true;
        HappyFace();
        EyesShift.Y = -1;
        Fireworks.IsVisible = true;

        for (var i = 0; i < _bursts.Count; i++)
        {
            var (burst, pop) = _bursts[i];
            var begin = i * 0.45;
            var grow = Anim.Keys(1.3, (0, 0.2), (0.55, 1.2), (1.3, 1.2)).Copy(begin: begin, repeat: 3, fps: 30);
            _state.Run(pop, ScaleX, grow);
            _state.Run(pop, ScaleY, grow);
            _state.Run(burst, Alpha, Anim.Keys(1.3, (0, 1), (0.5, 1), (0.95, 0), (1.3, 0)).Copy(begin: begin, repeat: 3, fps: 30));
        }
        Jump(times: 4);
    }

    private void BuildFireworks()
    {
        foreach (var (x, y, color) in new[] { (8.0, 5.0, Color.FromRgb(0xFF, 0xD1, 0x66)), (32.0, 3.0, Color.FromRgb(0xFF, 0x6F, 0x91)), (20.0, -2.0, Color.FromRgb(0x7A, 0xB8, 0xFF)) })
        {
            var brush = new ImmutableSolidColorBrush(color);
            var burst = new Canvas { Opacity = 0 };
            for (var k = 0; k < 8; k++)
            {
                var a = Math.PI * 2 * k / 8;
                burst.Children.Add(new Line
                {
                    StartPoint = new Point(x + Math.Cos(a) * 1.6, y + Math.Sin(a) * 1.6),
                    EndPoint = new Point(x + Math.Cos(a) * 4.4, y + Math.Sin(a) * 4.4),
                    Stroke = brush, StrokeThickness = 0.9, StrokeLineCap = PenLineCap.Round,
                });
            }
            var pop = new ScaleTransform();
            burst.RenderTransformOrigin = new RelativePoint(x, y, RelativeUnit.Absolute);
            burst.RenderTransform = pop;
            Fireworks.Children.Add(burst);
            _bursts.Add((burst, pop));
        }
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
}
