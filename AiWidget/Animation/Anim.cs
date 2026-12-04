namespace AiWidget.Animation;

/// <summary>
/// A double animation in the spirit of WPF's DoubleAnimation / DoubleAnimationUsingKeyFrames:
/// from → to (or key frames) over <see cref="Duration"/>, optionally delayed, reversed, repeated and eased,
/// updated at most <see cref="Fps"/> times a second. Played by <see cref="Tween"/>.
/// </summary>
public sealed class Anim
{
    public const double Forever = double.PositiveInfinity;

    public Anim(double from, double to, double seconds)
    {
        From = from;
        To = to;
        Duration = seconds;
    }

    public double From { get; }
    public double To { get; }

    /// <summary>Seconds for one pass (forwards only, even with <see cref="AutoReverse"/>).</summary>
    public double Duration { get; }

    /// <summary>Key frames (time in seconds, value), linear in between; used instead of From/To.</summary>
    public (double At, double Value)[]? KeyFrames { get; private init; }

    /// <summary>Delay before the first frame, seconds. Until then the property keeps its own value.</summary>
    public double Begin { get; init; }

    /// <summary>Play forwards, then backwards (one repeat = both halves).</summary>
    public bool AutoReverse { get; init; }

    /// <summary>How many times to play; <see cref="Forever"/> loops. Afterwards the last value is held until stopped.</summary>
    public double Repeat { get; init; } = 1;

    public Func<double, double>? Ease { get; init; }

    public int Fps { get; init; } = 30;

    // ---- common shapes ----

    /// <summary>Key frames (time in seconds, value), linear in between.</summary>
    public static Anim Keys(double seconds, params (double At, double Value)[] keys) =>
        new(keys.Length > 0 ? keys[0].Value : 0, keys.Length > 0 ? keys[^1].Value : 0, seconds) { KeyFrames = keys };

    /// <summary>Back and forth between two values, forever.</summary>
    public static Anim Loop(double from, double to, double seconds, int fps, double begin = 0, Func<double, double>? ease = null) =>
        new(from, to, seconds) { AutoReverse = true, Repeat = Forever, Begin = begin, Ease = ease, Fps = fps };

    /// <summary>A one-off curve through the given points (typically opacity).</summary>
    public static Anim Curve(double seconds, params (double At, double Value)[] points) =>
        Keys(seconds, points).Copy(repeat: 1, fps: 20);

    /// <summary>A looping curve through the given points, starting after <paramref name="begin"/> seconds.</summary>
    public static Anim LoopCurve(double seconds, double begin, params (double At, double Value)[] points) =>
        Keys(seconds, points).Copy(begin: begin, repeat: Forever, fps: 20);

    /// <summary>The same animation with some timing changed.</summary>
    public Anim Copy(double? begin = null, double? repeat = null, int? fps = null) =>
        new(From, To, Duration)
        {
            KeyFrames = KeyFrames,
            Begin = begin ?? Begin,
            AutoReverse = AutoReverse,
            Repeat = repeat ?? Repeat,
            Ease = Ease,
            Fps = fps ?? Fps,
        };

    /// <summary>Value at <paramref name="t"/> seconds after start (null before <see cref="Begin"/>); <paramref name="done"/> once the last repeat ended.</summary>
    internal double? ValueAt(double t, out bool done)
    {
        done = false;
        var local = t - Begin;
        if (local < 0 || Duration <= 0) return null;

        var cycle = AutoReverse ? Duration * 2 : Duration;
        double p;
        if (!double.IsInfinity(Repeat) && local >= cycle * Repeat)
        {
            done = true;
            p = AutoReverse ? 0 : 1;
        }
        else
        {
            p = local % cycle / Duration;
            if (p > 1) p = 2 - p;
        }

        if (KeyFrames is { Length: > 0 } keys) return Interpolate(keys, p * Duration);
        var eased = Ease?.Invoke(p) ?? p;
        return From + (To - From) * eased;
    }

    private static double Interpolate((double At, double Value)[] keys, double time)
    {
        if (time <= keys[0].At) return keys[0].Value;
        for (var i = 1; i < keys.Length; i++)
        {
            if (time > keys[i].At) continue;
            var (t0, v0) = keys[i - 1];
            var (t1, v1) = keys[i];
            return t1 <= t0 ? v1 : v0 + (v1 - v0) * (time - t0) / (t1 - t0);
        }
        return keys[^1].Value;
    }
}

/// <summary>Easing curves with WPF's defaults (EaseOut unless noted).</summary>
public static class Ease
{
    public static double SineOut(double p) => Math.Sin(p * Math.PI / 2);

    public static double QuadOut(double p) => 1 - (1 - p) * (1 - p);

    public static double QuadIn(double p) => p * p;

    /// <summary>Slow at both ends: a pendulum.</summary>
    public static double SineInOut(double p) => (1 - Math.Cos(p * Math.PI)) / 2;

    /// <summary>Overshoots a little before settling (WPF BackEase, EaseOut).</summary>
    public static Func<double, double> BackOut(double amplitude) => p =>
    {
        var t = 1 - p;
        return 1 - (t * t * t - t * amplitude * Math.Sin(Math.PI * t));
    };
}
