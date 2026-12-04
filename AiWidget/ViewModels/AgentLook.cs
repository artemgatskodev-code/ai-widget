using Avalonia.Media;

namespace AiWidget.ViewModels;

/// <summary>How an agent appears on the plate: its name, glyph and accent colour.</summary>
/// <param name="FilledGlyph">Fill the glyph with the accent (otherwise it is only stroked).</param>
public sealed record AgentLook(string Name, Geometry Glyph, Color Accent, bool FilledGlyph)
{
    // Own simple glyphs (not brand logos): a spark for Claude, a terminal prompt for Codex.

    public static AgentLook Claude { get; } = new("Claude",
        Geometry.Parse("M12,2 L14.2,9.8 L22,12 L14.2,14.2 L12,22 L9.8,14.2 L2,12 L9.8,9.8 Z"),
        Color.FromRgb(0xE8, 0x87, 0x5B), FilledGlyph: true);

    public static AgentLook Codex { get; } = new("Codex",
        Geometry.Parse("M4,6 L10,12 L4,18 M13,18 L20,18"),
        Color.FromRgb(0x7A, 0xB8, 0xFF), FilledGlyph: false);

    public static AgentLook For(AgentKind kind) => kind switch
    {
        AgentKind.Claude => Claude,
        AgentKind.Codex => Codex,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}
