using AiWidget.Animation;
using AiWidget.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace AiWidget.Views;

// Short scenes played instead of the base state: petting, startle, morning stretch, yawn, clap, high five.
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
        Refresh(force: true);
    }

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
