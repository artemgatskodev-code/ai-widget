using System.Globalization;
using System.Text.Json;

namespace AiWidget.Core.Providers.Claude;

/// <summary>
/// Sums today's token usage from Claude Code transcripts (~/.claude/projects/**/*.jsonl) and notes each session's model.
/// Each API response is logged once per content block with the same message id, so lines are de-duplicated by id.
/// </summary>
internal sealed class ClaudeTranscriptStats : PollingLoop
{
    private static readonly byte[] KUsage = "\"usage\""u8.ToArray();
    private static readonly byte[] KAssistant = "\"assistant\""u8.ToArray();

    private readonly JsonlTailer _tailer = new(maxInitialRead: long.MaxValue);
    private readonly Dictionary<string, string> _models = new(StringComparer.OrdinalIgnoreCase);
    private DateOnly _day = DateOnly.FromDateTime(DateTime.Now);
    private Dictionary<string, TokenUsage> _seen = new();
    private TokenUsage _today = TokenUsage.Zero;
    private TokenUsage? _published;
    private bool _modelsDirty;

    /// <summary>Today's totals across all sessions.</summary>
    public event Action<TokenUsage>? TokensUpdated;

    /// <summary>Latest model per Claude session id.</summary>
    public event Action<IReadOnlyDictionary<string, string>>? ModelsUpdated;

    protected override TimeSpan Interval => TimeSpan.FromSeconds(10);

    protected override void Poll()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (today != _day)
        {
            // New day: start over.
            _day = today;
            _seen = new Dictionary<string, TokenUsage>();
            _today = TokenUsage.Zero;
        }

        if (!Directory.Exists(AppPaths.ClaudeProjects)) return;
        var midnight = DateTime.Today;
        var files = new List<string>();
        foreach (var path in Directory.EnumerateFiles(AppPaths.ClaudeProjects, "*.jsonl", SearchOption.AllDirectories))
        {
            var info = new FileInfo(path);
            if (info.LastWriteTime < midnight) continue;
            files.Add(path);
            try { _tailer.Read(path, info.Length, OnLine); }
            catch (IOException) { } // being written or rotated: next time
        }
        _tailer.Forget(files);

        if (_today != _published)
        {
            _published = _today;
            TokensUpdated?.Invoke(_today);
        }
        if (_modelsDirty)
        {
            _modelsDirty = false;
            ModelsUpdated?.Invoke(new Dictionary<string, string>(_models, StringComparer.OrdinalIgnoreCase));
        }
    }

    private void OnLine(string path, ReadOnlySpan<byte> line, bool initial)
    {
        if (line.IndexOf(KUsage) < 0 || line.IndexOf(KAssistant) < 0) return;
        try
        {
            var reader = new Utf8JsonReader(line);
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            if (!DateTimeOffset.TryParse(root.Str("timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var ts)
                || DateOnly.FromDateTime(ts.LocalDateTime) != _day) return;
            if (!root.TryGetObject("message", out var msg)) return;

            NoteModel(path, msg);
            if (!msg.TryGetObject("usage", out var u)) return;

            var id = msg.Str("id") ?? root.Str("requestId");
            var usage = new TokenUsage(
                u.Long("input_tokens"),
                u.Long("cache_read_input_tokens"),
                u.Long("cache_creation_input_tokens"),
                u.Long("output_tokens"));

            // Later lines of the same message carry the final numbers: replace, don't add.
            if (id is not null)
            {
                if (_seen.TryGetValue(id, out var old)) _today -= old;
                _seen[id] = usage;
            }
            _today += usage;
        }
        catch (JsonException)
        {
            // malformed line
        }
    }

    /// <summary>Model of the session: top-level transcripts are &lt;project&gt;/&lt;session id&gt;.jsonl (sub-agents live deeper).</summary>
    private void NoteModel(string path, JsonElement msg)
    {
        if (msg.Str("model") is not { Length: > 0 } model || model.StartsWith('<')) return;
        if (!string.Equals(Path.GetDirectoryName(Path.GetDirectoryName(path)), AppPaths.ClaudeProjects, StringComparison.OrdinalIgnoreCase))
            return;

        var session = Path.GetFileNameWithoutExtension(path);
        if (_models.TryGetValue(session, out var known) && known == model) return;
        _models[session] = model;
        _modelsDirty = true;
    }
}
