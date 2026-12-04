using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace AiWidget.Core.Providers.Claude;

/// <summary>
/// Polls Claude subscription usage via the (undocumented) OAuth usage endpoint that Claude Code's /usage uses.
/// Reads the access token via <see cref="ClaudeCredentials"/> (file or macOS Keychain). Never refreshes the token
/// itself (that would rotate Claude Code's refresh token) and never logs or stores it.
/// </summary>
internal sealed class ClaudeUsageClient : IDisposable
{
    private const string UsageUrl = "https://api.anthropic.com/api/oauth/usage";
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan BackoffInterval = TimeSpan.FromMinutes(5);

    private static readonly (string Key, string Label)[] KnownWindows =
    [
        ("five_hour", "5h"),
        ("seven_day", "7d"),
        ("seven_day_opus", "7d Opus"),
        ("seven_day_sonnet", "7d Sonnet"),
    ];

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly SemaphoreSlim _refreshSignal = new(0);
    private readonly UsageCache _cache = new(Path.Combine(AppPaths.DataDir, "claude-usage.json"));
    private LimitsSnapshot? _last;

    public event Action<LimitsSnapshot>? Updated;

    /// <summary>Poll now instead of waiting for the next interval.</summary>
    public void RequestRefresh()
    {
        if (_refreshSignal.CurrentCount == 0) _refreshSignal.Release();
    }

    public async Task RunAsync(CancellationToken ct)
    {
        // Show the last known values right away and don't hit the API again while they are fresh
        // (restarts would otherwise trigger the endpoint's rate limit).
        var delay = TimeSpan.Zero;
        if (_cache.Load() is { } cached)
        {
            _last = cached;
            Updated?.Invoke(cached);
            var age = DateTimeOffset.Now - (cached.UpdatedAt ?? DateTimeOffset.MinValue);
            if (age < Interval) delay = Interval - age;
        }

        while (true)
        {
            if (delay > TimeSpan.Zero && !await WaitAsync(delay, ct).ConfigureAwait(false)) return;
            try
            {
                delay = await PollAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Network errors, timeouts (TaskCanceledException without our token), odd responses: try again later.
                if (ex is not (HttpRequestException or TaskCanceledException)) Log.Error("claude usage", ex);
                Publish("n/a: request failed");
                delay = Interval;
            }
        }
    }

    /// <summary>Waits for the delay or a refresh request; false once cancelled.</summary>
    private async Task<bool> WaitAsync(TimeSpan delay, CancellationToken ct)
    {
        try
        {
            await _refreshSignal.WaitAsync(delay, ct).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>One request; returns how long to wait before the next.</summary>
    private async Task<TimeSpan> PollAsync(CancellationToken ct)
    {
        ClaudeCredentials? cred;
        try
        {
            cred = await ClaudeCredentials.ReadAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            cred = null;
        }

        if (cred is null) return Notice("n/a: not signed in to Claude Code");
        if (cred.IsExpired) return Notice("token expired, open Claude Code");

        using var req = new HttpRequestMessage(HttpMethod.Get, UsageUrl);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cred.AccessToken);
        req.Headers.Add("anthropic-beta", "oauth-2025-04-20");
        req.Headers.UserAgent.ParseAdd("AiWidget/1.0");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        switch (resp.StatusCode)
        {
            case HttpStatusCode.Unauthorized:
                return Notice("token rejected, open Claude Code");
            case HttpStatusCode.TooManyRequests:
                Publish("rate limited, retrying later");
                var retry = resp.Headers.RetryAfter is { } ra
                    ? ra.Delta ?? (ra.Date is { } d ? d - DateTimeOffset.UtcNow : null)
                    : null;
                return retry is { } r && r > BackoffInterval ? r : BackoffInterval;
            case var code when !resp.IsSuccessStatusCode:
                return Notice($"n/a: HTTP {(int)code}");
        }

        await using var body = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(body, cancellationToken: ct).ConfigureAwait(false);
        var windows = ParseWindows(doc.RootElement);
        if (windows.Count == 0) return Notice("n/a: unexpected response");

        _last = new LimitsSnapshot(windows, DateTimeOffset.Now, Fmt.Capitalize(cred.Plan), null, false);
        Updated?.Invoke(_last);
        _cache.Save(_last);
        return Interval;
    }

    internal static List<LimitWindow> ParseWindows(JsonElement root)
    {
        var list = new List<LimitWindow>();
        foreach (var (key, label) in KnownWindows)
        {
            if (!root.TryGetObject(key, out var w) || w.Double("utilization") is not { } used) continue;
            DateTimeOffset? resets = DateTimeOffset.TryParse(w.Str("resets_at"), out var parsed) ? parsed : null;
            list.Add(new LimitWindow(label, used, resets));
        }
        return list;
    }

    private TimeSpan Notice(string note)
    {
        Publish(note);
        return Interval;
    }

    /// <summary>Publishes a notice, keeping the last good values marked as stale.</summary>
    private void Publish(string note) =>
        Updated?.Invoke(_last is null ? LimitsSnapshot.Unavailable(note) : _last with { Note = note, Stale = true });

    public void Dispose()
    {
        _http.Dispose();
        _refreshSignal.Dispose();
    }

    /// <summary>The last good values on disk (only usage numbers, never the token).</summary>
    private sealed class UsageCache(string path)
    {
        private sealed record CacheDto(List<CacheWindow> Windows, DateTimeOffset UpdatedAt, string? Plan);
        private sealed record CacheWindow(string Label, double UsedPercent, DateTimeOffset? ResetsAt);

        public void Save(LimitsSnapshot s)
        {
            try
            {
                var dto = new CacheDto(s.Windows.Select(w => new CacheWindow(w.Label, w.UsedPercent, w.ResetsAt)).ToList(),
                    s.UpdatedAt ?? DateTimeOffset.Now, s.Plan);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, JsonSerializer.Serialize(dto));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error("usage cache", ex);
            }
        }

        public LimitsSnapshot? Load()
        {
            try
            {
                if (!File.Exists(path)) return null;
                var dto = JsonSerializer.Deserialize<CacheDto>(File.ReadAllText(path));
                if (dto?.Windows is not { Count: > 0 } windows) return null;
                return new LimitsSnapshot(windows.Select(w => new LimitWindow(w.Label, w.UsedPercent, w.ResetsAt)).ToList(),
                    dto.UpdatedAt, dto.Plan, null, false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return null;
            }
        }
    }
}
