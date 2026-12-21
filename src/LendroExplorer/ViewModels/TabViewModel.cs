using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Channels;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using LendroExplorer.Core.Formatting;
using LendroExplorer.Core.Grouping;
using LendroExplorer.Core.Paths;
using LendroExplorer.Core.Settings;
using LendroExplorer.FileOps;
using LendroExplorer.Localization;
using LendroExplorer.Search;
using LendroExplorer.Services;
using LendroExplorer.Settings;
using LendroExplorer.Shell;

namespace LendroExplorer.ViewModels;

public sealed record TabServices(
    LocationService Locations,
    LocationResolver Resolver,
    ItemFactory Factory,
    ConfigStore Config,
    ViewStateStore ViewStates,
    SearchService Search,
    ClipboardService Clipboard,
    FileOperationService Operations,
    PinService Pins);

public sealed record HistoryEntry(Location Location, string? SelectedPath);

public sealed partial class TabViewModel : ObservableObject, IDisposable
{
    private const int MaxHistory = 64;
    private const int LargeListingThreshold = 5000;

    private readonly TabServices _services;
    private readonly Dispatcher _dispatcher;
    private readonly DisplayListBuilder _builder = new();
    private readonly List<FileItem> _items = [];
    private readonly Dictionary<string, FileItem> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<HistoryEntry> _history = [];
    private readonly DebouncedAction _filterDebounce;
    private int _historyIndex = -1;
    private CancellationTokenSource? _loadCancellation;
    private CancellationTokenSource? _buildCancellation;
    private FolderWatcher? _watcher;
    private int _buildVersion;
    private bool _applyingState;
    private IReadOnlyList<FileItem> _selection = [];

    public TabViewModel(TabServices services, Location initial)
    {
        _services = services;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _filterDebounce = new DebouncedAction(TimeSpan.FromMilliseconds(70), () => _dispatcher.InvokeAsync(() => _ = RebuildAsync(false)));
        Current = initial;
        Title = services.Resolver.GetTitle(initial);
        IconKey = IconKeyFor(initial);
        _services.Clipboard.CutChanged += OnCutChanged;
        _services.Operations.DirectoriesChanged += OnDirectoriesChanged;
        _services.Pins.Changed += OnPinsChanged;
    }

    public event EventHandler? EntriesReset;

    public event EventHandler<string>? SelectPathRequested;

    public event EventHandler<string>? ErrorRaised;

    public event EventHandler? SelectionChanged;

    public RangeObservableCollection<IDisplayEntry> Entries { get; } = [];

    public ObservableCollection<BreadcrumbSegment> Breadcrumbs { get; } = [];

    public IReadOnlyList<FileItem> AllItems => _items;

    public IReadOnlyList<FileItem> Selection => _selection;

    public nint Owner { get; set; }

    public string? PendingSelectPath { get; set; }

    public string? PendingRenamePath { get; set; }

    [ObservableProperty]
    public partial Location Current { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; }

