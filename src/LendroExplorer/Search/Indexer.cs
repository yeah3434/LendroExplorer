using System.Diagnostics;
using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;
using LendroExplorer.Core.Paths;
using LendroExplorer.Core.Search;
using LendroExplorer.Core.Settings;
using LendroExplorer.Core.Text;
using LendroExplorer.Services;
using LendroExplorer.Settings;
using LendroExplorer.Shell;
using LendroExplorer.Shell.Interop;

namespace LendroExplorer.Search;

public enum IndexState
{
    Disabled,
    Starting,
    Crawling,
    Watching,
    Error
}

public sealed class Indexer : IDisposable
{
    private static readonly TimeSpan ReconcileInterval = TimeSpan.FromHours(6);
    private static readonly TimeSpan CommitInterval = TimeSpan.FromMilliseconds(500);
    private const int CommitRows = 1500;

    private readonly IndexDatabase _database;
    private readonly ConfigStore _config;
    private readonly Lock _gate = new();
    private readonly HashSet<string> _dirty = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _deepDirty = new(StringComparer.OrdinalIgnoreCase);
    private readonly AutoResetEvent _signal = new(false);
    private readonly List<FileSystemWatcher> _watchers = [];
    private Thread? _thread;
    private CancellationTokenSource? _cancellation;
    private string _signature = string.Empty;
    private IReadOnlyList<string> _roots = [];
    private ExclusionMatcher _exclusions = new([]);
    private long _count;
    private long _lastReport;
    private bool _disposed;

    public Indexer(IndexDatabase database, ConfigStore config)
    {
        _database = database;
        _config = config;
        _config.Changed += OnConfigChanged;
    }

    public event EventHandler? StatusChanged;

    public IndexState State { get; private set; } = IndexState.Disabled;

    public IndexDatabase Database => _database;

    public long Count => Interlocked.Read(ref _count);

    public bool IsComplete { get; private set; }

