namespace AiWidget.Providers;

/// <summary>
/// Incrementally reads appended lines of growing .jsonl files.
/// Keeps a byte offset per file and only hands out complete lines.
/// </summary>
public sealed class JsonlTailer
{
    public delegate void LineHandler(string path, ReadOnlySpan<byte> line, bool initial);

    private readonly long _maxInitialRead;
    private readonly Dictionary<string, long> _offsets = new(StringComparer.OrdinalIgnoreCase);

    public JsonlTailer(long maxInitialRead) => _maxInitialRead = maxInitialRead;

    public bool IsTracked(string path) => _offsets.ContainsKey(path);

    /// <summary>Read whatever was appended since the last call. Returns false when nothing new.</summary>
    public bool Read(string path, long length, LineHandler onLine)
    {
        var initial = !_offsets.TryGetValue(path, out var offset);
        if (initial) offset = Math.Max(0, length - _maxInitialRead);
        if (length < offset) offset = 0; // truncated or replaced
        if (length == offset)
        {
            _offsets[path] = offset;
            return false;
        }

        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        fs.Seek(offset, SeekOrigin.Begin);

        var buffer = new byte[256 * 1024];
        var filled = 0;
        var skipPartial = initial && offset > 0; // started mid-file: first line is partial
        long consumedTotal = 0;

        while (true)
        {
            if (filled == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2); // very long line
            var n = fs.Read(buffer, filled, buffer.Length - filled);
            if (n == 0) break;
            filled += n;

            var span = buffer.AsSpan(0, filled);
            var pos = 0;
            while (true)
            {
                var nl = span[pos..].IndexOf((byte)'\n');
                if (nl < 0) break;
                var line = span.Slice(pos, nl);
                pos += nl + 1;
                if (skipPartial) { skipPartial = false; continue; }
                if (line.Length > 0 && line[^1] == '\r') line = line[..^1];
                if (line.Length > 0) onLine(path, line, initial);
            }

            consumedTotal += pos;
            span[pos..].CopyTo(buffer);
            filled -= pos;
        }

        // Keep an incomplete trailing line for the next call.
        _offsets[path] = offset + consumedTotal;
        return consumedTotal > 0;
    }

    public void Forget(IEnumerable<string> keep)
    {
        var set = new HashSet<string>(keep, StringComparer.OrdinalIgnoreCase);
        foreach (var k in _offsets.Keys.Where(k => !set.Contains(k)).ToList()) _offsets.Remove(k);
    }
}
