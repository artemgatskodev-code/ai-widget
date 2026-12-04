using AiWidget.Animation;
using AiWidget.ViewModels;

namespace AiWidget.Views;

/// <summary>What an idle mascot is up to.</summary>
public enum IdleMood { Read, YoYo, Sleep }

// Idle in the daytime: a mascot doesn't drop off at once. It reads a book first, then plays with a yo-yo, then sleeps.
public partial class Mascot
{
    private static readonly TimeSpan ReadFor = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan YoYoFor = TimeSpan.FromMinutes(3);

    /// <summary>Daytime, when idle mascots stay up for a while.</summary>
    public static bool IsDaytime => Clock().Hour is >= 8 and < 22;

    /// <summary>What an idle mascot does: in the evening and at night it sleeps straight away.</summary>
    public static IdleMood IdleMoodOf(PetViewModel pet)
    {
        if (!IsDaytime) return IdleMood.Sleep;
        var idle = Clock() - pet.IdleSince;
        return idle < ReadFor ? IdleMood.Read
            : idle < ReadFor + YoYoFor ? IdleMood.YoYo
            : IdleMood.Sleep;
    }

    /// <summary>Nose in a book: eyes running along the lines, a page turned now and then.</summary>
    private void Read()
    {
        Book.IsVisible = true;
        EyesShift.Y = 1.4;
        Blink();

        _state.Run(EyesShift, X, new Anim(-0.9, 0.9, 1.4) { Repeat = Anim.Forever, Fps = 12 });
        _state.Run(RigTilt, Angle, Anim.Loop(-2, 2, 3, fps: 12, ease: Ease.SineInOut));
        _state.Run(RigScale, ScaleY, Anim.Loop(1, 0.98, 2.2, fps: 10));

        const double period = 7;
        _state.Run(BookPageFlip, ScaleX, Anim.Keys(period, (0, 1), (6.2, 1), (6.9, -1), (period, -1)).Copy(repeat: Anim.Forever, fps: 24));
        _state.Run(BookPage, Alpha, Anim.Keys(period, (0, 0), (6.2, 0), (6.21, 1), (6.95, 1), (period, 0)).Copy(repeat: Anim.Forever, fps: 24));
    }

    /// <summary>The yo-yo going up and down, the eyes following it.</summary>
    private void PlayYoYo()
    {
        PawR.IsVisible = false;
        ToolArm.IsVisible = true;
        YoYo.IsVisible = true;
        Smile.IsVisible = true;
        EyesShift.X = 0.8;

        const double half = 0.55;
        _state.Run(YoYoStringScale, ScaleY, new Anim(0.08, 1, half) { AutoReverse = true, Repeat = Anim.Forever, Ease = Ease.SineInOut, Fps = 30 });
        _state.Run(YoYoToyMove, Y, new Anim(-12, 0, half) { AutoReverse = true, Repeat = Anim.Forever, Ease = Ease.SineInOut, Fps = 30 });
        _state.Run(EyesShift, Y, new Anim(-0.4, 1.4, half) { AutoReverse = true, Repeat = Anim.Forever, Ease = Ease.SineInOut, Fps = 20 });
        // A flick of the paw at the top.
        _state.Run(ToolSwing, Angle, new Anim(6, -4, half) { AutoReverse = true, Repeat = Anim.Forever, Ease = Ease.SineInOut, Fps = 20 });
    }
}
