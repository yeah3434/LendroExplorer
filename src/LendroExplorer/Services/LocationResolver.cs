using System.IO;
using LendroExplorer.Core.Paths;
using LendroExplorer.FileOps;
using LendroExplorer.Localization;
using LendroExplorer.Shell;

namespace LendroExplorer.Services;

public sealed class LocationResolver
{
    private static readonly TimeSpan ResolveTimeout = TimeSpan.FromSeconds(8);
    private readonly ItemFactory _factory;
    private readonly StaWorkerPool _pool = new("Resolver", 1, lifo: false);

    public LocationResolver(ItemFactory factory)
    {
        _factory = factory;
    }

    public async Task<ResolvedInput> ResolveAsync(string input, Location? current, CancellationToken cancellationToken)
    {
        var text = input.Trim().Trim('"');
        if (text.Length == 0)
        {
            return new ResolvedInput(null, null);
        }

        var named = ResolveNamed(text);
        if (named is not null)
        {
            return new ResolvedInput(named, null);
        }

        if (text.StartsWith("lendro:", StringComparison.OrdinalIgnoreCase))
        {
            return new ResolvedInput(Location.FromKey(text), null);
        }

        text = Environment.ExpandEnvironmentVariables(text);

        if (text.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || text.StartsWith("::", StringComparison.Ordinal))
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ResolveTimeout);
            var resolved = await _pool.InvokeAsync(() => (Path: ShellNamespace.ResolveShellPath(text, out var isVirtual), Virtual: isVirtual), timeout.Token).ConfigureAwait(true);
            if (resolved.Path is null)
            {
                return new ResolvedInput(null, null);
            }

