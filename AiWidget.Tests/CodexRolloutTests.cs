using System.Text;
using System.Text.Json;
using AiWidget.Core.Providers.Claude;
using AiWidget.Core.Providers.Codex;

namespace AiWidget.Tests;

public class CodexRolloutTests
{
    private const string Path = "/s/rollout-2026-12-03T10-00-00-0199a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b.jsonl";

    private sealed class Events : ICodexRolloutEvents
    {
        public readonly List<(SessionInfo Session, TimeSpan? Duration)> Completed = new();
        public readonly List<string> Failed = new();
        public readonly List<CommandKind> Commands = new();
        public readonly List<LimitsSnapshot> Limits = new();
        public TokenUsage Tokens = TokenUsage.Zero;

        public void TurnCompleted(SessionInfo session, TimeSpan? duration) => Completed.Add((session, duration));
        public void ToolFailed(string rolloutPath) => Failed.Add(rolloutPath);
        public void CommandStarted(string rolloutPath, CommandKind kind) => Commands.Add(kind);
        public void RateLimits(LimitsSnapshot limits, DateTimeOffset ts) => Limits.Add(limits);
        public void TokensUsed(TokenUsage delta, DateTimeOffset ts) => Tokens += delta;
    }

    private static void Feed(CodexRollout rollout, Events events, bool initial, params string[] lines)
    {
        foreach (var line in lines) rollout.ProcessLine(Encoding.UTF8.GetBytes(line), initial, events);
    }

    private static string Event(string payload, string ts = "2026-12-03T10:00:00Z") =>
        $$"""{"timestamp":"{{ts}}","type":"event_msg","payload":{{payload}}}""";

    private static string Item(string payload) => $$"""{"type":"response_item","payload":{{payload}}}""";

    private static CodexRollout NewRollout() => new(Path) { LastWriteUtc = DateTime.UtcNow };

    [Fact]
    public void ATurnRunsAndCompletes()
    {
        var rollout = NewRollout();
        var events = new Events();
        Feed(rollout, events, initial: false,
            """{"type":"session_meta","payload":{"cwd":"C:\\src\\widget","originator":"codex_vscode","model":"gpt-5"}}""",
            Event("""{"type":"task_started"}""", "2026-12-03T10:00:00Z"));

        var session = rollout.ToSession(DateTime.UtcNow, hook: null);
        Assert.Equal(AgentStatus.Working, session.Status);
        Assert.Equal("widget", session.Project);
        Assert.Equal("codex_vscode", session.Origin);
        Assert.Equal("gpt-5", session.Model);

        Feed(rollout, events, initial: false, Event("""{"type":"task_complete"}""", "2026-12-03T10:04:00Z"));
        var (done, duration) = Assert.Single(events.Completed);
        Assert.Equal("widget", done.Project);
        Assert.Equal(TimeSpan.FromMinutes(4), duration);
        Assert.Equal(AgentStatus.Idle, rollout.ToSession(DateTime.UtcNow, null).Status);
    }

    [Fact]
    public void HistoryAndSubAgentTurnsDoNotNotify()
    {
        var rollout = NewRollout();
        var events = new Events();
        Feed(rollout, events, initial: true, Event("""{"type":"task_started"}"""), Event("""{"type":"task_complete"}"""));
        Feed(rollout, events, initial: false,
            Event("""{"type":"task_started"}"""),
            Event("""{"type":"task_complete","turn_id":"b","root_turn_id":"a"}"""));
        Assert.Empty(events.Completed);
    }

    [Fact]
    public void ToolCallsSetTheToolAndFailuresAreReported()
    {
        var rollout = NewRollout();
        var events = new Events();
        Feed(rollout, events, initial: false,
            Event("""{"type":"task_started"}"""),
            Item("""{"type":"function_call","name":"shell","arguments":"{\"command\":[\"bash\",\"-lc\",\"rg x\"]}"}"""));
        Assert.Equal(ToolKind.Search, rollout.ToSession(DateTime.UtcNow, null).Tool);

        Feed(rollout, events, initial: false, Item("""{"type":"function_call_output","output":"exit_code: 1"}"""));
        Assert.Equal([Path], events.Failed);

        Feed(rollout, events, initial: false, Item("""{"type":"message","role":"assistant","content":[]}"""));
        Assert.Equal(ToolKind.None, rollout.ToSession(DateTime.UtcNow, null).Tool);
    }

