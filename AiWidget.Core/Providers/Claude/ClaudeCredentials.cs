using System.Diagnostics;
using System.Text.Json;

namespace AiWidget.Core.Providers.Claude;

/// <summary>The parts of Claude Code's OAuth sign-in the widget needs. Never stored or logged.</summary>
/// <param name="ExpiresAt">When the access token expires, if known.</param>
/// <param name="Plan">Subscription type ("pro", "max", …).</param>
internal sealed record ClaudeCredentials(string AccessToken, DateTimeOffset? ExpiresAt, string? Plan)
{
    private const string KeychainService = "Claude Code-credentials";

    private static readonly string FilePath = Path.Combine(AppPaths.ClaudeHome, ".credentials.json");

    public bool IsExpired => ExpiresAt is { } e && e <= DateTimeOffset.UtcNow;

    /// <summary>
    /// The sign-in, or null when Claude Code is not signed in. Windows and Linux keep it in ~/.claude/.credentials.json;
    /// macOS keeps it in the login Keychain. Throws <see cref="JsonException"/> / <see cref="IOException"/> for
    /// unreadable credentials.
    /// </summary>
    public static async Task<ClaudeCredentials?> ReadAsync(CancellationToken ct)
    {
        using var doc = await ReadDocumentAsync(ct).ConfigureAwait(false);
        if (doc is null || !doc.RootElement.TryGetObject("claudeAiOauth", out var oauth)) return null;
        if (oauth.Str("accessToken") is not { Length: > 0 } token) return null;

        var expiresAt = oauth.Long("expiresAt");
        return new ClaudeCredentials(
            token,
            expiresAt > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(expiresAt) : null,
            oauth.Str("subscriptionType"));
    }

    private static async Task<JsonDocument?> ReadDocumentAsync(CancellationToken ct)
    {
        if (OperatingSystem.IsMacOS() && await ReadKeychainAsync(ct).ConfigureAwait(false) is { } fromKeychain)
            return fromKeychain;

        if (!File.Exists(FilePath)) return null;
        await using var fs = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return await JsonDocument.ParseAsync(fs, cancellationToken: ct).ConfigureAwait(false);
    }

    /// <summary>
    /// `security find-generic-password -w` prints the stored JSON. The first time, macOS asks whether to allow
    /// access to the item ("Always Allow" keeps it from asking again).
    /// </summary>
    private static async Task<JsonDocument?> ReadKeychainAsync(CancellationToken ct)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("/usr/bin/security")
            {
                ArgumentList = { "find-generic-password", "-s", KeychainService, "-w" },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (p is null) return null;
            var output = await p.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
            await p.WaitForExitAsync(ct).ConfigureAwait(false);
            if (p.ExitCode != 0 || string.IsNullOrWhiteSpace(output)) return null;
            return JsonDocument.Parse(output.Trim());
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is JsonException or IOException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    // The token must never end up in a log line or exception message.
    public override string ToString() => $"ClaudeCredentials {{ Plan = {Plan}, ExpiresAt = {ExpiresAt} }}";
}
