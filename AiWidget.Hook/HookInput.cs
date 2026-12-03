using System.Text.Json;
using AiWidget.Core;

namespace AiWidget.Hook;

/// <summary>What the hook needs from the event JSON the agent pipes to stdin.</summary>
internal sealed record HookInput(string SessionId, string Cwd, string Message)
{
    private const int MaxMessageLength = 200;

    public static HookInput ReadStdin()
    {
        var empty = new HookInput("default", "", "");
        if (!Console.IsInputRedirected) return empty;
        // Some shells (Windows PowerShell 5.1) put a byte order mark in front of piped text.
        var text = Console.In.ReadToEnd().TrimStart('﻿');
        if (string.IsNullOrWhiteSpace(text)) return empty;

        try
        {
            using var doc = JsonDocument.Parse(text);
            return Parse(doc.RootElement);
        }
        catch (JsonException ex)
        {
            // Still record the state, under the default session.
            Debug("stdin parse: " + ex.Message);
            return empty;
        }
    }

    internal static HookInput Parse(JsonElement root) =>
        new(root.Str("session_id") ?? "default", root.Str("cwd") ?? "", root.Str("message") is { Length: > 0 } m ? m : Describe(root));

    /// <summary>Codex PermissionRequest: what needs approval ("Bash: npm test").</summary>
    private static string Describe(JsonElement root)
    {
        if (!root.TryGetObject("tool_input", out var ti)) return "";
        var what = ti.Str("description") ?? ti.Str("command");
        var tool = root.Str("tool_name");
        var message = (tool, what) switch
        {
            (not null, not null) => $"{tool}: {what}",
            (null, not null) => what,
            (not null, null) => tool,
            _ => "",
        };
        return message.Length > MaxMessageLength ? message[..MaxMessageLength] + "…" : message;
    }

    /// <summary>Diagnostics on stderr, only with AIW_DEBUG=1.</summary>
    public static void Debug(string message)
    {
        if (Environment.GetEnvironmentVariable("AIW_DEBUG") == "1") Console.Error.WriteLine(message);
    }
}