    [Fact]
    public void WaitingComesFromTheHook()
    {
        var rollout = NewRollout();
        var events = new Events();
        Feed(rollout, events, initial: false, Event("""{"type":"task_started"}"""));

        var hook = new SessionStatusFile(HookState.Waiting, "", "Bash: rm -rf build", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), 0, []);
        var session = rollout.ToSession(DateTime.UtcNow, hook);
        Assert.Equal(AgentStatus.Waiting, session.Status);
        Assert.Equal("Bash: rm -rf build", session.Message);
    }

    [Fact]
    public void ASilentTurnGoesStale()
    {
        var rollout = NewRollout();
        Feed(rollout, new Events(), initial: false, Event("""{"type":"task_started"}"""));
        rollout.LastWriteUtc = DateTime.UtcNow.AddMinutes(-30);
        Assert.Equal(AgentStatus.Idle, rollout.ToSession(DateTime.UtcNow, null).Status);
    }

    [Fact]
    public void TokensAreTheGrowthOfTheRunningTotal()
    {
        var rollout = NewRollout();
        var events = new Events();
        static string Count(long input, long cached, long output) =>
            Event($$"""{"type":"token_count","info":{"total_token_usage":{"input_tokens":{{input}},"cached_input_tokens":{{cached}},"output_tokens":{{output}}""" + "}}}");

        Feed(rollout, events, initial: false, Count(100, 40, 10), Count(250, 100, 30));
        Assert.Equal(new TokenUsage(150, 100, 0, 30), events.Tokens);

        // A counter reset (new total below the old one) adds nothing.
        Feed(rollout, events, initial: false, Count(10, 0, 1));
        Assert.Equal(new TokenUsage(150, 100, 0, 30), events.Tokens);
    }

    [Fact]
    public void TheFirstTotalOfAFileReadMidwayIsOnlyABaseline()
    {
        var rollout = NewRollout();
        rollout.StartedMidFile = true;
        var events = new Events();
        Feed(rollout, events, initial: true,
            Event("""{"type":"token_count","info":{"total_token_usage":{"input_tokens":1000,"output_tokens":10}}}"""),
            Event("""{"type":"token_count","info":{"total_token_usage":{"input_tokens":1500,"output_tokens":20}}}"""));
        Assert.Equal(new TokenUsage(500, 0, 0, 10), events.Tokens);
    }

    [Fact]
    public void RateLimitsAreParsed()
    {
        var rollout = NewRollout();
        var events = new Events();
        Feed(rollout, events, initial: false, Event(
            """{"type":"token_count","rate_limits":{"plan_type":"plus","primary":{"used_percent":12.5,"window_minutes":300,"resets_at":1800000000},"secondary":{"used_percent":40,"window_minutes":10080}}}"""));

        var limits = Assert.Single(events.Limits);
        Assert.Equal("Plus", limits.Plan);
        Assert.Equal(["5h", "7d"], limits.Windows.Select(w => w.Label));
        Assert.Equal(12.5, limits.Windows[0].UsedPercent);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_800_000_000), limits.Windows[0].ResetsAt);
        Assert.Null(limits.Windows[1].ResetsAt);
    }

    [Fact]
    public void MalformedLinesAreIgnored()
    {
        var rollout = NewRollout();
        var events = new Events();
        Feed(rollout, events, initial: false, "{\"type\":\"event_msg\",\"payload\":{\"type\":\"task_started\"", "garbage task_started");
        Assert.Equal(AgentStatus.Idle, rollout.ToSession(DateTime.UtcNow, null).Status);
    }

    [Fact]
    public void ClaudeUsageWindowsAreParsed()
    {
        using var doc = JsonDocument.Parse(
            """{"five_hour":{"utilization":33.0,"resets_at":"2026-12-03T15:00:00Z"},"seven_day":{"utilization":5},"seven_day_opus":null}""");
        var windows = ClaudeUsageClient.ParseWindows(doc.RootElement);
        Assert.Equal(["5h", "7d"], windows.Select(w => w.Label));
        Assert.Equal(33.0, windows[0].UsedPercent);
        Assert.NotNull(windows[0].ResetsAt);
        Assert.Null(windows[1].ResetsAt);
    }

    [Fact]
    public void CommandsAndContextAreTracked()
    {
        var rollout = NewRollout();
        var events = new Events();
        Feed(rollout, events, initial: true,
            Event("""{"type":"task_started"}"""),
            Item("""{"type":"function_call","name":"exec_command","arguments":"{\"cmd\":\"git commit -m old\"}"}"""));
        Assert.Empty(events.Commands); // history

        Feed(rollout, events, initial: false,
            Item("""{"type":"function_call","name":"exec_command","arguments":"{\"cmd\":\"git push\"}"}"""),
            Event("""{"type":"token_count","info":{"total_token_usage":{"input_tokens":10},"last_token_usage":{"input_tokens":123456}}}"""));
        Assert.Equal([CommandKind.Push], events.Commands);
        var session = rollout.ToSession(DateTime.UtcNow, null);
        Assert.Equal(CommandKind.Push, session.Command);
        Assert.Equal(123456, session.ContextTokens);

        Feed(rollout, events, initial: false,
            Item("""{"type":"function_call","name":"exec_command","arguments":"{\"cmd\":\"npm test\"}"}"""));
        Assert.Equal(CommandKind.Test, rollout.ToSession(DateTime.UtcNow, null).Command);

        Feed(rollout, events, initial: false, Event("""{"type":"task_complete"}"""));
        Assert.Equal(CommandKind.Other, rollout.ToSession(DateTime.UtcNow, null).Command);
    }

    [Fact]
    public void ADangerousCommandAwaitingApprovalComesFromTheHookMessage()
    {
        var rollout = NewRollout();
        var events = new Events();
        Feed(rollout, events, initial: false, Event("""{"type":"task_started"}"""));
        var hook = new SessionStatusFile(HookState.Waiting, "", "Bash: rm -rf build", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), 0, []);
        Assert.Equal(CommandKind.Danger, rollout.ToSession(DateTime.UtcNow, hook).Command);
    }
}
