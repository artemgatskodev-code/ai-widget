using System.Text.Json;
using AiWidget.Platform;

namespace AiWidget.Services;

/// <summary>The user's choices, kept in settings.json in the data folder.</summary>
public sealed class Settings
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static readonly string FilePath = Path.Combine(AppPaths.DataDir, $"settings{SingleInstance.Suffix}.json");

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

    /// <summary>Download new releases by themselves and install them on restart.</summary>
    public bool AutoUpdate { get; set; } = true;

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Error("settings load", ex);
        }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("settings save", ex);
        }
    }
}