    public bool HasData => Count > 0;

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _thread is not null)
            {
                return;
            }

            var settings = _config.Current.Search;
            _signature = Signature(settings);
            if (!settings.IndexingEnabled)
            {
                SetState(IndexState.Disabled);
                LoadCountQuietly();
                return;
            }

            _roots = NormalizeRoots(settings.Roots);
            _exclusions = new ExclusionMatcher(settings.Exclusions.Append(AppPaths.DataDirectory));
            _cancellation = new CancellationTokenSource();
            var token = _cancellation.Token;
            var throttle = settings.Throttle;
            _thread = new Thread(() => Run(throttle, token))
            {
                IsBackground = true,
                Name = "LendroIndexer",
                Priority = ThreadPriority.Lowest
            };
            SetState(IndexState.Starting);
            _thread.Start();
        }
    }

    public void Stop()
    {
        Thread? thread;
        lock (_gate)
        {
            thread = _thread;
            _thread = null;
            _cancellation?.Cancel();
        }

        _signal.Set();
        StopWatchers();
        thread?.Join(TimeSpan.FromSeconds(5));
        lock (_gate)
        {
            _cancellation?.Dispose();
            _cancellation = null;
        }
    }

    public void Rebuild()
    {
        Stop();
        try
        {
            _database.EnsureSchema();
            _database.Reset();
            Interlocked.Exchange(ref _count, 0);
            IsComplete = false;
        }
        catch (SqliteException exception)
        {
            AppLog.Error("No se pudo reiniciar el índice", exception);
        }

        Start();
    }

    public bool Covers(string path)
    {
        if (State == IndexState.Disabled || _roots.Count == 0)
        {
            return false;
        }

        var normalized = PathText.Normalize(path);
        return _roots.Any(root => PathText.IsSameOrChild(root, normalized)) && !_exclusions.IsExcluded(normalized, PathText.GetName(normalized));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _config.Changed -= OnConfigChanged;
        Stop();
        _signal.Dispose();
    }

    private static string Signature(SearchSettings settings)
    {
        return string.Join("|", settings.IndexingEnabled, settings.Throttle, string.Join(";", settings.Roots), string.Join(";", settings.Exclusions));
    }

    private static List<string> NormalizeRoots(IEnumerable<string> roots)
    {
        var normalized = roots
            .Select(root => Environment.ExpandEnvironmentVariables(root.Trim()))
            .Where(root => root.Length > 0)
            .Select(PathText.Normalize)
            .Where(root => Directory.Exists(root))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(root => root.Length)
            .ToList();

        var result = new List<string>();
        foreach (var root in normalized)
        {
            if (!result.Any(parent => PathText.IsSameOrChild(parent, root)))
            {
                result.Add(root);
            }
        }

        return result;
    }

    private void OnConfigChanged(object? sender, EventArgs e)
    {
        var signature = Signature(_config.Current.Search);
        if (signature == _signature)
        {
            return;
        }

        ThreadPool.QueueUserWorkItem(_ =>
        {
            Stop();
            Start();
        });
    }

    private void LoadCountQuietly()
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                if (File.Exists(_database.Path))
                {
                    Interlocked.Exchange(ref _count, _database.CountFiles());
                    IsComplete = _database.GetMeta("complete") == "1";
                    RaiseStatus(force: true);
                }
            }
            catch (SqliteException exception)
            {
                AppLog.Warn("No se pudo leer el índice", exception);
            }
        });
    }

    private void SetState(IndexState state)
    {
        State = state;
        RaiseStatus(force: true);
    }

    private void RaiseStatus(bool force)
    {
        var now = Environment.TickCount64;
        if (!force && now - Interlocked.Read(ref _lastReport) < 500)
        {
            return;
        }

        Interlocked.Exchange(ref _lastReport, now);
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Run(ThrottleLevel throttle, CancellationToken cancellationToken)
    {
        NativeMethods.SetThreadPriority(NativeMethods.GetCurrentThread(), NativeMethods.ThreadModeBackgroundBegin);
        try
        {
            _database.EnsureSchema();
            using var connection = _database.OpenConnection();
            var writer = new IndexWriter(connection);
            Interlocked.Exchange(ref _count, writer.CountFiles());
            IsComplete = IndexDatabase.GetMeta(connection, "complete") == "1";

            PurgeOutsideRoots(writer);
            var lastFull = ParseTime(IndexDatabase.GetMeta(connection, "last_full"));
            var rootsKey = string.Join(";", _roots);
            var rootsChanged = IndexDatabase.GetMeta(connection, "roots") != rootsKey;
            if (rootsChanged || !IsComplete || DateTime.UtcNow - lastFull > ReconcileInterval)
            {
                if (!writer.HasPending() || rootsChanged)
                {
                    foreach (var root in _roots)
                    {
                        writer.Enqueue(root, true);
                    }
                }

                IndexDatabase.SetMeta(connection, null, "roots", rootsKey);
                IndexDatabase.SetMeta(connection, null, "complete", "0");
                IsComplete = false;
            }

            StartWatchers();
            var fullCrawl = writer.HasPending();
            SetState(fullCrawl ? IndexState.Crawling : IndexState.Watching);
            Loop(writer, connection, throttle, fullCrawl, cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is SqliteException or IOException or UnauthorizedAccessException)
        {
            AppLog.Error("El indexador se detuvo por un error", exception);
            SetState(IndexState.Error);
        }
    }

    private void Loop(IndexWriter writer, SqliteConnection connection, ThrottleLevel throttle, bool fullCrawl, CancellationToken cancellationToken)
    {
        var commitWatch = Stopwatch.StartNew();
        var lastReconcile = DateTime.UtcNow;
        writer.Begin();

        while (!cancellationToken.IsCancellationRequested)
        {
            DrainDirty(writer);
            var batch = writer.TakePending(48);
            if (batch.Count == 0)
            {
                writer.Commit();
                Interlocked.Exchange(ref _count, Math.Max(0, Count + writer.TakeCountDelta()));
                if (fullCrawl)
                {
                    IndexDatabase.SetMeta(connection, null, "complete", "1");
                    IndexDatabase.SetMeta(connection, null, "last_full", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                    IsComplete = true;
                    fullCrawl = false;
                    lastReconcile = DateTime.UtcNow;
                    AppLog.Info($"Indexación completa: {Count} entradas");
                }

                if (State != IndexState.Watching)
                {
                    SetState(IndexState.Watching);
                }

                _signal.WaitOne(TimeSpan.FromMinutes(5));
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                if (DateTime.UtcNow - lastReconcile > ReconcileInterval)
                {
                    foreach (var root in _roots)
                    {
                        writer.Enqueue(root, true);
                    }

                    lastReconcile = DateTime.UtcNow;
                    fullCrawl = true;
                }

                writer.Begin();
                continue;
            }

            if (State != IndexState.Crawling && batch.Any(entry => entry.Deep))
            {
                SetState(IndexState.Crawling);
            }

            foreach (var (path, deep) in batch)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ScanDirectory(writer, path, deep, cancellationToken);
                writer.RemovePending(path);

                if (writer.PendingRows >= CommitRows || commitWatch.Elapsed >= CommitInterval)
                {
                    writer.Commit();
                    writer.Begin();
                    commitWatch.Restart();
                    Interlocked.Exchange(ref _count, Math.Max(0, Count + writer.TakeCountDelta()));
                    RaiseStatus(force: false);
                }

                Pause(throttle, cancellationToken);
            }
        }

        writer.Commit();
    }

    private static void Pause(ThrottleLevel throttle, CancellationToken cancellationToken)
    {
        var delay = throttle switch
        {
            ThrottleLevel.Gentle => 12,
            ThrottleLevel.Balanced => 1,
            _ => 0
        };

        if (delay > 0)
        {
            cancellationToken.WaitHandle.WaitOne(delay);
        }
    }

    private void ScanDirectory(IndexWriter writer, string path, bool deep, CancellationToken cancellationToken)
    {
        if (IsExcluded(path) || !_roots.Any(root => PathText.IsSameOrChild(root, path)))
        {
            writer.DeleteSubtree(path);
            return;
        }

        List<RawEntry> children;
        try
        {
            children = [.. FileSystemEnumerator.Enumerate(path, cancellationToken, throwOnError: true)];
        }
        catch (DirectoryAccessException exception) when (exception.IsNotFound)
        {
            writer.DeleteSubtree(path);
            return;
        }
        catch (Exception exception) when (exception is DirectoryAccessException or IOException or UnauthorizedAccessException)
        {
            return;
        }

        var dirId = writer.GetOrCreateDirectory(path);
        var existing = writer.LoadChildren(dirId);

        foreach (var raw in children)
        {
            var childPath = PathText.Combine(path, raw.Name);
            if (_exclusions.IsExcluded(childPath, raw.Name))
            {
                continue;
            }

            if (existing.Remove(raw.Name, out var stored))
            {
                if (stored.Size != raw.Size || stored.ModifiedFileTime != raw.LastWriteTime || stored.Attributes != raw.Attributes || !string.Equals(stored.Name, raw.Name, StringComparison.Ordinal))
                {
                    writer.UpdateFile(stored.Id, raw.Name, TextFolding.Fold(raw.Name), ExtensionFor(raw), raw.IsDirectory ? 0 : raw.Size, raw.LastWriteTime, raw.Attributes);
                }
            }
            else
            {
                writer.InsertFile(dirId, raw.Name, TextFolding.Fold(raw.Name), ExtensionFor(raw), raw.IsDirectory ? 0 : raw.Size, raw.LastWriteTime, raw.Attributes);
            }

            if (raw.IsDirectory && !raw.IsLinkLoopRisk)
            {
                if (deep || !writer.DirectoryExists(childPath))
                {
                    writer.Enqueue(childPath, true);
                }
            }
        }

        foreach (var removed in existing.Values)
        {
            writer.DeleteFile(removed.Id);
            if ((removed.Attributes & NativeMethods.FileAttributeDirectory) != 0)
            {
                writer.DeleteSubtree(PathText.Combine(path, removed.Name));
            }
        }

        writer.MarkScanned(dirId);
    }

    private static string ExtensionFor(RawEntry raw) => raw.IsDirectory ? string.Empty : FileTypeCatalog.ExtensionOf(raw.Name);

    private bool IsExcluded(string path)
    {
        return _exclusions.IsExcluded(path, PathText.GetName(path));
    }

    private void PurgeOutsideRoots(IndexWriter writer)
    {
        writer.Begin();
        foreach (var (id, path) in writer.AllDirectories())
        {
            if (!_roots.Any(root => PathText.IsSameOrChild(root, path)) || IsExcluded(path))
            {
                writer.DeleteDirectoryById(id);
            }
        }

        writer.Commit();
        Interlocked.Exchange(ref _count, writer.CountFiles());
    }

    private static DateTime ParseTime(string? text)
    {
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var value) ? value.ToUniversalTime() : DateTime.MinValue;
    }

    private void DrainDirty(IndexWriter writer)
    {
        string[] shallow;
        string[] deep;
        lock (_gate)
        {
            if (_dirty.Count == 0 && _deepDirty.Count == 0)
            {
                return;
            }

            shallow = [.. _dirty];
            deep = [.. _deepDirty];
            _dirty.Clear();
            _deepDirty.Clear();
        }

        foreach (var path in deep)
        {
            writer.Enqueue(path, true);
        }

        foreach (var path in shallow)
        {
            writer.Enqueue(path, false);
        }
    }

    private void StartWatchers()
    {
        StopWatchers();
        foreach (var root in _roots)
        {
            try
            {
                var watcher = new FileSystemWatcher(root)
                {
                    IncludeSubdirectories = true,
                    InternalBufferSize = 64 * 1024,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.Attributes
                };
                var rootPath = root;
                watcher.Created += (_, e) => MarkParent(e.FullPath);
                watcher.Deleted += (_, e) => MarkParent(e.FullPath);
                watcher.Changed += (_, e) => MarkParent(e.FullPath);
                watcher.Renamed += (_, e) =>
                {
                    MarkParent(e.OldFullPath);
                    MarkParent(e.FullPath);
                };
                watcher.Error += (_, _) => MarkDeep(rootPath);
                watcher.EnableRaisingEvents = true;
                lock (_gate)
                {
                    _watchers.Add(watcher);
                }
            }
            catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
            {
                AppLog.Info($"Sin vigilancia del índice para {root}: {exception.Message}");
            }
        }
    }

    private void StopWatchers()
    {
        List<FileSystemWatcher> watchers;
        lock (_gate)
        {
            watchers = [.. _watchers];
            _watchers.Clear();
        }

        foreach (var watcher in watchers)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }
    }

    private void MarkParent(string fullPath)
    {
        var parent = PathText.GetParent(fullPath);
        if (parent is null || IsExcluded(fullPath) || IsExcluded(parent))
        {
            return;
        }

        lock (_gate)
        {
            if (_dirty.Count < 50000)
            {
                _dirty.Add(parent);
            }
        }

        _signal.Set();
    }

    private void MarkDeep(string path)
    {
        lock (_gate)
        {
            _deepDirty.Add(path);
        }

        _signal.Set();
    }
}
