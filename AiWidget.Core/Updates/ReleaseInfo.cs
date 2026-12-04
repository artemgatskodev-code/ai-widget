using System.Text.Json;

namespace AiWidget.Core.Updates;

/// <summary>The package of one release for this machine, read from GitHub's "latest release" API answer.</summary>
/// <param name="Sha256">Lower-case hex from the asset's "digest" ("sha256:…"); null when GitHub didn't give one.</param>
public sealed record ReleaseInfo(ReleaseVersion Version, string Url, long Size, string? Sha256)
{
    /// <summary>Null for drafts, prereleases, a tag that isn't a version, or a release without the asset.</summary>
    public static ReleaseInfo? Parse(JsonElement release, string assetName)
    {
        if (release.TryGet("draft", JsonValueKind.True, out _) || release.TryGet("prerelease", JsonValueKind.True, out _))
            return null;
        if (ReleaseVersion.Parse(release.Str("tag_name")) is not { } version) return null;
        if (!release.TryGetArray("assets", out var assets)) return null;

        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.Str("name") != assetName) continue;
            if (asset.Str("browser_download_url") is not { Length: > 0 } url) return null;
            var digest = asset.Str("digest");
            var sha = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                ? digest["sha256:".Length..].ToLowerInvariant()
                : null;
            return new ReleaseInfo(version, url, asset.Long("size"), sha);
        }
        return null;
    }
}
