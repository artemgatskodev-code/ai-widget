namespace AiWidget.Core.Providers;

/// <summary>
/// Runs <see cref="Poll"/> every <see cref="Interval"/> until cancelled. A failed poll is logged (once per distinct
/// error, so a persistent problem doesn't flood the log) and the loop keeps going.
/// </summary>
public abstract class PollingLoop
{
    private string? _lastError;

    protected abstract TimeSpan Interval { get; }

    protected abstract void Poll();

    public async Task RunAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                Poll();
                _lastError = null;
            }
            catch (Exception ex)
            {
                var error = $"{GetType().Name}: {ex.GetType().Name}: {ex.Message}";
                if (error != _lastError) Log.Write(error);
                _lastError = error;
            }
        }
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
    }
}
