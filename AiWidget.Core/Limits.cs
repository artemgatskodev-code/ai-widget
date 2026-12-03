namespace AiWidget.Core;

/// <summary>One usage window, e.g. "5h" or "7d".</summary>
public sealed record LimitWindow(string Label, double UsedPercent, DateTimeOffset? ResetsAt)
{
    /// <summary>The window rolled over since the data was captured, so the old usage no longer applies.</summary>
    public bool IsReset => ResetsAt is { } r && r <= DateTimeOffset.Now;

    public double Remaining => IsReset ? 100 : Math.Clamp(100 - UsedPercent, 0, 100);
}

/// <summary>Limits snapshot reported by a provider.</summary>
/// <param name="Note">A notice shown next to the numbers ("rate limited, retrying later").</param>
/// <param name="Stale">The numbers are the last good ones, not fresh.</param>
public sealed record LimitsSnapshot(
    IReadOnlyList<LimitWindow> Windows,
    DateTimeOffset? UpdatedAt,
    string? Plan,
    string? Note,
    bool Stale)
{
    /// <summary>No numbers yet, only a notice.</summary>
    public static LimitsSnapshot Unavailable(string note) => new([], null, null, note, true);
}

public enum LimitLevel
{
    Normal,
    Low,
    Critical,
}

public static class LimitThresholds
{
    /// <summary>Percent left at or below which a limit counts as running low.</summary>
    public const double Low = 20;

    /// <summary>Percent left at or below which a limit is nearly used up.</summary>
    public const double Critical = 5;

    public static LimitLevel LevelOf(double remaining) =>
        remaining <= Critical ? LimitLevel.Critical
        : remaining <= Low ? LimitLevel.Low
        : LimitLevel.Normal;

    /// <summary>The level of the tightest window (normal when there are none).</summary>
    public static LimitLevel LevelOf(IEnumerable<LimitWindow> windows) =>
        LevelOf(windows.Select(w => w.Remaining).DefaultIfEmpty(100).Min());

    /// <summary>The threshold (percent) a level stands for; 0 for normal.</summary>
    public static double PercentOf(LimitLevel level) => level switch
    {
        LimitLevel.Critical => Critical,
        LimitLevel.Low => Low,
        _ => 0,
    };
}
