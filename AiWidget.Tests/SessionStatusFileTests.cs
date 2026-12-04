using AiWidget.Core.Providers.Codex;

namespace AiWidget.Tests;

public class SessionStatusFileTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void RoundTrips()
    {
        var path = _dir.File("s.json");
        var file = new SessionStatusFile(HookState.Waiting, @"C:\src\Проект", "Bash: npm test", 1_700_000_000_000, 1_699_999_000_000, [42, 7]);
        file.Write(path);

        var read = SessionStatusFile.TryRead(path);
        Assert.NotNull(read);
        Assert.Equal(file with { Pids = [] }, read with { Pids = [] });
        Assert.Equal(file.Pids, read.Pids);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1_699_999_000_000), read.StartedAt);
        Assert.Empty(Directory.GetFiles(_dir.Path, "*.tmp"));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"ts":1}""")]
    [InlineData("""{"state":"working"}""")]
    [InlineData("""{"state":"","ts":1}""")]
    [InlineData("[]")]
    public void RejectsIncompleteFiles(string json)
    {
        var path = _dir.File("bad.json");
        File.WriteAllText(path, json);
        Assert.Null(SessionStatusFile.TryRead(path));
    }

    [Fact]
    public void ToleratesMissingOptionalFields()
    {
        var path = _dir.File("min.json");
        File.WriteAllText(path, """{"state":"done","ts":5,"pids":[1,"x",2.5,3]}""");

        var read = SessionStatusFile.TryRead(path)!;
        Assert.Equal("", read.Cwd);
        Assert.Null(read.StartedAt);
        Assert.Equal([1, 3], read.Pids);
    }

    [Fact]
    public void MissingFileReadsAsNull() => Assert.Null(SessionStatusFile.TryRead(_dir.File("nope.json")));

    [Theory]
    [InlineData("abc-123", "abc-123.json")]
    [InlineData("a/b:c", "a_b_c.json")]
    public void FileNameFor(string id, string expected) => Assert.Equal(expected, SessionStatusFile.FileNameFor(id));

    [Fact]
    public void HookStates()
    {
        Assert.True(HookState.IsActive(HookState.Working));
        Assert.True(HookState.IsActive(HookState.Waiting));
        Assert.False(HookState.IsActive(HookState.Done));
        Assert.False(HookState.IsActive(null));
        Assert.False(HookState.IsKnown("sleeping"));
    }

    [Fact]
    public void CodexThreadIdComesFromTheRolloutName()
    {
        Assert.Equal("0199a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b",
            CodexThread.IdFromPath("/x/rollout-2026-12-03T10-00-00-0199a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b.jsonl"));
        Assert.Null(CodexThread.IdFromPath("/x/notes.jsonl"));
        Assert.Null(CodexThread.IdFromPath(null));
    }
}