    [ObservableProperty]
    public partial string IconKey { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    public partial bool IsError { get; private set; }

    [ObservableProperty]
    public partial bool IsSettings { get; private set; }

    [ObservableProperty]
    public partial ViewMode View { get; set; }

    [ObservableProperty]
    public partial SortColumn Sort { get; set; }

    [ObservableProperty]
    public partial bool Descending { get; set; }

    [ObservableProperty]
    public partial GroupKind Group { get; set; }

    [ObservableProperty]
    public partial string FilterText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int VisibleItemCount { get; private set; }

    [ObservableProperty]
    public partial string ItemCountText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string SelectionText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string FreeSpaceText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanGoBack { get; private set; }

    [ObservableProperty]
    public partial bool CanGoForward { get; private set; }

    [ObservableProperty]
    public partial bool CanGoUp { get; private set; }

    [ObservableProperty]
    public partial bool IsSearch { get; private set; }

    [ObservableProperty]
    public partial string? SearchInfo { get; private set; }

    public bool ShowLocationColumn => Current.Kind is LocationKind.Search or LocationKind.Home or LocationKind.Gallery;

    public bool CanWriteHere => Current.Kind == LocationKind.FileSystem;

    public string? FileSystemFolder => Current.Kind == LocationKind.FileSystem ? Current.Path : null;

    public IEnumerable<HistoryEntry> BackHistory => _history.Take(Math.Max(0, _historyIndex)).Reverse();

    public IEnumerable<HistoryEntry> ForwardHistory => _history.Skip(_historyIndex + 1);

    public Task NavigateAsync(Location location, string? selectPath = null)
    {
        RecordSelectionInHistory();
        if (_historyIndex < _history.Count - 1)
        {
            _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
        }

        _history.Add(new HistoryEntry(location, null));
        if (_history.Count > MaxHistory)
        {
            _history.RemoveAt(0);
        }

        _historyIndex = _history.Count - 1;
        return LoadAsync(location, selectPath, resetFilter: true);
    }

    public Task GoBackAsync(int steps = 1)
    {
        if (_historyIndex - steps < 0)
        {
            return Task.CompletedTask;
        }

        RecordSelectionInHistory();
        _historyIndex -= steps;
        var entry = _history[_historyIndex];
        return LoadAsync(entry.Location, entry.SelectedPath, resetFilter: true);
    }

    public Task GoForwardAsync(int steps = 1)
    {
        if (_historyIndex + steps >= _history.Count)
        {
            return Task.CompletedTask;
        }

        RecordSelectionInHistory();
        _historyIndex += steps;
        var entry = _history[_historyIndex];
        return LoadAsync(entry.Location, entry.SelectedPath, resetFilter: true);
    }

    public Task GoUpAsync()
    {
        var parent = _services.Resolver.GetParent(Current);
        if (parent is null)
        {
            return Task.CompletedTask;
        }

        var selectPath = Current.Kind switch
        {
            LocationKind.FileSystem => Current.Path,
            LocationKind.Zip when Current.Query.Length == 0 => Current.Path,
            _ => null
        };
        return NavigateAsync(parent, selectPath);
    }

    public Task RefreshAsync()
    {
        _services.Factory.ClearTypeNames();
        var keep = _selection.Count > 0 ? _selection[0].Path : null;
        return LoadAsync(Current, keep, resetFilter: false);
    }

    public async Task NavigateToInputAsync(string input)
    {
        try
        {
            var resolved = await _services.Resolver.ResolveAsync(input, Current, CancellationToken.None).ConfigureAwait(true);
            if (resolved.FileToOpen is not null)
            {
                if (!ShellLauncher.Open(resolved.FileToOpen, Owner, null, PathText.GetParent(resolved.FileToOpen)))
                {
                    ErrorRaised?.Invoke(this, Loc.Format("Error_OpenFailed", resolved.FileToOpen, string.Empty));
                }

                return;
            }

            if (resolved.Location is { } location)
            {
                await NavigateAsync(location).ConfigureAwait(true);
                return;
            }

            ErrorRaised?.Invoke(this, Loc.Format("Nav_NotFound", input));
        }
        catch (TimeoutException)
        {
            ErrorRaised?.Invoke(this, Loc.Format("Nav_Timeout", input));
        }
    }

    public void UpdateSelection(IReadOnlyList<FileItem> selection)
    {
        _selection = selection;
        UpdateSelectionText();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RequestSelect(string path)
    {
        if (_byPath.ContainsKey(path))
        {
            PendingSelectPath = null;
            SelectPathRequested?.Invoke(this, path);
            return;
        }

        PendingSelectPath = path;
    }

    public FileItem? FindItem(string path)
    {
        return _byPath.GetValueOrDefault(path);
    }

    public void ToggleGroup(GroupHeader header)
    {
        header.IsCollapsed = !header.IsCollapsed;
        _ = RebuildAsync(true);
    }

    public void SetSort(SortColumn column)
    {
        if (Sort == column)
        {
            Descending = !Descending;
        }
        else
        {
            _applyingState = true;
            Sort = column;
            Descending = column is SortColumn.Modified or SortColumn.Size or SortColumn.Created;
            _applyingState = false;
            PersistViewState();
            _ = RebuildAsync(false);
        }
    }

    public void Dispose()
    {
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _buildCancellation?.Cancel();
        _buildCancellation?.Dispose();
        _filterDebounce.Dispose();
        StopWatcher();
        _services.Clipboard.CutChanged -= OnCutChanged;
        _services.Operations.DirectoriesChanged -= OnDirectoriesChanged;
        _services.Pins.Changed -= OnPinsChanged;
    }

    public void ApplyItemRename(string oldPath, string newPath)
    {
        if (!_byPath.Remove(oldPath, out var old))
        {
            return;
        }

        _items.Remove(old);
        var raw = FileSystemEnumerator.Stat(newPath);
        var parent = PathText.GetParent(newPath);
        if (raw is { } entry && parent is not null)
        {
            var item = _services.Factory.FromRaw(parent, entry, Options(), _services.Factory.IsUnderCloudRoot(parent));
            AddItem(item);
        }

        PendingSelectPath = newPath;
        _ = RebuildAsync(true);
    }

    partial void OnViewChanged(ViewMode value) => PersistViewState();

    partial void OnDescendingChanged(bool value)
    {
        if (_applyingState)
        {
            return;
        }

        PersistViewState();
        _ = RebuildAsync(false);
    }

    partial void OnSortChanged(SortColumn value)
    {
        if (_applyingState)
        {
            return;
        }

        PersistViewState();
        _ = RebuildAsync(false);
    }

    partial void OnGroupChanged(GroupKind value)
    {
        if (_applyingState)
        {
            return;
        }

        PersistViewState();
        _builder.ResetHeaders();
        _ = RebuildAsync(false);
    }

    partial void OnFilterTextChanged(string value)
    {
        if (_applyingState)
        {
            return;
        }

        _filterDebounce.Trigger();
    }

    private async Task LoadAsync(Location location, string? selectPath, bool resetFilter)
    {
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        var cancellation = new CancellationTokenSource();
        _loadCancellation = cancellation;
        var token = cancellation.Token;

        StopWatcher();
        Current = location;
        Title = _services.Resolver.GetTitle(location);
        IconKey = IconKeyFor(location);
        IsSearch = location.Kind == LocationKind.Search;
        IsSettings = location.Kind == LocationKind.Settings;
        SearchInfo = null;
        UpdateHistoryFlags();
        ReplaceBreadcrumbs(location);
        OnPropertyChanged(nameof(ShowLocationColumn));
        OnPropertyChanged(nameof(CanWriteHere));
        OnPropertyChanged(nameof(FileSystemFolder));

        _applyingState = true;
        if (resetFilter)
        {
            FilterText = string.Empty;
        }

        ApplyViewState(location);
        _applyingState = false;

        _builder.ResetHeaders();
        _items.Clear();
        _byPath.Clear();
        _selection = [];
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        Entries.ReplaceAll([]);
        EntriesReset?.Invoke(this, EventArgs.Empty);
        Message = null;
        IsError = false;
        VisibleItemCount = 0;
        UpdateCountText();
        UpdateSelectionText();
        FreeSpaceText = string.Empty;
        PendingSelectPath = selectPath;

        if (IsSettings)
        {
            IsLoading = false;
            return;
        }

        IsLoading = true;
        _ = UpdateFreeSpaceAsync(location, token);

        if (location.Kind == LocationKind.FileSystem)
        {
            StartWatcher(location.Path);
        }

        try
        {
            var options = Options();
            var source = location.Kind == LocationKind.Search
                ? _services.Search.SearchAsync(location, options, info => _dispatcher.InvokeAsync(() => SearchInfo = info), token)
                : _services.Locations.EnumerateAsync(location, options, token);

            var first = true;
            var watch = Stopwatch.StartNew();
            var firstBatchMs = 0L;
            await foreach (var batch in source.WithCancellation(token).ConfigureAwait(true))
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                foreach (var item in batch)
                {
                    AddItem(item);
                }

                if (location.Kind == LocationKind.Home)
                {
                    AssignHomeScores();
                }

                await RebuildAsync(!first).ConfigureAwait(true);
                if (first)
                {
                    firstBatchMs = watch.ElapsedMilliseconds;
                }

                first = false;
            }

            if (token.IsCancellationRequested)
            {
                return;
            }

            if (_items.Count >= LargeListingThreshold)
            {
                AppLog.Info(string.Create(CultureInfo.InvariantCulture, $"Listado de {location.Key}: {_items.Count} elementos, primer lote {firstBatchMs} ms, completo {watch.ElapsedMilliseconds} ms"));
            }

            if (_items.Count == 0)
            {
                Message = location.Kind == LocationKind.Search
                    ? Loc.Format("Search_NoResults", location.Query)
                    : Loc.Get("Nav_Empty");
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception) when (Unwrap(exception) is { } inner && IsListingFailure(inner))
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            ShowFailure(inner);
        }
        finally
        {
            if (ReferenceEquals(_loadCancellation, cancellation))
            {
                IsLoading = false;
            }
        }
    }

    private void ShowFailure(Exception exception)
    {
        IsError = true;
        Message = exception switch
        {
            DirectoryAccessException { IsAccessDenied: true } => Loc.Get("Nav_AccessDenied"),
            UnauthorizedAccessException => Loc.Get("Nav_AccessDenied"),
            DirectoryAccessException { IsNotFound: true } => Loc.Get("Nav_Unavailable"),
            TimeoutException => Loc.Format("Nav_Timeout", Title),
            InvalidDataException => Loc.Get("Error_ZipRead"),
            _ => Loc.Get("Nav_Unavailable")
        };
        AppLog.Info($"No se pudo listar {Current.Key}: {exception.Message}");
    }

    private static Exception? Unwrap(Exception exception)
    {
        var current = exception;
        while (current is ChannelClosedException or AggregateException && current.InnerException is not null)
        {
            current = current.InnerException;
        }

        return current;
    }

    private static bool IsListingFailure(Exception exception)
    {
        return exception is DirectoryAccessException or IOException or UnauthorizedAccessException or InvalidDataException or TimeoutException or System.Runtime.InteropServices.COMException;
    }

    private async Task RebuildAsync(bool incremental)
    {
        _buildCancellation?.Cancel();
        _buildCancellation?.Dispose();
        var cancellation = new CancellationTokenSource();
        _buildCancellation = cancellation;
        var version = ++_buildVersion;
        var snapshot = _items.ToArray();
        var culture = CultureInfo.CurrentCulture;
        var options = new DisplayOptions(Sort, Descending, Group, FilterText ?? string.Empty, DateTime.Now, culture.DateTimeFormat.FirstDayOfWeek);

        DisplayResult result;
        try
        {
            result = snapshot.Length < 1500
                ? _builder.Build(snapshot, options, cancellation.Token)
                : await Task.Run(() =>
                {
                    CultureInfo.CurrentCulture = culture;
                    CultureInfo.CurrentUICulture = Loc.Instance.Culture;
                    return _builder.Build(snapshot, options, cancellation.Token);
                }, cancellation.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (version != _buildVersion)
        {
            return;
        }

        foreach (var (header, count) in result.Counts)
        {
            header.Count = count;
        }

        foreach (var entry in result.Entries)
        {
            if (entry is FileItem item)
            {
                item.CommitHighlights();
            }
        }

        if (incremental)
        {
            Entries.ApplyOrdered(result.Entries);
        }
        else
        {
            Entries.ReplaceAll(result.Entries);
        }

        EntriesReset?.Invoke(this, EventArgs.Empty);
        VisibleItemCount = result.VisibleItemCount;
        UpdateCountText();
        UpdateSelectionText();

        if (PendingSelectPath is { } select && _byPath.ContainsKey(select))
        {
            PendingSelectPath = null;
            SelectPathRequested?.Invoke(this, select);
        }

        if (_items.Count > 0 && Message is not null && !IsError)
        {
            Message = null;
        }
    }

    private void AddItem(FileItem item)
    {
        if (_byPath.TryGetValue(item.Path, out var existing))
        {
            _items.Remove(existing);
        }

        _byPath[item.Path] = item;
        _items.Add(item);
        if (_services.Clipboard.CutPaths.Count > 0 && _services.Clipboard.CutPaths.Contains(item.Path))
        {
            item.IsCut = true;
        }
    }

    private void AssignHomeScores()
    {
        var pins = _services.Pins.Pins;
        foreach (var item in _items)
        {
            if (item.CategoryOrder == 0)
            {
                var index = -1;
                for (var position = 0; position < pins.Count; position++)
                {
                    if (string.Equals(PathText.Normalize(pins[position]), item.Path, StringComparison.OrdinalIgnoreCase))
                    {
                        index = position;
                        break;
                    }
                }

                item.Score = 1_000_000_000d - Math.Max(0, index);
            }
            else
            {
                item.Score = item.Modified.Ticks / 1e10;
            }
        }
    }

    private ListingOptions Options()
    {
        var behavior = _services.Config.Current.Behavior;
        return new ListingOptions(behavior.ShowHidden, behavior.ShowProtectedSystemFiles, behavior.ShowExtensions);
    }

    private void ApplyViewState(Location location)
    {
        var state = _services.ViewStates.Get(ViewStateKey(location)) ?? DefaultViewState(location);
        View = state.View;
        Sort = state.Sort;
        Descending = state.Descending;
        Group = state.Group;
    }

    private void PersistViewState()
    {
        if (_applyingState || IsSettings)
        {
            return;
        }

        _services.ViewStates.Set(ViewStateKey(Current), new FolderViewState
        {
            View = View,
            Sort = Sort,
            Descending = Descending,
            Group = Group
        });
    }

    private static string ViewStateKey(Location location) => location.Kind switch
    {
        LocationKind.Search => "lendro:search",
        LocationKind.Zip => "lendro:zip",
        _ => location.Key
    };

    private FolderViewState DefaultViewState(Location location)
    {
        var behavior = _services.Config.Current.Behavior;
        return location.Kind switch
        {
            LocationKind.ThisPC => new FolderViewState { View = ViewMode.Tiles, Sort = SortColumn.Name },
            LocationKind.Home => new FolderViewState { View = ViewMode.Details, Sort = SortColumn.Relevance },
            LocationKind.Gallery => new FolderViewState { View = ViewMode.IconsLarge, Sort = SortColumn.Modified, Descending = true, Group = GroupKind.Date },
            LocationKind.Search => new FolderViewState { View = ViewMode.Details, Sort = SortColumn.Relevance },
            LocationKind.Network or LocationKind.Linux => new FolderViewState { View = ViewMode.Tiles, Sort = SortColumn.Name },
            LocationKind.RecycleBin => new FolderViewState { View = ViewMode.Details, Sort = SortColumn.Name },
            LocationKind.FileSystem when behavior.GroupByDate && IsDownloads(location.Path) => new FolderViewState { View = behavior.DefaultView, Sort = SortColumn.Modified, Descending = true, Group = GroupKind.Date },
            _ => new FolderViewState { View = behavior.DefaultView, Sort = SortColumn.Name }
        };
    }

    private static bool IsDownloads(string path)
    {
        var downloads = KnownFolders.GetPath(KnownFolders.Downloads);
        return downloads is not null && string.Equals(PathText.Normalize(downloads), path, StringComparison.OrdinalIgnoreCase);
    }

    private void ReplaceBreadcrumbs(Location location)
    {
        Breadcrumbs.Clear();
        foreach (var segment in _services.Resolver.GetBreadcrumbs(location))
        {
            Breadcrumbs.Add(segment);
        }
    }

    private void UpdateHistoryFlags()
    {
        CanGoBack = _historyIndex > 0;
        CanGoForward = _historyIndex >= 0 && _historyIndex < _history.Count - 1;
        CanGoUp = _services.Resolver.GetParent(Current) is not null;
    }

    private void RecordSelectionInHistory()
    {
        if (_historyIndex >= 0 && _historyIndex < _history.Count)
        {
            _history[_historyIndex] = _history[_historyIndex] with { SelectedPath = _selection.Count > 0 ? _selection[0].Path : null };
        }
    }

    private void UpdateCountText()
    {
        var total = _items.Count;
        var visible = VisibleItemCount;
        if (total == 0 && IsLoading)
        {
            ItemCountText = Loc.Get("Status_Loading");
            return;
        }

        if (!string.IsNullOrWhiteSpace(FilterText) && visible != total)
        {
            ItemCountText = Loc.Format("Status_Filtered", visible.ToString("N0", CultureInfo.CurrentCulture), total.ToString("N0", CultureInfo.CurrentCulture));
            return;
        }

        ItemCountText = total == 1 ? Loc.Get("Status_ItemOne") : Loc.Format("Status_Items", total.ToString("N0", CultureInfo.CurrentCulture));
    }

    private void UpdateSelectionText()
    {
        var count = _selection.Count;
        if (count == 0)
        {
            SelectionText = string.Empty;
            return;
        }

        var text = count == 1 ? Loc.Get("Status_SelectedOne") : Loc.Format("Status_Selected", count.ToString("N0", CultureInfo.CurrentCulture));
        long bytes = 0;
        var anyFile = false;
        foreach (var item in _selection)
        {
            if (item.Kind == ItemKind.File)
            {
                bytes += item.Size;
                anyFile = true;
            }
        }

        SelectionText = anyFile ? text + "  ·  " + ByteSizeFormatter.Format(bytes, CultureInfo.CurrentCulture) : text;
    }

    private async Task UpdateFreeSpaceAsync(Location location, CancellationToken cancellationToken)
    {
        if (location.Kind != LocationKind.FileSystem)
        {
            return;
        }

        try
        {
            var lookup = Task.Run(() => DriveInfoSafe.TryGet(location.Path), cancellationToken);
            var finished = await Task.WhenAny(lookup, Task.Delay(TimeSpan.FromSeconds(3), cancellationToken)).ConfigureAwait(true);
            if (finished != lookup || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            var drive = await lookup.ConfigureAwait(true);
            if (drive is not null && drive.TotalBytes > 0)
            {
                FreeSpaceText = Loc.Format("Status_Free", ByteSizeFormatter.Format(drive.FreeBytes, CultureInfo.CurrentCulture));
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void StartWatcher(string path)
    {
        StopWatcher();
        var folder = path;
        _watcher = new FolderWatcher(folder, names => OnWatcherChanged(folder, names), () => OnWatcherRescan(folder), () => OnWatcherLost(folder));
    }

    private void StopWatcher()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    private void OnWatcherChanged(string folder, IReadOnlyCollection<string> names)
    {
        var options = Options();
        var underCloud = _services.Factory.IsUnderCloudRoot(folder);
        var updates = new List<(string Path, FileItem? Item)>(names.Count);
        foreach (var name in names)
        {
            var path = PathText.Combine(folder, name);
            var raw = FileSystemEnumerator.Stat(path);
            FileItem? item = null;
            if (raw is { } entry && ItemFactory.IsVisible(entry, options))
            {
                var created = _services.Factory.FromRaw(folder, entry, options, underCloud);
                item = new FileItem(created.Path, created.Name, created.Kind, created.Size, created.ModifiedFileTime, created.CreatedFileTime, created.Attributes, created.TypeName, options.ShowExtensions, created.Cloud)
                {
                    LocationText = folder
                };
            }

            updates.Add((path, item));
        }

        _dispatcher.InvokeAsync(() =>
        {
            if (!Current.IsFileSystem || !string.Equals(Current.Path, folder, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            foreach (var (path, item) in updates)
            {
                if (_byPath.Remove(path, out var existing))
                {
                    _items.Remove(existing);
                }

                if (item is not null)
                {
                    AddItem(item);
                }
            }

            if (_items.Count > 0 && Message is not null && !IsError)
            {
                Message = null;
            }
            else if (_items.Count == 0 && !IsError)
            {
                Message = Loc.Get("Nav_Empty");
            }

            _ = RebuildAsync(true);
        });
    }

    private void OnWatcherRescan(string folder)
    {
        _dispatcher.InvokeAsync(async () =>
        {
            if (!Current.IsFileSystem || !string.Equals(Current.Path, folder, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            await SilentReloadAsync().ConfigureAwait(true);
        });
    }

    private void OnWatcherLost(string folder)
    {
        _dispatcher.InvokeAsync(() =>
        {
            if (!Current.IsFileSystem || !string.Equals(Current.Path, folder, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _items.Clear();
            _byPath.Clear();
            Entries.ReplaceAll([]);
            EntriesReset?.Invoke(this, EventArgs.Empty);
            IsError = true;
            Message = Loc.Get("Nav_Unavailable");
            VisibleItemCount = 0;
            UpdateCountText();
        });
    }

    private async Task SilentReloadAsync()
    {
        var location = Current;
        var token = _loadCancellation?.Token ?? CancellationToken.None;
        var fresh = new List<FileItem>();
        try
        {
            await foreach (var batch in _services.Locations.EnumerateAsync(location, Options(), token).ConfigureAwait(true))
            {
                fresh.AddRange(batch);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception) when (Unwrap(exception) is { } inner && IsListingFailure(inner))
        {
            ShowFailure(inner);
            return;
        }

        if (token.IsCancellationRequested || !location.IsSameAs(Current))
        {
            return;
        }

        var previous = new Dictionary<string, FileItem>(_byPath, StringComparer.OrdinalIgnoreCase);
        _items.Clear();
        _byPath.Clear();
        foreach (var item in fresh)
        {
            if (previous.TryGetValue(item.Path, out var old) && old.ModifiedFileTime == item.ModifiedFileTime && old.Size == item.Size && old.Attributes == item.Attributes && old.Name == item.Name)
            {
                AddItem(old);
            }
            else
            {
                AddItem(item);
            }
        }

        if (location.Kind == LocationKind.Home)
        {
            AssignHomeScores();
        }

        IsError = false;
        Message = _items.Count == 0 ? Loc.Get("Nav_Empty") : null;
        await RebuildAsync(true).ConfigureAwait(true);
    }

    private void OnCutChanged(object? sender, EventArgs e)
    {
        _dispatcher.InvokeAsync(() =>
        {
            var cut = _services.Clipboard.CutPaths;
            foreach (var item in _items)
            {
                item.IsCut = cut.Count > 0 && cut.Contains(item.Path);
            }
        });
    }

    private void OnDirectoriesChanged(object? sender, IReadOnlyList<string> directories)
    {
        _dispatcher.InvokeAsync(async () =>
        {
            var refresh = Current.Kind switch
            {
                LocationKind.FileSystem => _watcher is not { IsActive: true } && directories.Any(directory => string.Equals(PathText.Normalize(directory), Current.Path, StringComparison.OrdinalIgnoreCase)),
                LocationKind.RecycleBin or LocationKind.Home or LocationKind.ThisPC or LocationKind.Zip or LocationKind.Gallery => true,
                LocationKind.Search => false,
                _ => false
            };

            if (refresh && !IsLoading)
            {
                await SilentReloadAsync().ConfigureAwait(true);
            }
        });
    }

    private void OnPinsChanged(object? sender, EventArgs e)
    {
        if (Current.Kind == LocationKind.Home)
        {
            _dispatcher.InvokeAsync(async () => await SilentReloadAsync().ConfigureAwait(true));
        }
    }

    public static string IconKeyFor(Location location) => location.Kind switch
    {
        LocationKind.Home => "IconHome",
        LocationKind.Gallery => "IconGallery",
        LocationKind.ThisPC => "IconThisPC",
        LocationKind.Network => "IconNetwork",
        LocationKind.Linux => "IconLinux",
        LocationKind.RecycleBin => "IconRecycleBin",
        LocationKind.Search => "IconSearch",
        LocationKind.Settings => "IconSettings",
        LocationKind.Zip => "IconZip",
        LocationKind.FileSystem when PathText.IsDriveRoot(location.Path) => "IconDrive",
        LocationKind.FileSystem => KnownFolderNames.IconKeyFor(location.Path),
        _ => "IconFolder"
    };
}
