namespace LendroExplorer.Services;

public sealed class DebouncedAction : IDisposable
{
    private readonly TimeSpan _delay;
    private readonly Action _action;
    private readonly Lock _gate = new();
    private Timer? _timer;

    public DebouncedAction(TimeSpan delay, Action action)
    {
        _delay = delay;
        _action = action;
    }

    public void Trigger()
    {
        lock (_gate)
        {
            _timer ??= new Timer(_ => Fire(), null, Timeout.Infinite, Timeout.Infinite);
            _timer.Change(_delay, Timeout.InfiniteTimeSpan);
        }
    }

    public void Cancel()
    {
        lock (_gate)
        {
            _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    private void Fire()
    {
        try
        {
            _action();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            AppLog.Error("Error en una acción diferida", exception);
        }
    }
}
