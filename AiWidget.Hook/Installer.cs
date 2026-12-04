using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using AiWidget.Core;

namespace AiWidget.Hook;

/// <summary>
/// Adds/removes aiw-hook entries in ~/.claude/settings.json and ~/.codex/hooks.json
/// without touching other hooks. Both files use the same shape: { "hooks": { Event: [ { matcher?, hooks: [ {type, command, timeout} ] } ] } }.
/// </summary>
internal static class Installer
{
    private const string Marker = "aiw-hook";

    // event -> (matcher or null, state)
    private static readonly (string Event, string? Matcher, string State)[] ClaudeHooks =
    [
        ("UserPromptSubmit", null, HookState.Working),
        ("PreToolUse", "*", HookState.Working),
        ("PostToolUse", "*", HookState.Working),
        ("Notification", null, HookState.Waiting),
        ("Stop", null, HookState.Done),
        ("SessionEnd", null, HookState.End),
    ];

    // Codex: status comes from its rollout logs; hooks only add "waiting for approval" (which the logs don't have).
    // Codex matchers are regexes, so no matcher = every tool. A hook that prints nothing leaves the approval prompt as is.
    private static readonly (string Event, string? Matcher, string State)[] CodexHooks =
    [
        ("PermissionRequest", null, HookState.Waiting),
        ("PostToolUse", null, HookState.Working),
        ("Stop", null, HookState.Done),
    ];

    public static int Run(bool install)
    {
        Merge(Path.Combine(AppPaths.ClaudeHome, "settings.json"), "claude", ClaudeHooks, install, createIfMissing: true);

        // Only touch Codex if it is installed.
        if (Directory.Exists(AppPaths.CodexHome))
            Merge(Path.Combine(AppPaths.CodexHome, "hooks.json"), "codex", CodexHooks, install, createIfMissing: install);
        return 0;
    }

    private static void Merge(string path, string agent, (string Event, string? Matcher, string State)[] entries, bool install, bool createIfMissing)
    {
        JsonObject root;
        if (File.Exists(path))
        {
            var text = File.ReadAllText(path);
            root = string.IsNullOrWhiteSpace(text)
                ? new JsonObject()
                : JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
                  ?? throw new InvalidOperationException($"{path} is not a JSON object");
            File.Copy(path, path + ".aiwidget.bak", overwrite: true);
        }
        else
        {
            if (!createIfMissing) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            root = new JsonObject();
        }

        var hooks = root["hooks"] as JsonObject;
        if (hooks is null)
        {
            hooks = new JsonObject();
            root["hooks"] = hooks;
        }

        // Remove our previous entries (idempotent re-install / uninstall).
        foreach (var (evt, _) in hooks.ToList())
        {
            if (hooks[evt] is not JsonArray groups) continue;
            foreach (var group in groups.OfType<JsonObject>().ToList())
            {
                if (group["hooks"] is not JsonArray list) continue;
                foreach (var h in list.OfType<JsonObject>().Where(IsOurs).ToList()) list.Remove(h);
                if (list.Count == 0) groups.Remove(group);
            }
            if (groups.Count == 0) hooks.Remove(evt);
        }

        if (install)
        {
            var exe = Environment.ProcessPath!.Replace('\\', '/');
            foreach (var (evt, matcher, state) in entries)
            {
                if (hooks[evt] is not JsonArray groups)
                {
                    groups = new JsonArray();
                    hooks[evt] = groups;
                }
                var group = new JsonObject();
                if (matcher is not null) group["matcher"] = matcher;
                group["hooks"] = new JsonArray(new JsonObject
                {
                    ["type"] = "command",
                    ["command"] = $"\"{exe}\" {agent} {state}",
                    ["timeout"] = 5,
                });
                groups.Add((JsonNode)group); // the non-generic overload: no reflection, safe for Native AOT
            }
        }

        if (hooks.Count == 0) root.Remove("hooks");

        var json = root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json + Environment.NewLine);
        File.Move(tmp, path, overwrite: true);

        Console.WriteLine(install ? $"Hooks installed into {path}" : $"Hooks removed from {path}");
    }

    private static bool IsOurs(JsonObject h) =>
        h["command"]?.GetValue<string>() is { } cmd && cmd.Contains(Marker, StringComparison.OrdinalIgnoreCase);
}
