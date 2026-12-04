using System.Text;
using AiWidget.Core.Providers;

namespace AiWidget.Tests;

public class JsonlTailerTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private static List<(string Line, bool Initial)> ReadAll(JsonlTailer tailer, string path)
    {
        var lines = new List<(string, bool)>();
        tailer.Read(path, new FileInfo(path).Length, (_, line, initial) => lines.Add((Encoding.UTF8.GetString(line), initial)));
        return lines;
    }

    [Fact]
    public void ReadsCompleteLinesAndKeepsThePartialOneForLater()
    {
        var path = _dir.File("a.jsonl");
        File.WriteAllText(path, "one\r\ntwo\nthr");
        var tailer = new JsonlTailer(long.MaxValue);

        Assert.Equal([("one", true), ("two", true)], ReadAll(tailer, path));

        File.AppendAllText(path, "ee\n\nfour\n");
        Assert.Equal([("three", false), ("four", false)], ReadAll(tailer, path));
        Assert.Empty(ReadAll(tailer, path));
    }

    [Fact]
    public void StartingMidFileSkipsTheCutLine()
    {
        var path = _dir.File("b.jsonl");
        File.WriteAllText(path, "aaaaaaaaaa\nbbbb\ncc\n");
        var tailer = new JsonlTailer(maxInitialRead: 7); // starts inside "bbbb"

        Assert.Equal([("cc", true)], ReadAll(tailer, path));
    }

    [Fact]
    public void StartsOverWhenTheFileShrinks()
    {
        var path = _dir.File("c.jsonl");
        File.WriteAllText(path, "first line\nsecond line\n");
        var tailer = new JsonlTailer(long.MaxValue);
        ReadAll(tailer, path);

        File.WriteAllText(path, "new\n");
        Assert.Equal([("new", false)], ReadAll(tailer, path));
    }

    [Fact]
    public void HandlesLinesLongerThanTheBuffer()
    {
        var path = _dir.File("d.jsonl");
        var longLine = new string('x', 600_000);
        File.WriteAllText(path, longLine + "\nshort\n");
        var tailer = new JsonlTailer(long.MaxValue);

        var lines = ReadAll(tailer, path);
        Assert.Equal(2, lines.Count);
        Assert.Equal(longLine.Length, lines[0].Line.Length);
        Assert.Equal("short", lines[1].Line);
    }

    [Fact]
    public void ForgottenFilesAreReadAgainAsHistory()
    {
        var path = _dir.File("e.jsonl");
        File.WriteAllText(path, "x\n");
        var tailer = new JsonlTailer(long.MaxValue);
        ReadAll(tailer, path);
        Assert.True(tailer.IsTracked(path));

        tailer.Forget([]);
        Assert.False(tailer.IsTracked(path));
        Assert.Equal([("x", true)], ReadAll(tailer, path));
    }
}
