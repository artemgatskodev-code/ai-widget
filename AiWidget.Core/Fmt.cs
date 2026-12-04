namespace AiWidget.Core;

/// <summary>Short, human-friendly text for times, sizes and names shown in the widget.</summary>
public static class Fmt
{
    /// <summary>A limit window's length: 300 → "5h", 10080 → "7d".</summary>
    public static string WindowLabel(int minutes) => minutes switch
    {
        > 0 when minutes % 1440 == 0 => $"{minutes / 1440}d",
        > 0 when minutes % 60 == 0 => $"{minutes / 60}h",
        _ => $"{minutes}m",
    };

    /// <summary>Coarse duration for resets and ages: "2d 3h", "1h 12m", "4m"; "now" when not positive.</summary>
    public static string Duration(TimeSpan t)
    {
        if (t <= TimeSpan.Zero) return "now";
        if (t.TotalDays >= 1) return $"{(int)t.TotalDays}d {t.Hours}h";
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h {t.Minutes}m";
        return $"{Math.Max(1, t.Minutes)}m";
    }

    /// <summary>Precise duration for running tasks: "45s", "4m 12s", "1h 05m".</summary>
    public static string Elapsed(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h {t.Minutes:00}m";
        if (t.TotalMinutes >= 1) return $"{(int)t.TotalMinutes}m {t.Seconds:00}s";
        return $"{t.Seconds}s";
    }

    /// <summary>"just now", "5m ago", "2h 10m ago".</summary>
    public static string Ago(DateTimeOffset t, DateTimeOffset? now = null)
    {
        var d = (now ?? DateTimeOffset.Now) - t;
        return d < TimeSpan.FromMinutes(1) ? "just now" : Duration(d) + " ago";
    }

    public static string Tokens(long n) => n switch
    {
        >= 1_000_000_000 => $"{n / 1e9:0.#}B",
        >= 1_000_000 => $"{n / 1e6:0.#}M",
        >= 1_000 => $"{n / 1e3:0.#}K",
        _ => n.ToString(),
    };

    /// <summary>"claude-opus-5-5" → "Opus 5.5", "claude-sonnet-4-5-20250929" → "Sonnet 4.5"; other names as is.</summary>
    public static string ModelName(string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) return "";
        if (!model.StartsWith("claude-", StringComparison.OrdinalIgnoreCase)) return model;

        var parts = model["claude-".Length..].Split('-', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !(p.Length == 8 && p.All(char.IsAsciiDigit))) // drop the date suffix
            .ToList();
        if (parts.Count == 0) return model;
        var family = Capitalize(parts[0])!;
        var version = string.Join(".", parts.Skip(1).Where(p => p.All(char.IsAsciiDigit)));
        return version.Length > 0 ? $"{family} {version}" : family;
    }

    /// <summary>The last folder of a working directory: "C:\src\widget\" → "widget".</summary>
    public static string ProjectName(string? cwd)
    {
        if (string.IsNullOrWhiteSpace(cwd)) return "";
        var trimmed = cwd.TrimEnd('\\', '/');
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? trimmed : name;
    }

    /// <summary>"pro" → "Pro"; null or empty → null.</summary>
    public static string? Capitalize(string? s) =>
        string.IsNullOrEmpty(s) ? null : char.ToUpperInvariant(s[0]) + s[1..];
}
