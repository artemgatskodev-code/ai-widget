using System.Text.Json;

namespace AiWidget.Core;

/// <summary>Lenient property access: a missing property or a value of the wrong kind reads as null / 0 instead of throwing.</summary>
internal static class JsonElementExtensions
{
    public static string? Str(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    public static long Long(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
        && v.TryGetInt64(out var n)
            ? n
            : 0;

    public static double? Double(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.GetDouble()
            : null;

    public static bool TryGet(this JsonElement e, string name, JsonValueKind kind, out JsonElement value)
    {
        if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out value) && value.ValueKind == kind) return true;
        value = default;
        return false;
    }

    public static bool TryGetObject(this JsonElement e, string name, out JsonElement value) =>
        e.TryGet(name, JsonValueKind.Object, out value);

    public static bool TryGetArray(this JsonElement e, string name, out JsonElement value) =>
        e.TryGet(name, JsonValueKind.Array, out value);
}
