namespace AiWidget.Core;

public enum AgentKind
{
    Claude,
    Codex,
}

public enum AgentStatus
{
    Idle,
    Working,
    Waiting,
}

/// <summary>One live agent session (a Claude Code session or a Codex rollout).</summary>
/// <param name="Id">Claude: the session id. Codex: the rollout file path.</param>
/// <param name="Project">Folder name the session runs in ("" if unknown).</param>
/// <param name="Started">When the current turn started.</param>
/// <param name="Pids">Process chain from the agent up to its host window, nearest first (Claude only).</param>
/// <param name="Message">What a waiting session asks for.</param>
/// <param name="Origin">Which client runs the session (Codex: "codex_vscode", "codex_cli_rs", …).</param>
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
    ToolKind Tool = ToolKind.None,
    CommandKind Command = CommandKind.Other,
    long ContextTokens = 0)
{
    public bool IsActive => Status != AgentStatus.Idle;
}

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

/// <summary>What a shell command is about, as far as the mascot cares.</summary>
public enum CommandKind
{
    Other,
    /// <summary>Running tests: a flask in the paw.</summary>
    Test,
    /// <summary>git commit: plants a flag.</summary>
    Commit,
    /// <summary>git push: launches a rocket.</summary>
    Push,
    /// <summary>rm -rf, force push, DROP TABLE…: covers its eyes.</summary>
    Danger,
}

/// <summary>
/// What a session is doing: the tool, how many sub-agents it is running (for <see cref="ToolKind.Agent"/>),
/// and what the shell command is about.
/// </summary>
public readonly record struct ToolState(ToolKind Kind, int Helpers = 0, CommandKind Command = CommandKind.Other)
{
    public static readonly ToolState None = new(ToolKind.None);
}

/// <summary>A session's current tool and how full its context is (tokens of the latest request).</summary>
public readonly record struct SessionActivity(ToolState Tool, long ContextTokens)
{
    public static readonly SessionActivity None = new(ToolState.None, 0);
}

/// <summary>Token totals (today's, or a session's running total).</summary>
public sealed record TokenUsage(long Input, long CacheRead, long CacheWrite, long Output)
{
    public static readonly TokenUsage Zero = new(0, 0, 0, 0);

    public long Total => Input + CacheRead + CacheWrite + Output;

    public bool AnyNegative => Input < 0 || CacheRead < 0 || CacheWrite < 0 || Output < 0;

    public static TokenUsage operator +(TokenUsage a, TokenUsage b) =>
        new(a.Input + b.Input, a.CacheRead + b.CacheRead, a.CacheWrite + b.CacheWrite, a.Output + b.Output);

    public static TokenUsage operator -(TokenUsage a, TokenUsage b) =>
        new(a.Input - b.Input, a.CacheRead - b.CacheRead, a.CacheWrite - b.CacheWrite, a.Output - b.Output);
}
