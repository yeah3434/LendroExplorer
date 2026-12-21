using LendroExplorer.Services;

namespace LendroExplorer.Shell;

public sealed class StaWorkerPool : IDisposable
{
    private readonly Lock _gate = new();
    private readonly LinkedList<WorkItem> _queue = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly List<Thread> _threads = [];
    private readonly CancellationTokenSource _shutdown = new();
    private readonly bool _lifo;

    public StaWorkerPool(string name, int threadCount, bool lifo, ThreadPriority priority = ThreadPriority.BelowNormal)
    {
        _lifo = lifo;
        for (var i = 0; i < threadCount; i++)
        {
            var thread = new Thread(Run)
            {
                IsBackground = true,
                Name = $"{name}-{i}",
                Priority = priority
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            _threads.Add(thread);
        }
    }

    public Task<T> InvokeAsync<T>(Func<T> work, CancellationToken cancellationToken = default)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (cancellationToken.IsCancellationRequested)
        {
            completion.TrySetCanceled(cancellationToken);
            return completion.Task;
        }

        var item = new WorkItem(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                completion.TrySetCanceled(cancellationToken);
                return;
            }

            try
            {
                completion.TrySetResult(work());
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }
        }, () => completion.TrySetCanceled(cancellationToken));

        lock (_gate)
        {
            item.Node = _lifo ? _queue.AddFirst(item) : _queue.AddLast(item);
        }

        if (cancellationToken.CanBeCanceled)
        {
            cancellationToken.Register(() =>
            {
                bool removed;
                lock (_gate)
                {
                    removed = Remove(item);
                }

                if (removed)
                {
                    item.Cancel();
                }
            });
        }

        _signal.Release();
        return completion.Task;
    }

    public Task InvokeAsync(Action work, CancellationToken cancellationToken = default)
    {
        return InvokeAsync(() =>
        {
            work();
            return true;
        }, cancellationToken);
    }

    public void Dispose()
    {
        _shutdown.Cancel();
        _signal.Release(_threads.Count);
    }

    private bool Remove(WorkItem item)
    {
        if (item.Node?.List is null)
        {
            return false;
        }

        _queue.Remove(item.Node);
        return true;
    }

    private void Run()
    {
        while (!_shutdown.IsCancellationRequested)
        {
            try
            {
                _signal.Wait(_shutdown.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            WorkItem? item = null;
            lock (_gate)
            {
                if (_queue.First is { } first)
                {
                    item = first.Value;
                    _queue.RemoveFirst();
                }
            }

            if (item is null)
            {
                continue;
            }

            try
            {
                item.Execute();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                AppLog.Warn("Fallo en un trabajador STA", exception);
            }
        }
    }

    private sealed class WorkItem
    {
        private readonly Action _execute;
        private readonly Action _cancel;

        public WorkItem(Action execute, Action cancel)
        {
            _execute = execute;
            _cancel = cancel;
        }

        public LinkedListNode<WorkItem>? Node { get; set; }

        public void Execute() => _execute();

        public void Cancel() => _cancel();
    }
}
