namespace AiWidget.Core;

/// <summary>Small diagnostic log: widget.log in the data folder (started over when it grows past 256 KB).</summary>
public static class Log
{
    private const long MaxSize = 256 * 1024;
    private static readonly string FilePath = Path.Combine(AppPaths.DataDir, "widget.log");
    private static readonly Lock Gate = new();

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > MaxSize) info.Delete();
                Directory.CreateDirectory(AppPaths.DataDir);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging must never take the widget down.
        }
    }

    public static void Error(string context, Exception ex) => Write($"{context}: {ex.GetType().Name}: {ex.Message}");
}