            return new ResolvedInput(resolved.Virtual ? MapVirtual(resolved.Path) : Location.FileSystem(resolved.Path), null);
        }

        if (!Path.IsPathRooted(text) && current is { Kind: LocationKind.FileSystem })
        {
            text = Path.GetFullPath(Path.Combine(current.Path, text));
        }

        return await Task.Run(() => ResolvePath(text), cancellationToken).WaitAsync(ResolveTimeout, cancellationToken).ConfigureAwait(true);
    }

    public string GetTitle(Location location)
    {
        return location.Kind switch
        {
            LocationKind.Home => Loc.Get("Nav_Home"),
            LocationKind.Gallery => Loc.Get("Nav_Gallery"),
            LocationKind.ThisPC => Loc.Get("Nav_ThisPC"),
            LocationKind.Network => Loc.Get("Nav_Network"),
            LocationKind.Linux => Loc.Get("Nav_Linux"),
            LocationKind.RecycleBin => Loc.Get("Nav_RecycleBin"),
            LocationKind.Settings => Loc.Get("Nav_Settings"),
            LocationKind.Search => Loc.Format("Search_TabTitle", location.Query),
            LocationKind.Zip => location.Query.Length == 0 ? Path.GetFileName(location.Path) : location.Query.Split('/').Last(),
            LocationKind.Shell => ShellTitle(location.Path),
            _ => FileSystemTitle(location.Path)
        };
    }

    public string GetEditableText(Location location)
    {
        return location.Kind switch
        {
            LocationKind.FileSystem => location.Path,
            LocationKind.Zip => location.Query.Length == 0 ? location.Path : location.Path + "\\" + location.Query.Replace('/', '\\'),
            LocationKind.Shell => location.Path,
            _ => GetTitle(location)
        };
    }

    public Location? GetParent(Location location)
    {
        switch (location.Kind)
        {
            case LocationKind.FileSystem:
                if (PathText.IsDriveRoot(location.Path))
                {
                    return Location.ThisPC;
                }

                var normalized = PathText.Normalize(location.Path);
                if (IsWslRoot(normalized))
                {
                    return Location.Linux;
                }

                var parent = PathText.GetParent(normalized);
                if (parent is null)
                {
                    return Location.ThisPC;
                }

                return PathText.IsUnc(parent) && parent.Count(character => character == '\\') == 2 ? Location.Shell(parent) : Location.FileSystem(parent);
            case LocationKind.Zip:
                if (location.Query.Length == 0)
                {
                    return PathText.GetParent(location.Path) is { } archiveParent ? Location.FileSystem(archiveParent) : null;
                }

                var slash = location.Query.LastIndexOf('/');
                return Location.Zip(location.Path, slash < 0 ? string.Empty : location.Query[..slash]);
            case LocationKind.Shell when PathText.IsUnc(location.Path):
                return Location.Network;
            case LocationKind.Search when location.Path.Length > 0:
                return Location.FromKey(location.Path);
            default:
                return null;
        }
    }

    public IReadOnlyList<BreadcrumbSegment> GetBreadcrumbs(Location location)
    {
        var segments = new List<BreadcrumbSegment>();
        switch (location.Kind)
        {
            case LocationKind.FileSystem:
                AddFileSystemSegments(location.Path, segments);
                break;
            case LocationKind.Zip:
                AddFileSystemSegments(location.Path, segments);
                var accumulated = string.Empty;
                foreach (var part in location.Query.Split('/', StringSplitOptions.RemoveEmptyEntries))
                {
                    accumulated = accumulated.Length == 0 ? part : accumulated + "/" + part;
                    segments.Add(new BreadcrumbSegment(part, Location.Zip(location.Path, accumulated)));
                }

                break;
            case LocationKind.Shell when PathText.IsUnc(location.Path):
                segments.Add(new BreadcrumbSegment(Loc.Get("Nav_Network"), Location.Network));
                segments.Add(new BreadcrumbSegment(location.Path.TrimStart('\\'), location));
                break;
            case LocationKind.Search:
                if (Location.FromKey(location.Path) is { } scope)
                {
                    segments.AddRange(GetBreadcrumbs(scope));
                }

                segments.Add(new BreadcrumbSegment(GetTitle(location), location));
                break;
            default:
                segments.Add(new BreadcrumbSegment(GetTitle(location), location));
                break;
        }

        return segments;
    }

    private void AddFileSystemSegments(string path, List<BreadcrumbSegment> segments)
    {
        var normalized = PathText.Normalize(path);

        foreach (var id in KnownFolders.QuickAccessFolders)
        {
            if (KnownFolders.GetPath(id) is { } knownPath && PathText.IsSameOrChild(knownPath, normalized))
            {
                segments.Add(new BreadcrumbSegment(KnownFolderNames.NameFor(id) ?? PathText.GetName(knownPath), Location.FileSystem(knownPath)));
                AddRelative(knownPath, normalized, segments);
                return;
            }
        }

        foreach (var root in _factory.CloudRoots)
        {
            if (PathText.IsSameOrChild(root.Path, normalized))
            {
                segments.Add(new BreadcrumbSegment(root.Name, Location.FileSystem(root.Path)));
                AddRelative(root.Path, normalized, segments);
                return;
            }
        }

        if (PathText.IsUnc(normalized))
        {
            var parts = PathText.GetSegments(normalized);
            if (IsWslPath(normalized))
            {
                segments.Add(new BreadcrumbSegment(Loc.Get("Nav_Linux"), Location.Linux));
                for (var i = 1; i < parts.Count; i++)
                {
                    segments.Add(new BreadcrumbSegment(PathText.GetName(parts[i]), Location.FileSystem(parts[i])));
                }

                return;
            }

            segments.Add(new BreadcrumbSegment(Loc.Get("Nav_Network"), Location.Network));
            for (var i = 0; i < parts.Count; i++)
            {
                var target = i == 0 ? Location.Shell(parts[i]) : Location.FileSystem(parts[i]);
                segments.Add(new BreadcrumbSegment(i == 0 ? parts[i].TrimStart('\\') : PathText.GetName(parts[i]), target));
            }

            return;
        }

        segments.Add(new BreadcrumbSegment(Loc.Get("Nav_ThisPC"), Location.ThisPC));
        var pieces = PathText.GetSegments(normalized);
        for (var i = 0; i < pieces.Count; i++)
        {
            var title = i == 0 ? DriveTitle(pieces[i]) : PathText.GetName(pieces[i]);
            segments.Add(new BreadcrumbSegment(title, Location.FileSystem(pieces[i])));
        }
    }

    private static void AddRelative(string root, string path, List<BreadcrumbSegment> segments)
    {
        var relative = path.Length > root.TrimEnd('\\').Length ? path[(root.TrimEnd('\\').Length + 1)..] : string.Empty;
        var current = root.TrimEnd('\\');
        foreach (var part in relative.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            current = current + "\\" + part;
            segments.Add(new BreadcrumbSegment(part, Location.FileSystem(current)));
        }
    }

    private static string DriveTitle(string root)
    {
        var drive = DriveInfoSafe.TryGet(root);
        var letter = root.TrimEnd('\\');
        if (drive is null)
        {
            return letter;
        }

        var label = string.IsNullOrWhiteSpace(drive.Label) ? ItemFactory.DefaultDriveLabel(drive.Type) : drive.Label;
        return $"{label} ({letter})";
    }

    private string FileSystemTitle(string path)
    {
        if (PathText.IsDriveRoot(path))
        {
            return DriveTitle(path);
        }

        foreach (var root in _factory.CloudRoots)
        {
            if (string.Equals(PathText.Normalize(root.Path), PathText.Normalize(path), StringComparison.OrdinalIgnoreCase))
            {
                return root.Name;
            }
        }

        return KnownFolderNames.DisplayNameFor(path) ?? PathText.GetName(path);
    }

    private static string ShellTitle(string parsingName)
    {
        return parsingName.TrimStart('\\').Length > 0 && PathText.IsUnc(parsingName) ? parsingName.TrimStart('\\') : parsingName;
    }

    private static Location? ResolveNamed(string text)
    {
        foreach (var kind in new[] { LocationKind.Home, LocationKind.Gallery, LocationKind.ThisPC, LocationKind.Network, LocationKind.Linux, LocationKind.RecycleBin, LocationKind.Settings })
        {
            var key = "Nav_" + kind;
            if (string.Equals(text, Loc.Get(key), StringComparison.CurrentCultureIgnoreCase) ||
                string.Equals(text, Loc.GetInvariant(key), StringComparison.OrdinalIgnoreCase))
            {
                return new Location(kind);
            }
        }

        return null;
    }

    private static Location? MapVirtual(string parsingName)
    {
        if (parsingName.Contains("20D04FE0-3AEA-1069-A2D8-08002B30309D", StringComparison.OrdinalIgnoreCase))
        {
            return Location.ThisPC;
        }

        if (parsingName.Contains("645FF040-5081-101B-9F08-00AA002F954E", StringComparison.OrdinalIgnoreCase))
        {
            return Location.RecycleBin;
        }

        if (parsingName.Contains("F02C1A0D-BE21-4350-88B0-7367FC96EF3C", StringComparison.OrdinalIgnoreCase))
        {
            return Location.Network;
        }

        return Location.Shell(parsingName);
    }

    private static ResolvedInput ResolvePath(string text)
    {
        var normalized = PathText.Normalize(text);
        if (IsWslRootOnly(normalized))
        {
            return new ResolvedInput(Location.Linux, null);
        }

        if (PathText.IsUnc(normalized) && normalized.Count(character => character == '\\') == 2)
        {
            return new ResolvedInput(Location.Shell(normalized), null);
        }

        if (Directory.Exists(normalized))
        {
            return new ResolvedInput(Location.FileSystem(normalized), null);
        }

        if (File.Exists(normalized))
        {
            return ZipService.IsZipPath(normalized)
                ? new ResolvedInput(Location.Zip(normalized, string.Empty), null)
                : new ResolvedInput(null, normalized);
        }

        if (ZipService.SplitArchivePath(normalized) is { } zip)
        {
            return new ResolvedInput(Location.Zip(zip.Archive, zip.Inner), null);
        }

        return new ResolvedInput(null, null);
    }

    private static bool IsWslPath(string path)
    {
        return path.StartsWith(@"\\wsl$", StringComparison.OrdinalIgnoreCase) || path.StartsWith(@"\\wsl.localhost", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsWslRootOnly(string path)
    {
        return string.Equals(path, @"\\wsl$", StringComparison.OrdinalIgnoreCase) || string.Equals(path, @"\\wsl.localhost", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsWslRoot(string path)
    {
        return IsWslPath(path) && path.Count(character => character == '\\') == 3;
    }
}
