using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using LendroExplorer.Core.Paths;
using LendroExplorer.Core.Text;
using LendroExplorer.Localization;
using LendroExplorer.Services;
using LendroExplorer.Shell;

namespace LendroExplorer.ViewModels;

public enum SidebarNodeKind
{
    Location,
    Pin,
    Drive,
    Folder,
    Separator
}

public sealed partial class SidebarNode : ObservableObject
{
    private readonly Func<SidebarNode, Task>? _loadChildren;
    private bool _loaded;

    public SidebarNode(SidebarNodeKind kind, string title, string iconKey, Location? target, int depth, Func<SidebarNode, Task>? loadChildren = null)
    {
        Kind = kind;
        Title = title;
        IconKey = iconKey;
        Target = target;
        Depth = depth;
        _loadChildren = loadChildren;
        CanExpand = loadChildren is not null;
        if (CanExpand)
        {
            Children.Add(Placeholder(depth + 1));
        }
    }

    public SidebarNodeKind Kind { get; }

    public string IconKey { get; }

    public Location? Target { get; }

    public int Depth { get; }

    public ObservableCollection<SidebarNode> Children { get; } = [];

    public bool IsSeparator => Kind == SidebarNodeKind.Separator;

    public bool IsPinned => Kind == SidebarNodeKind.Pin;

    public bool IsDrive => Kind == SidebarNodeKind.Drive;

    public string? FileSystemPath => Target is { Kind: LocationKind.FileSystem } location ? location.Path : null;

    public bool IsPlaceholder { get; private init; }

    [ObservableProperty]
    public partial string Title { get; set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool CanExpand { get; set; }

    [ObservableProperty]
    public partial bool IsDropTarget { get; set; }

    [ObservableProperty]
    public partial double UsedFraction { get; set; }

    [ObservableProperty]
    public partial bool IsNearlyFull { get; set; }

    [ObservableProperty]
    public partial string? CapacityText { get; set; }

    public static SidebarNode Separator() => new(SidebarNodeKind.Separator, string.Empty, string.Empty, null, 0);

    public void Invalidate()
    {
        if (_loadChildren is null)
        {
            return;
        }

        _loaded = false;
        Children.Clear();
        Children.Add(Placeholder(Depth + 1));
        CanExpand = true;
        if (IsExpanded)
        {
            _ = EnsureLoadedAsync();
        }
    }

    public async Task EnsureLoadedAsync()
    {
        if (_loaded || _loadChildren is null)
        {
            return;
        }

        _loaded = true;
        await _loadChildren(this).ConfigureAwait(true);
        if (Children.Count == 0)
        {
            CanExpand = false;
        }
    }

    partial void OnIsExpandedChanged(bool value)
    {
        if (value)
        {
            _ = EnsureLoadedAsync();
        }
    }

    private static SidebarNode Placeholder(int depth) => new(SidebarNodeKind.Folder, string.Empty, string.Empty, null, depth) { IsPlaceholder = true };
}

public sealed class SidebarViewModel : IDisposable
{
    private readonly AppServices _services;
    private readonly Dispatcher _dispatcher;
    private SidebarNode? _thisPc;
    private int _pinStart;
    private int _pinCount;
    private string _language;

    public SidebarViewModel(AppServices services, MainViewModel owner)
    {
        _services = services;
        Owner = owner;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _language = services.Config.Current.Language;
        Build();
        services.Pins.Changed += OnPinsChanged;
        services.Config.Changed += OnConfigChanged;
    }

    public MainViewModel Owner { get; }

    public ObservableCollection<SidebarNode> Roots { get; } = [];

    public int PinInsertIndex => _pinStart;

    public void Dispose()
    {
        _services.Pins.Changed -= OnPinsChanged;
        _services.Config.Changed -= OnConfigChanged;
    }

    public void RefreshDrives()
    {
        _thisPc?.Invalidate();
    }

    public void Refresh()
    {
        var expanded = Roots.Where(node => node.IsExpanded).Select(node => node.Target?.Key).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        Build();
        foreach (var node in Roots)
        {
            if (node.Target is { } target && expanded.Contains(target.Key))
            {
                node.IsExpanded = true;
            }
        }
    }

    public int PinIndexOf(SidebarNode node)
    {
        var index = Roots.IndexOf(node);
        return index < _pinStart || index >= _pinStart + _pinCount ? -1 : index - _pinStart;
    }

    public void SyncSelection(Location? location)
    {
        SidebarNode? match = null;
        if (location is not null)
        {
            match = Find(Roots, location);
        }

        ClearSelection(Roots, match);
        if (match is not null)
        {
            match.IsSelected = true;
        }
    }

    private static SidebarNode? Find(IEnumerable<SidebarNode> nodes, Location location)
    {
        foreach (var node in nodes)
        {
            if (node.Target is { } target && target.IsSameAs(location))
            {
                return node;
            }

            if (node.IsExpanded)
            {
                var nested = Find(node.Children, location);
                if (nested is not null)
                {
                    return nested;
                }
            }
        }

        return null;
    }

    private static void ClearSelection(IEnumerable<SidebarNode> nodes, SidebarNode? keep)
    {
        foreach (var node in nodes)
        {
            if (!ReferenceEquals(node, keep) && node.IsSelected)
            {
                node.IsSelected = false;
            }

            if (node.Children.Count > 0)
            {
                ClearSelection(node.Children, keep);
            }
        }
    }

