namespace AiWidget;

/// <summary>Small diagnostic log: widget.log in the data folder (trimmed when it grows past 256 KB).</summary>
public static class Log
{
    private static readonly string FilePath = Path.Combine(AppPaths.DataDir, "widget.log");
    private static readonly object Gate = new();

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > 256 * 1024) info.Delete();
                Directory.CreateDirectory(AppPaths.DataDir);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
        }
        catch { }
    }
}
