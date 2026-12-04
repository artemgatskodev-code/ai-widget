using Avalonia.Media;

namespace AiWidget.ViewModels;

/// <summary>A limit window in the hover card: a bar, the percentage left and when it resets.</summary>
public sealed class LimitRowViewModel(LimitWindow window) : ObservableObject
{
    public LimitWindow Window { get; private set; } = window;

    public string Label => Window.Label;
    public double Remaining => Window.Remaining;

    public string Text
    {
        get
        {
            if (Window.IsReset) return "window reset · 100%";
            var s = $"{Remaining:0}% left";
            if (Window.ResetsAt is { } r) s += $" · resets in {Fmt.Duration(r - DateTimeOffset.Now)}";
            return s;
        }
    }

    public string Percent => $"{Remaining:0}%";

    /// <summary>Time until the window resets ("1h 11m"), or "reset".</summary>
    public string ResetText =>
        Window.IsReset ? "reset"
        : Window.ResetsAt is { } r ? Fmt.Duration(r - DateTimeOffset.Now)
        : "";

    public IBrush BarBrush => Remaining switch
    {
        > 50 => Brushes.MediumSeaGreen,
        > LimitThresholds.Low => Brushes.Goldenrod,
        _ => Brushes.IndianRed,
    };

    public void Update(LimitWindow w)
    {
        Window = w;
        Tick();
        Raise(nameof(Label));
    }

    public void Tick() => Raise(nameof(Remaining), nameof(Text), nameof(Percent), nameof(ResetText), nameof(BarBrush));
}