    private void Build()
    {
        Roots.Clear();
        Roots.Add(new SidebarNode(SidebarNodeKind.Location, Loc.Get("Nav_Home"), "IconHome", Location.Home, 0));
        if (KnownFolders.GetPath(KnownFolders.Pictures) is not null)
        {
            Roots.Add(new SidebarNode(SidebarNodeKind.Location, Loc.Get("Nav_Gallery"), "IconGallery", Location.Gallery, 0));
        }

        foreach (var cloud in _services.Factory.CloudRoots)
        {
            if (Directory.Exists(cloud.Path))
            {
                Roots.Add(FolderNode(SidebarNodeKind.Location, cloud.Name, "IconCloud", cloud.Path, 0));
            }
        }

        Roots.Add(SidebarNode.Separator());
        _pinStart = Roots.Count;
        _pinCount = 0;
        foreach (var pin in _services.Pins.Pins)
        {
            var path = PathText.Normalize(pin);
            var title = KnownFolderNames.DisplayNameFor(path) ?? PathText.GetName(path);
            Roots.Add(FolderNode(SidebarNodeKind.Pin, title, KnownFolderNames.IconKeyFor(path), path, 0));
            _pinCount++;
        }

        Roots.Add(SidebarNode.Separator());
        _thisPc = new SidebarNode(SidebarNodeKind.Location, Loc.Get("Nav_ThisPC"), "IconThisPC", Location.ThisPC, 0, LoadDrivesAsync)
        {
            IsExpanded = true
        };
        Roots.Add(_thisPc);
        Roots.Add(new SidebarNode(SidebarNodeKind.Location, Loc.Get("Nav_Network"), "IconNetwork", Location.Network, 0));
        if (ShellNamespace.GetWslDistributions().Count > 0)
        {
            Roots.Add(new SidebarNode(SidebarNodeKind.Location, Loc.Get("Nav_Linux"), "IconLinux", Location.Linux, 0, LoadLinuxAsync));
        }
    }

    private SidebarNode FolderNode(SidebarNodeKind kind, string title, string icon, string path, int depth)
    {
        return new SidebarNode(kind, title, icon, Location.FileSystem(path), depth, LoadFoldersAsync);
    }

    private async Task LoadDrivesAsync(SidebarNode parent)
    {
        var drives = await Task.Run(DriveInfoSafe.GetDrives).ConfigureAwait(true);
        parent.Children.Clear();
        foreach (var drive in drives)
        {
            var item = _services.Factory.CreateDrive(drive);
            var node = new SidebarNode(SidebarNodeKind.Drive, item.DisplayName, "IconDrive", Location.FileSystem(item.Path), parent.Depth + 1, LoadFoldersAsync)
            {
                UsedFraction = item.UsedFraction,
                IsNearlyFull = item.IsNearlyFull,
                CapacityText = item.TotalBytes > 0 ? item.CapacityText : null
            };
            parent.Children.Add(node);
        }
    }

    private async Task LoadLinuxAsync(SidebarNode parent)
    {
        var distributions = await Task.Run(ShellNamespace.GetWslDistributions).ConfigureAwait(true);
        parent.Children.Clear();
        foreach (var distribution in distributions)
        {
            parent.Children.Add(FolderNode(SidebarNodeKind.Folder, distribution.Name, "IconLinux", distribution.Path, parent.Depth + 1));
        }
    }

    private async Task LoadFoldersAsync(SidebarNode parent)
    {
        if (parent.FileSystemPath is not { } path)
        {
            parent.Children.Clear();
            return;
        }

        var options = _services.Config.Current.Behavior;
        List<string> folders;
        try
        {
            folders = await Task.Run(() =>
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                return FileSystemEnumerator.Enumerate(path, timeout.Token)
                    .Where(raw => raw.IsDirectory && (options.ShowHidden || !raw.IsHidden) && (options.ShowProtectedSystemFiles || !(raw.IsHidden && raw.IsSystem)))
                    .Select(raw => raw.Name)
                    .ToList();
            }).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            folders = [];
        }

        folders.Sort(new NaturalStringComparer(System.Globalization.CultureInfo.CurrentCulture));
        parent.Children.Clear();
        foreach (var name in folders)
        {
            var child = PathText.Combine(path, name);
            parent.Children.Add(FolderNode(SidebarNodeKind.Folder, KnownFolderNames.DisplayNameFor(child) ?? name, KnownFolderNames.IconKeyFor(child), child, parent.Depth + 1));
        }
    }

    private void OnPinsChanged(object? sender, EventArgs e)
    {
        _dispatcher.InvokeAsync(Refresh);
    }

    private void OnConfigChanged(object? sender, EventArgs e)
    {
        _dispatcher.InvokeAsync(() =>
        {
            if (!string.Equals(_language, _services.Config.Current.Language, StringComparison.Ordinal))
            {
                _language = _services.Config.Current.Language;
                _thisPc?.Invalidate();
            }

            foreach (var node in Roots)
            {
                if (node.Kind == SidebarNodeKind.Location && node.Target is not null)
                {
                    var key = node.Target.Kind switch
                    {
                        LocationKind.Home => "Nav_Home",
                        LocationKind.Gallery => "Nav_Gallery",
                        LocationKind.ThisPC => "Nav_ThisPC",
                        LocationKind.Network => "Nav_Network",
                        LocationKind.Linux => "Nav_Linux",
                        _ => null
                    };
                    if (key is not null)
                    {
                        node.Title = Loc.Get(key);
                    }
                }
                else if (node.Kind == SidebarNodeKind.Pin && node.FileSystemPath is { } path)
                {
                    node.Title = KnownFolderNames.DisplayNameFor(path) ?? PathText.GetName(path);
                }
            }
        });
    }
}
