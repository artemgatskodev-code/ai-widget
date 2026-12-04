namespace AiWidget.Core.Providers;

/// <summary>
/// Incrementally reads appended lines of growing .jsonl files.
/// Keeps a byte offset per file and only hands out complete lines.
/// </summary>
/// <param name="maxInitialRead">How far back from the end to start the first time a file is read.</param>
public sealed class JsonlTailer(long maxInitialRead)
{
    /// <param name="initial">The line comes from the first read of the file (history), not from new activity.</param>
    public delegate void LineHandler(string path, ReadOnlySpan<byte> line, bool initial);

    private const int BufferSize = 256 * 1024;

    private readonly Dictionary<string, long> _offsets = new(StringComparer.OrdinalIgnoreCase);

    public bool IsTracked(string path) => _offsets.ContainsKey(path);

    /// <summary>Reads whatever was appended since the last call. Returns false when there was nothing new.</summary>
    public bool Read(string path, long length, LineHandler onLine)
    {
        var initial = !_offsets.TryGetValue(path, out var offset);
        if (initial) offset = Math.Max(0, length - maxInitialRead);
        if (length < offset) offset = 0; // truncated or replaced
        if (length == offset)
        {
            _offsets[path] = offset;
            return false;
        }

        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 1, FileOptions.SequentialScan);
        fs.Seek(offset, SeekOrigin.Begin);

        var buffer = new byte[BufferSize];
        var filled = 0;
        var skipPartial = initial && offset > 0; // started mid-file: the first line is partial
        long consumed = 0;

        while (true)
        {
            if (filled == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2); // a very long line
            var n = fs.Read(buffer, filled, buffer.Length - filled);
            if (n == 0) break;
            filled += n;

            var span = buffer.AsSpan(0, filled);
            var pos = 0;
            int nl;
            while ((nl = span[pos..].IndexOf((byte)'\n')) >= 0)
            {
                var line = span.Slice(pos, nl);
                pos += nl + 1;
                if (skipPartial)
                {
                    skipPartial = false;
                    continue;
                }
                if (line.Length > 0 && line[^1] == '\r') line = line[..^1];
                if (line.Length > 0) onLine(path, line, initial);
            }

            consumed += pos;
            span[pos..].CopyTo(buffer);
            filled -= pos;
        }

        // An incomplete trailing line is read again next time.
        _offsets[path] = offset + consumed;
        return consumed > 0;
    }

    /// <summary>Forgets every file not in <paramref name="keep"/> (read again from its recent tail if it comes back).</summary>
    public void Forget(IEnumerable<string> keep)
    {
        var set = keep as ISet<string> ?? new HashSet<string>(keep, StringComparer.OrdinalIgnoreCase);
        foreach (var k in _offsets.Keys.Where(k => !set.Contains(k)).ToList()) _offsets.Remove(k);
    }
}
