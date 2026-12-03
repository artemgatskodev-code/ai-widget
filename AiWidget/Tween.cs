using System.Diagnostics;
using Avalonia;
using Avalonia.Threading;

namespace AiWidget;

/// <summary>
/// A double animation in the spirit of WPF's DoubleAnimation / DoubleAnimationUsingKeyFrames:
/// from → to (or key frames) over <see cref="Duration"/>, optionally delayed, reversed, repeated and eased,
/// updated at most <see cref="Fps"/> times a second.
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

    /// <summary>Key frames (time in seconds, value), linear in between; used instead of From/To.</summary>
    public static Anim Keys(double seconds, params (double At, double Value)[] keys) =>
        new(keys.Length > 0 ? keys[0].Value : 0, keys.Length > 0 ? keys[^1].Value : 0, seconds) { KeyFrames = keys };

    public double From { get; }
    public double To { get; }
    public double Duration { get; }
    public (double At, double Value)[]? KeyFrames { get; private init; }

    /// <summary>Delay before the first frame, seconds. Until then the property keeps its own value.</summary>
    public double Begin { get; init; }

    /// <summary>Play forwards, then backwards (one repeat = both halves).</summary>
    public bool AutoReverse { get; init; }

    /// <summary>How many times to play; <see cref="Forever"/> loops. Afterwards the last value is held until stopped.</summary>
    public double Repeat { get; init; } = 1;

    public Func<double, double>? Ease { get; init; }

    public int Fps { get; init; } = 30;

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

    /// <summary>Value at <paramref name="t"/> seconds after start; <paramref name="done"/> once the last repeat ended.</summary>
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
            var within = local % cycle;
            p = within / Duration;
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

    /// <summary>Overshoots a little before settling (WPF BackEase, EaseOut).</summary>
    public static Func<double, double> BackOut(double amplitude) => p =>
    {
        var t = 1 - p;
        return 1 - (t * t * t - t * amplitude * Math.Sin(Math.PI * t));
    };
}

/// <summary>
/// Runs <see cref="Anim"/>s on Avalonia properties with one shared UI-thread timer that only ticks while something plays.
/// Starting an animation on a property that is already animated replaces it; stopping restores the value the
/// property had before the first one started (like WPF's BeginAnimation(prop, null)).
/// </summary>
public static class Tween
{
    private sealed class Running(AvaloniaObject target, AvaloniaProperty<double> property, Anim anim, double baseValue)
    {
        public readonly AvaloniaObject Target = target;
        public readonly AvaloniaProperty<double> Property = property;
        public readonly double BaseValue = baseValue;
        public Anim Anim = anim;
        public long StartedAt = Stopwatch.GetTimestamp();
        public long LastFrame;
        public bool Done;
    }

    private static readonly Dictionary<(AvaloniaObject, AvaloniaProperty), Running> Active = new();
    private static readonly DispatcherTimer Timer = new(TimeSpan.FromMilliseconds(1000.0 / 30), DispatcherPriority.Render, (_, _) => Tick());

    public static void Start(AvaloniaObject target, AvaloniaProperty<double> property, Anim anim)
    {
        var key = (target, (AvaloniaProperty)property);
        if (Active.TryGetValue(key, out var running))
        {
            running.Anim = anim;
            running.StartedAt = Stopwatch.GetTimestamp();
            running.LastFrame = 0;
            running.Done = false;
        }
        else
        {
            running = new Running(target, property, anim, (double)target.GetValue(property)!);
            Active[key] = running;
        }
        Apply(running, 0, force: true);
        if (!Timer.IsEnabled) Timer.Start();
    }

    public static void Stop(AvaloniaObject target, AvaloniaProperty<double> property)
    {
        if (!Active.Remove((target, property), out var running)) return;
        target.SetValue(property, running.BaseValue);
        if (Active.Count == 0) Timer.Stop();
    }

    private static void Tick()
    {
        var now = Stopwatch.GetTimestamp();
        var anyPlaying = false;
        foreach (var r in Active.Values)
        {
            if (r.Done) continue;
            anyPlaying = true;
            var sinceFrame = Stopwatch.GetElapsedTime(r.LastFrame, now).TotalSeconds;
            if (r.LastFrame != 0 && sinceFrame < 1.0 / r.Anim.Fps - 0.004) continue;
            Apply(r, Stopwatch.GetElapsedTime(r.StartedAt, now).TotalSeconds, force: false);
            r.LastFrame = now;
        }
        // Finished ones only hold their last value: no need to keep ticking for them.
        if (!anyPlaying) Timer.Stop();
    }

    private static void Apply(Running r, double t, bool force)
    {
        var value = r.Anim.ValueAt(t, out var done);
        if (value is { } v) r.Target.SetValue(r.Property, v);
        else if (force) r.Target.SetValue(r.Property, r.BaseValue);
        r.Done = done;
    }
}

/// <summary>A group of animations that start and stop together.</summary>
public sealed class AnimSet
{
    private readonly List<(AvaloniaObject Target, AvaloniaProperty<double> Property)> _running = new();

    public void Run(AvaloniaObject target, AvaloniaProperty<double> property, Anim anim)
    {
        Tween.Start(target, property, anim);
        _running.Add((target, property));
    }

    public void Stop()
    {
        foreach (var (target, property) in _running) Tween.Stop(target, property);
        _running.Clear();
    }
}
