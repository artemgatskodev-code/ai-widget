using System.Text.Json;

namespace AiWidget.Core;

/// <summary>The states aiw-hook records for a session.</summary>
public static class HookState
{
    public const string Working = "working";
    public const string Waiting = "waiting";
    public const string Done = "done";

    /// <summary>The session ended: its file is deleted rather than written.</summary>
    public const string End = "end";

    public static bool IsKnown(string? state) => state is Working or Waiting or Done or End;

    /// <summary>Mid-turn: working or waiting for the user.</summary>
    public static bool IsActive(string? state) => state is Working or Waiting;
}

/// <summary>
/// One session's status, written by aiw-hook to &lt;data dir&gt;/&lt;agent&gt;/&lt;session id&gt;.json and read by the widget:
/// <c>{"state":"working","cwd":"…","message":"…","ts":&lt;unix ms&gt;,"started":&lt;unix ms&gt;,"pids":[…]}</c>.
/// </summary>
/// <param name="Ts">When the hook last wrote the file (unix milliseconds).</param>
/// <param name="Started">When the current turn started (unix milliseconds), 0 if unknown.</param>
/// <param name="Pids">The hook's parent process chain, nearest first: used to find the session's window.</param>
public sealed record SessionStatusFile(string State, string Cwd, string Message, long Ts, long Started, int[] Pids)
{
    public DateTimeOffset Updated => DateTimeOffset.FromUnixTimeMilliseconds(Ts);

    public DateTimeOffset? StartedAt => Started > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(Started) : null;

    /// <summary>The session id: the file name without extension.</summary>
    public static string SessionIdOf(string path) => Path.GetFileNameWithoutExtension(path);

    /// <summary>A file name for a session id that may contain characters a file name can't.</summary>
    public static string FileNameFor(string sessionId) =>
        string.Concat(sessionId.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_')) + ".json";

    /// <summary>The file's contents, or null when it is missing, being replaced or malformed.</summary>
    public static SessionStatusFile? TryRead(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(fs);
            return Parse(doc.RootElement);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    internal static SessionStatusFile? Parse(JsonElement root)
    {
        if (root.Str("state") is not { Length: > 0 } state) return null;
        if (!root.TryGet("ts", JsonValueKind.Number, out var ts) || !ts.TryGetInt64(out var tsValue)) return null;

        var pids = root.TryGetArray("pids", out var arr)
            ? arr.EnumerateArray()
                .Where(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out _))
                .Select(x => x.GetInt32())
                .ToArray()
            : [];

        return new SessionStatusFile(state, root.Str("cwd") ?? "", root.Str("message") ?? "", tsValue,
            Math.Max(0, root.Long("started")), pids);
    }

    /// <summary>Writes the file through a temporary one, so a reader never sees it half written.</summary>
    public void Write(string path)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("state", State);
            w.WriteString("cwd", Cwd);
            w.WriteString("message", Message);
            w.WriteNumber("ts", Ts);
            w.WriteNumber("started", Started);
            w.WriteStartArray("pids");
            foreach (var pid in Pids) w.WriteNumberValue(pid);
            w.WriteEndArray();
            w.WriteEndObject();
        }

        var tmp = $"{path}.{Environment.ProcessId}.tmp";
        File.WriteAllBytes(tmp, ms.ToArray());
        File.Move(tmp, path, overwrite: true);
    }
}
