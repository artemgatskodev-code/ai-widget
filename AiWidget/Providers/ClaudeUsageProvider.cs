using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace AiWidget.Providers;

/// <summary>
/// Polls Claude subscription usage via the (undocumented) OAuth usage endpoint that
/// Claude Code's /usage uses. Reads the access token from ~/.claude/.credentials.json.
/// Never refreshes the token itself (that would rotate Claude Code's refresh token)
/// and never logs or stores it.
/// </summary>
public sealed class ClaudeUsageProvider
{
    private const string UsageUrl = "https://api.anthropic.com/api/oauth/usage";
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan BackoffInterval = TimeSpan.FromMinutes(5);

    private static readonly string CredentialsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", ".credentials.json");

    private static readonly (string Key, string Label)[] KnownWindows =
    [
        ("five_hour", "5h"),
        ("seven_day", "7d"),
        ("seven_day_opus", "7d Opus"),
        ("seven_day_sonnet", "7d Sonnet"),
    ];

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly SemaphoreSlim _refreshSignal = new(0);
    private LimitsSnapshot? _last;

    public event Action<LimitsSnapshot>? Updated;

    public void RequestRefresh()
    {
        if (_refreshSignal.CurrentCount == 0) _refreshSignal.Release();
    }

    public async Task RunAsync(CancellationToken ct)
    {
        // Show the last known values right away and don't hit the API again if they are fresh
        // (restarts would otherwise trigger the endpoint's rate limit).
        if (LoadCache() is { } cached)
        {
            _last = cached;
            Updated?.Invoke(cached);
            var age = DateTimeOffset.Now - (cached.UpdatedAt ?? DateTimeOffset.MinValue);
            if (age < Interval)
            {
                try { await _refreshSignal.WaitAsync(Interval - age, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }

        while (!ct.IsCancellationRequested)
        {
            var delay = Interval;
            try
            {
                delay = await PollAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch
            {
                Publish(note: "n/a: request failed");
            }

            try { await _refreshSignal.WaitAsync(delay, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task<TimeSpan> PollAsync(CancellationToken ct)
    {
        string? token, plan;
        long expiresAt;
        try
        {
            using var fs = new FileStream(CredentialsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var cred = await JsonDocument.ParseAsync(fs, cancellationToken: ct).ConfigureAwait(false);
            var oauth = cred.RootElement.GetProperty("claudeAiOauth");
            token = oauth.GetProperty("accessToken").GetString();
            expiresAt = oauth.TryGetProperty("expiresAt", out var e) && e.ValueKind == JsonValueKind.Number ? e.GetInt64() : 0;
            plan = oauth.TryGetProperty("subscriptionType", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        }
        catch
        {
            Publish(note: "n/a: not signed in to Claude Code");
            return Interval;
        }

        if (string.IsNullOrEmpty(token))
        {
            Publish(note: "n/a: no token");
            return Interval;
        }

        if (expiresAt > 0 && DateTimeOffset.FromUnixTimeMilliseconds(expiresAt) <= DateTimeOffset.UtcNow)
        {
            Publish(note: "token expired, open Claude Code");
            return Interval;
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, UsageUrl);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("anthropic-beta", "oauth-2025-04-20");
        req.Headers.UserAgent.ParseAdd("AiWidget/1.0");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.Unauthorized)
        {
            Publish(note: "token rejected, open Claude Code");
            return Interval;
        }
        if (resp.StatusCode == HttpStatusCode.TooManyRequests)
        {
            Publish(note: "rate limited, retrying later");
            var retry = resp.Headers.RetryAfter is { } ra
                ? ra.Delta ?? (ra.Date is { } d ? d - DateTimeOffset.UtcNow : null)
                : null;
            return retry is { } r && r > BackoffInterval ? r : BackoffInterval;
        }
        if (!resp.IsSuccessStatusCode)
        {
            Publish(note: $"n/a: HTTP {(int)resp.StatusCode}");
            return Interval;
        }

        await using var body = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(body, cancellationToken: ct).ConfigureAwait(false);
        var windows = Parse(doc.RootElement);
        if (windows.Count == 0)
        {
            Publish(note: "n/a: unexpected response");
            return Interval;
        }

        _last = new LimitsSnapshot(windows, DateTimeOffset.Now, PlanName(plan), null, false);
        Updated?.Invoke(_last);
        SaveCache(_last);
        return Interval;
    }

    // ---- cache of the last good values (only usage numbers, never the token) ----

    private static readonly string CachePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AiWidget", "claude-usage.json");

    private sealed record CacheDto(List<CacheWindow> Windows, DateTimeOffset UpdatedAt, string? Plan);
    private sealed record CacheWindow(string Label, double UsedPercent, DateTimeOffset? ResetsAt);

    private static void SaveCache(LimitsSnapshot s)
    {
        try
        {
            var dto = new CacheDto(s.Windows.Select(w => new CacheWindow(w.Label, w.UsedPercent, w.ResetsAt)).ToList(),
                s.UpdatedAt ?? DateTimeOffset.Now, s.Plan);
            File.WriteAllText(CachePath, JsonSerializer.Serialize(dto));
        }
        catch { }
    }

    private static LimitsSnapshot? LoadCache()
    {
        try
        {
            if (!File.Exists(CachePath)) return null;
            var dto = JsonSerializer.Deserialize<CacheDto>(File.ReadAllText(CachePath));
            if (dto is null || dto.Windows.Count == 0) return null;
            var windows = dto.Windows.Select(w => new LimitWindow(w.Label, w.UsedPercent, w.ResetsAt)).ToList();
            return new LimitsSnapshot(windows, dto.UpdatedAt, dto.Plan, null, false);
        }
        catch { return null; }
    }

    private static List<LimitWindow> Parse(JsonElement root)
    {
        var list = new List<LimitWindow>();
        if (root.ValueKind != JsonValueKind.Object) return list;

        foreach (var (key, label) in KnownWindows)
        {
            if (!root.TryGetProperty(key, out var w) || w.ValueKind != JsonValueKind.Object) continue;
            if (!w.TryGetProperty("utilization", out var u) || u.ValueKind != JsonValueKind.Number) continue;

            DateTimeOffset? resets = null;
            if (w.TryGetProperty("resets_at", out var r) && r.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(r.GetString(), out var parsed))
                resets = parsed;

            list.Add(new LimitWindow(label, u.GetDouble(), resets));
        }
        return list;
    }

    private static string? PlanName(string? plan) => string.IsNullOrEmpty(plan)
        ? null
        : char.ToUpperInvariant(plan[0]) + plan[1..];

    /// <summary>Publish an error/notice, keeping the last good values marked as stale.</summary>
    private void Publish(string note)
    {
        var snap = _last is null
            ? new LimitsSnapshot([], null, null, note, true)
            : _last with { Note = note, Stale = true };
        Updated?.Invoke(snap);
    }
}
