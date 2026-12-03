using System.Diagnostics;
using Avalonia;
using Avalonia.Threading;

namespace AiWidget.Animation;

/// <summary>
/// Runs <see cref="Anim"/>s on Avalonia properties with one shared UI-thread timer that only ticks while something plays.
/// Starting an animation on a property that is already animated replaces it; stopping restores the value the
/// property had before the first one started (like WPF's BeginAnimation(prop, null)).
/// </summary>
public static class Tween
{
    private const int TimerFps = 30;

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

    private static readonly DispatcherTimer Timer =
        new(TimeSpan.FromMilliseconds(1000.0 / TimerFps), DispatcherPriority.Render, (_, _) => Tick());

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
            // Each animation runs at its own (lower) frame rate; a little slack for timer jitter.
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
