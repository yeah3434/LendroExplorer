using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using LendroExplorer.Core.Paths;
using LendroExplorer.Core.Search;
using LendroExplorer.FileOps;
using LendroExplorer.Localization;
using LendroExplorer.Shell;
using LendroExplorer.ViewModels;

namespace LendroExplorer.Services;

public sealed record BreadcrumbSegment(string Title, Location Target);

public sealed record ResolvedInput(Location? Location, string? FileToOpen);

public sealed class LocationService : IDisposable
{
    private const int FirstBatchSize = 200;
    private const int BatchSize = 4000;
    private static readonly TimeSpan FirstBatchDelay = TimeSpan.FromMilliseconds(30);
    private static readonly TimeSpan BatchDelay = TimeSpan.FromMilliseconds(140);
    private const int GalleryLimit = 60000;
    private const int GalleryMaxDepth = 16;

    private readonly ItemFactory _factory;
    private readonly ZipService _zip;
    private readonly StaWorkerPool _shellPool = new("ShellNamespace", 1, lifo: false);

    public LocationService(ItemFactory factory, ZipService zip)
    {
        _factory = factory;
        _zip = zip;
    }

    public ItemFactory Factory => _factory;

    public Func<IReadOnlyList<string>> PinsProvider { get; set; } = () => [];

    public async IAsyncEnumerable<IReadOnlyList<FileItem>> EnumerateAsync(Location location, ListingOptions options, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var channel = Channel.CreateUnbounded<IReadOnlyList<FileItem>>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        var producer = Task.Run(() => Produce(location, options, channel.Writer, cancellationToken), CancellationToken.None);

        await foreach (var batch in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(true))
        {
            yield return batch;
        }

        await producer.ConfigureAwait(true);
    }

    public void Dispose() => _shellPool.Dispose();

    private async Task Produce(Location location, ListingOptions options, ChannelWriter<IReadOnlyList<FileItem>> writer, CancellationToken cancellationToken)
    {
        try
        {
            switch (location.Kind)
            {
                case LocationKind.FileSystem:
                    ProduceFileSystem(location.Path, options, writer, cancellationToken);
                    break;
                case LocationKind.ThisPC:
                    writer.TryWrite(DriveInfoSafe.GetDrives().Select(_factory.CreateDrive).ToList());
                    break;
                case LocationKind.Home:
                    writer.TryWrite(BuildHome(options, cancellationToken));
                    break;
                case LocationKind.Gallery:
                    ProduceGallery(options, writer, cancellationToken);
                    break;
                case LocationKind.Linux:
                    writer.TryWrite(ShellNamespace.GetWslDistributions()
                        .Select(distribution => _factory.CreateVirtual(distribution.Name, distribution.Path, true, Loc.Get("Type_LinuxDistribution"), distribution.Path))
                        .ToList());
                    break;
                case LocationKind.Network:
                    writer.TryWrite(await EnumerateShellAsync(KnownFolders.Network, null, cancellationToken).ConfigureAwait(false));
                    break;
                case LocationKind.RecycleBin:
                    writer.TryWrite(await EnumerateShellAsync(KnownFolders.RecycleBin, null, cancellationToken).ConfigureAwait(false));
                    break;
                case LocationKind.Shell:
                    writer.TryWrite(await EnumerateShellAsync(null, location.Path, cancellationToken).ConfigureAwait(false));
                    break;
                case LocationKind.Zip:
                    writer.TryWrite(ListZip(location, options, cancellationToken));
                    break;
            }

            writer.TryComplete();
        }
        catch (OperationCanceledException)
        {
            writer.TryComplete();
        }
        catch (Exception exception) when (exception is DirectoryAccessException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            writer.TryComplete(exception);
        }
    }

    private void ProduceFileSystem(string path, ListingOptions options, ChannelWriter<IReadOnlyList<FileItem>> writer, CancellationToken cancellationToken)
    {
        var underCloud = _factory.IsUnderCloudRoot(path);
        var batch = new List<FileItem>(FirstBatchSize);
        var watch = Stopwatch.StartNew();
        var first = true;

        foreach (var raw in FileSystemEnumerator.Enumerate(path, cancellationToken, throwOnError: true))
        {
            if (!ItemFactory.IsVisible(raw, options))
            {
                continue;
            }

            batch.Add(_factory.FromRaw(path, raw, options, underCloud));
            var threshold = first ? FirstBatchSize : BatchSize;
            var delay = first ? FirstBatchDelay : BatchDelay;
            if (batch.Count >= threshold || watch.Elapsed >= delay)
            {
                writer.TryWrite(batch);
                batch = new List<FileItem>(BatchSize);
                watch.Restart();
                first = false;
            }
        }

        if (batch.Count > 0 || first)
        {
            writer.TryWrite(batch);
        }
    }

    private List<FileItem> BuildHome(ListingOptions options, CancellationToken cancellationToken)
    {
        var items = new List<FileItem>();
        var quickAccess = Loc.Get("Group_QuickAccess");
        var recent = Loc.Get("Group_Recent");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var folder in PinsProvider())
        {
            if (!seen.Add(folder) || !Directory.Exists(folder))
            {
                continue;
            }

            var item = _factory.FromPath(folder, options with { ShowHidden = true, ShowProtected = true });
            if (item is not null)
            {
                items.Add(new FileItem(item.Path, item.Name, item.Kind, item.Size, item.ModifiedFileTime, item.CreatedFileTime, item.Attributes, item.TypeName, true, item.Cloud)
                {
                    DisplayName = KnownFolderNames.DisplayNameFor(folder) ?? item.Name,
                    LocationText = PathText.GetParent(folder) ?? folder,
                    Category = quickAccess,
                    CategoryOrder = 0
                });
            }
        }

