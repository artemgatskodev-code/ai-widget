namespace AiWidget.Tests;

public class LimitsTests
{
    [Theory]
    [InlineData(100, LimitLevel.Normal)]
    [InlineData(21, LimitLevel.Normal)]
    [InlineData(20, LimitLevel.Low)]
    [InlineData(6, LimitLevel.Low)]
    [InlineData(5, LimitLevel.Critical)]
    [InlineData(0, LimitLevel.Critical)]
    public void LevelOfRemaining(double remaining, LimitLevel expected) =>
        Assert.Equal(expected, LimitThresholds.LevelOf(remaining));

    [Fact]
    public void LevelOfWindowsUsesTheTightest()
    {
        var windows = new[] { new LimitWindow("5h", 10, null), new LimitWindow("7d", 90, null) };
        Assert.Equal(LimitLevel.Low, LimitThresholds.LevelOf(windows));
        Assert.Equal(LimitLevel.Normal, LimitThresholds.LevelOf([]));
    }

    [Fact]
    public void RemainingIsClampedAndResetsWithTheWindow()
    {
        Assert.Equal(0, new LimitWindow("5h", 130, null).Remaining);
        Assert.Equal(75, new LimitWindow("5h", 25, DateTimeOffset.Now.AddHours(1)).Remaining);

        var rolledOver = new LimitWindow("5h", 99, DateTimeOffset.Now.AddMinutes(-1));
        Assert.True(rolledOver.IsReset);
        Assert.Equal(100, rolledOver.Remaining);
    }

    [Fact]
    public void TokenArithmetic()
    {
        var a = new TokenUsage(10, 20, 30, 40);
        var b = new TokenUsage(1, 2, 3, 4);
        Assert.Equal(new TokenUsage(11, 22, 33, 44), a + b);
        Assert.Equal(new TokenUsage(9, 18, 27, 36), a - b);
        Assert.Equal(100, a.Total);
        Assert.True((b - a).AnyNegative);
    }
}
