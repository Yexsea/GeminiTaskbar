using System.Media;

namespace GeminiTaskbar.Services;

public sealed class LocalTimerService : IDisposable
{
    private readonly object _lock = new();
    private readonly List<CancellationTokenSource> _activeTimers = [];
    private bool _disposed;

    public event Action<string>? TimerCompleted;

    public int ActiveCount
    {
        get
        {
            lock (_lock)
            {
                return _activeTimers.Count;
            }
        }
    }

    public void StartTimer(TimeSpan duration, string label)
    {
        if (duration <= TimeSpan.Zero)
        {
            return;
        }

        string safeLabel = string.IsNullOrWhiteSpace(label) ? "Süre doldu!" : label.Trim();
        var cts = new CancellationTokenSource();

        lock (_lock)
        {
            if (_disposed)
            {
                cts.Dispose();
                return;
            }

            _activeTimers.Add(cts);
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(duration, cts.Token).ConfigureAwait(false);
                if (cts.IsCancellationRequested)
                {
                    return;
                }

                try { SystemSounds.Asterisk.Play(); } catch { }
                TimerCompleted?.Invoke(safeLabel);
            }
            catch (OperationCanceledException)
            {
                // Cancelled explicitly or during shutdown.
            }
            finally
            {
                lock (_lock)
                {
                    _activeTimers.Remove(cts);
                }

                cts.Dispose();
            }
        });
    }

    public int CancelAll()
    {
        List<CancellationTokenSource> snapshot;
        lock (_lock)
        {
            snapshot = new List<CancellationTokenSource>(_activeTimers);
            _activeTimers.Clear();
        }

        foreach (CancellationTokenSource cts in snapshot)
        {
            try { cts.Cancel(); } catch { }
        }

        return snapshot.Count;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
        }

        _ = CancelAll();
    }
}
