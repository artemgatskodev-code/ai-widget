namespace AiWidget.Tests;

public class FmtTests
{
    [Theory]
    [InlineData(300, "5h")]
    [InlineData(10080, "7d")]
    [InlineData(1440, "1d")]
    [InlineData(90, "90m")]
    public void WindowLabel(int minutes, string expected) => Assert.Equal(expected, Fmt.WindowLabel(minutes));

    [Theory]
    [InlineData(0, "now")]
    [InlineData(-5, "now")]
    [InlineData(20, "1m")]
    [InlineData(4 * 60 + 30, "4m")]
    [InlineData(72 * 60, "1h 12m")]
    [InlineData(27 * 3600, "1d 3h")]
    public void Duration(int seconds, string expected) => Assert.Equal(expected, Fmt.Duration(TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData(-1, "0s")]
    [InlineData(45, "45s")]
    [InlineData(252, "4m 12s")]
    [InlineData(3900, "1h 05m")]
    public void Elapsed(int seconds, string expected) => Assert.Equal(expected, Fmt.Elapsed(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Ago()
    {
        var now = DateTimeOffset.Now;
        Assert.Equal("just now", Fmt.Ago(now.AddSeconds(-30), now));
        Assert.Equal("5m ago", Fmt.Ago(now.AddMinutes(-5), now));
    }

    [Theory]
    [InlineData(999, "999")]
    [InlineData(1_500, "1.5K")]
    [InlineData(2_000_000, "2M")]
    [InlineData(3_240_000_000, "3.2B")]
    public void Tokens(long n, string expected) => Assert.Equal(expected, Fmt.Tokens(n));

    [Theory]
    [InlineData("claude-opus-5-5", "Opus 5.5")]
    [InlineData("claude-sonnet-4-5-20250929", "Sonnet 4.5")]
    [InlineData("claude-haiku", "Haiku")]
    [InlineData("gpt-5-codex", "gpt-5-codex")]
    [InlineData(null, "")]
    [InlineData("  ", "")]
    public void ModelName(string? model, string expected) => Assert.Equal(expected, Fmt.ModelName(model));

    [Theory]
    [InlineData(@"C:\src\widget\", "widget")]
    [InlineData("/home/me/project", "project")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void ProjectName(string? cwd, string expected) => Assert.Equal(expected, Fmt.ProjectName(cwd));

    [Fact]
    public void Capitalize()
    {
        Assert.Equal("Pro", Fmt.Capitalize("pro"));
        Assert.Null(Fmt.Capitalize(""));
        Assert.Null(Fmt.Capitalize(null));
    }
}
