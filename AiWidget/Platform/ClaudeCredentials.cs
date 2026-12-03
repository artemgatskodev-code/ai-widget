using System.Diagnostics;
using System.Text.Json;

namespace AiWidget;

/// <summary>
/// Claude Code's OAuth credentials ({"claudeAiOauth": {...}}). Windows and Linux keep them in ~/.claude/.credentials.json;
/// macOS keeps them in the login Keychain (service "Claude Code-credentials"). Read-only, never stored or logged.
/// </summary>
public static class ClaudeCredentials
{
    private const string KeychainService = "Claude Code-credentials";

    private static readonly string FilePath = Path.Combine(AppPaths.Home, ".claude", ".credentials.json");

    /// <summary>The credentials document, or null when Claude Code is not signed in.</summary>
    public static async Task<JsonDocument?> ReadAsync(CancellationToken ct)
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
        catch { return null; }
    }
}
