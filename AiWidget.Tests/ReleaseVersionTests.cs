using System.Runtime.InteropServices;
using System.Text.Json;
using AiWidget.Core.Updates;

namespace AiWidget.Tests;

public class ReleaseVersionTests
{
    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("1.2", "1.2.0")]
    [InlineData("1.2.3.4", "1.2.3.4")]
    [InlineData("1.2.3-beta.1", "1.2.3-beta.1")]
    [InlineData("1.2.3+8f2c1ab", "1.2.3")]
    [InlineData("0.0.0-dev+8f2c1ab", "0.0.0-dev")]
    public void Parse(string text, string expected) => Assert.Equal(expected, ReleaseVersion.Parse(text)?.ToString());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("1")]
    [InlineData("v1.x")]
    public void ParseRejects(string? text) => Assert.Null(ReleaseVersion.Parse(text));

    [Theory]
    [InlineData("1.10.0", "1.9.0")]
    [InlineData("2.0.0", "1.99.99")]
    [InlineData("1.2.4", "1.2.3")]
    [InlineData("1.2.3", "1.2.3-beta")]
    [InlineData("1.2.3-rc", "1.2.3-beta")]
    [InlineData("1.2.3.1", "1.2.3")]
    public void Newer(string newer, string older)
    {
        var a = ReleaseVersion.Parse(newer)!;
        var b = ReleaseVersion.Parse(older)!;
        Assert.True(a > b);
        Assert.True(b < a);
    }

    [Fact]
    public void SameVersionIsNotNewer()
    {
        var a = ReleaseVersion.Parse("v1.2.3")!;
        var b = ReleaseVersion.Parse("1.2.3+abc")!;
        Assert.Equal(0, a.CompareTo(b));
        Assert.False(a > b);
    }

    [Fact]
    public void DevBuild()
    {
        Assert.True(ReleaseVersion.Parse("0.0.0-dev")!.IsDevBuild);
        Assert.False(ReleaseVersion.Parse("1.0.0")!.IsDevBuild);
    }

    [Fact]
    public void AssetNames()
    {
        Assert.Equal("AiWidget-windows-x64.zip", ReleaseVersion.AssetName(OSPlatform.Windows, Architecture.X64));
        Assert.Equal("AiWidget-macos-arm64.zip", ReleaseVersion.AssetName(OSPlatform.OSX, Architecture.Arm64));
        Assert.Equal("AiWidget-macos-x64.zip", ReleaseVersion.AssetName(OSPlatform.OSX, Architecture.X64));
        Assert.Null(ReleaseVersion.AssetName(OSPlatform.Linux, Architecture.X64));
    }

    // Trimmed from a real GET /repos/{owner}/{repo}/releases/latest answer.
    private const string Release = """
        {
          "tag_name": "v1.2.0",
          "draft": false,
          "prerelease": false,
          "assets": [
            {
              "name": "AiWidget-macos-arm64.zip",
              "size": 40000000,
              "digest": "sha256:aaaa",
              "browser_download_url": "https://github.com/o/r/releases/download/v1.2.0/AiWidget-macos-arm64.zip"
            },
            {
              "name": "AiWidget-windows-x64.zip",
              "size": 51234567,
              "digest": "sha256:0123ABCDEF",
              "browser_download_url": "https://github.com/o/r/releases/download/v1.2.0/AiWidget-windows-x64.zip"
            }
          ]
        }
        """;

    [Fact]
    public void ReleaseInfoPicksTheAsset()
    {
        using var doc = JsonDocument.Parse(Release);
        var info = ReleaseInfo.Parse(doc.RootElement, "AiWidget-windows-x64.zip");
        Assert.NotNull(info);
        Assert.Equal("1.2.0", info.Version.ToString());
        Assert.Equal(51234567, info.Size);
        Assert.Equal("0123abcdef", info.Sha256);
        Assert.EndsWith("/AiWidget-windows-x64.zip", info.Url);
    }

    [Fact]
    public void ReleaseInfoWithoutTheAsset()
    {
        using var doc = JsonDocument.Parse(Release);
        Assert.Null(ReleaseInfo.Parse(doc.RootElement, "AiWidget-macos-x64.zip"));
    }

    [Fact]
    public void ReleaseInfoSkipsPrereleases()
    {
        using var doc = JsonDocument.Parse(Release.Replace("\"prerelease\": false", "\"prerelease\": true"));
        Assert.Null(ReleaseInfo.Parse(doc.RootElement, "AiWidget-windows-x64.zip"));
    }
}
