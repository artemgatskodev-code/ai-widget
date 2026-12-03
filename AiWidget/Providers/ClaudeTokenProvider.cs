using System.Globalization;
using System.Text.Json;

namespace AiWidget.Providers;

/// <summary>
/// Sums today's token usage from Claude Code transcripts (~/.claude/projects/**/*.jsonl).
/// Each API response is logged once per content block with the same message id, so lines are de-duplicated by id.
/// </summary>
public sealed class ClaudeTokenProvider
{
    private static readonly string ProjectsRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");

    private static readonly byte[] KUsage = "\"usage\""u8.ToArray();
    private static readonly byte[] KAssistant = "\"assistant\""u8.ToArray();

    private readonly JsonlTailer _tailer = new(maxInitialRead: long.MaxValue);
    private DateOnly _day = DateOnly.FromDateTime(DateTime.Now);
    private Dictionary<string, TokenUsage> _seen = new();
    private TokenUsage _today = TokenUsage.Zero;
    private TokenUsage? _published;

    public event Action<TokenUsage>? Updated;

    public async Task RunAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        do
        {
            try { Poll(); } catch { /* keep polling */ }
        }
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
    }

    private void Poll()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (today != _day)
        {
            // New day: start over.
            _day = today;
            _seen = new Dictionary<string, TokenUsage>();
            _today = TokenUsage.Zero;
        }

        if (!Directory.Exists(ProjectsRoot)) return;
        var midnight = DateTime.Today;
        var files = new List<string>();
        foreach (var path in Directory.EnumerateFiles(ProjectsRoot, "*.jsonl", SearchOption.AllDirectories))
        {
            FileInfo info;
            try { info = new FileInfo(path); } catch { continue; }
            if (info.LastWriteTime < midnight) continue;
            files.Add(path);
            try { _tailer.Read(path, info.Length, OnLine); } catch { }
        }
        _tailer.Forget(files);

        if (_today != _published)
        {
            _published = _today;
            Updated?.Invoke(_today);
        }
        if (_modelsDirty)
        {
            _modelsDirty = false;
            ModelsUpdated?.Invoke(new Dictionary<string, string>(_models, StringComparer.OrdinalIgnoreCase));
        }
    }

    private readonly Dictionary<string, string> _models = new(StringComparer.OrdinalIgnoreCase);
    private bool _modelsDirty;

    /// <summary>Latest model per Claude session id.</summary>
    public event Action<IReadOnlyDictionary<string, string>>? ModelsUpdated;

    private void OnLine(string path, ReadOnlySpan<byte> line, bool initial)
    {
        if (line.IndexOf(KUsage) < 0 || line.IndexOf(KAssistant) < 0) return;
        try
        {
            var reader = new Utf8JsonReader(line);
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            if (!root.TryGetProperty("timestamp", out var tsEl) || tsEl.ValueKind != JsonValueKind.String) return;
            if (!DateTimeOffset.TryParse(tsEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var ts)) return;
            if (DateOnly.FromDateTime(ts.LocalDateTime) != _day) return;

            if (!root.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object) return;

            // Model of the session: top-level transcripts are <project>/<session id>.jsonl (sub-agents live deeper).
            if (msg.TryGetProperty("model", out var mEl) && mEl.GetString() is { Length: > 0 } model && !model.StartsWith('<')
                && string.Equals(Path.GetDirectoryName(Path.GetDirectoryName(path)), ProjectsRoot, StringComparison.OrdinalIgnoreCase))
            {
                var session = Path.GetFileNameWithoutExtension(path);
                if (!_models.TryGetValue(session, out var known) || known != model)
                {
                    _models[session] = model;
                    _modelsDirty = true;
                }
            }

            if (!msg.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object) return;

            var id = msg.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? idEl.GetString() : null;
            id ??= root.TryGetProperty("requestId", out var rq) && rq.ValueKind == JsonValueKind.String ? rq.GetString() : null;
            var usage = new TokenUsage(
                Num(u, "input_tokens"),
                Num(u, "cache_read_input_tokens"),
                Num(u, "cache_creation_input_tokens"),
                Num(u, "output_tokens"));

            // Later lines of the same message carry the final numbers: replace, don't add.
            if (id is not null && _seen.TryGetValue(id, out var old))
                _today = _today.Add(new TokenUsage(-old.Input, -old.CacheRead, -old.CacheWrite, -old.Output));
            if (id is not null) _seen[id] = usage;
            _today = _today.Add(usage);
        }
        catch
        {
            // malformed line
        }
    }

    private static long Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
}
