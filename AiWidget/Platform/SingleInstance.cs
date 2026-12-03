namespace AiWidget.Platform;

/// <summary>Only one widget per user session. Windows: a named mutex. Elsewhere: an exclusively opened lock file.</summary>
public static class SingleInstance
{
    private static IDisposable? _held;

    /// <summary>
    /// Development: AIW_INSTANCE=&lt;name&gt; runs a second widget next to the installed one, with its own settings.
    /// "" for the normal instance, ".&lt;name&gt;" otherwise.
    /// </summary>
    public static string Suffix { get; } =
        Environment.GetEnvironmentVariable("AIW_INSTANCE") is { Length: > 0 } name ? "." + name : "";

    public static bool TryAcquire()
    {
        if (OperatingSystem.IsWindows())
        {
            var mutex = new Mutex(true, @"Local\AiWidget.SingleInstance" + Suffix, out var isFirst);
            if (!isFirst)
            {
                mutex.Dispose();
                return false;
            }
            _held = mutex;
            return true;
        }

        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            // The OS drops the lock when the process ends, even after a crash.
            _held = new FileStream(Path.Combine(AppPaths.DataDir, $"widget{Suffix}.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    public static void Release()
    {
        _held?.Dispose();
        _held = null;
    }
}
