using System.Text.Json;
using System.Text.RegularExpressions;

namespace AiWidget.Core;

/// <summary>Tells from a tool call what the agent is doing (see <see cref="ToolKind"/>).</summary>
public static partial class ToolClassifier
{
    /// <summary>Claude Code tool name → kind.</summary>
    public static ToolKind FromClaude(string? name) => name switch
    {
        null or "" => ToolKind.None,
        "Bash" or "BashOutput" or "KillShell" or "KillBash" or "PowerShell" => ToolKind.Shell,
        "Read" or "Grep" or "Glob" or "LS" or "NotebookRead" => ToolKind.Search,
        "Edit" or "Write" or "MultiEdit" or "NotebookEdit" => ToolKind.Edit,
        "WebFetch" or "WebSearch" => ToolKind.Web,
        "Task" or "Agent" => ToolKind.Agent,
        _ when IsMcp(name) => ToolKind.Web,
        _ => ToolKind.None,
    };

    /// <summary>
    /// Codex tool call → kind. <paramref name="input"/> is the call's arguments (JSON) or, for the "exec" code tool,
    /// the script that calls tools.exec_command / tools.apply_patch / tools.mcp__… . Commands that only read count as searching.
    /// </summary>
    public static ToolKind FromCodex(string? name, string? input) => name switch
    {
        null or "" => ToolKind.None,
        "apply_patch" => ToolKind.Edit,
        "view_image" => ToolKind.Search,
        "spawn_agent" or "wait_agent" or "followup_task" or "send_message" or "list_agents" => ToolKind.Agent,
        "exec" => FromExecScript(input ?? ""),
        "shell" or "shell_command" or "exec_command" or "local_shell" or "container.exec" or "write_stdin"
            => FromCommand(CommandFromArgs(input)),
        _ when IsExternalCodexTool(name) => ToolKind.Web,
        _ => ToolKind.None,
    };

    /// <summary>A Codex tool output line that reports a failed command.</summary>
    public static bool IsFailedCodexOutput(string rawLine) => FailedOutput().IsMatch(rawLine);

    private static bool IsMcp(string name) => name.StartsWith("mcp__", StringComparison.Ordinal);

    private static bool IsExternalCodexTool(string name) =>
        IsMcp(name) || name.StartsWith("web__", StringComparison.Ordinal);

    private static ToolKind FromExecScript(string script)
    {
        var called = ExecTool().Matches(script).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        if (called.Contains("spawn_agent") || called.Contains("wait_agent")) return ToolKind.Agent;
        if (called.Contains("apply_patch")) return ToolKind.Edit;
        if (called.Any(IsExternalCodexTool)) return ToolKind.Web;
        if (called.Contains("exec_command"))
            return ExecCmd().Match(script) is { Success: true } m ? FromCommand(m.Groups[2].Value) : ToolKind.Shell;
        if (called.Contains("write_stdin")) return ToolKind.Shell;
        if (called.Contains("view_image")) return ToolKind.Search;
        return ToolKind.None;
    }

    private static string? CommandFromArgs(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return null;
            foreach (var key in (ReadOnlySpan<string>)["cmd", "command"])
            {
                if (!r.TryGetProperty(key, out var v)) continue;
                if (v.ValueKind == JsonValueKind.String) return v.GetString();
                // ["bash", "-lc", "rg foo"] → the last element is the actual command line
                if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0
                    && v[v.GetArrayLength() - 1] is { ValueKind: JsonValueKind.String } last)
                    return last.GetString();
            }
        }
        catch (JsonException) { }
        return null;
    }

    private static readonly HashSet<string> ReadCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "rg", "grep", "cat", "sed", "head", "tail", "ls", "find", "fd", "wc", "nl", "tree", "less", "more",
        "get-content", "gc", "select-string", "sls", "get-childitem", "gci", "dir", "type",
    };

    private static ToolKind FromCommand(string? command)
    {
        var first = (command ?? "").TrimStart().Split([' ', '\t', '\n', '|', ';'], 2)[0];
        first = Path.GetFileNameWithoutExtension(first.Trim('"', '\'', '&', '('));
        return ReadCommands.Contains(first) ? ToolKind.Search : ToolKind.Shell;
    }

    [GeneratedRegex(@"tools\.([A-Za-z0-9_]+)\s*\(")]
    private static partial Regex ExecTool();

    [GeneratedRegex(@"\bcmd\s*:\s*([""'`])((?:\\.|(?!\1).)*)\1")]
    private static partial Regex ExecCmd();

    [GeneratedRegex(@"exit_code\\*""?\s*:\s*-?[1-9]|exit code:?\s*-?[1-9]|exited with code\s*-?[1-9]|Script failed",
        RegexOptions.IgnoreCase)]
    private static partial Regex FailedOutput();
}
