using System.Text.Json;

namespace AiWidget;

public sealed class Settings
{
    // Position in screen units of the windowing system (physical pixels on Windows).
    public double? Left { get; set; }
    public double? Top { get; set; }

    /// <summary>Right edge, kept when the widget sits on the right half of its screen (it then grows to the left).</summary>
    public double? Right { get; set; }
    public bool ToastEnabled { get; set; } = true;

    /// <summary>Skip the toast when the session's window is already in front.</summary>
    public bool QuietWhenFocused { get; set; } = true;

    /// <summary>Toast when a limit window drops to 20% / 5% left.</summary>
    public bool LimitWarnings { get; set; } = true;

    /// <summary>Fade the plate while nothing is happening.</summary>
    public bool DimWhenIdle { get; set; } = true;

    /// <summary>Hide while a full-screen app, game or presentation is in front.</summary>
    public bool HideInFullscreen { get; set; } = true;

    /// <summary>Keep the widget out of screen sharing, recordings and screenshots (still visible on the monitor).</summary>
    public bool ExcludeFromCapture { get; set; } = true;

    /// <summary>Animated mascots instead of the plain glyphs.</summary>
    public bool Mascots { get; set; } = true;

    /// <summary>Seasonal decorations on the mascots (Santa hat, lights, snow in December).</summary>
    public bool SeasonalDecor { get; set; } = true;

    private static readonly string Dir = AppPaths.DataDir;
    // AIW_INSTANCE (development, see SingleInstance) keeps a second widget's settings apart.
    private static readonly string FilePath = Path.Combine(Dir,
        Environment.GetEnvironmentVariable("AIW_INSTANCE") is { Length: > 0 } s ? $"settings.{s}.json" : "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch { }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
