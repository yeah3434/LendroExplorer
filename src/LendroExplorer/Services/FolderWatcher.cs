using System.IO;

namespace LendroExplorer.Services;

public sealed class FolderWatcher : IDisposable
{
    private readonly Lock _gate = new();
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly DebouncedAction _flush;
    private readonly Action<IReadOnlyCollection<string>> _changed;
    private readonly Action _rescan;
    private readonly Action _lost;
    private FileSystemWatcher? _watcher;
    private bool _needsRescan;
    private bool _disposed;

    public FolderWatcher(string path, Action<IReadOnlyCollection<string>> changed, Action rescan, Action lost)
    {
        Path = path;
        _changed = changed;
        _rescan = rescan;
        _lost = lost;
        _flush = new DebouncedAction(TimeSpan.FromMilliseconds(220), Flush);
        Start();
    }

    public string Path { get; }

    public bool IsActive => _watcher is not null;

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
        }

        _flush.Dispose();
        DisposeWatcher();
    }

    private void Start()
    {
        try
        {
            var watcher = new FileSystemWatcher(Path)
            {
                IncludeSubdirectories = false,
                InternalBufferSize = 64 * 1024,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite |
                               NotifyFilters.Size | NotifyFilters.Attributes | NotifyFilters.CreationTime
            };
            watcher.Created += OnChanged;
            watcher.Deleted += OnChanged;
            watcher.Changed += OnChanged;
            watcher.Renamed += OnRenamed;
            watcher.Error += OnError;
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            AppLog.Info($"Sin vigilancia de cambios para {Path}: {exception.Message}");
            _watcher = null;
        }
    }

    private void OnChanged(object sender, FileSystemEventArgs e)
    {
        Queue(e.Name);
    }

    private void OnRenamed(object sender, RenamedEventArgs e)
    {
        Queue(e.OldName);
        Queue(e.Name);
    }

    private void OnError(object sender, ErrorEventArgs e)
    {
        var exception = e.GetException();
        if (exception is InternalBufferOverflowException)
        {
            lock (_gate)
            {
                _needsRescan = true;
            }

            _flush.Trigger();
            return;
        }

        AppLog.Info($"La vigilancia de {Path} se detuvo: {exception.Message}");
        DisposeWatcher();
        if (!Directory.Exists(Path))
        {
            _lost();
            return;
        }

        lock (_gate)
        {
            _needsRescan = true;
            if (_disposed)
            {
                return;
            }
        }

        Start();
        _flush.Trigger();
    }

    private void Queue(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_pending.Count > 2000)
            {
                _needsRescan = true;
                _pending.Clear();
            }
            else if (!_needsRescan)
            {
                _pending.Add(name);
            }
        }

        _flush.Trigger();
    }

    private void Flush()
    {
        string[] names;
        bool rescan;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            rescan = _needsRescan;
            names = [.. _pending];
            _pending.Clear();
            _needsRescan = false;
        }

        if (rescan)
        {
            _rescan();
        }
        else if (names.Length > 0)
        {
            _changed(names);
        }
    }

    private void DisposeWatcher()
    {
        var watcher = Interlocked.Exchange(ref _watcher, null);
        if (watcher is null)
        {
            return;
        }

        watcher.EnableRaisingEvents = false;
        watcher.Created -= OnChanged;
        watcher.Deleted -= OnChanged;
        watcher.Changed -= OnChanged;
        watcher.Renamed -= OnRenamed;
        watcher.Error -= OnError;
        watcher.Dispose();
    }
}
