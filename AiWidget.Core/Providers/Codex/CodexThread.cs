using System.Text.RegularExpressions;

namespace AiWidget.Core.Providers.Codex;

/// <summary>Codex identifies a chat ("thread") by a UUID; its rollout log is named rollout-&lt;date&gt;-&lt;thread id&gt;.jsonl.</summary>
public static partial class CodexThread
{
    /// <summary>The thread id at the end of a rollout file name (also the hooks' session_id), or null.</summary>
    public static string? IdFromPath(string? rolloutPath) =>
        rolloutPath is not null && ThreadIdInFileName().Match(rolloutPath) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex(@"([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\.jsonl$", RegexOptions.IgnoreCase)]
    private static partial Regex ThreadIdInFileName();
}