        foreach (var target in RecentItemsReader.Read(40, cancellationToken))
        {
            if (!seen.Add(target) || Directory.Exists(target))
            {
                continue;
            }

            var item = _factory.FromPath(target, options);
            if (item is not null)
            {
                items.Add(new FileItem(item.Path, item.Name, item.Kind, item.Size, item.ModifiedFileTime, item.CreatedFileTime, item.Attributes, item.TypeName, options.ShowExtensions, item.Cloud)
                {
                    LocationText = PathText.GetParent(target) ?? target,
                    Category = recent,
                    CategoryOrder = 1
                });
            }
        }

        return items;
    }

    private void ProduceGallery(ListingOptions options, ChannelWriter<IReadOnlyList<FileItem>> writer, CancellationToken cancellationToken)
    {
        var root = KnownFolders.GetPath(KnownFolders.Pictures);
        if (root is null || !Directory.Exists(root))
        {
            writer.TryWrite([]);
            return;
        }

        var pending = new Stack<(string Path, int Depth)>();
        pending.Push((root, 0));
        var batch = new List<FileItem>();
        var watch = Stopwatch.StartNew();
        var total = 0;

        while (pending.Count > 0 && total < GalleryLimit)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (directory, depth) = pending.Pop();
            var underCloud = _factory.IsUnderCloudRoot(directory);
            foreach (var raw in FileSystemEnumerator.Enumerate(directory, cancellationToken))
            {
                if (!ItemFactory.IsVisible(raw, options))
                {
                    continue;
                }

                if (raw.IsDirectory)
                {
                    if (depth < GalleryMaxDepth && !raw.IsLinkLoopRisk)
                    {
                        pending.Push((PathText.Combine(directory, raw.Name), depth + 1));
                    }

                    continue;
                }

                if (!FileTypeCatalog.IsKind(FileTypeCatalog.NormalizeExtension(raw.Name), FileKind.Image))
                {
                    continue;
                }

                var item = _factory.FromRaw(directory, raw, options, underCloud);
                batch.Add(new FileItem(item.Path, item.Name, item.Kind, item.Size, item.ModifiedFileTime, item.CreatedFileTime, item.Attributes, item.TypeName, options.ShowExtensions, item.Cloud)
                {
                    LocationText = directory
                });
                total++;
            }

            if (batch.Count >= BatchSize || watch.Elapsed >= BatchDelay)
            {
                writer.TryWrite(batch);
                batch = [];
                watch.Restart();
            }
        }

        writer.TryWrite(batch);
    }

    private async Task<List<FileItem>> EnumerateShellAsync(Guid? knownFolder, string? parsingName, CancellationToken cancellationToken)
    {
        var children = await _shellPool.InvokeAsync(
            () => knownFolder is { } id ? ShellNamespace.EnumerateKnownFolder(id, cancellationToken) : ShellNamespace.EnumerateParsingName(parsingName!, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        var items = new List<FileItem>(children.Count);
        foreach (var child in children)
        {
            var typeName = child.IsFolder ? Loc.Get("Type_Folder") : _factory.GetTypeName(child.Name, false);
            var stat = child.FileSystemPath is not null ? FileSystemEnumerator.Stat(child.FileSystemPath) : null;
            if (stat is { } raw && child.FileSystemPath is not null && knownFolder != KnownFolders.RecycleBin)
            {
                var parent = PathText.GetParent(child.FileSystemPath) ?? child.FileSystemPath;
                items.Add(_factory.FromRaw(parent, raw, new ListingOptions(true, true, true), false));
                continue;
            }

            var item = _factory.CreateVirtual(child.Name, child.ParsingName, child.IsFolder, typeName, child.IsFolder ? child.FileSystemPath : null);
            if (stat is { } recycled)
            {
                item = new FileItem(item.Path, item.Name, ItemKind.Virtual, recycled.Size, recycled.LastWriteTime, recycled.CreationTime, recycled.Attributes, _factory.GetTypeName(child.Name, recycled.IsDirectory), true)
                {
                    ParsingName = child.ParsingName,
                    IsContainer = false
                };
            }

            items.Add(item);
        }

        return items;
    }

    private List<FileItem> ListZip(Location location, ListingOptions options, CancellationToken cancellationToken)
    {
        var entries = _zip.List(location.Path, location.Query, cancellationToken);
        var basePath = location.Query.Length == 0 ? location.Path : location.Path + "\\" + location.Query.Replace('/', '\\');
        return entries.Select(entry =>
        {
            var path = basePath + "\\" + entry.Name;
            return new FileItem(path, entry.Name, ItemKind.Virtual, entry.Size, entry.Modified.UtcDateTime.ToFileTimeUtc(), 0, entry.IsDirectory ? 0x10u : 0x80u, _factory.GetTypeName(entry.Name, entry.IsDirectory), options.ShowExtensions)
            {
                ParsingName = entry.FullPath,
                IsContainer = entry.IsDirectory,
                UsesExtensionIcon = true
            };
        }).ToList();
    }
}
