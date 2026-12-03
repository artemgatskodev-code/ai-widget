namespace AiWidget.Core.Providers.Codex;

/// <summary>
/// Finds the rollout logs worth reading: the newest day folders, the ones already followed, and — via a full scan
/// every 20th call — recently written logs in older folders (a resumed chat keeps writing to its original day folder).
/// </summary>
internal sealed class CodexRolloutFiles(string? root = null)
{
    private const int FullScanEvery = 20;
    private const int NewestDays = 3;

    private readonly string _root = root ?? AppPaths.CodexSessions;
    private int _calls;
    private List<string> _recentAnywhere = [];

    public List<string> Candidates(IEnumerable<string> followed)
    {
        if (!Directory.Exists(_root)) return [];

        if (_calls++ % FullScanEvery == 0)
        {
            var cutoff = DateTime.UtcNow - CodexSource.TrackWindow;
            _recentAnywhere = Directory.EnumerateFiles(_root, "*.jsonl", SearchOption.AllDirectories)
                .Where(f => File.GetLastWriteTimeUtc(f) >= cutoff)
                .ToList();
        }

        return NewestDayFiles()
            .Concat(_recentAnywhere)
            .Concat(followed)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(File.Exists)
            .ToList();
    }

    /// <summary>Logs in the newest few day folders (YYYY/MM/DD, sorted descending).</summary>
    private IEnumerable<string> NewestDayFiles()
    {
        static IEnumerable<string> Desc(string dir) =>
            Directory.EnumerateDirectories(dir).OrderByDescending(d => d, StringComparer.Ordinal);

        var days = Desc(_root).SelectMany(Desc).SelectMany(Desc).Take(NewestDays).ToList();
        return days.SelectMany(d => Directory.EnumerateFiles(d, "*.jsonl"));
    }
}
