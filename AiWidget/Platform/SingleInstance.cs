namespace AiWidget;

/// <summary>Only one widget per user session. Windows: a named mutex. Elsewhere: an exclusively opened lock file.</summary>
public static class SingleInstance
{
    private static IDisposable? _held;

    public static bool TryAcquire()
    {
        // Development: AIW_INSTANCE=<name> runs a second widget next to the installed one.
        var suffix = Environment.GetEnvironmentVariable("AIW_INSTANCE") is { Length: > 0 } s ? "." + s : "";
        if (OperatingSystem.IsWindows())
        {
            var mutex = new Mutex(true, @"Local\AiWidget.SingleInstance" + suffix, out var isFirst);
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
            _held = new FileStream(Path.Combine(AppPaths.DataDir, $"widget{suffix}.lock"), FileMode.OpenOrCreate,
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
