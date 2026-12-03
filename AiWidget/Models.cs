namespace AiWidget;

public enum AgentStatus
{
    Idle,
    Working,
    Waiting,
}

public enum AgentKind
{
    Claude,
    Codex,
}

/// <summary>One usage window, e.g. "5h" or "7d".</summary>
public sealed record LimitWindow(string Label, double UsedPercent, DateTimeOffset? ResetsAt)
{
    /// <summary>The window rolled over since the data was captured, so the old usage no longer applies.</summary>
    public bool IsReset => ResetsAt is { } r && r <= DateTimeOffset.Now;

    public double Remaining => IsReset ? 100 : Math.Clamp(100 - UsedPercent, 0, 100);
}

/// <summary>Limits snapshot reported by a provider.</summary>
public sealed record LimitsSnapshot(
    IReadOnlyList<LimitWindow> Windows,
    DateTimeOffset? UpdatedAt,
    string? Plan,
    string? Note,
    bool Stale);

/// <summary>One live agent session (a Claude Code session or a Codex rollout).</summary>
public sealed record SessionInfo(
    string Id,
    string Project,
    AgentStatus Status,
    DateTimeOffset? Started,
    DateTimeOffset Updated,
    IReadOnlyList<int> Pids,
    string? Message,
    string? Origin = null,
    string? Model = null,
    ToolKind Tool = ToolKind.None);

/// <summary>What kind of tool the agent is using right now (drives the mascot's prop).</summary>
public enum ToolKind
{
    /// <summary>Thinking or writing text.</summary>
    None,
    /// <summary>Running commands: hammer.</summary>
    Shell,
    /// <summary>Reading and searching files: magnifier.</summary>
    Search,
    /// <summary>Editing files: pencil.</summary>
    Edit,
    /// <summary>Web and external (MCP) tools: globe.</summary>
    Web,
    /// <summary>Delegating to sub-agents: little helpers appear next to the mascot.</summary>
    Agent,
}

/// <summary>What a session is doing: the tool, and how many sub-agents it is running (for <see cref="ToolKind.Agent"/>).</summary>
public readonly record struct ToolState(ToolKind Kind, int Helpers = 0)
{
    public static readonly ToolState None = new(ToolKind.None);
}

public static class Tools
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
        _ when name.StartsWith("mcp__", StringComparison.Ordinal) => ToolKind.Web,
        _ => ToolKind.None,
    };

    private static readonly HashSet<string> ReadCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "rg", "grep", "cat", "sed", "head", "tail", "ls", "find", "fd", "wc", "nl", "tree", "less", "more",
        "get-content", "gc", "select-string", "sls", "get-childitem", "gci", "dir", "type",
    };

    private static readonly System.Text.RegularExpressions.Regex ExecTool =
        new(@"tools\.([A-Za-z0-9_]+)\s*\(", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex ExecCmd =
        new(@"\bcmd\s*:\s*([""'`])((?:\\.|(?!\1).)*)\1", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Codex tool call → kind. <paramref name="input"/> is the call's arguments (JSON) or, for the "exec" code tool,
    /// the script that calls tools.exec_command / tools.apply_patch / tools.mcp__… . Commands that only read count as searching.
    /// </summary>
    public static ToolKind FromCodex(string? name, string? input)
    {
        switch (name)
        {
            case null or "": return ToolKind.None;
            case "apply_patch": return ToolKind.Edit;
            case "view_image": return ToolKind.Search;
            case "spawn_agent" or "wait_agent" or "followup_task" or "send_message" or "list_agents":
                return ToolKind.Agent;
            case "exec": return FromExecScript(input ?? "");
            case "shell" or "shell_command" or "exec_command" or "local_shell" or "container.exec" or "write_stdin":
                return FromCommand(CommandFromArgs(input));
            default:
                return name.StartsWith("mcp__", StringComparison.Ordinal) || name.StartsWith("web__", StringComparison.Ordinal)
                    ? ToolKind.Web
                    : ToolKind.None;
        }
    }

    private static ToolKind FromExecScript(string script)
    {
        var called = ExecTool.Matches(script).Select(m => m.Groups[1].Value).ToList();
        if (called.Contains("spawn_agent") || called.Contains("wait_agent")) return ToolKind.Agent;
        if (called.Contains("apply_patch")) return ToolKind.Edit;
        if (called.Any(t => t.StartsWith("mcp__", StringComparison.Ordinal) || t.StartsWith("web__", StringComparison.Ordinal)))
            return ToolKind.Web;
        if (called.Contains("exec_command"))
            return ExecCmd.Match(script) is { Success: true } m ? FromCommand(m.Groups[2].Value) : ToolKind.Shell;
        if (called.Contains("write_stdin")) return ToolKind.Shell;
        if (called.Contains("view_image")) return ToolKind.Search;
        return ToolKind.None;
    }

    private static string? CommandFromArgs(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var r = doc.RootElement;
            foreach (var key in new[] { "cmd", "command" })
            {
                if (!r.TryGetProperty(key, out var v)) continue;
                if (v.ValueKind == System.Text.Json.JsonValueKind.String) return v.GetString();
                // ["bash", "-lc", "rg foo"] → the last element is the actual command line
                if (v.ValueKind == System.Text.Json.JsonValueKind.Array && v.GetArrayLength() > 0)
                    return v[v.GetArrayLength() - 1].GetString();
            }
        }
        catch (System.Text.Json.JsonException) { }
        return null;
    }

    private static ToolKind FromCommand(string? command)
    {
        var first = (command ?? "").TrimStart().Split([' ', '\t', '\n', '|', ';'], 2)[0];
        first = Path.GetFileNameWithoutExtension(first.Trim('"', '\'', '&', '('));
        return ReadCommands.Contains(first) ? ToolKind.Search : ToolKind.Shell;
    }

    private static readonly System.Text.RegularExpressions.Regex FailedOutput = new(
        @"exit_code\\*""?\s*:\s*-?[1-9]|exit code:?\s*-?[1-9]|exited with code\s*-?[1-9]|Script failed",
        System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>A Codex tool output line that reports a failed command.</summary>
    public static bool IsFailedOutput(string rawLine) => FailedOutput.IsMatch(rawLine);
}

/// <summary>Today's token totals.</summary>
public sealed record TokenUsage(long Input, long CacheRead, long CacheWrite, long Output)
{
    public static readonly TokenUsage Zero = new(0, 0, 0, 0);
    public long Total => Input + CacheRead + CacheWrite + Output;
    public TokenUsage Add(TokenUsage o) => new(Input + o.Input, CacheRead + o.CacheRead, CacheWrite + o.CacheWrite, Output + o.Output);
}

public static class Fmt
{
    public static string WindowLabel(int minutes) => minutes switch
    {
        300 => "5h",
        10080 => "7d",
        _ when minutes % 1440 == 0 => $"{minutes / 1440}d",
        _ when minutes % 60 == 0 => $"{minutes / 60}h",
        _ => $"{minutes}m",
    };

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

        var parts = model["claude-".Length..].Split('-')
            .Where(p => !(p.Length == 8 && p.All(char.IsDigit))) // drop date suffix
            .ToList();
        if (parts.Count == 0) return model;
        var family = char.ToUpperInvariant(parts[0][0]) + parts[0][1..];
        var version = string.Join(".", parts.Skip(1).Where(p => p.All(char.IsDigit)));
        return version.Length > 0 ? $"{family} {version}" : family;
    }

    public static string ProjectName(string? cwd)
    {
        if (string.IsNullOrWhiteSpace(cwd)) return "";
        var trimmed = cwd.TrimEnd('\\', '/');
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? trimmed : name;
    }
}
